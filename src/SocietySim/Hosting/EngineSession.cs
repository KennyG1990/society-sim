using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SocietySim.Hosting;

public sealed record CheckpointReceipt(string Ticket, string State, string? PayloadSha256 = null, string? Error = null);
public sealed record SessionStats(string World, string[] Enabled, int? BoundIdentities, int? MemoryActors,
    int? Observations, int? Accounts, int? Workers, int? MealSchedules, long? WorkdayTick, int? CivicUnits)
{
    public EpochSummary? Epoch { get; init; }
}

/// <summary>One host thread owns a session. A checkpoint slot admits one writer.</summary>
public sealed partial class EngineSession : IDisposable
{
    private static readonly byte[] Header = "SocietySim.Host/1\n"u8.ToArray();
    private const int MaxCheckpointBytes = 128 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // JSON can hold null where a row belongs, in a call as well as in a save. No module expects that.
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RefuseEmptyRows } }
    };
    private static readonly JsonSerializerOptions Tolerant = new(Json) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };
    private sealed record Image(string World, MemoryImage? Memory = null, LedgerImage? Economy = null, CivicChange[]? Civic = null,
        WorkdayImage? Workday = null, ActorIdentity[]? Identities = null, BehaviorImage? Behavior = null,
        SocialImage? Social = null,
        CommerceImage? Commerce = null,
        DeliberationImage? Deliberation = null,
        InstitutionImage? Institution = null,
        CooperationImage? Cooperation = null)
    {
        public EpochMetadata? Epoch { get; init; }
        public LifecycleImage? Lifecycle { get; init; }
        public ContestImage? Contests { get; init; }
        public HouseholdImage? Households { get; init; }
        public ChronicleImage? Chronicle { get; init; }
        public MarketsImage? Markets { get; init; }
        public CoalitionsImage? Coalitions { get; init; }
        public AffectImage? Affect { get; init; }
        public SkillsImage? Skills { get; init; }
        public NetworkImage? Network { get; init; }
        public CommandImage? Command { get; init; }
        public RegionsImage? Regions { get; init; }
        public SensorsImage? Sensors { get; init; }
        public SupplyImage? Supply { get; init; }
        public QueuesImage? Queues { get; init; }
        public DiplomacyImage? Diplomacy { get; init; }
        public UpbringingImage? Upbringing { get; init; }
    }
    private Cooperation? cooperation;
    private Institution? institution;
    private Deliberation? deliberation;
    private Commerce? commerce;
    private LifecycleBook? lifecycle;
    private ContestBook? contests;
    private HouseholdBook? households;
    private UpbringingBook? upbringing;
    private ChronicleBook? chronicle;
    private MarketsBook? markets;
    private CoalitionsBook? coalitions;
    private AffectBook? affect;
    private SkillsBook? skills;
    private HashSet<(string ActorId, long Tick)>? parkedSkillsBusy;
    private HashSet<string>? parkedSkillsActors;
    private HashSet<string>? parkedSkillsReceipts;
    private HashSet<string>? parkedSkillsCoordinators;
    private NetworkBook? settlementNetwork;
    private HashSet<string>? parkedNetworkTransit;
    private HashSet<string>? parkedNetworkActors;
    private HashSet<string>? parkedNetworkAccounts;
    private CommandBook? command;
    private HashSet<string>? parkedCommandActors;
    private RegionsBook? regions;
    private SensorsBook? sensors;
    private SupplyBook? supply;
    private QueuesBook? queues;
    private DiplomacyBook? diplomacy;
    private readonly DecisionPacketBook decisionPackets = new();
    private HashSet<string>? parkedOwners;
    private Social? social;
    private readonly string world;
    private readonly string executionSession = Guid.NewGuid().ToString("N");
    private readonly string? slot;
    private FileStream? lease;
    private Image image;
    private long parkedImageMaxTick;
    private long parkedCardTick;
    private PersonalMemory? memory;
    private AccountLedger? economy;
    private CivicServices? civic;
    private Workday? workday;
    private ActorIdentities? identities;
    private Behavior? behavior;
    private HashSet<string> active = new(StringComparer.Ordinal);
    private bool disposed;
    private HostedContext? hostedContext;
    private readonly FactualReplies replies = new();
    private HashSet<string>? retrievalDomains;
    private string? latestTicket;
    private Task<CheckpointReceipt>? writer;

    public static EngineSession Connect(HostManifest manifest, string? checkpoint = null) => new(manifest, checkpoint, null);

    public static EngineSession OpenVerified(HostManifest manifest, string checkpoint, string expectedPayloadSha256) =>
        new(manifest, checkpoint, expectedPayloadSha256 ?? throw new ArgumentNullException(nameof(expectedPayloadSha256)));

    public static EngineSession OpenFromStream(HostManifest manifest, Stream checkpointStream, string? expectedPayloadSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(checkpointStream);
        return new(checkpointStream, manifest, expectedPayloadSha256);
    }

    public static EngineSession OpenFromBytes(HostManifest manifest, byte[] checkpointBytes, string? expectedPayloadSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(checkpointBytes);
        using var stream = new MemoryStream(checkpointBytes, writable: false);
        return new(stream, manifest, expectedPayloadSha256);
    }

    private EngineSession(HostManifest manifest, string? checkpoint, string? expectedHash)
    {
        var plan = RequirePlan(manifest);
        if (expectedHash != null && (checkpoint == null || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit)))
            throw new ArgumentException("A verified restore requires a checkpoint and its 64-digit SHA-256.");
        world = manifest.World;
        checkpointEncoding = manifest.CheckpointEncoding ?? "plain";
        compactionPolicy = manifest.Compaction ?? new CompactionPolicy();
        image = new(world);
        try
        {
            if (checkpoint != null)
            {
                slot = Path.GetFullPath(checkpoint);
                lease = Lock(slot + ".lock");
                ClearUnfinished(UnfinishedOf(slot));
                if (expectedHash != null || File.Exists(slot)) image = Read(slot, expectedHash);
            }
            Restore(plan, manifest);
        }
        catch
        {
            lease?.Dispose();
            throw;
        }
    }

    private EngineSession(Stream checkpointStream, HostManifest manifest, string? expectedHash)
    {
        var plan = RequirePlan(manifest);
        if (!checkpointStream.CanRead) throw new ArgumentException("Checkpoint stream must be readable.");
        if (expectedHash != null && (expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit)))
            throw new ArgumentException("A verified restore requires a 64-digit SHA-256.");
        world = manifest.World;
        checkpointEncoding = manifest.CheckpointEncoding ?? "plain";
        compactionPolicy = manifest.Compaction ?? new CompactionPolicy();
        image = ReadFromStream(checkpointStream, expectedHash);
        Restore(plan, manifest);
    }

    /// <summary>This save is fine, but what the manifest switches on doesn't go with it yet.</summary>
    private sealed class NotYetException(string message) : ArgumentException(message);
    private sealed class InTheWayException(string message) : InvalidOperationException(message);

    // Every module checks its own part, each in its own way. Whatever is wrong with a save ends in InvalidDataException with that reason. The manifest has been checked before.
    private void Restore(HostPlan plan, HostManifest manifest)
    {
        try
        {
            ValidateLoadedImage(image, plan);
            Apply(plan, manifest.RetrievalDomains, manifest.Judgment);
        }
        catch (Exception e) when (e is not (InvalidDataException or NotYetException or InTheWayException or OutOfMemoryException) && image != new Image(world))
        {
            throw new InvalidDataException($"Something in this save can't be right: {e.Message}", e);
        }
    }

    private void ValidateLoadedImage(Image loaded, HostPlan plan)
    {
        // Memory is checked before anything reads it, also when it stays switched off, because then it's written back as it is.
        // Apply takes this one over, so nothing is restored twice.
        var checkedMemory = loaded.Memory == null ? null : PersonalMemory.Restore(loaded.Memory);
        if (plan.Enabled.Contains("memory")) memory = checkedMemory;
        ValidateEstates(loaded);
        LoadTerminalActors(loaded);
        ValidateInstructions(loaded);
        ValidateProduction(loaded);
        ValidateSettlementHistory(loaded);
        ValidateWorkdayBridges(loaded);
        ValidateFundedDispatches(loaded);
        ValidateAdjudications(loaded);
        ValidateContests(loaded);
        if (loaded.Chronicle != null)
        {
            var restoredChronicle = ChronicleBook.Restore(loaded.Chronicle);
            if (loaded.Chronicle.Community != null)
            {
                ActorIdentities? restoredIds = loaded.Identities != null ? ActorIdentities.Restore(loaded.Identities) : null;
                if (restoredIds != null)
                    restoredChronicle.Community.ValidateIdentities(restoredIds);
                else if (plan.Enabled.Contains("identity") &&
                         loaded.Chronicle.Community.Facts.Any(f => f.Kind != "setAccess"))
                    throw new InvalidDataException("Missing identity state for stored community chronicle.");
                else if (checkedMemory != null)
                    restoredChronicle.Community.ValidateWitnesses(checkedMemory.Registered);
                else if (plan.Enabled.Contains("memory"))
                    restoredChronicle.Community.ValidateWitnesses(static _ => false);

                LifecycleBook? restoredLifecycle = loaded.Lifecycle != null && restoredIds != null
                    ? LifecycleBook.Restore(loaded.Lifecycle, restoredIds)
                    : null;
                restoredChronicle.Community.ValidateWithLifecycle(restoredLifecycle);
            }
        }
        ValidateMarkets(loaded, world);
        ValidateCoalitions(loaded);
        ValidateAffect(loaded);
        ValidateSkills(loaded);
        ValidateNetwork(loaded);
        ValidateCommand(loaded);
        if (loaded.Regions != null) RegionsBook.Restore(loaded.Regions);
        if (loaded.Sensors != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored sensors history.");
            if (loaded.Memory?.Cards?.Any(c => c.Domain == "intelligence" &&
                c.RecordId.StartsWith(SensorsBook.TrackEvidencePrefix, StringComparison.Ordinal)) == true)
                throw new InvalidDataException("Stored sensors history conflicts with manual 'sensors/' intelligence cards in memory.");
            SensorsBook.Restore(loaded.Sensors, ActorIdentities.Restore(loaded.Identities));
        }
        if (loaded.Supply != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored supply history.");
            SupplyBook.Restore(loaded.Supply, ActorIdentities.Restore(loaded.Identities));
        }
        if (loaded.Queues != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored queues history.");
            QueuesBook.Restore(loaded.Queues, ActorIdentities.Restore(loaded.Identities));
        }
        ValidateLadders(loaded);
        if (loaded.Diplomacy != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored diplomacy history.");
            DiplomacyBook.Restore(loaded.Diplomacy, ActorIdentities.Restore(loaded.Identities));
        }
        if (loaded.Upbringing != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored upbringing history.");
            var upgIds = identities ?? ActorIdentities.Restore(loaded.Identities);
            var upgLife = loaded.Lifecycle == null ? null : LifecycleBook.Restore(loaded.Lifecycle, upgIds);
            var upgHh = loaded.Households == null ? null : HouseholdBook.Restore(loaded.Households, upgIds);
            UpbringingBook.Restore(loaded.Upbringing, world, upgIds, upgLife, upgHh, loaded.Skills);
        }
        if (loaded.Social != null)
        {
            if (loaded.Identities == null)
                throw new InvalidDataException("Missing identity state for stored social history.");
            var checkedIds = identities ?? ActorIdentities.Restore(loaded.Identities);
            if (plan.Enabled.Contains("identity")) identities = checkedIds;
            var checkedSocial = Social.Restore(loaded.Social, checkedIds);
            checkedSocial.CheckRecordedRivals(loaded.Contests, checkedIds);
            if (plan.Enabled.Contains("social")) social = checkedSocial;
        }
        if (loaded.Workday != null)
        {
            var roster = ScheduledActors(loaded.Workday.Setup).ToHashSet(StringComparer.Ordinal);
            if (loaded.Behavior?.Autonomy != null &&
                (loaded.Behavior.Autonomy.Minds.Any(m => m.Goals != null && roster.Contains(m.Profile.ActorId)) ||
                 loaded.Behavior.Autonomy.Work?.Batches.Any(b => b.Returned == null && b.Last?.Kind != "delivered" &&
                     b.Unclaimed != true && roster.Contains(b.Holder)) == true))
                throw new InvalidDataException("Duplicate workday and commitment schedule.");
            if (roster.Any(who => Commerce.Worked(loaded.Commerce, who)))
                throw new InvalidDataException("Duplicate workday and commitment schedule.");
        }
        if (loaded.World != world) throw new InvalidDataException("Checkpoint belongs to a different world or save branch.");
    }

    private static HostPlan RequirePlan(HostManifest manifest)
    {
        var plan = ModuleCatalog.Check(manifest);
        if (!plan.Ready) throw new ArgumentException(string.Join("; ", plan.Problems.Select(p => $"{p.Module} {p.Code}: {p.Detail}")));
        return plan;
    }

    public HostPlan Configure(HostManifest manifest)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CheckForkMutation();
        var plan = RequirePlan(manifest);
        if (manifest.World != world) throw new ArgumentException("Reconfiguration must use the same world.");
        if ((manifest.CheckpointEncoding ?? "plain") != checkpointEncoding ||
            (manifest.Compaction ?? new CompactionPolicy()) != compactionPolicy)
            throw new ArgumentException("Reconnect to change checkpoint encoding.");
        Apply(plan, manifest.RetrievalDomains, manifest.Judgment);
        CommitForkMutation();
        EmitDelta(CurrentMaxTick(), "session", "configured", subjectId: world);
        return plan;
    }

    private void Apply(HostPlan plan, string[]? domains, string? judgment)
    {
        // Prepare the complete change before switching either module.
        var selected = plan.Enabled.ToHashSet(StringComparer.Ordinal);
        var nextMemory = selected.Contains("memory")
            ? memory ?? (image.Memory == null ? new PersonalMemory() : PersonalMemory.Restore(image.Memory)) : null;
        var networkForEconomy = settlementNetwork?.Capture() ?? image.Network;
        var nextEconomy = selected.Contains("economy")
            ? economy ?? (image.Economy == null ? new AccountLedger() : AccountLedger.Restore(image.Economy, networkForEconomy)) : null;
        var nextCivic = selected.Contains("law") || selected.Contains("witnessReports") || selected.Any(CivicServices.IsService)
            ? civic ?? (image.Civic == null ? new CivicServices() : CivicServices.Restore(image.Civic)) : null;
        var nextWorkday = selected.Contains("workday")
            ? workday ?? (image.Workday == null ? null : Workday.Restore(image.Workday, nextEconomy!)) : null;
        var nextIds = selected.Contains("identity")
            ? identities ?? (image.Identities == null ? new ActorIdentities() : ActorIdentities.Restore(image.Identities)) : null;
        if (nextIds != null)
            try { nextWorkday?.CheckRoster(nextIds); }
            catch (InvalidOperationException e) { throw new InTheWayException(e.Message); }
        var nextBehavior = selected.Contains("behavior")
            ? behavior ?? (image.Behavior == null ? new Behavior(world) : Behavior.Restore(world, image.Behavior, nextIds!)) : null;
        var nextSocial = selected.Contains("social")
            ? social ?? (image.Social == null ? new Social() : Social.Restore(image.Social, nextIds!)) : null;
        // Somebody can have died while this module was off, also in a save.
        nextSocial?.ForgetStandoffs(terminalActors);
        if (nextBehavior != null && (nextSocial?.Tick ?? social?.Tick ?? SocialImageTick(image.Social)) > nextBehavior.Now)
            throw new NotYetException("Social history is ahead of behavior. Align clocks before activation.");
        if (commerce?.Funded == true && (!selected.Contains("commerce") || nextEconomy == null))
            throw new InvalidOperationException("Drain funded orders and agreements first.");
        var parkedBook = selected.Contains("commerce") ? null : commerce ?? (image.Commerce == null ? null :
            Commerce.Restore(image.Commerce, nextEconomy ?? economy ?? (image.Economy == null ? null : AccountLedger.Restore(image.Economy, networkForEconomy)), world));
        if (parkedBook?.Funded == true)
            throw new InvalidDataException("A funded market requires commerce and economy.");
        if (commerce?.UsesAccounts == true && selected.Contains("commerce") && nextEconomy == null)
            throw new InvalidOperationException("Keep economy enabled with monetary market history.");
        var nextCommerce = selected.Contains("commerce") ? commerce ??
            (image.Commerce == null ? new Commerce(world) : Commerce.Restore(image.Commerce,nextEconomy,world)) : null;
        var economyForCommerce = economy?.Capture() ?? image.Economy;
        if (nextCommerce!=null && nextEconomy==null && economyForCommerce?.Transfers.Any(p=>p.Port is "trade" or "settlement" or "market" or "marketTax" or "caravan")==true)
            throw new InvalidDataException("Keep economy enabled with market payments.");
        if (selected.Contains("network") && nextEconomy == null &&
            (economy?.CaravanPaymentCount > 0 || image.Economy?.Transfers.Any(p => p.Port == "caravan") == true))
            throw new InvalidDataException("Keep economy enabled with caravan coin history.");
        if (selected.Contains("network") && nextCommerce == null &&
            (commerce?.NetworkTrades.Any() == true ||
             image.Commerce?.Events.Any(e =>
                 e.Input.Kind is "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn") == true))
            throw new InvalidDataException("Keep commerce enabled with caravan cargo history.");
        if (selected.Contains("network") && nextSocial == null &&
            (social?.CourierEvents.Any() == true ||
             image.Social?.Events.Any(e => e.Kind == "courier") == true))
            throw new InvalidDataException("Keep social enabled with courier message history.");
        var nextDeliberation = selected.Contains("deliberation") ? deliberation ??
            (image.Deliberation == null ? new Deliberation() : Deliberation.Restore(image.Deliberation,nextBehavior!,nextIds!)) : null;
        if (!selected.Contains("institutions") && (institution?.HasRecords == true || image.Institution?.Entries.Length > 0))
            throw new InvalidDataException("Keep the treasury authority enabled with its records.");
        var nextInstitution = selected.Contains("institutions") ? institution ??
            (image.Institution == null ? new Institution() : Institution.Restore(image.Institution,nextSocial!,nextEconomy!,nextIds!)) : null;
        var nextCooperation = selected.Contains("cooperation") ? cooperation ??
            Cooperation.Restore(image.Cooperation,nextBehavior!,nextEconomy!,nextSocial!,nextInstitution!) : null;
        var nextLifecycle = selected.Contains("identity") ? lifecycle ??
            (image.Lifecycle == null ? new LifecycleBook() : LifecycleBook.Restore(image.Lifecycle, nextIds!)) : null;
        var nextHouseholds = selected.Contains("identity") ? households ??
            (image.Households == null ? new HouseholdBook() : HouseholdBook.Restore(image.Households, nextIds!)) : null;
        var nextUpbringing = selected.Contains("identity") ? upbringing ??
            (image.Upbringing == null ? new UpbringingBook(world) : UpbringingBook.Restore(image.Upbringing, world, nextIds!, nextLifecycle, nextHouseholds, skills?.Capture() ?? image.Skills)) : null;
        var nextContests = selected.Contains("social") ? contests ??
            (image.Contests == null ? new ContestBook() : ContestBook.Restore(image.Contests, nextIds!)) : null;
        var nextChronicle = selected.Contains("chronicle") ? chronicle ??
            (image.Chronicle == null ? new ChronicleBook() : ChronicleBook.Restore(image.Chronicle)) : null;
        var nextMarkets = selected.Contains("markets") ? markets ??
            (image.Markets == null ? new MarketsBook() : MarketsBook.Restore(
                image.Markets, nextEconomy!, nextCommerce!, nextInstitution!, nextSocial!,
                nextCivic ?? civic ?? (image.Civic == null ? null : CivicServices.Restore(image.Civic)), nextIds!)) : null;
        var nextCoalitions = selected.Contains("coalitions") ? coalitions ??
            (image.Coalitions == null ? new CoalitionsBook() : CoalitionsBook.Restore(
                image.Coalitions, nextIds!, nextSocial!, nextLifecycle,
                RetiredWithoutExit(nextBehavior ?? behavior, image, nextSocial!, nextLifecycle),
                (obs, off, ev, at, reqSite, breachSite, sc) =>
                    CoalitionEvidenceBasis(obs, off, ev, at, reqSite, breachSite,
                        nextMemory ?? memory ?? (image.Memory == null ? null : PersonalMemory.Restore(image.Memory)), nextSocial!, sc))) : null;
        if (nextBehavior != null && (nextCoalitions?.Tick ?? coalitions?.Tick ?? CoalitionImageTick(image.Coalitions)) > nextBehavior.Now)
            throw new NotYetException("Coalition history is ahead of behavior. Align clocks before activation.");
        // What goes off in this very call isn't in the image yet, so moods are checked against the live one (#629).
        var affectSocial = selected.Contains("affect") && affect == null && image.Affect != null
            ? nextSocial ?? social ?? (image.Social == null ? null : Social.Restore(image.Social, nextIds!))
            : nextSocial;
        var affectMem = selected.Contains("affect") && affect == null && image.Affect != null
            ? nextMemory ?? memory ?? (image.Memory == null ? null : PersonalMemory.Restore(image.Memory))
            : nextMemory;
        var nextAffect = selected.Contains("affect") ? affect ??
            (image.Affect == null ? new AffectBook() : AffectBook.Restore(
                image.Affect, nextIds!, affectSocial, nextLifecycle, affectMem,
                RetiredWithoutExit(nextBehavior ?? behavior, image, affectSocial, nextLifecycle))) : null;
        if (nextBehavior != null && (nextAffect?.Tick ?? affect?.Tick ?? AffectImageTick(image.Affect)) > nextBehavior.Now)
            throw new NotYetException("Affect history is ahead of behavior. Align clocks before activation.");
        var skillsSoc = nextSocial ?? social;
        var skillsLife = nextLifecycle ?? lifecycle;
        var skillsEcon = nextEconomy ?? economy;
        var skillsComm = nextCommerce ?? commerce;
        var skillsWork = nextWorkday ?? workday;
        var skillsBeh = nextBehavior ?? behavior;
        var skillsInst = nextInstitution ?? institution;
        SkillsBook? nextSkills = null;
        if (selected.Contains("skills"))
        {
            nextSkills = skills ?? (image.Skills == null
                ? new SkillsBook()
                : RestoreSkillsFromImage(
                    image, nextIds!, skillsSoc, skillsLife, skillsEcon, skillsComm, skillsWork, skillsBeh, skillsInst, networkForEconomy));
        }
        long activeSkillsTick = nextSkills?.Tick ?? skills?.Tick ?? SkillsImageTick(image.Skills);
        if (nextBehavior != null && activeSkillsTick > nextBehavior.Now)
            throw new NotYetException("Skills history is ahead of behavior. Align clocks before activation.");
        if (nextBehavior != null)
            nextBehavior.TrackWorkCompletions = nextSkills != null || skills != null || image.Skills != null;
        HashSet<(string ActorId, long Tick)>? nextParkedSkillsBusy = null;
        HashSet<string>? nextParkedSkillsActors = null;
        HashSet<string>? nextParkedSkillsReceipts = null;
        HashSet<string>? nextParkedSkillsCoordinators = null;
        if (nextSkills == null && skills != null)
        {
            nextParkedSkillsBusy = skills.BookedShiftsCopy();
            nextParkedSkillsActors = skills.ActorsWithHistory();
            nextParkedSkillsReceipts = skills.ProcedureReceiptsCopy();
            nextParkedSkillsCoordinators = skills.ActiveCrewCoordinatorsCopy();
        }
        else if (nextSkills == null && image.Skills != null)
        {
            var idsForSkills = nextIds ?? identities ?? ActorIdentities.Restore(image.Identities!);
            var parkedSkills = RestoreSkillsFromImage(
                image, idsForSkills, skillsSoc, skillsLife, skillsEcon, skillsComm, skillsWork, skillsBeh, skillsInst, networkForEconomy);
            nextParkedSkillsBusy = parkedSkills.BookedShiftsCopy();
            nextParkedSkillsActors = parkedSkills.ActorsWithHistory();
            nextParkedSkillsReceipts = parkedSkills.ProcedureReceiptsCopy();
            nextParkedSkillsCoordinators = parkedSkills.ActiveCrewCoordinatorsCopy();
        }
        var netSoc = nextSocial ?? social;
        var netLife = nextLifecycle ?? lifecycle;
        var netEcon = nextEconomy ?? economy;
        var netComm = nextCommerce ?? commerce;
        var netChron = nextChronicle ?? chronicle;
        var netBeh = nextBehavior ?? behavior;
        var netInst = nextInstitution ?? institution;
        NetworkBook? nextNetwork = null;
        if (selected.Contains("network"))
        {
            nextNetwork = settlementNetwork ?? (image.Network == null
                ? new NetworkBook()
                : RestoreNetworkFromImage(
                    image, nextIds!, netSoc, netLife, netEcon, netComm, netChron, netBeh, netInst));
        }
        long activeNetworkTick = nextNetwork?.Tick ?? settlementNetwork?.Tick ?? NetworkImageTick(image.Network);
        if (nextBehavior != null && activeNetworkTick > nextBehavior.Now)
            throw new NotYetException("Settlement network history is ahead of behavior. Align clocks before activation.");
        HashSet<string>? nextParkedNetworkTransit = null;
        HashSet<string>? nextParkedNetworkActors = null;
        HashSet<string>? nextParkedNetworkAccounts = null;
        if (nextNetwork == null && settlementNetwork != null)
        {
            nextParkedNetworkTransit = settlementNetwork.ActiveParticipantsCopy();
            nextParkedNetworkActors = settlementNetwork.ActorsWithHistoryCopy();
            nextParkedNetworkAccounts = settlementNetwork.ActiveAccountsCopy();
        }
        else if (nextNetwork == null && image.Network != null)
        {
            var idsForNet = nextIds ?? identities ?? ActorIdentities.Restore(image.Identities!);
            var parkedNet = RestoreNetworkFromImage(
                image, idsForNet, netSoc, netLife, netEcon, netComm, netChron, netBeh, netInst);
            nextParkedNetworkTransit = parkedNet.ActiveParticipantsCopy();
            nextParkedNetworkActors = parkedNet.ActorsWithHistoryCopy();
            nextParkedNetworkAccounts = parkedNet.ActiveAccountsCopy();
        }
        var idsForCmd = nextIds ?? identities ?? (image.Identities == null ? null : ActorIdentities.Restore(image.Identities));
        var cmdSoc = nextSocial ?? social;
        var cmdLife = nextLifecycle ?? lifecycle ??
            (image.Lifecycle == null || idsForCmd == null ? null : LifecycleBook.Restore(image.Lifecycle, idsForCmd));
        var cmdBeh = nextBehavior ?? behavior;
        var cmdRetired = RetiredWithoutExit(cmdBeh, image, cmdSoc, cmdLife);
        var cmdExited = (cmdSoc?.EventsSnapshot() ?? image.Social?.Events ?? [])
            .Where(e => e.Kind == "exit").Select(e => e.ActorId).ToHashSet(StringComparer.Ordinal);
        bool IsCmdDeparted(string a) =>
            terminalActors.Contains(a) ||
            cmdRetired.ContainsKey(a) ||
            cmdLife?.IsInactive(a) == true ||
            cmdExited.Contains(a);
        CommandBook? nextCommand = null;
        if (selected.Contains("command"))
        {
            nextCommand = command ?? (image.Command == null
                ? new CommandBook()
                : CommandBook.Restore(image.Command, nextIds!, IsCmdDeparted));
        }
        HashSet<string>? nextParkedCommandActors = null;
        if (nextCommand == null && command != null)
        {
            nextParkedCommandActors = command.ActiveParticipantIdsCopy();
        }
        else if (nextCommand == null && image.Command != null)
        {
            var parkedCmd = CommandBook.Restore(image.Command, idsForCmd!, IsCmdDeparted);
            nextParkedCommandActors = parkedCmd.ActiveParticipantIdsCopy();
        }
        RegionsBook? nextRegions = null;
        if (selected.Contains("regions"))
        {
            nextRegions = regions ?? (image.Regions == null ? new RegionsBook() : RegionsBook.Restore(image.Regions));
        }
        SensorsBook? nextSensors = null;
        if (selected.Contains("sensors"))
        {
            var memForSensors = nextMemory?.Capture() ?? memory?.Capture() ?? image.Memory;
            if (memForSensors?.Cards?.Any(c => c.Domain == "intelligence" &&
                c.RecordId.StartsWith(SensorsBook.TrackEvidencePrefix, StringComparison.Ordinal)) == true)
                throw new InTheWayException("Cannot enable sensors while manual 'sensors/' intelligence cards exist in memory.");
            nextSensors = sensors ?? (image.Sensors == null ? new SensorsBook() : SensorsBook.Restore(image.Sensors, nextIds!));
        }
        SupplyBook? nextSupply = null;
        if (selected.Contains("supply"))
        {
            nextSupply = supply ?? (image.Supply == null ? new SupplyBook() : SupplyBook.Restore(image.Supply, nextIds!));
        }
        QueuesBook? nextQueues = null;
        if (selected.Contains("queues"))
            nextQueues = queues ?? (image.Queues == null ? new QueuesBook() : QueuesBook.Restore(image.Queues, nextIds!));
        DiplomacyBook? nextDiplomacy = null;
        if (selected.Contains("diplomacy"))
            nextDiplomacy = diplomacy ?? (image.Diplomacy == null ? new DiplomacyBook() : DiplomacyBook.Restore(image.Diplomacy, nextIds!));
        image = new(world, nextMemory == null ? memory?.Capture() ?? image.Memory : null,
            nextEconomy == null ? economy?.Capture() ?? image.Economy : null,
            nextCivic == null ? civic?.Capture() ?? image.Civic : null,
            nextWorkday == null ? workday?.Capture() ?? image.Workday : null,
            nextIds == null ? identities?.Capture() ?? image.Identities : null,
            nextBehavior == null ? behavior?.Capture() ?? image.Behavior : null,
            nextSocial == null ? social?.Capture() ?? image.Social : null,
            nextCommerce == null ? commerce?.Capture() ?? image.Commerce : null,
            nextDeliberation == null ? deliberation?.Capture() ?? image.Deliberation : null,
            nextInstitution == null ? institution?.Capture() ?? image.Institution : null,
            nextCooperation == null ? cooperation?.Capture() ?? image.Cooperation : null)
        {
            Lifecycle = nextLifecycle == null ? lifecycle?.Capture() ?? image.Lifecycle : null,
            Contests = nextContests == null ? contests?.Capture() ?? image.Contests : null,
            Households = nextHouseholds == null ? households?.Capture() ?? image.Households : null,
            Chronicle = nextChronicle == null ? chronicle?.Capture() ?? image.Chronicle : null,
            Markets = nextMarkets == null ? markets?.Capture() ?? image.Markets : null,
            Coalitions = nextCoalitions == null ? coalitions?.Capture() ?? image.Coalitions : null,
            Affect = nextAffect == null ? affect?.Capture() ?? image.Affect : null,
            Skills = nextSkills == null ? skills?.Capture() ?? image.Skills : null,
            Network = nextNetwork == null ? settlementNetwork?.Capture() ?? image.Network : null,
            Command = nextCommand == null ? command?.Capture() ?? image.Command : null,
            Regions = nextRegions == null ? regions?.Capture() ?? image.Regions : null,
            Sensors = nextSensors == null ? sensors?.Capture() ?? image.Sensors : null,
            Supply = nextSupply == null ? supply?.Capture() ?? image.Supply : null,
            Queues = nextQueues == null ? queues?.Capture() ?? image.Queues : null,
            Diplomacy = nextDiplomacy == null ? diplomacy?.Capture() ?? image.Diplomacy : null,
            Upbringing = nextUpbringing == null ? upbringing?.Capture() ?? image.Upbringing : null
        };
        cooperation = nextCooperation;
        institution = nextInstitution;
        deliberation = nextDeliberation;
        commerce = nextCommerce;
        lifecycle = nextLifecycle;
        households = nextHouseholds;
        upbringing = nextUpbringing;
        contests = nextContests;
        chronicle = nextChronicle;
        markets = nextMarkets;
        coalitions = nextCoalitions;
        affect = nextAffect;
        skills = nextSkills;
        settlementNetwork = nextNetwork;
        command = nextCommand;
        regions = nextRegions;
        sensors = nextSensors;
        supply = nextSupply;
        queues = nextQueues;
        diplomacy = nextDiplomacy;
        parkedSkillsBusy = nextParkedSkillsBusy;
        parkedSkillsActors = nextParkedSkillsActors;
        parkedSkillsReceipts = nextParkedSkillsReceipts;
        parkedSkillsCoordinators = nextParkedSkillsCoordinators;
        parkedNetworkTransit = nextParkedNetworkTransit;
        parkedNetworkActors = nextParkedNetworkActors;
        parkedNetworkAccounts = nextParkedNetworkAccounts;
        parkedCommandActors = nextParkedCommandActors;
        parkedOwners = parkedBook?.Commitments();
        parkedShifts = parkedBook?.BatchTicks;
        parkedExits = image.Social?.Events.Where(e=>e.Kind=="exit").GroupBy(e=>e.ActorId,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.First().Tick,StringComparer.Ordinal);
        if (nextLifecycle == null && image.Lifecycle != null)
        {
            var tmpLife = LifecycleBook.Restore(image.Lifecycle, nextIds ?? identities ?? ActorIdentities.Restore(image.Identities!));
            var seenIds = image.Lifecycle.Events.Select(e => e.ActorId).Distinct(StringComparer.Ordinal).ToArray();
            parkedLifecycleInactive = seenIds.Where(tmpLife.IsInactive).ToHashSet(StringComparer.Ordinal);
            parkedLifecycleNonWorkers = seenIds.Where(a => !tmpLife.CanWork(a)).ToHashSet(StringComparer.Ordinal);
        }
        else
        {
            parkedLifecycleInactive = null;
            parkedLifecycleNonWorkers = null;
        }
        if (nextHouseholds == null && image.Households != null)
        {
            var tmpHh = HouseholdBook.Restore(image.Households, nextIds ?? identities ?? ActorIdentities.Restore(image.Identities!));
            var hhIds = image.Households.Events.SelectMany(e => new[] { e.ActorId, e.DependentId, e.CaregiverId })
                .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).ToArray();
            parkedHouseholdActors = hhIds.Where(a => tmpHh.HasActiveMembershipOrShift(a)).ToHashSet(StringComparer.Ordinal);
        }
        else
        {
            parkedHouseholdActors = null;
        }
        hostedContext?.Dispose();
        hostedContext = null;
        replies.Clear();
        decisionPackets.Clear();
        ResetSnapshots();
        active = selected;
        currentPlan = plan;
        currentDomains = domains?.ToArray();
        retrievalDomains = domains?.ToHashSet(StringComparer.Ordinal);
        memory = nextMemory;
        economy = nextEconomy;
        civic = nextCivic;
        workday = nextWorkday;
        identities = nextIds;
        behavior = nextBehavior;
        if (behavior != null && judgment != null) behavior.Judges = judgment == "own";
        social = nextSocial;
        if (social != null)
        {
            social.Recorded = contests;
            social.LeaningOf = nextBehavior == null ? null : nextBehavior.LeaningOf;
        }
        if (social != null)
        {
            social.NormImpact = coalitions == null ? null : coalitions.NormImpact;
            social.NormTargets = coalitions == null ? null : coalitions.NormTargets;
            social.GotToKnow = nextBehavior == null ? null : nextBehavior.GotToKnow;
        }
        behavior?.AttachSocial(social);
        if (behavior!=null)
        {
            behavior.Unscheduled=Unscheduled;
            behavior.ProductionShift=ProductionShift;
            behavior.SkillsShift=SkillsBusyAt;
            behavior.NetworkTransit=NetworkInTransit;
            behavior.WorkdayOwned=actor=>ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(actor);
            behavior.ActorDeparted=Departed;
            behavior.ActorEnded=EndedAt;
            behavior.ActorCanWork=CanWorkLifecycle;
            behavior.SkillOf=(actor,domain)=>skills==null ? (0,10_000) : (skills.LevelAt(actor,domain,Math.Max(SkillsTick,behavior.Now)),skills.TalentOf(actor,domain));
            behavior.ShortageDelta=(atTick,kind,actorId,siteId,ticketId)=>
                EmitDelta(atTick,"behavior",kind,actorId:actorId,siteId:siteId,referenceId:ticketId);
            behavior.GroupDelta=(atTick,group,siteId,projectId)=>EmitDelta(atTick,"behavior","groupChoice",siteId:siteId,subjectId:group,referenceId:projectId);
            behavior.HazardDelta=(atTick,kind,actorId,siteId,subjectId,conditionId,severity)=>
                EmitDelta(atTick,"behavior",kind,actorId:actorId,siteId:siteId,subjectId:subjectId,referenceId:conditionId,amount:severity);
            behavior.DiscretionaryDelta=(atTick,kind,actorId,siteId,subjectId,refId,score)=>
                EmitDelta(atTick,"behavior",kind,actorId:actorId,siteId:siteId,subjectId:subjectId,referenceId:refId,amount:score);
            behavior.PlacementDelta=(atTick,actorId,fromSite,toSite,reason)=>
            {
                EmitDelta(atTick,"behavior","actorMoved",actorId:actorId,siteId:toSite,subjectId:fromSite,referenceId:reason);
                LearnAnnouncementsOnArrival(actorId, toSite, atTick, reason);
            };
            behavior.SustainedReleasedDelta=(atTick,actorId,siteId)=>
                LearnAnnouncementsOnArrival(actorId, siteId, atTick, "sustainedReleased");
            behavior.SocialBlocked=coalitions==null ? null : (actorId,otherId,siteId,atTick)=>
                coalitions.BlocksUnrestricted(actorId,otherId,siteId,atTick,ActiveDepSeq);
            behavior.SiteBlocked=coalitions==null ? null : (actorId,siteId,atTick)=>
                coalitions.BlocksSite(actorId,siteId,atTick,ActiveDepSeq);
            behavior.AffectState=affect==null ? null : affect.QuickState;
            behavior.AffectPeerResentment=affect==null ? null : affect.PeerResentment;
            behavior.BeforeNeedMutation=affect==null ? null : (actorId, atTick) =>
                affect.SyncActorBeforeNeedChange(actorId, atTick, behavior, identities, social, EmitDailyMoodDelta);
            behavior.SocialExchangeActive=()=>IsDeltaFeedActive("social","socialExchange");
            behavior.SocialExchangeDelta=(atTick,speakerId,listenerId,siteId,exchangeKind,subjectId,isPrivate)=>
                EmitSocialExchange(atTick,speakerId,listenerId,siteId,exchangeKind,subjectId,isPrivate);
            behavior.ResolveIdentity=actorId=>identities?.Resolve(new(ActorId:actorId));
        }
        if (behavior!=null) behavior.ParkedRelationships=social==null && (image.Social?.Events.Length>0 || image.Social?.Relations?.Together!=null);
        if (behavior != null) behavior.Planner = deliberation;
        if (behavior != null) behavior.Coordinator = cooperation == null ? null : this;
        if (behavior != null) behavior.AffectBias = affect == null ? null : affect.ScoreMultiplierBps;
        if (behavior != null) behavior.AffectCauses = affect == null ? null : affect.TopStepCauses;
        if (behavior != null)
        {
            behavior.RegionOperationBlocked = regions == null ? null : (actorId, siteId) =>
                regions.BlocksActorAtSite(actorId, siteId, "operation", identities!);
            behavior.RegionFacilityBlocked = regions == null ? null : (actorId, siteId) =>
                regions.BlocksActorAtSite(actorId, siteId, "facility", identities!);
            behavior.RegionTransitBlocked = regions == null ? null : (actorId, fromSiteId, toSiteId) =>
                regions.BlocksActorTransit(actorId, fromSiteId, toSiteId, identities!);
            behavior.RegionNames = regions == null ? null : regions.Names;
            behavior.RegionSites = regions == null ? null : () => regions.BoundSites;
            behavior.SensorTargetVisible = sensors == null ? null : (actorId, targetId, siteId, atTick) =>
                IsSensorTargetVisibleToActor(actorId, targetId, siteId, atTick);
            behavior.SensorSightingDisproven = sensors == null ? null : (actorId, targetId, siteId, sightingTick, atTick) =>
                sensors.IsSightingDisproven(actorId, targetId, siteId, null, sightingTick, atTick, identities!,
                    regions == null ? null : regions.RegionOfSite);
        }
        if (behavior != null)
        {
            behavior.SkillGranted = skills != null ? skills.GrantedByProcedure
                : parkedSkillsReceipts != null ? parkedSkillsReceipts.Contains : null;
            behavior.RuntimeRetainHabitatChanges = checkpointEncoding == "br2" ? compactionPolicy.RetainHabitatChanges : null;
            behavior.RuntimeRetainNeedDeltas = checkpointEncoding == "br2" ? compactionPolicy.RetainNeedDeltas : null;
            behavior.RuntimeRetainSettledOrders = checkpointEncoding == "br2" ? compactionPolicy.RetainSettledOrders : null;
            behavior.RuntimeRetainSettledHazards = checkpointEncoding == "br2" ? compactionPolicy.RetainSettledHazards : null;
            behavior.RuntimeRetainSustainedEvents = checkpointEncoding == "br2" ? compactionPolicy.RetainSustainedEvents : null;
        }
        commerce?.KeepState(checkpointEncoding == "br2" ? compactionPolicy.RetainTrades : null);
        if (markets != null) markets.RetainSignals = checkpointEncoding == "br2" ? compactionPolicy.RetainMarketSignals : null;
        if (memory != null)
        {
            memory.Social = social;
            memory.Affect = affect;
            memory.AffectListenerCanSee = CanListenerSeeAffectEvidence;
            memory.Sensors = sensors;
            memory.Identities = identities;
        }
        affect?.AttachDailyContext(behavior, identities, social, ActiveDepSeq, EmitDailyMoodDelta);
        if (affect != null) affect.Felt = memory == null ? null : memory.Feel;
        if (memory != null && identities != null)
            foreach (var actor in identities.ActorIds) memory.Register(actor);
        parkedImageMaxTick = ComputeParkedImageMaxTick(image);
        parkedCardTick = MaxTickOrZero(image.Memory?.Cards, c => c.Tick);
    }

    private Image Capture() => new(world, memory?.Capture() ?? image.Memory, economy?.Capture() ?? image.Economy,
        civic?.Capture() ?? image.Civic, workday?.Capture() ?? image.Workday, identities?.Capture() ?? image.Identities,
        behavior?.Capture() ?? image.Behavior, social?.Capture() ?? image.Social,
        commerce?.Capture() ?? image.Commerce,
        deliberation?.Capture() ?? image.Deliberation,
        institution?.Capture() ?? image.Institution,
        cooperation?.Capture() ?? image.Cooperation)
    {
        Lifecycle = lifecycle?.Capture() ?? image.Lifecycle,
        Contests = contests?.Capture() ?? image.Contests,
        Households = households?.Capture() ?? image.Households,
        Chronicle = chronicle?.Capture() ?? image.Chronicle,
        Markets = markets?.Capture() ?? image.Markets,
        Coalitions = coalitions?.Capture() ?? image.Coalitions,
        Affect = affect?.Capture() ?? image.Affect,
        Skills = skills?.Capture() ?? image.Skills,
        Network = settlementNetwork?.Capture() ?? image.Network,
        Command = command?.Capture() ?? image.Command,
        Regions = regions?.Capture() ?? image.Regions,
        Sensors = sensors?.Capture() ?? image.Sensors,
        Supply = supply?.Capture() ?? image.Supply,
        Queues = queues?.Capture() ?? image.Queues,
        Diplomacy = diplomacy?.Capture() ?? image.Diplomacy,
        Upbringing = upbringing?.Capture() ?? image.Upbringing
    };

    private Image CaptureCompacted()
    {
        var protectedObs = new HashSet<string>(
            civic?.ReferencedWitnessEventIds()
            ?? image.Civic?.Where(c => c.Report?.WitnessEventId != null).Select(c => c.Report!.WitnessEventId!)
                .Concat(image.Civic?.Where(c => c.Adjudication != null).SelectMany(c => c.Adjudication!.AdmissibleEvidenceIds) ?? [])
                .Concat(image.Civic?.Where(c => c.Appeal != null).SelectMany(c => c.Appeal!.NewEvidenceIds) ?? [])
                ?? [],
            StringComparer.Ordinal);
        foreach (string id in chronicle?.ReferencedEvidenceIds()
            ?? (image.Chronicle?.Entries.SelectMany(e => (e.EvidenceIds ?? []).Append(e.EntryId)) ?? [])
               .Concat(image.Chronicle?.Community?.Facts.SelectMany(f => (f.EvidenceIds ?? []).Append(f.EventId)) ?? []))
            protectedObs.Add(id);
        foreach (string id in coalitions?.ReferencedEvidenceIds()
            ?? image.Coalitions?.Events.Where(e => e.Breach != null).Select(e => e.Breach!.EvidenceId)
            ?? [])
            protectedObs.Add(id);
        foreach (string id in affect?.ReferencedEvidenceIds()
            ?? image.Affect?.Events.Select(e => e.Event?.EvidenceId ?? e.Support?.EvidenceId).Where(id => id != null).Select(id => id!)
            ?? [])
            protectedObs.Add(id);
        var memImg = memory != null ? memory.CaptureCompacted(compactionPolicy, protectedObs, LastEventTick()) : image.Memory;
        var ledImg = economy != null ? economy.CaptureCompacted(compactionPolicy) : image.Economy;
        var workImg = workday != null ? workday.CaptureCompacted(compactionPolicy) : image.Workday;
        var behImg = behavior != null ? behavior.CaptureCompacted(compactionPolicy.RetainHabitatChanges, compactionPolicy.RetainNeedDeltas, compactionPolicy.RetainSustainedEvents) : image.Behavior;
        long nextSeq = Math.Min(Volatile.Read(ref publishedEpoch)?.Sequence ?? 0L, long.MaxValue - 1) + 1;
        int foldedObs = memImg?.Compacted?.FoldedCount ?? 0;
        int foldedXfer = ledImg?.Compacted?.FoldedTransfers ?? 0;
        int foldedUses = workImg?.Compacted?.FoldedUses ?? 0;
        int foldedHab = behImg?.Autonomy?.FoldedMap?.FoldedThroughRevision ?? 0;
        int foldedNeed = behImg?.CompactedNeedDeltas?.FoldedCount ?? 0;
        var marketImg = markets?.Capture() ?? image.Markets;
        long foldedSignals = MarketsBook.DroppedSignals(marketImg);
        var tradeImg = commerce?.Capture() ?? image.Commerce;
        long foldedTrades = Commerce.DroppedTrades(tradeImg);
        var networkImg = settlementNetwork?.Capture() ?? image.Network;
        if (compactionPolicy.OmitCaravanManifests == true && networkImg != null)
            networkImg = networkImg with { Summary = networkImg.Summary with { CaravanManifests = [] } };
        return new(world, memImg, ledImg,
            civic?.Capture() ?? image.Civic, workImg, identities?.Capture() ?? image.Identities,
            behImg, social?.Capture() ?? image.Social,
            tradeImg,
            deliberation?.Capture() ?? image.Deliberation,
            institution?.Capture() ?? image.Institution,
            cooperation?.Capture() ?? image.Cooperation)
        {
            Lifecycle = lifecycle?.Capture() ?? image.Lifecycle,
            Contests = contests?.Capture() ?? image.Contests,
            Households = households?.Capture() ?? image.Households,
            Chronicle = chronicle?.CaptureCompacted(compactionPolicy.RetainCommunityFacts) ?? image.Chronicle,
            Markets = marketImg,
            Coalitions = coalitions?.Capture() ?? image.Coalitions,
            Affect = affect?.Capture() ?? image.Affect,
            Skills = skills?.Capture() ?? image.Skills,
            Network = networkImg,
            Command = command?.Capture() ?? image.Command,
            Regions = regions?.Capture() ?? image.Regions,
            Sensors = sensors?.Capture() ?? image.Sensors,
            Supply = supply?.Capture() ?? image.Supply,
            Queues = queues?.Capture() ?? image.Queues,
            Diplomacy = diplomacy?.Capture() ?? image.Diplomacy,
            Upbringing = upbringing?.Capture() ?? image.Upbringing,
            Epoch = new(1, nextSeq, foldedObs, foldedXfer, foldedUses)
            {
                FoldedHabitatChanges = foldedHab > 0 ? foldedHab : null,
                FoldedNeedDeltas = foldedNeed > 0 ? foldedNeed : null,
                FoldedMarketSignals = foldedSignals > 0 ? foldedSignals : null,
                FoldedTrades = foldedTrades > 0 ? foldedTrades : null
            }
        };
    }

    private Image CaptureForEncoding()
    {
        if (checkpointEncoding == "br2") return CaptureCompacted();
        // Other formats drop nothing, so they needn't say whose outcomes these are.
        var full = Capture();
        return full.Memory?.OwnOutcomes == null ? full : full with { Memory = full.Memory with { OwnOutcomes = null } };
    }

    private static IEnumerable<string> WorkAccounts(WorkdaySetup roster) =>
        roster.Residents.Select(x=>x.Account).Concat(roster.Routes.Select(x=>x.Employer))
            .Concat((roster.Meals??[]).SelectMany(m=>new[]{m.Seller,m.Account}));

    private static IEnumerable<string> ScheduledActors(WorkdaySetup? roster) =>
        roster == null ? [] : roster.Residents.Select(r => r.Actor).Concat((roster.Meals ?? []).Select(m => m.Actor));

    public bool Govern(CivicAct input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (input.Allocations?.Contains(null!) == true) throw new ArgumentException("A row is empty.");
        var council = Enabled(institution,"institutions");
        if (social!.Procedure(input.Group)!=null && input.Tick<SocialNow && !council.Repeated(input))
            throw new ArgumentException("Renew authority at the current tick.");
        if (social!.Managed(input.Group)) throw new ArgumentException("Automatic mandates are settled by the scheduler.");
        CheckParkedClock(input.Tick);
        if (input.Kind is "instruct" or "review" or "study" or "settleEstate" && !council.Repeated(input) &&
            (input.Tick < CoalitionsTick || input.Tick < AffectTick || input.Tick < SkillsTick || input.Tick < NetworkTick))
            throw new ArgumentException("Civic action predates an existing coalition, affect, skills, or network action.");
        if (input.Kind=="settleEstate")
            return RecordApplied(SettleEstate(input,council), input.Tick, "institutions", input.Kind,
                eventId: input.EventId, actorId: input.ActorId, otherActorId: input.Other, siteId: input.Site,
                subjectId: input.Group, referenceId: input.Reference, amount: input.Amount == 0 ? null : input.Amount);
        if (!council.Repeated(input))
        {
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Civic action predates an existing settlement network action.");
            if (Departed(input.ActorId) || (input.Other != null && Departed(input.Other)) ||
                (input.Kind is "enrollFacility" or "missFacility" && input.Reference != null && Departed(input.Reference)) ||
                input.Allocations?.Any(h => Departed(h.HeirId) || (h.CareForDependent != null && Departed(h.CareForDependent))) == true ||
                (input.Kind is "serve" or "instruct" or "maintainUtility" or "serveFacility" or "staffFacility" && input.Other != null && !CanWorkLifecycle(input.Other)))
                throw new ArgumentException("Actor is deceased, migrated, or lacks work eligibility.");
            if (input.Kind is "enrollFacility" or "missFacility" && input.Reference != null && NetworkInTransit(input.Reference))
                throw new ArgumentException("In-transit participant cannot hold local facility enrollment.");
        }
        if (input.Kind is "serve" or "instruct" or "maintainUtility" or "serveFacility" && !council.Repeated(input))
        {
            ModuleCatalog.CheckId(input.Other, "other");
            CheckPositionProvider(input.Other, input.Kind is "instruct" or "serveFacility" ? input.Reference : null);
            if (ProductionShift(input.Other!,input.Tick) || SkillsBusyAt(input.Other!, input.Tick) || NetworkInTransit(input.Other!) ||
                (input.Kind=="instruct" && (ProductionShift(input.Reference!,input.Tick) || SkillsBusyAt(input.Reference!, input.Tick) || NetworkInTransit(input.Reference!))) ||
                (input.Kind == "serveFacility" && input.Reference != null && NetworkInTransit(input.Reference)))
                throw new ArgumentException("A production, skills, or caravan shift already occupied this time.");
            if (input.Kind=="instruct") CheckAttendance(input);
            behavior?.CheckLabor(input.Other!);
        }
        if (input.Kind == "staffFacility" && !council.Repeated(input) && input.Other != null && NetworkInTransit(input.Other))
            throw new ArgumentException("In-transit participant cannot assume facility staffing role.");
        if (input.Kind=="charter" && input.Account is string account && !economy!.Protected(account))
        {
            var roster=workday?.Capture().Setup??image.Workday?.Setup;
            if (commerce?.Committed(account)==true || parkedOwners?.Contains(account)==true ||
                households?.HasActiveAccount(account)==true ||
                settlementNetwork?.UsesAccount(account)==true || parkedNetworkAccounts?.Contains(account)==true ||
                roster!=null && WorkAccounts(roster).Contains(account))
                throw new InvalidOperationException("A treasury needs a dedicated account. Enable dormant trade for this check.");
        }
        var applied=council.Execute(input,social!,economy!,civic,identities!,behavior);
        if (applied && input.Kind is "serve" or "instruct" or "maintainUtility" or "serveFacility") behavior?.BookLabor(input.Other!);
        if (applied && input.Kind=="instruct") behavior?.BookLabor(input.Reference!);
        bool isPrivate = input.Kind == "castSecretBallot";
        return RecordApplied(applied, input.Tick, "institutions", input.Kind, eventId: input.EventId,
            actorId: input.ActorId, otherActorId: isPrivate ? null : input.Other, siteId: input.Site,
            subjectId: input.Group, referenceId: input.Reference ?? input.BallotId ?? input.FacilityId ?? input.UtilityId,
            amount: input.Amount == 0 ? null : input.Amount, isPrivate: isPrivate);
    }
    private static long MarketImageTick(MarketsImage? img) =>
        img?.Events is { Length: > 0 } ev
            ? ev[^1] switch
            {
                { Config: { } c } => c.Tick,
                { Signal: { } s } => s.Tick,
                { Policy: { } p } => p.Tick,
                { Trade: { } t } => t.Tick,
                { Seizure: { } z } => z.Tick,
                _ => 0
            }
            : 0;
    private static long CoalitionImageTick(CoalitionsImage? img) =>
        img?.Events is { Length: > 0 } ev
            ? ev[^1] switch
            {
                { Form: { } f } => f.Tick,
                { Pledge: { } p } => p.Tick,
                { Action: { } a } => a.Tick,
                { Norm: { } n } => n.Tick,
                { Breach: { } b } => b.Tick,
                _ => 0
            }
            : 0;
    private static long AffectImageTick(AffectImage? img)
    {
        long t = img?.Events is { Length: > 0 } ev ? ev[^1].Event?.Tick ?? ev[^1].Support!.Tick : 0L;
        return Math.Max(t, img?.Daily?.Tick ?? 0L);
    }
    private static long SkillsImageTick(SkillsImage? img) =>
        img?.Events is { Length: > 0 } ev ? SkillsBook.TryEntryTick(ev[^1]) ?? 0 : 0;
    private static long SocialImageTick(SocialImage? img) =>
        img == null ? 0 : Math.Max(
            MaxTickOrZero(img.Events, e => e.Tick),
            Math.Max(MaxTickOrZero(img.Announcements, a => a.Tick), Math.Max(MaxTickOrZero(img.Relations?.Together, s => s.Last), img.Standoffs?.Last ?? 0)));
    private long SocialNow => Math.Max(Math.Max(behavior?.Now ?? image.Behavior?.Tick ?? 0, social?.Tick ?? 0),
        Math.Max(
            Math.Max(institution?.Tick ?? image.Institution?.Entries.LastOrDefault()?.Act.Tick ?? 0,
                commerce?.Tick ?? image.Commerce?.Events.LastOrDefault()?.Input.Tick ?? 0),
            Math.Max(markets?.Tick ?? MarketImageTick(image.Markets),
                Math.Max(coalitions?.Tick ?? CoalitionImageTick(image.Coalitions),
                    Math.Max(affect?.Tick ?? AffectImageTick(image.Affect),
                        Math.Max(skills?.Tick ?? SkillsImageTick(image.Skills),
                            NetworkTick))))));
    private static long MemoryImageTick(MemoryImage? img)
    {
        if (img == null) return 0;
        long t = img.Compacted?.FoldedThroughTick ?? 0;
        foreach (var e in img.Events) if (e.Tick > t) t = e.Tick;
        if (img.Cards != null) foreach (var c in img.Cards) if (c.LessonDepth != null && c.Tick > t) t = c.Tick;
        return t;
    }

    private static long CivicImageTick(CivicChange[]? civic)
    {
        if (civic == null || civic.Length == 0) return 0;
        long t = 0;
        foreach (var c in civic)
        {
            long ct = c.Report?.Tick ?? c.Adjudication?.Tick ?? c.Appeal?.Tick ?? 0;
            if (ct > t) t = ct;
        }
        return t;
    }

    private static long MaxTickOrZero<T>(T[]? items, Func<T, long> tickSelector)
    {
        if (items == null || items.Length == 0) return 0;
        long t = 0;
        foreach (var item in items)
        {
            long it = tickSelector(item);
            if (it > t) t = it;
        }
        return t;
    }

    private static long UpbringingImageTick(UpbringingImage? img) => img?.Tick ?? 0L;

    private static long ComputeParkedImageMaxTick(Image img)
    {
        long t = SocialImageTick(img.Social);
        t = Math.Max(t, MemoryImageTick(img.Memory));
        t = Math.Max(t, MaxTickOrZero(img.Households?.Events, e => e.Tick));
        t = Math.Max(t, MaxTickOrZero(img.Chronicle?.Entries, e => e.Tick));
        t = Math.Max(t, MaxTickOrZero(img.Chronicle?.Community?.Facts, f => f.Tick));
        t = Math.Max(t, img.Chronicle?.Community?.Compacted?.FoldedThroughTick ?? 0);
        t = Math.Max(t, MaxTickOrZero(img.Contests?.Outcomes, o => o.Tick));
        t = Math.Max(t, CivicImageTick(img.Civic));
        t = Math.Max(t, UpbringingImageTick(img.Upbringing));
        return t;
    }

    internal long CurrentMaxTick() => Math.Max(LastEventTick(), Math.Max(parkedCardTick, memory?.LastCardTick ?? 0L));

    // Memories fade by what has happened. Knowledge cards don't count: they say from when something is known, and that may lie ahead (#491).
    private long LastEventTick()
    {
        long t = Math.Max(SocialNow, parkedImageMaxTick);
        t = Math.Max(t, memory?.LastEventTick ?? 0L);
        t = Math.Max(t, LifecycleTick);
        t = Math.Max(t, households?.LastTick ?? 0L);
        t = Math.Max(t, upbringing?.Tick ?? UpbringingImageTick(image.Upbringing));
        t = Math.Max(t, workday?.Tick ?? image.Workday?.View.Tick ?? 0);
        t = Math.Max(t, chronicle?.LastTick ?? 0L);
        t = Math.Max(t, contests?.LastTick ?? 0L);
        t = Math.Max(t, civic?.LastTick ?? 0L);
        t = Math.Max(t, command?.Tick ?? (image.Command?.Tick ?? 0));
        t = Math.Max(t, regions?.Tick ?? (image.Regions?.Tick ?? 0));
        t = Math.Max(t, sensors?.Tick ?? (image.Sensors?.Tick ?? 0));
        t = Math.Max(t, supply?.Tick ?? (image.Supply?.Tick ?? 0));
        t = Math.Max(t, queues?.Tick ?? (image.Queues?.Tick ?? 0));
        t = Math.Max(t, diplomacy?.Tick ?? (image.Diplomacy?.Tick ?? 0));
        return t;
    }

    public InstitutionView ReadInstitution(CivicQuery query) =>
        Enabled(institution,"institutions").View(query,social!,economy!,SocialNow);

    public bool SuggestAction(ActionAdvice input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        if (Departed(input.ActorId)) throw new ArgumentException("Actor has departed.");
        if (NetworkInTransit(input.ActorId)) throw new ArgumentException("In-transit actor cannot accept local action advice.");
        if (behavior != null && behavior.Now < NetworkTick) throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Enabled(deliberation,"deliberation").Suggest(input,Decisions), CurrentMaxTick(),
            "deliberation", "suggestAction", actorId: input.ActorId, subjectId: input.ActionId, referenceId: input.AdviceId);
    }
    public bool SetAmbition(Ambition goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        CheckForkMutation();
        if (Departed(goal.ActorId)) throw new ArgumentException("Actor has departed.");
        if (NetworkInTransit(goal.ActorId)) throw new ArgumentException("In-transit actor cannot set local ambitions.");
        if (behavior != null && behavior.Now < NetworkTick) throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Enabled(deliberation,"deliberation").Set(goal, Decisions), CurrentMaxTick(),
            "deliberation", "setAmbition", actorId: goal.ActorId, subjectId: goal.NeedId);
    }
    private bool Departed(string actor) => terminalActors.Contains(actor) ||
        lifecycle?.IsInactive(actor) == true ||
        parkedLifecycleInactive?.Contains(actor) == true ||
        (social != null ? !social.Present(actor) : parkedExits?.ContainsKey(actor)==true);
    // The tick at which somebody died or left for good, also while social is switched off.
    private long? EndedAt(string actor)
    {
        long? died = lifecycle?.DiedAt(actor);
        long? left = social != null ? social.ExitedAt(actor) : parkedExits != null && parkedExits.TryGetValue(actor, out long tick) ? tick : null;
        return died == null || left < died ? left : died;
    }
    private bool CanWorkLifecycle(string actor) =>
        lifecycle != null ? lifecycle.CanWork(actor) : parkedLifecycleNonWorkers?.Contains(actor) != true;
    private Dictionary<string, long>? parkedExits;
    private HashSet<string>? parkedLifecycleInactive;
    private HashSet<string>? parkedLifecycleNonWorkers;
    private HashSet<string>? parkedHouseholdActors;
    private void CheckParkedClock(long tick)
    {
        if (image.Behavior is {} paused && tick>paused.Tick)
            throw new ArgumentException("Re-enable behavior before advancing the shared clock.");
    }
    public bool Measure(Reading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        CheckForkMutation();
        if (Departed(reading.ActorId)) throw new ArgumentException("Observer has departed.");
        if (NetworkInTransit(reading.ActorId)) throw new ArgumentException("In-transit observer cannot record local measurements.");
        if (behavior != null && behavior.Now < NetworkTick) throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Enabled(deliberation,"deliberation").Measure(reading,identities!), CurrentMaxTick(),
            "deliberation", "measure", eventId: reading.EventId, actorId: reading.ActorId, subjectId: reading.Study);
    }
    public Finding ReadStudy(Inquiry query) => Enabled(deliberation,"deliberation").View(query);

    private void CheckPositionProvider(string? actor,string? other)
    {
        if (behavior != null || image.Behavior is not { } parked) return;
        if (parked.Autonomy?.Minds.Any(m => m.Profile.ActorId == actor || m.Profile.ActorId == other) == true ||
            parked.Actors.Any(a => (a.ActorId == actor || a.ActorId == other) && a.Last?.State == "pending"))
            throw new ArgumentException("Re-enable behavior for enrolled or busy participants.");
    }

    public bool Trade(Trade request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book=Enabled(commerce,"commerce");
        if (request.Kind is "inherit" or "exportWorkday" or "contestLot" or "marketLot"
            or "crewCommit" or "crewConsume" or "crewRefund" or "apprenticeLoan" or "apprenticeReturn"
            or "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn")
            throw new ArgumentException("Use a consented estate settlement, contest, market trade, crew/apprenticeship, caravan, or workday bridge.");
        if (book.Repeated(request)) return false;
        if (request.Tick < CoalitionsTick)
            throw new ArgumentException("Trade predates an existing coalition action.");
        if (request.Tick < SkillsTick)
            throw new ArgumentException("Trade predates an existing skills action.");
        if (request.Tick < NetworkTick)
            throw new ArgumentException("Trade predates an existing settlement network action.");
        if (request.Kind=="settleDebts") CheckSettlementClock(request.ActorId,request.Tick);
        if (request.Kind=="shortage" && identities!=null && identities.Resolve(new(ActorId:request.ActorId))==null)
            throw new ArgumentException("Unknown reporter.");
        if (Departed(request.ActorId) || request.Other!=null && Departed(request.Other))
            throw new ArgumentException("Trading participant has departed.");
        if (NetworkInTransit(request.ActorId) || (request.Other != null && NetworkInTransit(request.Other)))
            throw new ArgumentException("In-transit caravan participant cannot execute local trades.");
        if (behavior!=null && request.Tick!=behavior.Now)
            throw new ArgumentException("Use the shared behavior tick.");
        CheckProcurement(request,book);
        AuthorizeWork(request);
        if (request.Conversion!=null) CheckConversion(request);
        if (request.Kind is "pickup" or "move" or "handover" or "deliver" or "return")
        {
            if (request.Kind == "handover") ModuleCatalog.CheckId(request.Other, "other");
            CheckPositionProvider(request.ActorId,request.Other);
            behavior?.RequireAvailable(request.ActorId,book.Location(request));
            if (request.Kind=="handover")
            {
                behavior?.CheckContact(request.ActorId,request.Other!,request.Tick);
                behavior?.RequireAvailable(request.Other!,request.Site ?? "");
            }
        }
        // A payment by itself is financial. Producing and moving stock consume actor time.
        string? worker=Commerce.Worker(request);
        bool marketBooking = worker != null || request.Kind == "buy" && request.Other != null;
        if (marketBooking)
        {
            var scheduled = ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).ToHashSet(StringComparer.Ordinal);
            if (worker != null && scheduled.Contains(worker) ||
                request.Kind is "buy" or "handover" && request.Other != null && scheduled.Contains(request.Other))
                throw new ArgumentException("Workday owns this actor's schedule.");
        }
        if (worker != null && !CanWorkLifecycle(worker) ||
            request.Kind == "handover" && !CanWorkLifecycle(request.Other!) ||
            request.Kind is "applyWork" or "freightBid" && !CanWorkLifecycle(request.ActorId))
            throw new ArgumentException("Actor lacks work eligibility in current lifecycle stage.");
        if (worker != null)
        {
            if (social?.Attending(worker, request.Tick) == true ||
                request.Kind == "handover" && social?.Attending(request.Other!, request.Tick) == true ||
                SkillsBusyAt(worker, request.Tick) ||
                request.Kind == "handover" && SkillsBusyAt(request.Other!, request.Tick) ||
                NetworkInTransit(worker) ||
                request.Kind == "handover" && NetworkInTransit(request.Other!))
                throw new ArgumentException("Instruction, skills shift, or caravan transit already occupies this tick.");
            CheckPositionProvider(worker, null);
            behavior?.CheckLabor(worker);
            if (request.Kind == "handover") behavior?.CheckLabor(request.Other!);
        }
        int maxSiteConcessions = request.Kind == "grantLease" && request.Site != null
            ? (institution?.MarketConcessionLimit(request.Site) ?? 1)
            : 1;
        var applied=book.Execute(request,economy,social,
            eligible:(actor,site,holder)=>CanHire(actor,site,request.Tick,holder),absent:Departed,
            maxSiteConcessions:maxSiteConcessions,
            blockedTrade:(a,b,site,good)=>coalitions?.BlocksTrade(a,b,site,good,request.Tick,ActiveDepSeq)==true,
            blockedLabor:(worker,employer,site,wage)=>coalitions?.BlocksLabor(worker,employer,site,null,wage,request.Tick,ActiveDepSeq)==true,
            blockedPair:(a,b,site)=>coalitions?.BlocksUnrestricted(a,b,site,request.Tick,ActiveDepSeq)==true);
        if (applied && worker!=null)
        {
            behavior?.BookLabor(worker);
            if (request.Kind=="handover") behavior?.BookLabor(request.Other!);
        }
        return RecordApplied(applied, request.Tick, "commerce", request.Kind, eventId: request.EventId,
            actorId: request.ActorId, otherActorId: request.Other, siteId: request.Site ?? request.Destination,
            subjectId: request.Good, referenceId: request.Reference ?? request.FirmId,
            amount: request.Units > 0 ? request.Units : (request.Price > 0 ? request.Price : null));
    }
    public TradeView ReadTrade() => Enabled(commerce,"commerce").View();

    public bool RecordSocial(SocialEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        CheckForkMutation(e.Tick);
        var network=Enabled(social,"social");
        if (e.Kind=="assemble" || (e.Kind is "join" or "leave" or "support" && e.Subject != null && network.Managed(e.Subject)))
            throw new ArgumentException("Managed membership comes from cooperation policies.");
        if (e.Entry != null) throw new ArgumentException("Invalid social event: entry is only set by the engine.");
        if (e.TakenBack != null) throw new ArgumentException("Invalid social event: takenBack is only set by the engine.");
        if (network.Repeated(e)) return false;
        if (e.Kind is "courier" or "announceDelivery" or "reading" or "instruction") throw new ArgumentException("Invalid social event: only the engine writes events of this kind.");
        if (e.Subject!=null && (network.Procedure(e.Subject)!=null || e.Mandate!=null) &&
            (e.Kind is "found" or "support" or "leave" or "join") && e.Tick<SocialNow)
            throw new ArgumentException("Use the current tick for membership and voting.");
        if (terminalActors.Contains(e.ActorId) || lifecycle?.IsInactive(e.ActorId) == true ||
            (e.Kind != "expose" && e.Other != null && (terminalActors.Contains(e.Other) || lifecycle?.IsInactive(e.Other) == true)))
            throw new ArgumentException("Actor has retired, migrated, or died.");
        CheckParkedClock(e.Tick);
        if (e.Kind == "leave" && e.Subject != null && institution?.HasFacilityRoleInGroup(e.Subject, e.ActorId) == true)
            throw new ArgumentException("Release facility staff and enrollment roles before leaving group.");
        if (e.Kind=="exit" && network.Outstanding(e.ActorId)) throw new ArgumentException("Resolve outstanding promises first.");
        if (e.Kind is "instruct" or "tell" or "lie" or "help" or "deception" or "promise" or "kept" or "broken" or "contest" or "rival" ||
            (e.Other != null && e.Kind is not ("expose" or "courier" or "bond")))
        {
            if (NetworkInTransit(e.ActorId) || (e.Other != null && NetworkInTransit(e.Other)))
                throw new ArgumentException("In-transit participant cannot hold local social contact.");
        }
        if (e.Other != null && e.Kind is not ("expose" or "bond")) CheckPositionProvider(e.ActorId,e.Other);
        CheckLatestCommitment(e.Tick);
        if (e.Kind == "exit" && e.Tick < CommandTick)
            throw new ArgumentException("Social exit predates existing command history.");
        if (e.Kind == "exit" && e.Tick < SensorsObserverTick(e.ActorId))
            throw new ArgumentException("Social exit predates existing sensor observation history.");
        if (e.Kind == "expose" && affect != null &&
            (e.Tick < SocialTick || e.Tick < LifecycleTick || (behavior != null && e.Tick > behavior.Now)))
            throw new ArgumentException("Expose clock conflicts with active affect, social, lifecycle, or behavior clock.");
        if (e.Kind=="exit" && (commerce?.Committed(e.ActorId)==true || parkedOwners?.Contains(e.ActorId)==true ||
            image.Behavior?.Autonomy?.Minds.Any(m=>m.Profile.ActorId==e.ActorId)==true ||
            image.Behavior?.Actors.Any(a=>a.ActorId==e.ActorId && a.Last?.State=="pending")==true ||
            ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(e.ActorId) ||
            households?.HasActiveMembershipOrShift(e.ActorId, e.Tick)==true ||
            parkedHouseholdActors?.Contains(e.ActorId)==true ||
            ActiveCrewCoordinator(e.ActorId) ||
            NetworkInTransit(e.ActorId) ||
            settlementNetwork?.UsesAccount(e.ActorId)==true ||
            parkedNetworkAccounts?.Contains(e.ActorId)==true ||
            parkedCommandActors?.Contains(e.ActorId) == true ||
            institution?.HasFacilityRole(e.ActorId)==true))
            throw new ArgumentException("Settle existing commitments before exit. Enable dormant commerce for this check.");
        // Who catches a lie feels betrayed. If they have felt that already about what they remember under the same ID, nothing may change (#593).
        if (e.Kind == "expose" && affect != null && !Departed(e.ActorId) &&
            AffectEvidenceBasis(e.ActorId, "betrayal", e.EventId, e.Other, null, e.Tick, memory, null, null).CanonicalId is string cited && affect.HasCited(e.ActorId, "betrayal", cited))
            throw new InvalidOperationException("This evidence has already been cited for this actor and affect kind.");
        var whereabouts = e.Kind == "exit" ? behavior?.WhereaboutsOf([e.ActorId]) : null;
        bool entryKnown = false;
        if (e is { Kind: "tell", Other: { Length: > 0 } listener, Reference: { Length: > 0 } told } && !network.Holds(e.ActorId, told) && chronicle?.TryGetEntry(told, out var entry) == true)
        {
            // What they don't know of is refused below like something that isn't there.
            string? basis = chronicle.BasisOf(entry, e.ActorId, e.Tick, ChronicleEvidence(e.ActorId));
            if (basis == "public") throw new ArgumentException("Everybody can see this chronicle entry already.");
            if (basis != null)
            {
                bool wasThere = basis == "witnessed";
                string? via = network.ReportToTell(e.ActorId, listener, entry.EvidenceIds!, entry.EntryId, e.Tick, wasThere);
                if (via != null) e = e with { Entry = new(via) };
                else if (wasThere) e = e with { Entry = new(null, entry.Kind, ModuleCatalog.ValidSingleLineText(entry.Summary, 512) ? entry.Summary : null) };
                entryKnown = chronicle.BasisOf(entry, listener, e.Tick, ChronicleEvidence(listener)) is "witnessed" or "hearsay";
            }
        }
        bool applied = network.Apply(e,identities!,behavior,entryKnown:entryKnown);
        if (applied && whereabouts != null) behavior!.NoteChanges(whereabouts, identities!.ActorIds);
        // Those who are at a place have told each other already. This is for people who aren't on the map.
        if (applied && e.Other != null && e.Kind is not ("expose" or "courier" or "bond")) behavior?.ShareNews([e.ActorId, e.Other]);
        if (applied && e.Kind == "expose" && affect != null && !Departed(e.ActorId))
        {
            bool autoApplied = affect.Record(
                new(AffectHookId("auto/expose/" + e.EventId), e.Tick, e.ActorId, "betrayal", e.EventId,
                    OtherActorId: e.Other, Intensity: 2, Private: true),
                identities!.Known,
                ActiveDepSeq,
                (obs, kind, ev, other, site, at) => AffectEvidenceBasis(obs, kind, ev, other, site, at, memory, social, lifecycle),
                SocialTick,
                LifecycleTick,
                SocialEventCount,
                LifecycleEventCount,
                autoHook: true);
            if (autoApplied)
                EmitDelta(e.Tick, "affect", "betrayal", eventId: AffectHookId("auto/expose/" + e.EventId),
                    actorId: e.ActorId, otherActorId: e.Other, referenceId: e.EventId, isPrivate: true);
        }
        bool isPrivate = e.Private || e.Entry != null || e.FalseClaim == true || e.Kind is "lie" or "deception" or "personality" ||
            (e.Kind == "withdraw" && e.Reference != null && network.IsEventPrivate(e.Reference));
        bool recorded = RecordApplied(applied, e.Tick, "social", e.Kind, eventId: e.EventId, actorId: e.ActorId,
            otherActorId: e.Other, subjectId: e.Subject, referenceId: e.Reference, isPrivate: isPrivate);
        if (applied && e.Kind == "exit")
        {
            affect?.FreezeActorAt(e.ActorId, e.Tick, behavior, identities, social, EmitDailyMoodDelta);
            NotifyCommandActorLost(e.ActorId, e.Tick, "exit");
        }
        if (recorded && deltaFeed != null && e.Other != null && behavior != null &&
            !NetworkInTransit(e.ActorId) && !NetworkInTransit(e.Other) &&
            behavior.CoLocatedSite(e.ActorId, e.Other) is string exSite &&
            network.TryDescribePlaceExchange(e, out var ex) &&
            IsDeltaFeedActive("social", "socialExchange", ex.Private))
        {
            EmitSocialExchange(e.Tick, ex.Speaker, ex.Listener, exSite, ex.ExchangeKind, ex.SubjectId, ex.Private);
        }
        return recorded;
    }
    public SocialView ReadSocial(SocialQuery q)
    {
        var network = Enabled(social, "social");
        ArgumentNullException.ThrowIfNull(q);
        if (identities!.Resolve(new(ActorId:q.ActorId)) == null) throw new ArgumentException("Unknown actor.");
        return network.View(q,SocialNow);
    }
    public VeracityReport ReadVeracity(VeracityQuery query) => Enabled(social, "social").Veracity(query);

    public SocialTellableView ReadTellable(SocialTellableQuery q)
    {
        var network = Enabled(social, "social");
        ArgumentNullException.ThrowIfNull(q);
        ModuleCatalog.CheckId(q.SpeakerId, "speakerId");
        ModuleCatalog.CheckId(q.ListenerId, "listenerId");
        if (q.SpeakerId == q.ListenerId) throw new ArgumentException("Speaker and listener must be distinct actors.");
        if (q.Subject != null) ModuleCatalog.CheckId(q.Subject, "subject");
        if (q.Predicate != null) ModuleCatalog.CheckId(q.Predicate, "predicate");
        if (q.Limit is < 1 or > 256) throw new ArgumentException("Supply a limit between 1 and 256.");
        if (q.AsOfTick is < 0 or > 1_000_000_000_000) throw new ArgumentException("Supply a valid asOfTick.");
        if (identities!.Resolve(new(ActorId: q.SpeakerId)) == null || identities.Resolve(new(ActorId: q.ListenerId)) == null)
            throw new ArgumentException("Unknown actor.");
        long at = q.AsOfTick ?? SocialNow;
        bool speakerInactive = terminalActors.Contains(q.SpeakerId) || lifecycle?.IsInactive(q.SpeakerId) == true;
        bool listenerInactive = terminalActors.Contains(q.ListenerId) || lifecycle?.IsInactive(q.ListenerId) == true;
        return network.Tellable(q, at, speakerInactive, listenerInactive);
    }

    public SessionStats ReadStats()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        EpochSummary? epoch = null;
        if (checkpointEncoding == "br2")
        {
            int foldedHab = behavior?.FoldedHabitatChanges ?? image.Behavior?.Autonomy?.FoldedMap?.FoldedThroughRevision ?? 0;
            int foldedNeed = behavior?.FoldedNeedDeltaCount ?? image.Behavior?.CompactedNeedDeltas?.FoldedCount ?? 0;
            long foldedSignals = markets?.DroppedCount ?? MarketsBook.DroppedSignals(image.Markets);
            long foldedTrades = commerce?.DroppedCount ?? Commerce.DroppedTrades(image.Commerce);
            epoch = Volatile.Read(ref publishedEpoch) ?? new("br2", 0,
                memory?.FoldedCount ?? image.Memory?.Compacted?.FoldedCount ?? 0,
                economy?.FoldedTransferCount ?? image.Economy?.Compacted?.FoldedTransfers ?? 0,
                workday?.FoldedUseCount ?? image.Workday?.Compacted?.FoldedUses ?? 0)
            {
                FoldedHabitatChanges = foldedHab > 0 ? foldedHab : null,
                FoldedNeedDeltas = foldedNeed > 0 ? foldedNeed : null,
                FoldedMarketSignals = foldedSignals > 0 ? foldedSignals : null,
                FoldedTrades = foldedTrades > 0 ? foldedTrades : null
            };
        }
        return new(world, active.Order(StringComparer.Ordinal).ToArray(), identities?.Count, memory?.ActorCount,
            memory?.ObservationCount, economy?.Count, workday?.WorkerCount, workday?.MealCount, workday?.Tick, civic?.UnitCount)
        {
            Epoch = epoch
        };
    }

    internal void SaveOnShutdown()
    {
        writer?.GetAwaiter().GetResult();
        Save();
    }
    private T Enabled<T>(T? module, string id) where T : class
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return module ?? throw new InvalidOperationException($"Module '{id}' is disabled.");
    }

    private PersonalMemory Retrieval => Enabled(active.Contains("retrieval") ? memory : null, "retrieval");
    private bool Accepts(string domain) => retrievalDomains == null || retrievalDomains.Contains(domain);
    public bool Learn(KnowledgeCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.LessonDepth != null) throw new ArgumentException("Only teach can issue a lesson.");
        CheckForkMutation(card.Tick);
        if (card.Domain=="turn" && snapshots.Values.Any(s=>s.Facts.Any(f=>f.Id==card.RecordId)))
            throw new ArgumentException("Choose a distinct permanent record ID.");
        if (!Accepts(card.Domain)) throw new InvalidOperationException("Knowledge domain disabled.");
        if ((sensors != null || image.Sensors != null) &&
            card.Domain == "intelligence" &&
            card.RecordId.StartsWith(SensorsBook.TrackEvidencePrefix, StringComparison.Ordinal))
            throw new ArgumentException("Sensor track evidence is managed by the sensors module.");
        return RecordApplied(Retrieval.Learn(card), card.Tick, "memory", "learn", eventId: card.RecordId,
            subjectId: card.Domain, referenceId: card.OriginId, isPrivate: true);
    }
    public bool Teach(Teaching lesson)
    {
        ArgumentNullException.ThrowIfNull(lesson);
        CheckForkMutation(lesson.Tick);
        ArgumentNullException.ThrowIfNull(lesson.From);
        if (!Accepts(ContextKnowledge.LessonDomain(lesson.From.Domain)) || !Accepts(lesson.From.Domain)) throw new InvalidOperationException("Knowledge domain disabled.");
        if (!Retrieval.HasLesson(lesson.LessonId))
        {
            if (Departed(lesson.TeacherId) || Departed(lesson.LearnerId))
                throw new ArgumentException("Teaching participant has departed.");
            if (NetworkInTransit(lesson.TeacherId) || NetworkInTransit(lesson.LearnerId))
                throw new ArgumentException("In-transit participant cannot participate in local teaching.");
            if (lesson.Tick < NetworkTick)
                throw new ArgumentException("Teaching lesson predates an existing settlement network action.");
        }
        return RecordApplied(Retrieval.Teach(lesson), lesson.Tick, "memory", "teach", eventId: lesson.LessonId,
            actorId: lesson.TeacherId, otherActorId: lesson.LearnerId, subjectId: lesson.From.Domain,
            referenceId: lesson.From.Id, isPrivate: true);
    }
    public AccountReading ReadAccount(ReadAccountRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Record);
        var store = Retrieval;
        var account = Accepts(request.Record.Domain) ? store.ReadAccount(request) : null;
        return account == null ? new("unknown", "I don't know.") : new("account", SourcedDialogue.Clause(account).Text, account);
    }

    public SearchResult SearchContext(ContextQuery query) => new ContextRetrieval(world, Retrieval, ContextAt(query), retrievalDomains).Search();
    public ContextPacket CompileContext(ContextQuery query)
    {
        var search = new ContextRetrieval(world, Retrieval, ContextAt(query), retrievalDomains);
        return search.Compile(search.Search());
    }
    public string BeginContext(HostedQuery request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = request with { Query = ContextAt(request.Query) };
        var search = new ContextRetrieval(world, Retrieval, request.Query, retrievalDomains);
        return (hostedContext ??= new()).Begin(search, request);
    }
    public ContextJob ContextStatus(string ticket)
    {
        CheckCurrent(hostedContext?.Captured);
        var job = Enabled(hostedContext, "hosted context ticket").Status(ticket);
        return job.Packet is { } packet
            ? job with { Packet = packet with { Evidence = packet.Evidence.ToArray(), Messages = packet.Messages.ToArray(), Links = packet.Links?.ToArray() } }
            : job;
    }

    public ReplyPrompt PrepareReply(PrepareReplyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var store = Retrieval;
        if ((request.Query == null) == (request.ContextTicket == null))
            throw new ArgumentException("Supply either a query or a completed hosted context ticket.");
        if (request.Query is { } query)
        {
            query = ContextAt(query);
            var search = new ContextRetrieval(world, store, query, retrievalDomains);
            var ranked = search.Search();
            return replies.Prepare(query, ranked.Hits.Select(hit => hit.Evidence), ranked.Method, null,
                request.Presentation, request.Intent, ContextRetrieval.LinkParents(ranked));
        }
        CheckCurrent(hostedContext?.Captured);
        var (captured, job) = Enabled(hostedContext, "hosted context ticket").Completed(request.ContextTicket!);
        var packet = job.Packet!;
        return replies.Prepare(captured, packet.Evidence, packet.Method, job.Detail, request.Presentation, request.Intent,
            packet.Links?.ToDictionary(link => link.To, link => link.From));
    }
    public FactualReply ResolveReply(ResolveReplyRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        CheckCurrent(replies.QueryFor(request.Turn));
        return replies.Resolve(request, identities);
    }

    public FactualReply ConfirmReply(ResolveReplyRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        CheckCurrent(replies.QueryFor(request.Turn));
        return replies.Confirm(request, identities);
    }

    public bool BindActor(ActorBinding request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        if (economy?.Protected(request.ActorId)==true) throw new ArgumentException("Reserved treasury identity.");
        if (terminalActors.Contains(request.ActorId)) throw new ArgumentException("Retired identity.");
        var directory = Enabled(identities, "identity");
        bool changed = directory.Bind(request, workday == null ? null : workday.CheckBinding, out bool coreChanged);
        memory?.Register(request.ActorId);
        if (changed && coreChanged) behavior?.OnActorIdentityChanged(request.ActorId, directory);
        return RecordApplied(changed, CurrentMaxTick(), "identity", "bindActor", actorId: request.ActorId, subjectId: request.Kind);
    }

    public ActorIdentity? ResolveActor(ActorLookup lookup) => Enabled(identities, "identity").Resolve(lookup);
    public bool RegisterActor(string actor)
    {
        CheckForkMutation();
        return RecordApplied(Enabled(memory, "memory").Register(actor), CurrentMaxTick(),
            "memory", "registerActor", actorId: actor);
    }

    // For all questions of one query. They are all about the same person.
    private KnownThrough ChronicleEvidence(string? actorId)
    {
        var told = actorId == null ? null : social?.EvidenceFor(actorId);
        return new((actor, evidenceId, asOfTick) =>
            memory?.WitnessedAtOrBefore(actor, evidenceId, asOfTick) == true ? "witnessed" : told?.Invoke(evidenceId, asOfTick),
            actorId == null ? null : social?.HeardOf(actorId));
    }

    public bool RecordChronicle(ChronicleEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        CheckForkMutation(entry.Tick);
        bool applied = Enabled(chronicle, "chronicle").Record(
            entry,
            identities != null ? identities.Known : null,
            identities == null && memory != null ? memory.Registered : null);
        return RecordApplied(applied, entry.Tick, "chronicle", entry.Kind, eventId: entry.EntryId,
            actorId: entry.Actors?.FirstOrDefault(), siteId: entry.Site, isPrivate: entry.Visibility != "public");
    }

    public ChronicleExplanation ExplainChronicle(ChronicleExplainQuery query) =>
        Enabled(chronicle, "chronicle").Explain(query, LastEventTick(), ChronicleEvidence(query?.ActorId));

    public ChronicleStatusView ChronicleStatus(ChronicleQuery? query = null) =>
        Enabled(chronicle, "chronicle").Query(query ?? new(), LastEventTick(), ChronicleEvidence(query?.ActorId));

    private static void ValidateMarkets(Image snapshot, string worldName)
    {
        if (snapshot.Markets == null)
        {
            if (snapshot.Commerce?.Events.Any(e => e.Input.Kind == "marketLot") == true)
                throw new InvalidDataException("Orphaned marketLot transfer in commerce journal.");
            if (snapshot.Economy?.Transfers.Any(p => p.Port is "market" or "marketTax") == true)
                throw new InvalidDataException("Orphaned market ledger payment.");
            return;
        }
        if (snapshot.Economy == null || snapshot.Commerce == null || snapshot.Institution == null ||
            snapshot.Social == null || snapshot.Identities == null)
            throw new InvalidDataException("Missing module state for stored markets history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        var bank = AccountLedger.Restore(snapshot.Economy, snapshot.Network);
        var market = Commerce.Restore(snapshot.Commerce, bank, worldName);
        var soc = Social.Restore(snapshot.Social, ids);
        var inst = Institution.Restore(snapshot.Institution, soc, bank, ids);
        var civ = snapshot.Civic == null ? null : CivicServices.Restore(snapshot.Civic);
        MarketsBook.Restore(snapshot.Markets, bank, market, inst, soc, civ, ids);
    }

    private void CheckSharedClock(long tick)
    {
        if (behavior != null && tick != behavior.Now)
            throw new ArgumentException("Use the shared behavior tick.");
        CheckParkedClock(tick);
    }

    public bool ConfigureMarket(MarketConfigRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(markets, "markets");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(book.ConfigureMarket(request), request.Tick, "markets", "configureMarket",
            eventId: request.EventId, siteId: request.Site, subjectId: request.Good, amount: request.BasePrice);
    }

    public bool RecordMarketSignal(MarketSignalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(markets, "markets");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(book.RecordSignal(request), request.Tick, "markets", request.Kind,
            eventId: request.EventId, siteId: request.Site, subjectId: request.Good, amount: request.Units);
    }

    public bool SetTaxPolicy(TaxPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(markets, "markets");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.ActorId))
                throw new ArgumentException("In-transit participant cannot enact local tax policies.");
        }
        return RecordApplied(book.SetTaxPolicy(request, institution!, social!, a => Departed(a)), request.Tick,
            "markets", "setTaxPolicy", eventId: request.EventId, actorId: request.ActorId,
            siteId: request.Site, subjectId: request.Good ?? request.Group, amount: request.RateBps);
    }

    public bool MarketTrade(MarketTradeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(markets, "markets");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < CoalitionsTick)
                throw new ArgumentException("Market trade predates an existing coalition action.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Market trade predates an existing settlement network action.");
            if (NetworkInTransit(request.Buyer) || NetworkInTransit(request.Seller) ||
                request.Witnesses?.Any(NetworkInTransit) == true)
                throw new ArgumentException("In-transit participant cannot execute or witness local market trades.");
        }
        bool applied = book.ExecuteTrade(
            request,
            economy!,
            commerce!,
            institution!,
            social!,
            identities != null ? identities.Known : null,
            identities != null ? (w => identities.Allows(w, "witness")) : (memory != null ? memory.Registered : null),
            a => Departed(a),
            blockedTrade: (a, b, site, good) => coalitions?.BlocksTrade(a, b, site, good, request.Tick, ActiveDepSeq) == true);
        return RecordApplied(applied, request.Tick, "markets", request.Covert ? "covertTrade" : "marketTrade",
            eventId: request.EventId, actorId: request.Buyer, otherActorId: request.Seller,
            siteId: request.Site, subjectId: request.Good, referenceId: request.LotId,
            amount: request.Units, isPrivate: request.Covert);
    }

    public bool SeizeCovert(CovertSeizureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(markets, "markets");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.ActorId) || NetworkInTransit(request.TargetActor))
                throw new ArgumentException("In-transit participant cannot execute or undergo local covert seizure.");
        }
        bool applied = book.SeizeCovert(
            request,
            economy!,
            institution!,
            social!,
            active.Contains("law") ? civic : null,
            a => Departed(a));
        return RecordApplied(applied, request.Tick, "markets", "seizeCovert", eventId: request.EventId,
            actorId: request.ActorId, otherActorId: request.TargetActor, subjectId: request.Group,
            referenceId: request.CovertTradeId, amount: request.FineAmount == 0 ? null : request.FineAmount);
    }

    public MarketStatusView MarketStatus(MarketQuery? query = null) =>
        Enabled(markets, "markets").View(query, institution!);

    private long CoalitionsTick => coalitions?.Tick ?? CoalitionImageTick(image.Coalitions);
    private long AffectTick => affect?.Tick ?? AffectImageTick(image.Affect);
    private long SkillsTick => skills?.Tick ?? SkillsImageTick(image.Skills);
    private static long NetworkImageTick(NetworkImage? img) =>
        img?.Summary.Tick ?? 0;
    private long NetworkTick => settlementNetwork?.Tick ?? NetworkImageTick(image.Network);
    private long CommandTick => command?.Tick ?? image.Command?.Tick ?? 0;
    private long CommerceTick =>
        commerce?.Tick ?? (image.Commerce?.Events.Length > 0 ? image.Commerce.Events.Max(e => e.Input.Tick) : 0);
    private bool NetworkInTransit(string actor) =>
        settlementNetwork?.IsInTransit(actor) == true || parkedNetworkTransit?.Contains(actor) == true;
    private bool NetworkHasActorHistory(string actor) =>
        settlementNetwork?.HasActorHistory(actor) == true || parkedNetworkActors?.Contains(actor) == true;
    private bool SkillsBusyAt(string actor, long atTick) =>
        skills?.BusyAt(actor, atTick) == true || parkedSkillsBusy?.Contains((actor, atTick)) == true;
    private bool ActiveCrewCoordinator(string actor) =>
        skills?.IsActiveCrewCoordinator(actor) == true || parkedSkillsCoordinators?.Contains(actor) == true;
    private long SocialTick => social?.Tick ?? SocialImageTick(image.Social);
    private int SocialEventCount => social?.Count ?? image.Social?.Events.Length ?? 0;
    private long LifecycleTick => lifecycle?.LastTick ?? image.Lifecycle?.Events.LastOrDefault()?.Tick ?? 0;
    private int LifecycleEventCount => lifecycle?.EventCount ?? image.Lifecycle?.Events.Length ?? 0;
    private long UpbringingTick => upbringing?.Tick ?? UpbringingImageTick(image.Upbringing);

    private int? ActiveDepSeq(string actorId)
    {
        if (Departed(actorId)) return null;
        int count = 0;
        foreach (var ev in lifecycle?.EventsSnapshot() ?? image.Lifecycle?.Events ?? [])
            if (ev.ActorId == actorId && ev.Kind is "migrate" or "death") count++;
        foreach (var ev in social?.EventsSnapshot() ?? image.Social?.Events ?? [])
            if (ev.ActorId == actorId && ev.Kind == "exit") count++;
        return count;
    }

    private static Dictionary<string, long> RetiredWithoutExit(Behavior? liveBehavior, Image snapshot, Social? soc, LifecycleBook? life)
    {
        var dict = new Dictionary<string, long>(StringComparer.Ordinal);
        var minds = (liveBehavior?.Capture() ?? snapshot.Behavior)?.Autonomy?.Minds;
        if (minds == null) return dict;
        var exited = (soc?.EventsSnapshot() ?? snapshot.Social?.Events ?? [])
            .Where(e => e.Kind == "exit").Select(e => e.ActorId).ToHashSet(StringComparer.Ordinal);
        var dead = (life?.EventsSnapshot() ?? snapshot.Lifecycle?.Events ?? [])
            .Where(e => e.Kind == "death").Select(e => e.ActorId).ToHashSet(StringComparer.Ordinal);
        foreach (var m in minds)
            if (m.Terminal != null && m.RetiredAt is long rt && !exited.Contains(m.Profile.ActorId) && !dead.Contains(m.Profile.ActorId))
                dict[m.Profile.ActorId] = rt;
        return dict;
    }

    private static string AffectHookId(string raw) => raw.Length <= 256 ? raw :
        "auto/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private bool CanListenerSeeAffectEvidence(string listenerId, string evidenceId, long asOfTick) =>
        memory?.WitnessedAtOrBefore(listenerId, evidenceId, asOfTick) == true ||
        social?.HasVisibleReport(listenerId, evidenceId, asOfTick) == true ||
        lifecycle?.TryGetDeathBereavement(evidenceId, listenerId, asOfTick, null, out _) == true;

    private static (string? Basis, string? CanonicalId) AffectEvidenceBasis(
        string actorId,
        string kind,
        string evidenceId,
        string? otherActorId,
        string? site,
        long asOfTick,
        PersonalMemory? mem,
        Social? soc,
        LifecycleBook? life)
    {
        if (kind == "bereavement" && life?.TryGetDeathBereavement(evidenceId, actorId, asOfTick, site, out string deceased) == true &&
            (otherActorId == null || deceased == otherActorId))
            return ("witnessed", "lc:" + evidenceId);
        if (mem?.TryGetWitnessedAtOrBefore(actorId, evidenceId, asOfTick, out var obs) == true &&
            (site == null || obs!.Site == site) &&
            (otherActorId == null || obs!.Subject == otherActorId))
            return ("witnessed", "mem:" + obs!.EventId);
        if (site != null || soc == null) return (null, null);
        var (sBasis, sCanonical) = soc.AffectEvidenceBasis(actorId, kind, evidenceId, otherActorId, asOfTick);
        return sBasis != null && sCanonical != null ? (sBasis, "soc:" + sCanonical) : (null, null);
    }

    private static void ValidateAffect(Image snapshot)
    {
        if (snapshot.Affect == null) return;
        if (snapshot.Identities == null)
            throw new InvalidDataException("Missing identity state for stored affect history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        var soc = snapshot.Social == null ? null : Social.Restore(snapshot.Social, ids);
        var mem = snapshot.Memory == null ? null : PersonalMemory.Restore(snapshot.Memory);
        var life = snapshot.Lifecycle == null ? null : LifecycleBook.Restore(snapshot.Lifecycle, ids);
        AffectBook.Restore(snapshot.Affect, ids, soc, life, mem, RetiredWithoutExit(null, snapshot, soc, life));
    }

    private static (string? Basis, string? CanonicalId) CoalitionEvidenceBasis(
        string observer,
        string offender,
        string evidenceId,
        long asOfTick,
        string? requiredSite,
        string? breachSite,
        PersonalMemory? mem,
        Social soc,
        int? socialEventCount = null)
    {
        string? expectedSite = requiredSite ?? breachSite;
        if (mem?.TryGetWitnessedAtOrBefore(observer, evidenceId, asOfTick, out var obs) == true &&
            obs!.Subject == offender &&
            (expectedSite == null || obs.Site == expectedSite))
            return ("witnessed", "mem:" + obs.EventId);
        if (expectedSite != null) return (null, null);
        var (basis, canonical) = soc.NormEvidenceBasis(observer, offender, evidenceId, asOfTick, socialEventCount);
        return basis != null && canonical != null ? (basis, "soc:" + canonical) : (null, null);
    }

    private static void ValidateCoalitions(Image snapshot)
    {
        if (snapshot.Coalitions == null) return;
        if (snapshot.Identities == null || snapshot.Social == null)
            throw new InvalidDataException("Missing module state for stored coalitions history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        var soc = Social.Restore(snapshot.Social, ids);
        var mem = snapshot.Memory == null ? null : PersonalMemory.Restore(snapshot.Memory);
        var life = snapshot.Lifecycle == null ? null : LifecycleBook.Restore(snapshot.Lifecycle, ids);
        CoalitionsBook.Restore(
            snapshot.Coalitions,
            ids,
            soc,
            life,
            RetiredWithoutExit(null, snapshot, soc, life),
            (obs, off, ev, at, reqSite, bSite, sc) => CoalitionEvidenceBasis(obs, off, ev, at, reqSite, bSite, mem, soc, sc));
    }

    public bool FormCoalition(CoalitionFormRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(coalitions, "coalitions");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(
            book.Form(request, social!, identities!.Known, ActiveDepSeq, LifecycleTick, social!.Count, LifecycleEventCount),
            request.Tick, "coalitions", "formCoalition", eventId: request.EventId, actorId: request.FounderId,
            siteId: request.Site, subjectId: request.CoalitionId);
    }

    public bool PledgeCoalition(CoalitionPledgeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(coalitions, "coalitions");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(
            book.Pledge(request, social!, identities!.Known, ActiveDepSeq, LifecycleTick, social!.Count, LifecycleEventCount),
            request.Tick, "coalitions", request.Kind, eventId: request.EventId, actorId: request.ActorId,
            subjectId: request.CoalitionId);
    }

    public bool DeclareCoalitionAction(CoalitionActionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(coalitions, "coalitions");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(
            book.DeclareAction(request, social!, identities!.Known, ActiveDepSeq, LifecycleTick, social!.Count, LifecycleEventCount),
            request.Tick, "coalitions", request.Kind, eventId: request.EventId, actorId: request.ActorId,
            otherActorId: request.TargetActor, siteId: request.Site, subjectId: request.CoalitionId,
            referenceId: request.ActionId);
    }

    public bool DefineNorm(NormRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(coalitions, "coalitions");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        return RecordApplied(
            book.DefineNorm(request, social!, identities!.Known, ActiveDepSeq, LifecycleTick, social!.Count, LifecycleEventCount),
            request.Tick, "coalitions", "defineNorm", eventId: request.EventId, actorId: request.ActorId,
            siteId: request.Site, subjectId: request.CoalitionId ?? request.NormId, referenceId: request.NormId);
    }

    public bool ReportNormBreach(NormBreachRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(coalitions, "coalitions");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool stranger = AreStrangers(request.ObserverId, request.OffenderId);
        bool applied = book.ReportBreach(
            request,
            social!,
            identities!.Known,
            ActiveDepSeq,
            (obs, off, ev, at, reqSite, bSite) => CoalitionEvidenceBasis(obs, off, ev, at, reqSite, bSite, memory, social!),
            LifecycleTick,
            social!.Count,
            LifecycleEventCount);
        if (applied && stranger) behavior?.GotToKnow(request.ObserverId, request.OffenderId);
        return RecordApplied(applied, request.Tick, "coalitions", "reportNormBreach", eventId: request.EventId,
            actorId: request.ObserverId, otherActorId: request.OffenderId, siteId: request.Site,
            subjectId: request.NormId, referenceId: request.EvidenceId);
    }

    private bool AreStrangers(string? who, string? other) => who != null && other != null && social?.Acquainted(who, other) == false;

    public CoalitionStatusView CoalitionStatus(CoalitionQuery? query = null) =>
        Enabled(coalitions, "coalitions").View(query, ActiveDepSeq);

    public bool RecordAffect(AffectEventRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(affect, "affect");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool applied = book.Record(
            request,
            identities!.Known,
            ActiveDepSeq,
            (obs, kind, ev, other, site, at) => AffectEvidenceBasis(obs, kind, ev, other, site, at, memory, social, lifecycle),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        // Whoever mourns knows.
        if (applied && request.Kind == "bereavement" && (lifecycle?.TryGetDeathBereavement(request.EvidenceId, request.ActorId, request.Tick, request.Site, out string dead) == true ? dead : request.OtherActorId) is { } mourned)
            behavior?.Mourns(request.ActorId, mourned);
        return RecordApplied(applied, request.Tick, "affect", request.Kind, eventId: request.EventId,
            actorId: request.ActorId, otherActorId: request.OtherActorId, siteId: request.Site,
            referenceId: request.EvidenceId, amount: request.Intensity, isPrivate: request.Private);
    }

    public bool SupportAffect(AffectSupportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(affect, "affect");
        if (!book.HasEvent(request.EventId))
        {
            if (social == null && image.Social?.Events.Length > 0)
                throw new InvalidOperationException("Enable parked social module before recording affect support.");
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.SupporterId) || NetworkInTransit(request.RecipientId))
                throw new ArgumentException("In-transit participant cannot exchange local affect support.");
        }
        bool applied = book.Support(
            request,
            social,
            identities!.Known,
            ActiveDepSeq,
            (obs, kind, ev, other, site, at) => AffectEvidenceBasis(obs, kind, ev, other, site, at, memory, social, lifecycle),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "affect", "support", eventId: request.EventId,
            actorId: request.SupporterId, otherActorId: request.RecipientId, siteId: request.Site,
            referenceId: request.EvidenceId, amount: request.Strength);
    }

    public AffectStatusView AffectStatus(AffectQuery? query = null) =>
        Enabled(affect, "affect").View(query, CanListenerSeeAffectEvidence);

    private static SkillsBook RestoreSkillsFromImage(
        Image snapshot,
        ActorIdentities ids,
        Social? soc,
        LifecycleBook? life,
        AccountLedger? econ,
        Commerce? comm,
        Workday? work,
        Behavior? beh,
        Institution? inst,
        NetworkImage? networkImage = null)
    {
        var effSoc = soc ?? (snapshot.Social == null ? null : Social.Restore(snapshot.Social, ids));
        var effLife = life ?? (snapshot.Lifecycle == null ? null : LifecycleBook.Restore(snapshot.Lifecycle, ids));
        var effEcon = econ ?? (snapshot.Economy == null ? null : AccountLedger.Restore(snapshot.Economy, networkImage ?? snapshot.Network));
        var effComm = comm ?? (snapshot.Commerce == null ? null : Commerce.Restore(snapshot.Commerce, effEcon, snapshot.World));
        if (snapshot.Workday != null && effEcon == null)
            throw new InvalidDataException("Missing economy state for stored workday history.");
        var effWork = work ?? (snapshot.Workday == null ? null : Workday.Restore(snapshot.Workday, effEcon!));
        var effBeh = beh ?? (snapshot.Behavior == null ? null : Behavior.Restore(snapshot.World, snapshot.Behavior, ids));
        if (snapshot.Institution != null && (effSoc == null || effEcon == null))
            throw new InvalidDataException("Missing social or economy state for stored institution history.");
        var effInst = inst ?? (snapshot.Institution == null ? null : Institution.Restore(snapshot.Institution, effSoc!, effEcon!, ids));
        return SkillsBook.Restore(
            snapshot.Skills!, ids, effSoc, effLife, effEcon, effComm, effWork, effBeh, effInst,
            RetiredWithoutExit(effBeh, snapshot, effSoc, effLife));
    }

    private static void ValidateSkills(Image snapshot)
    {
        var withoutOrder = Behavior.CompletionsWithoutOrder(snapshot.Behavior?.Autonomy?.Work).ToArray();
        if (snapshot.Skills == null)
        {
            if (withoutOrder.Length > 0)
                throw new InvalidDataException("Saved completion has no order and no skill gain.");
            if (snapshot.Commerce?.Events.Any(e =>
                    e.Input.Kind is "crewCommit" or "crewConsume" or "crewRefund" or "apprenticeLoan" or "apprenticeReturn") == true ||
                snapshot.Economy?.Transfers.Any(p => p.Port == "apprenticeship") == true)
                throw new InvalidDataException("Orphaned skills commerce or ledger entry without skills state.");
            return;
        }
        if (snapshot.Identities == null)
            throw new InvalidDataException("Missing identity state for stored skills history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        // Restoring a gain checks its completion's worker and tick, so a granted receipt vouches for both.
        var book = RestoreSkillsFromImage(snapshot, ids, null, null, null, null, null, null, null);
        if (withoutOrder.Any(c => !book.GrantedByProcedure($"{c.OrderId}/{c.Token}")))
            throw new InvalidDataException("Saved completion has no order and no skill gain.");
    }

    private string? VerifyLiveSkillReceipt(string sourceKind, string receiptId, string actorId, long atTick)
    {
        int slash = receiptId.LastIndexOf('/');
        if (slash <= 0 || slash >= receiptId.Length - 1) return null;
        string prefix = receiptId[..slash];
        string suffix = receiptId[(slash + 1)..];
        if (sourceKind == "workday")
        {
            var work = Enabled(workday, "workday");
            var econ = Enabled(economy, "economy");
            if (prefix != actorId || !work.IsScheduledWorker(actorId) ||
                !long.TryParse(suffix, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long trip) ||
                !econ.HasCompletedWorkdayTrip(actorId, trip))
                return null;
            return actorId + "/" + trip.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var beh = Enabled(behavior, "behavior");
        if (!beh.HasVerifiedCompletion(prefix, suffix, actorId, atTick))
            return null;
        return prefix + "/" + suffix;
    }

    private void CheckSkillsParticipantFree(string actor, long atTick)
    {
        if (ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(actor))
            throw new ArgumentException("Workday owns this actor's schedule.");
        if (ProductionShift(actor, atTick) ||
            commerce?.HasSkillsOrShiftWorkAt(actor, atTick) == true ||
            (commerce == null && image.Commerce?.Events.Any(e => e.Input.Tick == atTick &&
                (Commerce.Worker(e.Input) == actor || (e.Input.Kind == "handover" && e.Input.Other == actor))) == true))
            throw new ArgumentException("Commerce work already occupies this tick.");
        if (commerce?.ForgotWork(actor, atTick) ?? Commerce.ForgotWork(image.Commerce, actor, atTick))
            throw new ArgumentException("Commerce no longer keeps what this actor did at that tick.");
        if (social?.Attending(actor, atTick) == true ||
            (social == null && image.Social?.Events.Any(e => e.Kind == "instruction" && e.Tick == atTick &&
                (e.ActorId == actor || e.Other == actor)) == true))
            throw new ArgumentException("Social instruction already occupies this tick.");
        if (institution?.Worked(actor, atTick) == true ||
            (institution == null && image.Institution?.Entries.Any(r => r.Act.Tick == atTick &&
                ((r.Act.Kind is "serve" or "instruct" or "maintainUtility" or "serveFacility" && r.Act.Other == actor) ||
                 (r.Act.Kind == "instruct" && r.Act.Reference == actor))) == true))
            throw new ArgumentException("Civic service or instruction already occupies this tick.");
        if (behavior?.HasSkillsConflict(actor, atTick) == true ||
            (behavior == null && image.Behavior is { } parkedBeh &&
             (parkedBeh.Actors.Any(a => a.ActorId == actor && a.Last?.State == "pending") ||
              parkedBeh.Autonomy?.Sustained?.Active.Any(o => o.ActorId == actor) == true ||
              parkedBeh.Autonomy?.Minds.Any(m => m.Profile.ActorId == actor &&
                  (m.BusyAt == atTick || m.Step != null || m.RetiredAt != null ||
                   parkedBeh.Tick == atTick)) == true)))
            throw new ArgumentException("Behavior or autonomy already occupies this tick.");
        if (behavior?.HasOpenWorkOrder(actor) == true ||
            (behavior == null && image.Behavior?.Autonomy?.Work?.Batches.Any(b =>
                b.Holder == actor && b.Returned == null && b.Last?.Kind != "delivered" && b.Unclaimed != true) == true))
            throw new ArgumentException("Actor holds an open local work order.");
        behavior?.CheckAttendance(actor);
        behavior?.CheckLabor(actor);
        if (NetworkInTransit(actor))
            throw new ArgumentException("In-transit caravan participant cannot take local work.");
    }

    private void CheckCaravanParticipantFree(string actor, long atTick)
    {
        CheckSkillsParticipantFree(actor, atTick);
        if (households?.HasActiveCaregiverDuty(actor, atTick) == true ||
            households?.HasActiveMembershipOrShift(actor, atTick) == true ||
            parkedHouseholdActors?.Contains(actor) == true)
            throw new ArgumentException("Actor has an active local household membership or caregiver duty.");
        if (behavior?.HasBorrowedAsset(actor) == true ||
            (behavior == null && image.Behavior?.Autonomy?.Assets?.Assets.Any(a =>
                a.HolderId == actor && a.Status is "borrowed" or "missing") == true))
            throw new ArgumentException("Actor holds a borrowed asset.");
    }

    private static NetworkBook RestoreNetworkFromImage(
        Image snapshot,
        ActorIdentities ids,
        Social? soc,
        LifecycleBook? life,
        AccountLedger? econ,
        Commerce? comm,
        ChronicleBook? chron,
        Behavior? beh,
        Institution? inst,
        NetworkImage? networkImage = null)
    {
        var effSoc = soc ?? (snapshot.Social == null ? null : Social.Restore(snapshot.Social, ids));
        var effLife = life ?? (snapshot.Lifecycle == null ? null : LifecycleBook.Restore(snapshot.Lifecycle, ids));
        var effEcon = econ ?? (snapshot.Economy == null ? null : AccountLedger.Restore(snapshot.Economy, networkImage ?? snapshot.Network));
        var effComm = comm ?? (snapshot.Commerce == null ? null : Commerce.Restore(snapshot.Commerce, effEcon, snapshot.World));
        var effChron = chron ?? (snapshot.Chronicle == null ? null : ChronicleBook.Restore(snapshot.Chronicle));
        var effBeh = beh ?? (snapshot.Behavior == null ? null : Behavior.Restore(snapshot.World, snapshot.Behavior, ids));
        if (snapshot.Institution != null && (effSoc == null || effEcon == null))
            throw new InvalidDataException("Missing social or economy state for stored institution history.");
        _ = inst ?? (snapshot.Institution == null ? null : Institution.Restore(snapshot.Institution, effSoc!, effEcon!, ids));
        return NetworkBook.Restore(
            snapshot.Network!,
            ids,
            effSoc,
            effLife,
            effEcon,
            effComm,
            effChron,
            RetiredWithoutExit(effBeh, snapshot, effSoc, effLife));
    }

    private static void ValidateNetwork(Image snapshot)
    {
        if (snapshot.Network == null)
        {
            if (snapshot.Economy?.Transfers.Any(p => p.Port == "caravan") == true ||
                snapshot.Commerce?.Events.Any(e => e.Input.Kind is "caravanLoad" or "caravanLoss" or "caravanDeliver" or "caravanReturn") == true ||
                snapshot.Social?.Events.Any(e => e.Kind == "courier") == true ||
                snapshot.Lifecycle?.Events.Any(e => e.Reason != null &&
                    (e.Reason.StartsWith("caravan:", StringComparison.Ordinal) ||
                     e.Reason.StartsWith("caravanAbort:", StringComparison.Ordinal))) == true)
                throw new InvalidDataException("Orphaned caravan or courier entry without settlement network state.");
            return;
        }
        if (snapshot.Identities == null)
            throw new InvalidDataException("Missing identity state for stored settlement network history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        RestoreNetworkFromImage(snapshot, ids, null, null, null, null, null, null, null);
    }

    private void CheckMigrantEligible(string actorId, long tick)
    {
        if (HasBlockingCommitments(actorId, tick))
            throw new InvalidOperationException($"Resolve existing commitments before migrating '{actorId}'.");
        if (parkedCommandActors?.Contains(actorId) == true)
            throw new InvalidOperationException($"Restore command context before migrating '{actorId}'.");
        if (tick < CommandTick)
            throw new ArgumentException($"Caravan migration predates existing command history for '{actorId}'.");
        if (tick < SensorsObserverTick(actorId))
            throw new ArgumentException($"Caravan migration predates existing sensor observation for '{actorId}'.");
        CheckPositionProvider(actorId, null);
        behavior?.CheckLifecycleBlock(actorId, allowEnrolled: false, tick);
    }

    public bool DefineSettlement(SettlementDefRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.TariffAccount != null && households?.HasActiveAccount(request.TariffAccount) == true)
                throw new ArgumentException("Cannot bind an active household account as a settlement tariff account.");
            if (request.TariffAccount != null && identities!.Known(request.TariffAccount) && Departed(request.TariffAccount))
                throw new ArgumentException("Tariff account belongs to a departed or retired actor.");
        }
        return RecordApplied(
            book.DefineSettlement(request, social, economy, SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount,
                isKnownActor: identities!.Known, depSeq: ActiveDepSeq),
            request.Tick, "network", "defineSettlement", eventId: request.EventId, siteId: request.SiteId,
            subjectId: request.Kind, referenceId: request.AuthorityGroup);
    }

    public bool DefineRoute(NetworkRouteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId)) CheckSharedClock(request.Tick);
        return RecordApplied(
            book.DefineRoute(request, SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount),
            request.Tick, "network", "defineRoute", eventId: request.EventId, siteId: request.FromSiteId,
            subjectId: request.ToSiteId, referenceId: request.RouteId);
    }

    public bool SetSettlementRelation(SettlementRelationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId)) CheckSharedClock(request.Tick);
        return RecordApplied(
            book.SetRelation(request, identities!.Known, ActiveDepSeq, social, chronicle,
                SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount),
            request.Tick, "network", request.Kind, eventId: request.EventId, actorId: request.ActorId,
            siteId: request.FromSiteId, subjectId: request.ToSiteId, referenceId: request.ChronicleEntryId);
    }

    public bool DispatchCaravan(CaravanDispatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.CoinAccount != null && households?.HasActiveAccount(request.CoinAccount) == true)
                throw new ArgumentException("Cannot bind an active household account as a caravan coin account.");
            if (affect?.HasDailyPolicy == true && request.MigrantIds is { Length: > 0 } && request.Tick < AffectTick)
                throw new ArgumentException("Caravan migration predates existing daily mood history.");
        }
        var whereabouts = behavior?.WhereaboutsOf(request.MigrantIds?.Distinct(StringComparer.Ordinal) ?? []);
        bool applied = book.DispatchCaravan(request, identities!, ActiveDepSeq, CheckCaravanParticipantFree, CheckMigrantEligible,
            economy, commerce, lifecycle, chronicle, SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount,
            validatePendingLifecycle: events => ValidatePendingLifecycleWithCommunity(lifecycle, events));
        bool recorded = RecordApplied(
            applied, request.Tick, "network", "dispatchCaravan", eventId: request.EventId, actorId: request.LeaderId,
            siteId: request.FromSiteId, subjectId: request.ToSiteId, referenceId: request.CaravanId,
            amount: request.CoinEscrow == 0 ? null : request.CoinEscrow);
        if (applied && whereabouts != null) behavior!.NoteChanges(whereabouts, identities!.ActorIds, book.CaravanTravelers(request.CaravanId));
        if (applied && request.MigrantIds is { Length: > 0 })
        {
            foreach (string m in request.MigrantIds.OrderBy(id => id, StringComparer.Ordinal))
            {
                affect?.FreezeActorAt(m, request.Tick, behavior, identities, social, EmitDailyMoodDelta);
                NotifyCommandActorLost(m, request.Tick, "migrate");
            }
        }
        return recorded;
    }

    public bool ReportCaravanEvent(CaravanEventRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (affect?.HasDailyPolicy == true && request.Kind == "abort" &&
                book.CaravanMigrants(request.CaravanId).Length > 0 && request.Tick < AffectTick)
                throw new ArgumentException("Caravan abort return predates existing daily mood history.");
        }
        var whereabouts = MigrantsNow(book, request.CaravanId);
        bool applied = book.ReportCaravanEvent(request, identities!, ActiveDepSeq, economy, commerce, lifecycle, chronicle,
            SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount,
            validatePendingLifecycle: events => ValidatePendingLifecycleWithCommunity(lifecycle, events));
        bool recorded = RecordApplied(
            applied,
            request.Tick, "network", "caravan_" + request.Kind, eventId: request.EventId,
            referenceId: request.CaravanId, amount: request.CoinLost == 0 ? null : request.CoinLost);
        if (applied && request.Kind == "abort")
        {
            if (whereabouts != null) CaravanIsBack(whereabouts, book.CaravanTravelers(request.CaravanId));
            foreach (string m in book.CaravanMigrants(request.CaravanId))
                affect?.ReanchorActorAt(m, request.Tick, behavior, identities, social, EmitDailyMoodDelta);
        }
        return recorded;
    }

    public bool ArriveCaravan(CaravanArriveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (affect?.HasDailyPolicy == true && book.CaravanMigrants(request.CaravanId).Length > 0 && request.Tick < AffectTick)
                throw new ArgumentException("Caravan arrival predates existing daily mood history.");
        }
        var whereabouts = MigrantsNow(book, request.CaravanId);
        bool applied = book.ArriveCaravan(request, identities!, ActiveDepSeq, economy, commerce, lifecycle, chronicle,
            SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount,
            validatePendingLifecycle: events => ValidatePendingLifecycleWithCommunity(lifecycle, events));
        bool recorded = RecordApplied(
            applied,
            request.Tick, "network", "arriveCaravan", eventId: request.EventId,
            referenceId: request.CaravanId);
        if (applied)
        {
            if (whereabouts != null) CaravanIsBack(whereabouts, book.CaravanTravelers(request.CaravanId));
            foreach (string m in book.CaravanMigrants(request.CaravanId))
                affect?.ReanchorActorAt(m, request.Tick, behavior, identities, social, EmitDailyMoodDelta);
        }
        return recorded;
    }

    // The checks come later, so the name can still be missing.
    private Whereabouts[]? MigrantsNow(NetworkBook book, string? caravan) => caravan == null ? null : behavior?.WhereaboutsOf(book.CaravanMigrants(caravan));

    // They traveled together, and now they tell those around them.
    private void CaravanIsBack(Whereabouts[] migrants, string[] travelers)
    {
        behavior!.NoteChanges(migrants, identities!.ActorIds);
        behavior.ShareNews(travelers);
        foreach (string who in travelers) behavior.ShareNewsWith(who);
    }

    public bool SendDelayedMessage(DelayedMessageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId)) CheckSharedClock(request.Tick);
        bool applied = book.SendDelayedMessage(request, identities!.Known, ActiveDepSeq, social, chronicle,
            SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "network", "sendDelayedMessage", eventId: request.EventId,
            actorId: request.SenderId, otherActorId: request.RecipientId, siteId: request.FromSiteId,
            subjectId: request.Subject, referenceId: request.CaravanId ?? request.RouteId, isPrivate: request.IsFalseClaim || social?.TellsAnEntry(request.SourceEventId) == true);
    }

    public DeliverMessagesResult DeliverDelayedMessages(DeliverMessagesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(settlementNetwork, "network");
        if (!book.HasEvent(request.EventId)) CheckSharedClock(request.Tick);
        var res = book.DeliverDelayedMessages(request, identities!, ActiveDepSeq, social,
            SocialTick, LifecycleTick, CommerceTick, SocialEventCount, LifecycleEventCount);
        if (!res.Applied) return res;
        return RecordMutation(res, request.Tick, "network", "deliverDelayedMessages", eventId: request.EventId,
            otherActorId: request.RecipientId, siteId: request.ToSiteId,
            referenceId: request.CaravanId ?? request.MessageId, amount: res.DeliveredCount);
    }

    public NetworkStatusView NetworkStatus(NetworkQuery? query = null) =>
        Enabled(settlementNetwork, "network").View(query);

    public SettlementSignalsView SettlementSignals(SettlementSignalQuery? query = null) =>
        Enabled(settlementNetwork, "network").Signals(query, lifecycle, markets);

    private void ValidateCommand(Image snapshot)
    {
        if (snapshot.Command == null) return;
        if (snapshot.Identities == null)
            throw new InvalidDataException("Missing identity state for stored command history.");
        var ids = ActorIdentities.Restore(snapshot.Identities);
        var soc = snapshot.Social == null ? null : Social.Restore(snapshot.Social, ids);
        var life = snapshot.Lifecycle == null ? null : LifecycleBook.Restore(snapshot.Lifecycle, ids);
        var retired = RetiredWithoutExit(null, snapshot, soc, life);
        var exited = (snapshot.Social?.Events ?? [])
            .Where(e => e.Kind == "exit").Select(e => e.ActorId).ToHashSet(StringComparer.Ordinal);
        CommandBook.Restore(snapshot.Command, ids, a =>
            terminalActors.Contains(a) ||
            retired.ContainsKey(a) ||
            life?.IsInactive(a) == true ||
            exited.Contains(a));
    }

    internal void NotifyCommandActorLost(string actorId, long tick, string cause)
    {
        if (command == null || identities == null) return;
        var events = command.OnActorLost(actorId, tick, cause, identities, Departed);
        foreach (var sv in events)
        {
            EmitDelta(sv.Tick, "command", sv.Fragmented ? "groupFragmented" : "leaderSucceeded",
                actorId: sv.NewLeaderId, otherActorId: sv.PreviousLeaderId,
                subjectId: sv.GroupId, referenceId: sv.Cause, amount: sv.LeaderRevision);
        }
    }

    public bool DefineCommandGroup(CommandGroupRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        return RecordApplied(
            book.DefineGroup(request, identities!, Departed),
            request.Tick, "command", "defineCommandGroup", eventId: request.EventId,
            actorId: request.LeaderId, siteId: request.SiteId,
            subjectId: request.AffiliationId, referenceId: request.GroupId);
    }

    public bool ManageCommandGroup(CommandGroupManageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        var succ = book.ManageGroup(request, identities!, Departed, out bool applied);
        bool recorded = RecordApplied(
            applied, request.Tick, "command", "group_" + request.Kind, eventId: request.EventId,
            actorId: request.TargetActorId ?? request.IssuerId, siteId: request.SiteId,
            subjectId: request.RoleTag ?? request.NewParentGroupId, referenceId: request.GroupId);
        if (recorded && succ != null)
        {
            EmitDelta(succ.Tick, "command", succ.Fragmented ? "groupFragmented" : "leaderSucceeded",
                actorId: succ.NewLeaderId, otherActorId: succ.PreviousLeaderId,
                subjectId: succ.GroupId, referenceId: succ.Cause, amount: succ.LeaderRevision);
        }
        return recorded;
    }

    public bool SetCommandDelegation(CommandDelegationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        return RecordApplied(
            book.SetDelegation(request, identities!, Departed),
            request.Tick, "command", request.Active ? "setCommandDelegation" : "revokeCommandDelegation",
            eventId: request.EventId, actorId: request.GrantorId, otherActorId: request.GranteeId,
            subjectId: request.GroupId, referenceId: request.DelegationId, amount: request.Revision);
    }

    public bool SetStandingDirective(StandingDirectiveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        return RecordApplied(
            book.SetDirective(request, identities!, Departed),
            request.Tick, "command", "setStandingDirective",
            eventId: request.EventId, actorId: request.IssuerId, siteId: request.TargetSiteId,
            subjectId: request.Posture, referenceId: request.DirectiveId, amount: request.Priority);
    }

    public CommandOrderView IssueCommandOrder(CommandOrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        Func<string, (bool Found, bool Open, int LatencyTicks)>? lookupRoute =
            settlementNetwork == null ? null : settlementNetwork.TryGetRouteInfo;
        var view = book.IssueOrder(request, identities!, Departed, lookupRoute, out bool applied);
        if (!applied) return view;
        return RecordMutation(
            view, request.Tick, "command", "issueCommandOrder", eventId: request.EventId,
            actorId: request.IssuerId, siteId: request.TargetSiteId,
            subjectId: request.Kind, referenceId: request.OrderId, amount: request.Priority);
    }

    public CommandDeliveryResult DeliverCommandOrders(CommandDeliveryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        var res = book.DeliverOrders(request);
        if (!res.Applied) return res;
        return RecordMutation(
            res, request.Tick, "command", "deliverCommandOrders", eventId: request.EventId,
            referenceId: request.GroupId, amount: res.DeliveredOrderIds.Length);
    }

    public bool RespondCommandOrder(CommandOrderResponse request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        return RecordApplied(
            book.RespondOrder(request, identities!, Departed),
            request.Tick, "command", "order_" + request.Outcome,
            eventId: request.EventId, actorId: request.ActorId,
            subjectId: request.Reason, referenceId: request.OrderId);
    }

    public bool ReportCommandLink(CommandLinkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(command, "command");
        return RecordApplied(
            book.ReportLink(request),
            request.Tick, "command", "link_" + request.Status,
            eventId: request.EventId, actorId: request.Source,
            subjectId: request.Reason, referenceId: request.GroupId,
            amount: request.ExtraLatencyTicks == 0 ? null : request.ExtraLatencyTicks);
    }

    public CommandEvalView EvaluateCommand(CommandEvalQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var book = Enabled(command, "command");
        return book.Evaluate(
            query,
            identities!,
            Departed,
            behavior == null ? null : (actorId, needId, atTick) =>
            {
                bool ok = behavior.TryReadNeedPercent(actorId, needId, atTick, out int pct);
                return (ok, pct);
            },
            affect == null ? null : (actorId, atTick) =>
            {
                var st = affect.QuickState(actorId, atTick);
                return (st.Stress, st.Grief, st.Resentment, st.Morale);
            },
            behavior == null ? null : behavior.ReadSiteHazardSeverity);
    }

    public CommandStatusView CommandStatus(CommandStatusQuery? query = null) =>
        Enabled(command, "command").Status(query);

    private void EmitRegionTransitionsAndWake(
        List<RegionTransitionView> transitions,
        HashSet<string> wakeSites,
        long wakeTick)
    {
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i];
            string deltaKind = tr.NewState switch
            {
                "controlled" => "regionControlled",
                "contested" => "regionContested",
                _ => "regionNeutralized"
            };
            EmitDelta(tr.Tick, "regions", deltaKind,
                actorId: tr.NewControllerId, otherActorId: tr.PreviousControllerId,
                subjectId: tr.RegionId, referenceId: tr.Trigger, amount: tr.Sequence);
        }
        if (wakeSites.Count > 0 && behavior != null)
            behavior.WakeForRegionSites(wakeSites, wakeTick);
    }

    public bool DefineRegion(RegionDefRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineRegion(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "defineRegion",
            eventId: request.EventId, actorId: request.InitialControllerId,
            subjectId: request.RegionId, amount: request.Weight);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public bool DefineRegionEdge(RegionEdgeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineEdge(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "defineRegionEdge",
            eventId: request.EventId, siteId: request.FromRegionId,
            subjectId: request.ToRegionId, referenceId: request.EdgeId, amount: request.Cost);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public bool UpdateRegionEdge(RegionEdgeUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.UpdateEdge(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "updateRegionEdge",
            eventId: request.EventId, subjectId: request.BlockadeReason,
            referenceId: request.EdgeId, amount: request.Cost);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public bool SetRegionPolicy(RegionPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetPolicy(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "setRegionPolicy",
            eventId: request.EventId, subjectId: request.RegionId, amount: request.Weight);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public bool BindRegionSite(RegionSiteBindRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.BindSite(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "bindRegionSite",
            eventId: request.EventId, siteId: request.SiteId,
            subjectId: request.Action, referenceId: request.RegionId);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public bool ReportRegionPresence(RegionPresenceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ReportPresence(request, out var transitions, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "regions", "reportRegionPresence",
            eventId: request.EventId, actorId: request.AffiliationId,
            subjectId: request.RegionId, referenceId: request.Source, amount: request.Weight);
        if (recorded) EmitRegionTransitionsAndWake(transitions, wakeSites, request.Tick);
        return recorded;
    }

    public RegionAdvanceResult AdvanceRegions(RegionAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(regions, "regions");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.Advance(request, out var transitions, out var wakeSites);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, res.Tick, "regions", "advanceRegions",
            eventId: request.EventId, amount: res.Transitions.Length);
        EmitRegionTransitionsAndWake(transitions, wakeSites, res.Tick);
        return recorded;
    }

    public RegionAccessView EvaluateRegionAccess(RegionAccessQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Enabled(regions, "regions").EvaluateAccess(query, identities!);
    }

    public RegionRouteView RegionRoute(RegionRouteQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Enabled(regions, "regions").Route(query, identities!);
    }

    public RegionStatusView RegionStatus(RegionStatusQuery? query = null) =>
        Enabled(regions, "regions").Status(query);

    private void EmitSupplyTransitionsAndWake(
        List<SupplyTransitionView> transitions,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites,
        long wakeTick)
    {
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i];
            string deltaKind = tr.NewStatus switch
            {
                "cutOff" => "supplyCutOff",
                "strained" => "supplyStrained",
                _ => "supplyRestored"
            };
            EmitDelta(tr.Tick, "supply", deltaKind,
                actorId: tr.ActorId ?? tr.AffiliationId,
                siteId: tr.SiteId,
                subjectId: tr.ConsumerId,
                referenceId: tr.Trigger,
                amount: tr.Buffer);
        }
        if (behavior != null && (wakeActors.Count > 0 || wakeSites.Count > 0))
            behavior.WakeForSupply(wakeActors, wakeSites, wakeTick);
    }

    public bool DefineSupplyNode(SupplyNodeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineNode(request, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "defineSupplyNode",
            eventId: request.EventId, actorId: request.AffiliationId,
            siteId: request.SiteId, subjectId: request.NodeId, referenceId: request.SupplyKind, amount: request.CapacityPerTick);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool DefineSupplyEdge(SupplyEdgeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineEdge(request, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "defineSupplyEdge",
            eventId: request.EventId, siteId: request.FromNodeId,
            subjectId: request.EdgeId, referenceId: request.ToNodeId, amount: request.CapacityPerTick);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool UpdateSupplyEdge(SupplyEdgeUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.UpdateEdge(request, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "updateSupplyEdge",
            eventId: request.EventId, subjectId: request.EdgeId,
            referenceId: request.InterdictionReason, amount: request.CapacityPerTick);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool RegisterSupplyConsumer(SupplyConsumerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.RegisterConsumer(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "registerSupplyConsumer",
            eventId: request.EventId, actorId: request.ActorId ?? request.AffiliationId,
            siteId: request.SiteId, subjectId: request.ConsumerId, referenceId: request.NodeId, amount: request.BaseConsumptionPerTick);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool SetSupplyRegime(SupplyRegimeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetRegime(request, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "setSupplyRegime",
            eventId: request.EventId, subjectId: request.RegimeId,
            referenceId: request.ScopeId ?? request.Scope, amount: request.TargetBufferMultiplierBps);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool ReplenishSupplyBuffer(SupplyReplenishRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ReplenishBuffer(request, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "supply", "replenishSupplyBuffer",
            eventId: request.EventId, subjectId: request.ConsumerId, referenceId: request.Source, amount: request.Delta);
        if (recorded) EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public SupplyAdvanceResult AdvanceSupply(SupplyAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(supply, "supply");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.Advance(request, out var transitions, out var wakeActors, out var wakeSites);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, res.Tick, "supply", "advanceSupply",
            eventId: request.EventId, amount: res.Transitions.Length);
        EmitSupplyTransitionsAndWake(transitions, wakeActors, wakeSites, res.Tick);
        return recorded;
    }

    public SupplyFlowView QuerySupplyFlow(SupplyFlowQuery? query = null) =>
        Enabled(supply, "supply").QueryFlow(query);

    public SupplyStatusView SupplyStatus(SupplyStatusQuery? query = null) =>
        Enabled(supply, "supply").Status(query);

    private long SensorsObserverTick(string actorId)
    {
        if (sensors != null) return sensors.LatestObserverTick(actorId);
        if (image.Sensors == null) return -1;
        long latest = -1;
        foreach (var aa in image.Sensors.ActorActivity)
        {
            if (aa.ActorId == actorId && aa.LatestTick > latest)
                latest = aa.LatestTick;
        }
        return latest;
    }

    private IEnumerable<(long SightingTick, string? SiteId, string? RegionId)> OwnConfirmedSensorObservations(
        string actorId, string? subjectId, string? siteId, string? regionId, long asOfTick)
    {
        Func<string, string?>? siteToRegion = regions == null ? null : regions.RegionOfSite;
        if (behavior != null)
        {
            foreach (var (bTick, bSite) in behavior.OwnSightingsAtOrBefore(actorId, subjectId, siteId, regionId, asOfTick, siteToRegion))
                yield return (bTick, bSite, siteToRegion?.Invoke(bSite));
        }
        if (memory != null)
        {
            foreach (var (mTick, mSite) in memory.WitnessedSubjectOrSiteRecords(actorId, subjectId, siteId, regionId, asOfTick, siteToRegion))
                yield return (mTick, mSite, mSite == null ? null : siteToRegion?.Invoke(mSite));
        }
    }

    private bool IsSensorTargetVisibleToActor(string actorId, string targetId, string? siteId, long atTick)
    {
        if (sensors == null || !sensors.EnforcesBehaviorVisibilityFor(actorId, identities!))
            return true;
        if (sensors.HasLiveTargetTrackForActor(actorId, targetId, atTick, identities!))
            return true;
        Func<string, string?>? siteToRegion = regions == null ? null : regions.RegionOfSite;
        if (behavior != null)
        {
            foreach (var (bTick, bSite) in behavior.OwnSightingsAtOrBefore(actorId, targetId, siteId, null, atTick, siteToRegion))
            {
                string? effSite = bSite ?? siteId;
                string? effReg = effSite == null ? null : siteToRegion?.Invoke(effSite);
                if (!sensors.IsSightingDisproven(actorId, targetId, effSite, effReg, bTick, atTick, identities!, siteToRegion))
                    return true;
            }
        }
        if (memory != null)
        {
            foreach (var (mTick, mSite) in memory.WitnessedSubjectOrSiteRecords(actorId, targetId, null, null, atTick, siteToRegion))
            {
                string? effSite = mSite ?? siteId;
                string? effReg = effSite == null ? null : siteToRegion?.Invoke(effSite);
                if (!sensors.IsSightingDisproven(actorId, targetId, effSite, effReg, mTick, atTick, identities!, siteToRegion))
                    return true;
            }
        }
        return false;
    }

    private void EmitSensorTransitionsAndWake(
        List<SensorTransitionView> transitions,
        HashSet<string> affectedAffiliations,
        HashSet<string> wakeSites,
        long wakeTick,
        bool wakeAllSites = false,
        (string Aff, HashSet<string> Sites)? countsAgain = null)
    {
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i];
            if (tr.PreviousState == "none")
                continue;
            string deltaKind = tr.NewState switch
            {
                "stale" => "sensorStale",
                "lost" => "sensorLost",
                "disproven" => "sensorDisproven",
                _ => "sensorConfirmed"
            };
            EmitDelta(tr.Tick, "sensors", deltaKind,
                actorId: tr.AffiliationId,
                subjectId: tr.TrackId,
                referenceId: tr.ReferenceEventId ?? tr.Trigger,
                amount: tr.Confidence,
                isPrivate: true);
        }
        if (behavior != null && affectedAffiliations.Count > 0)
        {
            foreach (string aff in affectedAffiliations.Order(StringComparer.Ordinal))
                behavior.WakeForSensorAffiliation(aff, wakeSites, wakeTick, identities!, wakeAllSites);
        }
        // This may be another side, and it only cares about these places.
        if (countsAgain is var (side, sites))
            behavior?.WakeForSensorAffiliation(side, sites, wakeTick, identities!);
    }

    public bool SetSensorPolicy(SensorPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(sensors, "sensors");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetPolicy(request, regions == null ? null : regions.SitesInRegion,
            out var transitions, out var affs, out var wakeSites, out bool wakeAll);
        bool recorded = RecordApplied(applied, request.Tick, "sensors", "setSensorPolicy",
            eventId: request.EventId, actorId: request.AffiliationId,
            subjectId: request.ClearAffiliationOverride ? "clear" : "policy", isPrivate: true);
        if (recorded) EmitSensorTransitionsAndWake(transitions, affs, wakeSites, request.Tick, wakeAll);
        return recorded;
    }

    public bool ReportSensorDetection(SensorDetectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(sensors, "sensors");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ReportDetection(
            request, identities!, Departed,
            regions == null ? null : regions.HasRegion,
            regions == null ? null : regions.RegionOfSite,
            regions == null ? null : regions.SitesInRegion,
            out var transitions, out var affs, out var wakeSites, out bool wakeAll, out var countsAgain);
        bool recorded = RecordApplied(applied, request.Tick, "sensors", "reportSensorDetection",
            eventId: request.EventId, actorId: request.AffiliationId, otherActorId: request.ObserverActorId,
            siteId: request.SiteId, subjectId: request.TrackId, referenceId: request.SubjectId ?? request.Category ?? request.Signature,
            amount: request.Confidence, isPrivate: true);
        if (recorded) EmitSensorTransitionsAndWake(transitions, affs, wakeSites, request.Tick, wakeAll, countsAgain);
        return recorded;
    }

    public SensorSweepResult ReportAreaSweep(SensorSweepRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(sensors, "sensors");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.ReportSweep(
            request, identities!, Departed,
            regions == null ? null : regions.HasRegion,
            regions == null ? null : regions.RegionOfSite,
            regions == null ? null : regions.SitesInRegion,
            out var transitions, out var affs, out var wakeSites, out bool wakeAll, out var countsAgain);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, res.Tick, "sensors", "reportAreaSweep",
            eventId: request.EventId, actorId: request.AffiliationId, otherActorId: request.ObserverActorId,
            siteId: request.SiteId, subjectId: request.RegionId, referenceId: request.CategoryFilter,
            amount: res.DisprovenTrackIds.Length, isPrivate: true);
        EmitSensorTransitionsAndWake(transitions, affs, wakeSites, res.Tick, wakeAll, countsAgain);
        return recorded;
    }

    public bool ShareSensorTrack(SensorShareRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(sensors, "sensors");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ShareTrack(
            request, identities!, Departed,
            regions == null ? null : regions.SitesInRegion,
            out var transitions, out var affs, out var wakeSites, out bool wakeAll, out var countsAgain);
        bool recorded = RecordApplied(applied, request.Tick, "sensors", "shareSensorTrack",
            eventId: request.EventId, actorId: request.FromAffiliationId, otherActorId: request.ToAffiliationId,
            subjectId: request.TargetTrackId, referenceId: request.SourceTrackId,
            amount: request.ConfidencePenalty, isPrivate: true);
        if (recorded) EmitSensorTransitionsAndWake(transitions, affs, wakeSites, request.Tick, wakeAll, countsAgain);
        return recorded;
    }

    public SensorAdvanceResult AdvanceSensors(SensorAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(sensors, "sensors");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.Advance(request, regions == null ? null : regions.SitesInRegion,
            out var transitions, out var affs, out var wakeSites, out bool wakeAll);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, res.Tick, "sensors", "advanceSensors",
            eventId: request.EventId, amount: res.Transitions.Length, isPrivate: true);
        EmitSensorTransitionsAndWake(transitions, affs, wakeSites, res.Tick, wakeAll);
        return recorded;
    }

    public SensorContactQueryResult QuerySensorContacts(SensorContactQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Enabled(sensors, "sensors").Query(query, identities!, regions == null ? null : regions.RegionOfSite);
    }

    public SensorVisibilityView EvaluateSensorVisibility(SensorVisibilityQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Enabled(sensors, "sensors").EvaluateVisibility(
            query, identities!, OwnConfirmedSensorObservations, regions == null ? null : regions.RegionOfSite);
    }

    public SensorStatusView SensorStatus(SensorStatusQuery? query = null) =>
        Enabled(sensors, "sensors").Status(query, identities!);

    private void EmitQueueTransitionsAndWake(
        List<QueueTransitionView> transitions,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites,
        long wakeTick)
    {
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i];
            EmitDelta(tr.Tick, "queues", tr.Kind,
                actorId: tr.ActorId,
                otherActorId: tr.AffiliationId,
                siteId: tr.SiteId,
                subjectId: tr.Kind == "capabilityGranted" ? (tr.CapabilityId ?? tr.ItemId) : (tr.ItemId ?? tr.CapabilityId),
                referenceId: tr.FacilityId,
                amount: tr.Sequence);
        }
        if (behavior != null && (wakeActors.Count > 0 || wakeSites.Count > 0))
            behavior.WakeForQueues(wakeActors, wakeSites, wakeTick);
    }

    public bool DefineCapability(CapabilityDefRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineCapability(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "defineCapability",
            eventId: request.EventId, subjectId: request.CapabilityId, referenceId: request.Category);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool SetCapabilityGrant(CapabilityGrantRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetCapabilityGrant(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "setCapabilityGrant",
            eventId: request.EventId,
            actorId: request.Scope == "actor" ? request.ScopeId : null,
            otherActorId: request.Scope == "affiliation" ? request.ScopeId : null,
            siteId: request.Scope == "site" ? request.ScopeId : null,
            subjectId: request.CapabilityId,
            referenceId: request.GrantId);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool DefineFacility(FacilityDefRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineFacility(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "defineFacility",
            eventId: request.EventId, actorId: request.ActorId, otherActorId: request.AffiliationId,
            siteId: request.SiteId, subjectId: request.FacilityId, referenceId: request.FacilityKind,
            amount: request.ConcurrencySlots);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool SetFacilityRate(FacilityRateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetFacilityRate(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "setFacilityRate",
            eventId: request.EventId,
            otherActorId: request.Scope == "affiliation" ? request.ScopeId : null,
            siteId: request.Scope == "site" ? request.ScopeId : null,
            subjectId: request.ModifierId,
            referenceId: request.FacilityKind ?? request.ScopeId,
            amount: request.RateMultiplierBps);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool DefineQueueRecipe(QueueRecipeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineRecipe(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "defineQueueRecipe",
            eventId: request.EventId, subjectId: request.RecipeId, referenceId: request.FacilityKind,
            amount: request.WorkRequired);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool EnqueueFacilityItem(QueueEnqueueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.EnqueueItem(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "enqueueFacilityItem",
            eventId: request.EventId, actorId: request.OwnerActorId, otherActorId: request.AffiliationId,
            subjectId: request.ItemId, referenceId: request.FacilityId, amount: request.Quantity);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public bool ManageQueueItem(QueueManageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ManageItem(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        bool recorded = RecordApplied(applied, request.Tick, "queues", "manageQueueItem",
            eventId: request.EventId, subjectId: request.ItemId, referenceId: request.Action);
        if (recorded) EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, request.Tick);
        return recorded;
    }

    public QueueAdvanceResult AdvanceQueues(QueueAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(queues, "queues");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.Advance(request, identities!, behavior != null, out var transitions, out var wakeActors, out var wakeSites);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, res.Tick, "queues", "advanceQueues",
            eventId: request.EventId, amount: res.Transitions.Length);
        EmitQueueTransitionsAndWake(transitions, wakeActors, wakeSites, res.Tick);
        return recorded;
    }

    public CapabilityEvalView EvaluateCapabilities(CapabilityEvalQuery? query = null) =>
        Enabled(queues, "queues").EvaluateCapabilities(query, identities!);

    public QueueStatusView QueueStatus(QueueStatusQuery? query = null) =>
        Enabled(queues, "queues").Status(query, identities!);

    private void EmitDiplomacyTransitionsAndWake(
        List<DiplomacyTransition> transitions,
        DiplomacyWakeTargets wake,
        long wakeTick)
    {
        for (int i = 0; i < transitions.Count; i++)
        {
            var tr = transitions[i];
            EmitDelta(tr.Tick, "diplomacy", tr.Kind,
                actorId: tr.Kind == "cohesionUpdated" && tr.SecondaryId == "actor" ? tr.EntityId : null,
                otherActorId: null,
                siteId: tr.SiteId,
                subjectId: tr.Kind == "cohesionUpdated" ? tr.EntityId : tr.Detail,
                referenceId: tr.EntityId,
                amount: tr.Sequence);
        }
        if (behavior == null || !wake.Any) return;
        void AddWakeActor(string? actorId, bool onlyAffiliationless)
        {
            if (actorId == null) return;
            if (onlyAffiliationless && (identities?.AffiliationsUnsafe(actorId)?.Length ?? 0) != 0) return;
            wake.Actors.Add(actorId);
        }
        void AddGroupActors(string? groupId, string? affiliationId, bool onlyAffiliationless)
        {
            if (command == null) return;
            foreach (var grp in command.Status(new(GroupId: groupId, AffiliationId: affiliationId, IncludeDissolved: false)).Groups)
            {
                AddWakeActor(grp.LeaderId, onlyAffiliationless);
                foreach (var gm in grp.Members)
                    AddWakeActor(gm.ActorId, onlyAffiliationless);
            }
        }
        if (wake.Groups.Count > 0)
            foreach (string gid in wake.Groups) AddGroupActors(gid, null, onlyAffiliationless: false);
        if (wake.Affiliations.Count > 0)
            foreach (string aff in wake.Affiliations) AddGroupActors(null, aff, onlyAffiliationless: true);
        if (wake.Regions.Count > 0 && regions != null)
        {
            foreach (string rid in wake.Regions)
            {
                foreach (string siteId in regions.SitesInRegion(rid))
                    wake.Sites.Add(siteId);
            }
        }
        if (wake.WakeAll || wake.Actors.Count > 0 || wake.Sites.Count > 0 || wake.Affiliations.Count > 0)
            behavior.WakeForDiplomacy(wake.Actors, wake.Sites, wake.Affiliations, wakeTick, identities, wakeAll: wake.WakeAll);
    }

    public bool DefineDiplomaticTreaty(DiplomaticTreatyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefineTreaty(request, behavior != null, out var transitions, out var wake);
        bool recorded = RecordApplied(applied, request.Tick, "diplomacy", "defineDiplomaticTreaty",
            eventId: request.EventId, actorId: null,
            subjectId: request.Relation, referenceId: request.TreatyId);
        if (applied) EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public bool ReportTreatyBreach(TreatyBreachRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.ReportBreach(request, behavior != null, out var transitions, out var wake);
        bool recorded = RecordApplied(applied, request.Tick, "diplomacy", "reportTreatyBreach",
            eventId: request.EventId, actorId: null, otherActorId: null,
            subjectId: request.TreatyId, referenceId: request.BreachId, amount: request.Severity);
        if (applied) EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public bool DefinePostureRule(PostureRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.DefinePostureRule(request, identities!, behavior != null, out var transitions, out var wake);
        bool recorded = RecordApplied(applied, request.Tick, "diplomacy", "definePostureRule",
            eventId: request.EventId,
            actorId: request.Scope == "actor" ? request.ScopeId : null,
            otherActorId: null,
            siteId: request.Scope == "site" ? request.ScopeId : request.FallbackSiteId,
            subjectId: request.DefaultPosture, referenceId: request.RuleId);
        if (applied) EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public bool RecordEncounter(EncounterRecordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.RecordEncounter(request, identities!, behavior != null, out var transitions, out var wake);
        bool recorded = RecordApplied(applied, request.Tick, "diplomacy", "recordEncounter",
            eventId: request.EventId, siteId: request.SiteId,
            subjectId: request.Category, referenceId: request.EncounterId);
        if (applied) EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public bool SetCohesionState(CohesionAdjustRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        bool applied = book.SetCohesionState(request, identities!, behavior != null, out var transitions, out var wake);
        bool recorded = RecordApplied(applied, request.Tick, "diplomacy", "setCohesionState",
            eventId: request.EventId,
            actorId: request.Scope == "actor" ? request.ScopeId : null,
            otherActorId: null,
            siteId: request.Scope == "site" ? request.ScopeId : null,
            subjectId: request.Scope, referenceId: request.ScopeId);
        if (applied) EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public DiplomacyAdvanceResult AdvanceDiplomacy(DiplomacyAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(diplomacy, "diplomacy");
        if (!book.HasEvent(request.EventId)) CheckParkedClock(request.Tick);
        var res = book.Advance(request, behavior != null, out var transitions, out var wake);
        if (!res.Applied) return res;
        var recorded = RecordMutation(res, request.Tick, "diplomacy", "advanceDiplomacy",
            eventId: request.EventId, amount: res.TransitionsCount);
        EmitDiplomacyTransitionsAndWake(transitions, wake, request.Tick);
        return recorded;
    }

    public PostureEvaluation EvaluatePosture(PostureEvalQuery? query = null)
    {
        var q = query ?? new PostureEvalQuery();
        var book = Enabled(diplomacy, "diplomacy");
        if (q.ActorId != null)
        {
            ModuleCatalog.CheckId(q.ActorId, "actorId");
            if (!identities!.Known(q.ActorId))
                throw new ArgumentException($"Unknown actor '{q.ActorId}'.");
        }
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.GroupId != null) ModuleCatalog.CheckId(q.GroupId, "groupId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.RegionId != null) ModuleCatalog.CheckId(q.RegionId, "regionId");
        long asOf = q.AsOfTick ?? book.Tick;
        if (asOf < book.Tick || asOf > DiplomacyBook.MaxTick)
            throw new ArgumentException("Invalid evaluation tick.");

        string? resolvedGroup = null;
        string[] resolvedAffs = [];
        bool resolvedFromGroup = false;
        string? resolvedSite = null;
        if (command != null && q.GroupId != null)
        {
            var grp = command.Status(new(GroupId: q.GroupId, IncludeDissolved: true)).Groups.FirstOrDefault();
            if (grp != null)
            {
                if (q.AffiliationId == null && grp.AffiliationId != null)
                {
                    resolvedAffs = [grp.AffiliationId];
                    resolvedFromGroup = true;
                }
                if (q.SiteId == null) resolvedSite = grp.SiteId;
            }
        }
        else if (q.ActorId != null)
        {
            var grp = command?.Status(new(ActorId: q.ActorId)).Groups
                .OrderByDescending(g => g.Depth)
                .ThenBy(g => g.GroupId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (grp != null) resolvedGroup = grp.GroupId;
            if (q.AffiliationId == null)
            {
                var actorAffs = identities?.AffiliationsUnsafe(q.ActorId);
                if (actorAffs is { Length: > 0 })
                {
                    resolvedAffs = actorAffs;
                }
                else if (grp?.AffiliationId != null)
                {
                    resolvedAffs = [grp.AffiliationId];
                    resolvedFromGroup = true;
                }
            }
            if (q.SiteId == null)
                resolvedSite = behavior?.SiteOfActor(q.ActorId) ?? grp?.SiteId;
        }
        if (q.AffiliationId == null && resolvedAffs.Length == 0 && q.ActorId != null &&
            identities!.AffiliationsUnsafe(q.ActorId) is { Length: > 0 } fallbackAffs)
            resolvedAffs = fallbackAffs;
        if (q.SiteId == null && resolvedSite == null && q.ActorId != null)
            resolvedSite = behavior?.SiteOfActor(q.ActorId);

        string? effGroup = q.GroupId ?? resolvedGroup;
        string[] effAffs = q.AffiliationId != null ? [q.AffiliationId] : resolvedAffs;
        string? effSite = q.SiteId ?? resolvedSite;
        string? resolvedRegion = q.RegionId == null && effSite != null && regions != null
            ? regions.RegionOfSite(effSite)
            : null;

        int? liveHostiles = null;
        if (q.HostileContactCount == null && sensors != null)
        {
            bool useActorSensorScope = q.AffiliationId == null && q.ActorId != null && !resolvedFromGroup &&
                (identities?.AffiliationsUnsafe(q.ActorId)?.Length ?? 0) > 0;
            string? sensorActor = useActorSensorScope ? q.ActorId : null;
            string? sensorAff = sensorActor == null ? (effAffs.Length > 0 ? effAffs[0] : null) : null;
            if (sensorActor != null || sensorAff != null)
            {
                liveHostiles = sensors.CountMatchingLiveContacts(
                    actorId: sensorActor,
                    affiliationId: sensorAff,
                    asOfTick: asOf,
                    siteId: q.SiteId ?? (q.RegionId == null ? effSite : null),
                    regionId: q.RegionId,
                    ids: identities!,
                    siteToRegion: regions == null ? null : regions.RegionOfSite,
                    predicate: (trackAff, category, properties, subjectId) =>
                    {
                        bool hostileTag = string.Equals(category, "hostile", StringComparison.Ordinal) ||
                            properties.Any(p => string.Equals(p.Key, "hostile", StringComparison.Ordinal) &&
                                                string.Equals(p.Value, "true", StringComparison.OrdinalIgnoreCase));
                        bool hostileParty = false;
                        if (subjectId != null)
                        {
                            if (q.AffiliationId != null)
                                hostileParty = book.IsHostilePairAt(q.AffiliationId, subjectId, asOf, identities!);
                            else if (trackAff != null && book.IsHostilePairAt(trackAff, subjectId, asOf, identities!))
                                hostileParty = true;
                            else
                            {
                                foreach (string aff in effAffs)
                                {
                                    if (book.IsHostilePairAt(aff, subjectId, asOf, identities!))
                                    {
                                        hostileParty = true;
                                        break;
                                    }
                                }
                            }
                        }
                        return hostileTag || hostileParty;
                    });
            }
        }

        int? liveSupplyBps = null;
        if (q.SupplyRatioBps == null && supply != null &&
            (q.ActorId != null || effGroup != null || effSite != null || effAffs.Length > 0))
        {
            var consumers = supply.Status(new(IncludeInactive: false)).Consumers;
            int minRatio = int.MaxValue;
            int bestRank = 0;
            foreach (var c in consumers)
            {
                if (effAffs.Length > 0 && c.AffiliationId != null &&
                    Array.BinarySearch(effAffs, c.AffiliationId, StringComparer.Ordinal) < 0) continue;
                if (c.ActorId != null && c.ActorId != q.ActorId) continue;
                if (c.GroupId != null && c.GroupId != effGroup) continue;
                int rank =
                    q.ActorId != null && c.ActorId == q.ActorId ? 4 :
                    effGroup != null && c.GroupId == effGroup ? 3 :
                    effSite != null && c.SiteId == effSite ? 2 :
                    effAffs.Length > 0 && c.AffiliationId != null && Array.BinarySearch(effAffs, c.AffiliationId, StringComparer.Ordinal) >= 0 ? 1 : 0;
                if (rank == 0 || rank < bestRank) continue;
                int ratio = c.EffectiveTargetBuffer > 0
                    ? (int)Math.Clamp(((long)c.CurrentBuffer * 10_000L) / c.EffectiveTargetBuffer, 0L, 10_000L)
                    : (c.Status == "cutOff" ? 0 : 10_000);
                if (rank > bestRank)
                {
                    bestRank = rank;
                    minRatio = ratio;
                }
                else if (ratio < minRatio)
                {
                    minRatio = ratio;
                }
            }
            if (bestRank > 0) liveSupplyBps = minRatio;
        }

        return book.EvaluatePosture(q, identities!, liveHostiles, liveSupplyBps, effAffs, resolvedGroup, resolvedSite, resolvedRegion);
    }

    public DiplomacyAccessView EvaluateDiplomacyAccess(DiplomacyAccessQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Enabled(diplomacy, "diplomacy").EvaluateAccess(query, identities!);
    }

    public DiplomacyStatusView DiplomacyStatus(DiplomacyStatusQuery? query = null) =>
        Enabled(diplomacy, "diplomacy").Status(query, identities!);

    public bool RecordSkillGain(SkillGainRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool applied = book.RecordSkillGain(
            request,
            identities!.Known,
            ActiveDepSeq,
            VerifyLiveSkillReceipt,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "recordSkillGain", eventId: request.EventId,
            actorId: request.ActorId, subjectId: request.SkillDomain, referenceId: request.ReceiptId, amount: request.BaseGain);
    }

    public SkillStatusView SkillStatus(SkillQuery? query = null) =>
        Enabled(skills, "skills").SkillStatus(query);

    public bool StartApprenticeship(ApprenticeshipStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.MasterId) || NetworkInTransit(request.ApprenticeId))
                throw new ArgumentException("In-transit participant cannot start a local apprenticeship.");
            if (!Departed(request.MasterId) && !CanWorkLifecycle(request.MasterId))
                throw new ArgumentException("Master lacks work eligibility in current lifecycle stage.");
            if (request.StipendPerShift > 0 && !Departed(request.ApprenticeId) && !CanWorkLifecycle(request.ApprenticeId))
                throw new ArgumentException("Actor lacking work eligibility cannot receive apprenticeship wages.");
        }
        bool applied = book.StartApprenticeship(
            request,
            economy,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            a => ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(a),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "startApprenticeship", eventId: request.EventId,
            actorId: request.MasterId, otherActorId: request.ApprenticeId, siteId: request.Site,
            subjectId: request.SkillDomain, referenceId: request.ContractId);
    }

    public bool CompleteApprenticeshipShift(ApprenticeshipShiftRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (book.TryGetApprenticeshipParties(request.ContractId, out var mId, out var aId))
            {
                if (!Departed(mId) && !CanWorkLifecycle(mId))
                    throw new ArgumentException("Master lacks work eligibility in current lifecycle stage.");
                var contract = book.ApprenticeshipStatus(new(ContractId: request.ContractId)).Contracts.FirstOrDefault();
                if (contract is { StipendPerShift: > 0 } && !Departed(aId) && !CanWorkLifecycle(aId))
                    throw new ArgumentException("Actor lacking work eligibility cannot receive apprenticeship wages.");
            }
        }
        bool applied = book.CompleteShift(
            request,
            economy,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            CheckSkillsParticipantFree,
            a => behavior?.BookLabor(a),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "completeApprenticeshipShift",
            eventId: request.EventId, siteId: request.Site, referenceId: request.ContractId, amount: request.BaseGain);
    }

    public bool ManageApprenticeship(ApprenticeshipManageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (request.Kind == "reassign" && request.NewMasterId != null &&
                !Departed(request.NewMasterId) && !CanWorkLifecycle(request.NewMasterId))
                throw new ArgumentException("Master lacks work eligibility in current lifecycle stage.");
            if ((request.NewMasterId != null && NetworkInTransit(request.NewMasterId)) ||
                (request.ToolRecipientId != null && NetworkInTransit(request.ToolRecipientId)) ||
                (book.TryGetApprenticeshipParties(request.ContractId, out var mId, out var aId) &&
                 (NetworkInTransit(mId) || NetworkInTransit(aId))))
                throw new ArgumentException("In-transit participant cannot modify a local apprenticeship.");
        }
        bool applied = book.ManageApprenticeship(
            request,
            economy,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            a => ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(a),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "apprenticeship_" + request.Kind,
            eventId: request.EventId, actorId: request.NewMasterId ?? request.ToolRecipientId,
            referenceId: request.ContractId);
    }

    public ApprenticeshipStatusView ApprenticeshipStatus(ApprenticeshipQuery? query = null) =>
        Enabled(skills, "skills").ApprenticeshipStatus(query);

    public bool CreateCrewProject(CrewProjectRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.CoordinatorId))
                throw new ArgumentException("In-transit participant cannot create a local crew project.");
        }
        bool applied = book.CreateCrewProject(
            request,
            identities!.Known,
            ActiveDepSeq,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "createCrewProject", eventId: request.EventId,
            actorId: request.CoordinatorId, referenceId: request.ProjectId);
    }

    public bool AssignCrewMember(CrewAssignRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.ActorId) || NetworkInTransit(request.AssignedBy))
                throw new ArgumentException("In-transit participant cannot assign or accept local crew project work.");
            if (!Departed(request.ActorId) && !CanWorkLifecycle(request.ActorId))
                throw new ArgumentException("Actor lacks work eligibility in current lifecycle stage.");
        }
        bool applied = book.AssignCrewMember(
            request,
            identities!.Known,
            ActiveDepSeq,
            a => ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(a),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "assignCrewMember", eventId: request.EventId,
            actorId: request.ActorId, otherActorId: request.AssignedBy, subjectId: request.StageId, referenceId: request.ProjectId);
    }

    public bool CommitCrewPool(CrewPoolCommitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (NetworkInTransit(request.ContributorId))
                throw new ArgumentException("In-transit participant cannot commit materials to a local crew project.");
        }
        bool applied = book.CommitCrewPool(
            request,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "commitCrewPool", eventId: request.EventId,
            actorId: request.ContributorId, siteId: request.Site, subjectId: request.Good,
            referenceId: request.ProjectId, amount: request.Units);
    }

    public bool CompleteCrewStage(CrewStageCompleteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (!Departed(request.ActorId) && !CanWorkLifecycle(request.ActorId))
                throw new ArgumentException("Actor lacks work eligibility in current lifecycle stage.");
        }
        bool applied = book.CompleteCrewStage(
            request,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            CheckSkillsParticipantFree,
            a => behavior?.BookLabor(a),
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "completeCrewStage", eventId: request.EventId,
            actorId: request.ActorId, subjectId: request.StageId, referenceId: request.ProjectId, amount: request.BaseGain);
    }

    public bool ManageCrewProject(CrewProjectManageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if ((request.ActorId != null && NetworkInTransit(request.ActorId)) ||
                (request.RecipientId != null && NetworkInTransit(request.RecipientId)) ||
                (book.TryGetCrewProjectCoordinator(request.ProjectId, out var coordId) && NetworkInTransit(coordId)) ||
                (request.Kind is "refund" or "cancel" &&
                 book.GetCrewRefundParticipants(request.ProjectId, request.CommitId).Any(NetworkInTransit)))
                throw new ArgumentException("In-transit participant cannot manage or settle a local crew project.");
        }
        bool applied = book.ManageCrewProject(
            request,
            commerce,
            identities!.Known,
            ActiveDepSeq,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "crew_" + request.Kind, eventId: request.EventId,
            actorId: request.ActorId, otherActorId: request.RecipientId, subjectId: request.StageId,
            referenceId: request.ProjectId);
    }

    public CrewProjectStatusView CrewProjectStatus(CrewProjectQuery? query = null) =>
        Enabled(skills, "skills").CrewProjectStatus(query);
    public bool Observe(Observation value)
    {
        ArgumentNullException.ThrowIfNull(value);
        CheckForkMutation(value.Tick);
        var store = Enabled(memory, "memory");
        if (value.Witnesses?.Any(Departed)==true && !store.HasObservation(value.EventId))
            throw new ArgumentException("Witness has departed.");
        if (identities != null && value.Witnesses != null)
            foreach (var actor in value.Witnesses) identities.Require(actor, "witness");
        bool applied = store.Observe(value);
        if (applied) store.NoteObservationTick(value.Tick);
        return RecordApplied(applied, value.Tick, "memory", "observe", eventId: value.EventId,
            actorId: value.Witnesses?.FirstOrDefault(), siteId: value.Site, subjectId: value.Subject, isPrivate: true);
    }
    public bool SetMemoryPolicy(MemoryPolicy rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        var store = Enabled(memory, "memory");
        return RecordApplied(store.SetMemoryPolicy(rule), CurrentMaxTick(), "memory", "memoryPolicy",
            referenceId: rule.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    public Recollection[] Recall(string actor, int limit = 16, string? subject = null, string? kind = null, string? orderBy = null, long? asOfTick = null)
    {
        var store = Enabled(memory, "memory");
        long nowTick = store.HasMemoryPolicy && asOfTick == null ? LastEventTick() : 0L;
        return store.Recall(actor, limit, subject, kind, orderBy, asOfTick, nowTick);
    }
    public RoutineMemorySummary[] RecallSummaries(string actor, int limit = 32, string? subject = null, string? kind = null, long? asOfTick = null) =>
        Enabled(memory, "memory").RecallSummaries(actor, limit, subject, kind, asOfTick);
    public bool OpenAccount(OpeningBalance value)
    {
        ArgumentNullException.ThrowIfNull(value);
        CheckForkMutation();
        return RecordApplied(Enabled(economy, "economy").Open(value), CurrentMaxTick(), "economy", "openAccount",
            actorId: value.Account, subjectId: value.Currency, amount: value.Amount);
    }
    public bool Transfer(MoneyTransfer value)
    {
        ArgumentNullException.ThrowIfNull(value);
        CheckForkMutation();
        return RecordApplied(Enabled(economy, "economy").Transfer(value), CurrentMaxTick(), "economy", "transfer",
            eventId: value.EventId, actorId: value.From, otherActorId: value.To, amount: value.Amount);
    }
    public AccountBalance Balance(string account) => Enabled(economy, "economy").Balance(account);

    private Behavior Decisions => Enabled(behavior, "behavior");
    public bool DefineNeed(NeedRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Decisions.Define(rule), CurrentMaxTick(), "behavior", "defineNeed", subjectId: rule.NeedId);
    }
    public bool DefineResource(ResourceRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Decisions.Define(rule), CurrentMaxTick(), "behavior", "defineResource", subjectId: rule.ResourceId);
    }
    public DefinitionResult DefineAction(ActionRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        var res = Decisions.Define(rule);
        if (!res.Applied) return res;
        return RecordMutation(res, CurrentMaxTick(), "behavior", "defineAction", subjectId: rule.ActionId,
            referenceId: rule.ResourceId, amount: rule.Version);
    }
    public BehaviorDefinitions DescribeBehavior() => Decisions.Describe();
    public bool AddNeed(InitialNeed need)
    {
        ArgumentNullException.ThrowIfNull(need);
        CheckForkMutation();
        if (Departed(need.ActorId)) throw new ArgumentException("Actor has departed.");
        return RecordApplied(Decisions.Add(need,identities!), CurrentMaxTick(), "behavior", "addNeed",
            actorId: need.ActorId, subjectId: need.NeedId, amount: need.Level);
    }
    public bool SupplyTarget(Supply change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        return RecordApplied(Decisions.SupplyTarget(change), CurrentMaxTick(), "behavior", "supplyTarget",
            subjectId: change.TargetId, referenceId: change.ResourceId, amount: change.Units);
    }
    public bool ReconcileTarget(TargetReconciliation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        bool applied = Decisions.ReconcileTarget(request);
        if (!applied) return false;
        return RecordApplied(true, request.Tick, "behavior", "reconcileTarget",
            siteId: deltaFeed != null ? Decisions.SiteOfTarget(request.TargetId) : null,
            subjectId: request.TargetId, referenceId: request.Source, amount: request.Units);
    }
    public bool ReportNeedDelta(NeedDelta request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        bool applied = Decisions.ApplyNeedDelta(request, Departed(request.ActorId), NetworkInTransit(request.ActorId));
        if (!applied) return false;
        return RecordApplied(true, request.Tick, "behavior", "needDelta",
            eventId: request.EventId, actorId: request.ActorId,
            siteId: deltaFeed != null ? Decisions.SiteOfActor(request.ActorId) : null,
            subjectId: request.NeedId, referenceId: request.Source, amount: request.Delta);
    }
    public bool ReconcileNeedLevel(NeedReconciliation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        bool applied = Decisions.ReconcileNeedLevel(request, Departed(request.ActorId), NetworkInTransit(request.ActorId));
        if (!applied) return false;
        return RecordApplied(true, request.Tick, "behavior", "reconcileNeedLevel",
            actorId: request.ActorId,
            siteId: deltaFeed != null ? Decisions.SiteOfActor(request.ActorId) : null,
            subjectId: request.NeedId, referenceId: request.Source, amount: request.Level);
    }
    public Decision ChooseAction(ChoiceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        if (Departed(request.ActorId)) throw new ArgumentException("Actor has departed.");
        if (NetworkInTransit(request.ActorId)) throw new ArgumentException("In-transit participant cannot choose local actions.");
        if (!Decisions.ReplayedTurn(request))
        {
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Choice tick predates existing settlement network history.");
            if (social?.Attending(request.ActorId,request.Tick)==true || ProductionShift(request.ActorId,request.Tick) ||
                SkillsBusyAt(request.ActorId, request.Tick))
                throw new ArgumentException("Instruction, production, or skills shift already occupies this tick.");
        }
        bool replayed = Decisions.ReplayedTurn(request);
        var dec = Decisions.Choose(request, identities!);
        if (replayed) return dec;
        return RecordMutation(dec, request.Tick, "behavior", "chooseAction", actorId: request.ActorId,
            subjectId: dec.Intent?.ActionId, referenceId: dec.Intent?.IntentId);
    }
    public Decision ResolveAction(ActionOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        CheckForkMutation(outcome.Tick);
        var dec = Decisions.Resolve(outcome, identities!, memory, out bool replayed);
        if (replayed) return dec;
        return RecordMutation(dec, outcome.Tick, "behavior", "resolveAction", actorId: outcome.ActorId,
            subjectId: dec.Intent?.ActionId, referenceId: outcome.IntentId);
    }
    public BehaviorView ReadBehavior(BehaviorQuery query) => Decisions.View(query);

    public bool SetupAutonomy(Habitat setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        CheckForkMutation();
        return RecordApplied(Decisions.Setup(setup), CurrentMaxTick(), "behavior", "setupAutonomy", subjectId: setup.Execution);
    }
    public bool EnrollActor(Enrollment enrollment)
    {
        ArgumentNullException.ThrowIfNull(enrollment);
        CheckForkMutation();
        if (Departed(enrollment.ActorId)) throw new ArgumentException("Actor has departed.");
        if (NetworkInTransit(enrollment.ActorId)) throw new ArgumentException("In-transit participant cannot enroll locally.");
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(enrollment.ActorId))
            throw new ArgumentException("Workday owns this actor's schedule.");
        var added=Decisions.Enroll(enrollment);
        if (added && (social?.Attending(enrollment.ActorId,Decisions.Now)==true ||
            ProductionShift(enrollment.ActorId,Decisions.Now) ||
            SkillsBusyAt(enrollment.ActorId, Decisions.Now)))
            Decisions.BookLabor(enrollment.ActorId);
        return RecordApplied(added, Decisions.Now, "behavior", "enrollActor", actorId: enrollment.ActorId, siteId: enrollment.Home);
    }
    public bool SetPassage(Passage passage)
    {
        ArgumentNullException.ThrowIfNull(passage);
        CheckForkMutation();
        return RecordApplied(Decisions.ChangePassage(passage), CurrentMaxTick(), "behavior", "setPassage",
            siteId: passage.From, subjectId: passage.To);
    }
    public AdvanceResult AdvanceAutonomy(AdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Until);
        var res = Decisions.Advance(request, executionSession, identities!, memory, out bool replayed);
        if (replayed) return res;
        return RecordMutation(res, res.Tick, "behavior", "advanceAutonomy", amount: res.Events.Length);
    }
    public ExecutionView ReadExecution(MindQuery query) => Decisions.Execution(query, executionSession);
    public bool SetExecutor(ExecutorChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        return RecordApplied(Decisions.Transfer(change, executionSession), CurrentMaxTick(), "behavior", "setExecutor",
            actorId: change.ActorId, subjectId: change.Executor, referenceId: change.Token);
    }
    public LifeEvent RespondExecution(ExecutionReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        CheckForkMutation();
        var ev = Decisions.Reply(reply, executionSession, identities!, memory, out bool replayed);
        if (replayed) return ev;
        return RecordMutation(ev, ev.Tick, "behavior", "respondExecution", actorId: ev.ActorId,
            siteId: ev.SiteId, subjectId: ev.Kind);
    }
    public LifeEvent RespondAutonomy(HostResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CheckForkMutation();
        var ev = Decisions.Respond(result, identities!, memory, out bool replayed);
        if (replayed) return ev;
        return RecordMutation(ev, ev.Tick, "behavior", "respondAutonomy", actorId: ev.ActorId,
            siteId: ev.SiteId, subjectId: ev.Kind);
    }
    public AutonomyView ReadAutonomy(MindQuery query) => Decisions.Status(query);

    public bool SetUpWorkday(WorkdaySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        CheckForkMutation();
        var ledger = Enabled(active.Contains("workday") ? economy : null, "workday");
        var candidate = Workday.Create(setup, ledger);
        // A newly installed workday starts at tick zero. Never backdate it over a lesson, timeline, or commerce history.
        if (workday == null && ScheduledActors(setup).Any(HasAutonomousOrMarketHistory))
            throw new ArgumentException("An actor already has an autonomous timeline.");
        if (ScheduledActors(setup).Any(a => Departed(a) || !CanWorkLifecycle(a))) throw new ArgumentException("Departed or ineligible participant.");
        if (WorkAccounts(setup).Any(ledger.Protected)) throw new ArgumentException("Reserved treasury account.");
        if (identities != null) candidate.CheckRoster(identities);
        if (workday == null)
        {
            workday = candidate;
            return RecordApplied(true, 0, "workday", "setupWorkday", amount: setup.Residents.Length);
        }
        if (!workday.SameSetup(candidate)) throw new InvalidOperationException("This world already has different workday definitions.");
        return false;
    }

    private Workday Work => Enabled(workday, "workday (enable and set up first)");
    public WorkdayView ReadWorkday() => Work.View();
    public WorkdayProgress AdvanceWorkday(WorkdayAdvance request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.TargetTick);
        // Compare the requested tick, not the current one, or a workday that fell behind could never catch up.
        if (request.TargetTick < CoalitionsTick)
            throw new ArgumentException("Workday clock precedes existing coalition history.");
        if (request.TargetTick < NetworkTick)
            throw new ArgumentException("Workday clock precedes existing settlement network history.");
        long horizon = Math.Max(CoalitionsTick, NetworkTick);
        var res = Work.Advance(request, economy!, memory, identities,
            (actor, route, tick) => !Departed(actor) && CanWorkLifecycle(actor) && !NetworkInTransit(actor) &&
                coalitions?.BlocksLabor(actor, route.Employer, route.Source, route.Destination, route.Wage, tick, ActiveDepSeq, historical: true) != true &&
                coalitions?.BlocksUnrestricted(route.Employer, actor, route.Source, tick, ActiveDepSeq, historical: true) != true &&
                coalitions?.BlocksUnrestricted(route.Employer, actor, route.Destination, tick, ActiveDepSeq, historical: true) != true,
            coalitions == null ? null : tick => coalitions.NextChange(tick, horizon));
        return RecordMutation(res, res.Tick, "workday", "advanceWorkday");
    }
    public bool SetWorkRoad(WorkRoad change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        return RecordApplied(Work.SetRoad(change), Work.Tick, "workday", "setWorkRoad", referenceId: change.Route);
    }
    public bool ControlHaul(HaulControl change)
    {
        ArgumentNullException.ThrowIfNull(change);
        CheckForkMutation();
        return RecordApplied(Work.Control(change), Work.Tick, "workday", "controlHaul", actorId: change.Actor);
    }
    public bool ConsumeStock(StockUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        CheckForkMutation();
        return RecordApplied(Work.Consume(use), Work.Tick, "workday", "consumeStock", eventId: use.EventId,
            siteId: use.Place, subjectId: use.Good, amount: use.Quantity);
    }

    public bool TransferWorkdayStock(WorkdayStockBridge request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(commerce, "commerce");
        var work = Enabled(workday, "workday (enable and set up first)");
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        ModuleCatalog.CheckId(request.Place, "place");
        ModuleCatalog.CheckId(request.Good, "good");
        if (request.LotId != null) ModuleCatalog.CheckId(request.LotId, "lotId");
        if (request.Units <= 0 || request.Tick < 0)
            throw new ArgumentException("Supply positive units and a nonnegative tick.");
        if (request.Direction is not ("toCommerce" or "toWorkday"))
            throw new ArgumentException("Select direction 'toCommerce' or 'toWorkday'.");
        if (Departed(request.ActorId))
            throw new ArgumentException("Participant has departed.");
        if (behavior != null && request.Tick != behavior.Now)
            throw new ArgumentException("Use the shared behavior tick.");

        var desired = new WorkdayBridgeRecord(request.EventId, request.Direction, request.ActorId,
            request.Tick, request.Place, request.Good, request.Units, request.LotId);
        if (work.FindBridge(request.EventId) is { } prior)
        {
            if (prior != desired) throw new InvalidOperationException("Bridge event ID already identifies a different stock transfer.");
            return false;
        }
        if (book.HasEvent(request.EventId))
            throw new InvalidOperationException("Bridge event ID already exists in commerce.");
        if (NetworkInTransit(request.ActorId))
            throw new ArgumentException("In-transit participant cannot transfer local workday stock.");
        if (request.Tick < NetworkTick)
            throw new ArgumentException("Bridge transfer predates existing settlement network history.");
        if (work.ShelfOwner(request.Place, request.Good) != request.ActorId)
            throw new ArgumentException("Actor does not own this workday shelf.");

        if (request.Direction == "toCommerce")
        {
            if (request.LotId != null || work.AvailableStock(request.Place, request.Good) < request.Units)
                throw new ArgumentException("Insufficient workday stock or unexpected lotId for toCommerce.");
            if (!book.Execute(new(request.EventId, "stock", request.ActorId, request.Tick,
                Site: request.Place, Good: request.Good, Units: request.Units), economy, social))
                throw new InvalidOperationException("Bridge event failed in commerce.");
            work.RecordBridgeToCommerce(desired);
        }
        else
        {
            if (request.LotId == null || !book.CanExportToWorkday(request.LotId, request.ActorId, request.Place, request.Good, request.Units))
                throw new ArgumentException("Missing or encumbered commerce lot for toWorkday.");
            if (!book.Execute(new(request.EventId, "exportWorkday", request.ActorId, request.Tick,
                Reference: request.LotId, Site: request.Place, Good: request.Good, Units: request.Units), economy, social))
                throw new InvalidOperationException("Bridge event failed in commerce.");
            work.RecordBridgeToWorkday(desired);
        }
        return RecordApplied(true, request.Tick, "workday", "transferWorkdayStock", eventId: request.EventId,
            actorId: request.ActorId, siteId: request.Place, subjectId: request.Good,
            referenceId: request.LotId, amount: request.Units);
    }

    private bool HasAutonomousOrMarketHistory(string actor) =>
        social?.Attending(actor, 0) == true ||
        behavior?.OnTimeline(actor) == true ||
        behavior?.HasShortageHistory(actor) == true ||
        commerce?.HasScheduleHistory(actor) == true ||
        ProductionShift(actor, 0) ||
        skills?.HasActorHistory(actor) == true ||
        parkedSkillsActors?.Contains(actor) == true ||
        NetworkHasActorHistory(actor) ||
        image.Behavior?.Autonomy?.Minds.Any(m => m.Profile.ActorId == actor) == true ||
        image.Behavior?.Autonomy?.Work?.ShortagePool?.Any(st => st.Claimant == actor ||
            st.LastClaim?.ActorId == actor || st.LastRelease?.ActorId == actor) == true ||
        image.Social?.Events.Any(e => e.Kind == "instruction" && (e.ActorId == actor || e.Other == actor)) == true ||
        Commerce.Worked(image.Commerce, actor);

    private static void ValidateWorkdayBridges(Image image)
    {
        var bridges = image.Workday?.Bridges;
        if (bridges == null || bridges.Length == 0)
        {
            if (image.Commerce?.Events.Any(e => e.Input.Kind == "exportWorkday") == true)
                throw new InvalidDataException("Orphaned workday export in commerce log.");
            return;
        }
        var events = image.Commerce?.Events.ToDictionary(e => e.Input.EventId, e => e.Input, StringComparer.Ordinal)
            ?? throw new InvalidDataException("Missing commerce journal for workday bridge transfers.");
        // An old bridge can outlast its trade. Those of the last tick are always there.
        long? kept = Commerce.DroppedTrades(image.Commerce) > 0 ? image.Commerce!.Events.LastOrDefault()?.Input.Tick : null;
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in bridges)
        {
            string expectedKind = b.Direction == "toCommerce" ? "stock" : "exportWorkday";
            // Its name can belong to a later trade by now.
            if (b.Tick < kept && (!events.TryGetValue(b.EventId, out var t) || t.Tick > b.Tick)) continue;
            if (!events.TryGetValue(b.EventId, out t) || t.Kind != expectedKind || t.ActorId != b.ActorId ||
                t.Tick != b.Tick || t.Site != b.Place || t.Good != b.Good || t.Units != b.Units || t.Reference != b.LotId)
                throw new InvalidDataException("Workday bridge disagrees with commerce journal.");
            found.Add(b.EventId);
        }
        if (events.Values.Any(t => t.Kind == "exportWorkday" && !found.Contains(t.EventId)))
            throw new InvalidDataException("Orphaned workday export in commerce log.");
    }

    public bool Report(IncidentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        var desk = Enabled(civic, "incident reporting");
        if (active.Contains("witnessReports")) throw new InvalidOperationException("witnessReports owns incidentReports. Use reportFromMemory.");
        if (report.WitnessEventId != null) throw new ArgumentException("Only reportFromMemory can attest to a personal observation.");
        return RecordApplied(desk.Report(report), report.Tick, "civic", "report", eventId: report.ReportId,
            siteId: report.Site, subjectId: report.Kind, referenceId: report.Subject);
    }
    public bool ReportFromMemory(ReportIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        CheckForkMutation();
        var desk = Enabled(active.Contains("witnessReports") ? civic : null, "witnessReports");
        if (Departed(intent.ActorId) && !desk.HasReport(intent.ReportId)) throw new ArgumentException("Witness has departed.");
        return RecordApplied(desk.Report(Enabled(memory, "memory").MakeReport(intent)), CurrentMaxTick(), "civic",
            "reportFromMemory", eventId: intent.ReportId, actorId: intent.ActorId, referenceId: intent.EventId);
    }
    public bool DefineRule(LocalRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Enabled(active.Contains("law") ? civic : null, "law").Define(rule),
            CurrentMaxTick(), "civic", "defineRule", referenceId: rule.RuleId, subjectId: rule.Kind);
    }
    public ReportReview ReviewReport(string reportId) => Enabled(active.Contains("law") ? civic : null, "law").Review(reportId);
    public bool Adjudicate(AdjudicationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var desk = Enabled(active.Contains("law") ? civic : null, "law");
        return RecordApplied(desk.Adjudicate(request, (report, evId) => IsAdmissibleEvidence(report, evId)),
            request.Tick, "civic", "adjudicate", eventId: request.CaseId, actorId: request.ActorId,
            subjectId: request.Verdict, referenceId: request.ReportId);
    }
    public bool Appeal(AppealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var desk = Enabled(active.Contains("law") ? civic : null, "law");
        return RecordApplied(desk.Appeal(request, (report, evId) => IsAdmissibleEvidence(report, evId)),
            request.Tick, "civic", "appeal", eventId: request.AppealId, actorId: request.ActorId,
            subjectId: request.Verdict, referenceId: request.CaseId);
    }
    public CaseView[] CaseStatus(CaseQuery? query = null) =>
        Enabled(active.Contains("law") ? civic : null, "law").CaseStatus(query);
    public bool RegisterUnit(ServiceUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        CheckForkMutation();
        return RecordApplied(Desk(unit.Service).Register(unit), CurrentMaxTick(), "civic", "registerUnit",
            subjectId: unit.Service, referenceId: unit.UnitId);
    }
    public DispatchStatus RequestResponse(ResponseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        var desk = Desk(request.Service);
        bool hadRequest = desk.HasRequest(request);
        if (!hadRequest)
        {
            var review = desk.Review(request.ReportId);
            institution?.ReserveFundedDispatch(review.Report.Site, request.Service, request.ReportId, economy!);
        }
        var status = desk.Request(request);
        if (hadRequest) return status;
        return RecordMutation(status, CurrentMaxTick(), "civic", "requestResponse", actorId: status.UnitId,
            subjectId: request.Service, referenceId: request.ReportId);
    }
    public DispatchStatus DispatchStatus(ResponseRequest request) => Desk(request?.Service).Status(request!);
    public bool Arrive(Arrival receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation();
        return RecordApplied(Desk(receipt.Service).Arrive(receipt), CurrentMaxTick(), "civic", "arrive",
            siteId: receipt.Site, subjectId: receipt.Service, referenceId: receipt.ReportId);
    }
    public bool Resolve(Resolution receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation();
        return RecordApplied(Desk(receipt.Service).Resolve(receipt), CurrentMaxTick(), "civic", "resolve",
            subjectId: receipt.Outcome, referenceId: receipt.ReportId);
    }

    private CivicServices Desk(string? service)
    {
        if (!CivicServices.IsService(service)) throw new ArgumentException("Select a supported response service.");
        return Enabled(active.Contains(service!) ? civic : null, service!);
    }

    private void EnsureNotWritingOrFork()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork) throw new InvalidOperationException("Counterfactual forks are ephemeral and cannot save to disk.");
        if (writer is { IsCompleted: false }) throw new InvalidOperationException("A background checkpoint is still writing.");
    }

    private string AvailableSlot()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork) throw new InvalidOperationException("Counterfactual forks are ephemeral and cannot save to disk.");
        if (slot == null) throw new InvalidOperationException("Connect with a checkpoint path to save.");
        if (writer is { IsCompleted: false }) throw new InvalidOperationException("A background checkpoint is still writing.");
        return slot;
    }

    public void Save()
    {
        WriteSnapshot(AvailableSlot(), CaptureForEncoding());
        latestTicket = null;
        writer = null;
    }

    public string ExportCheckpoint(string destinationPath)
    {
        EnsureNotWritingOrFork();
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string fullDest = Path.GetFullPath(destinationPath);
        if (Directory.Exists(fullDest))
            throw new ArgumentException("Checkpoint export destination cannot be a directory.");
        if (slot != null)
        {
            var pathCmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (string.Equals(fullDest, slot, pathCmp))
                throw new ArgumentException("Checkpoint export destination cannot overwrite the active session slot.");
            if (string.Equals(fullDest, slot + ".lock", pathCmp))
                throw new ArgumentException("Checkpoint export destination cannot overwrite the active session lock.");
            if (string.Equals(fullDest, UnfinishedOf(slot), pathCmp))
                throw new ArgumentException("Checkpoint export destination cannot be where the active session writes its saves.");
        }
        return WriteSnapshot(fullDest, CaptureForEncoding());
    }

    public string ExportCheckpoint(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        EnsureNotWritingOrFork();
        if (!destination.CanWrite)
            throw new ArgumentException("Checkpoint export destination stream must be writable.");
        Image snapshot = CaptureForEncoding();
        bool useEpoch = checkpointEncoding == "br2";
        bool useCompact = checkpointEncoding == "br1" || useEpoch;
        byte[] headerBytes = useEpoch ? EpochHeader : useCompact ? CompactHeader : Header;
        byte[] digest;
        using var payloadBuffer = new MemoryStream();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        WritePayload(payloadBuffer, hash, snapshot, useCompact);
        digest = hash.GetHashAndReset();
        destination.Write(headerBytes);
        destination.Write(digest);
        destination.Write(payloadBuffer.GetBuffer(), 0, checked((int)payloadBuffer.Length));
        destination.Flush();
        PublishEpochIfBr2(useEpoch, snapshot);
        return Convert.ToHexStringLower(digest);
    }

    public byte[] ExportCheckpointBytes(out string payloadSha256)
    {
        using var buffer = new MemoryStream();
        payloadSha256 = ExportCheckpoint(buffer);
        return buffer.ToArray();
    }

    public byte[] ExportCheckpointBytes() => ExportCheckpointBytes(out _);

    private void PublishEpochIfBr2(bool useEpoch, Image snapshot)
    {
        if (useEpoch && snapshot.Epoch is { } ep)
            Volatile.Write(ref publishedEpoch, new EpochSummary("br2", ep.Sequence, ep.FoldedObservations, ep.FoldedTransfers, ep.FoldedUses)
            {
                FoldedHabitatChanges = ep.FoldedHabitatChanges,
                FoldedNeedDeltas = ep.FoldedNeedDeltas,
                FoldedMarketSignals = ep.FoldedMarketSignals,
                FoldedTrades = ep.FoldedTrades
            });
    }

    public string BeginSave() => BeginSave(TaskScheduler.Default);

    internal string BeginSave(TaskScheduler scheduler)
    {
        string path = AvailableSlot();
        // All module capture methods copy their indexes and expose only internally owned, immutable entries.
        Image snapshot = CaptureForEncoding();
        string ticket = Guid.NewGuid().ToString("N");
        writer = Task.Factory.StartNew(() =>
        {
            try { return new CheckpointReceipt(ticket, "durable", WriteSnapshot(path, snapshot)); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return new CheckpointReceipt(ticket, "failed", Error: error.Message);
            }
        }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler);
        latestTicket = ticket;
        return ticket;
    }

    public CheckpointReceipt SaveStatus(string ticket)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork) throw new InvalidOperationException("Counterfactual forks are ephemeral and cannot save to disk.");
        if (writer == null || latestTicket != ticket) throw new ArgumentException("Unknown or superseded checkpoint ticket.");
        return writer.IsCompleted ? writer.GetAwaiter().GetResult() : new(ticket, "writing");
    }

    // A save is written to this file first, and replaces the old one once it's complete. Nobody gives a save of their own such a name.
    private static string UnfinishedOf(string slot) => slot + "." + Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes("unfinished " + Path.GetFileName(slot).ToLowerInvariant())).AsSpan(0, 16)) + ".tmp";

    // What a program had written when it ended in the middle of saving goes the next time (#595), even if only the last step was missing. The save itself is
    // the last one that was reported as done. Only whoever holds the lock of the save writes there. Returns whether the place is free now. If it isn't one of our files, it stays.
    private static bool ClearUnfinished(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                byte[] start = new byte[16];
                int read;
                using (var file = File.OpenRead(path)) read = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
                if (read == 0 || start.AsSpan().SequenceEqual("SocietySim.Host/"u8)) File.Delete(path);
            }
            return !Path.Exists(path);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return false; }
    }

    private string WriteSnapshot(string path, Image snapshot)
    {
        // Anybody can export to the same place at the same time, so each export needs a name of its own.
        string temp = path == slot && ClearUnfinished(UnfinishedOf(path)) ? UnfinishedOf(path) : path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] digest;
        bool ours = false;
        bool useEpoch = checkpointEncoding == "br2";
        bool useCompact = checkpointEncoding == "br1" || useEpoch;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ours = true;
                output.Write(useEpoch ? EpochHeader : useCompact ? CompactHeader : Header);
                output.Write(new byte[SHA256.HashSizeInBytes]);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                WritePayload(output, hash, snapshot, useCompact);
                digest = hash.GetHashAndReset();
                output.Position = Header.Length;
                output.Write(digest);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            PublishEpochIfBr2(useEpoch, snapshot);
            return Convert.ToHexStringLower(digest);
        }
        finally { if (ours && File.Exists(temp)) File.Delete(temp); }
    }

    private Image Read(string path, string? expectedHash)
    {
        using var input = File.OpenRead(path);
        return ReadFromStream(input, expectedHash);
    }

    private Image ReadFromStream(Stream input, string? expectedHash)
    {
        int prefix = Header.Length + SHA256.HashSizeInBytes;
        if (input.CanSeek)
        {
            long remaining = input.Length - input.Position;
            if (remaining <= prefix || remaining - prefix > MaxCheckpointBytes)
                throw new InvalidDataException("Invalid checkpoint length.");
        }
        byte[] header = new byte[Header.Length], expected = new byte[SHA256.HashSizeInBytes];
        try { input.ReadExactly(header); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("Invalid checkpoint length.", ex); }
        bool epochFormat = header.AsSpan().SequenceEqual(EpochHeader);
        bool compactFormat = header.AsSpan().SequenceEqual(CompactHeader);
        bool plainFormat = header.AsSpan().SequenceEqual(Header);
        if (!epochFormat && !compactFormat && !plainFormat) throw new InvalidDataException("Unknown host checkpoint format.");
        if (epochFormat && checkpointEncoding != "br2") throw new InvalidDataException("This checkpoint requires checkpointEncoding br2.");
        if (compactFormat && checkpointEncoding == "plain") throw new InvalidDataException("This checkpoint requires checkpointEncoding br1.");
        try { input.ReadExactly(expected); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("Invalid checkpoint length.", ex); }
        byte[] data;
        if (input.CanSeek)
        {
            data = new byte[checked((int)(input.Length - input.Position))];
            try { input.ReadExactly(data); }
            catch (EndOfStreamException ex) { throw new InvalidDataException("Invalid checkpoint length.", ex); }
        }
        else
        {
            using var payloadBuf = new MemoryStream();
            byte[] chunk = new byte[64 * 1024];
            int n;
            while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (payloadBuf.Length + n > MaxCheckpointBytes)
                    throw new InvalidDataException("Invalid checkpoint length.");
                payloadBuf.Write(chunk, 0, n);
            }
            if (payloadBuf.Length == 0)
                throw new InvalidDataException("Invalid checkpoint length.");
            data = payloadBuf.ToArray();
        }
        if (!CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(data))) throw new InvalidDataException("Checkpoint checksum mismatch.");
        if (expectedHash != null && !string.Equals(expectedHash, Convert.ToHexString(expected), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Checkpoint does not match the expected game-save generation.");
        try
        {
            long unpacked = data.Length;
            var restored = (epochFormat || compactFormat)
                ? ReadCompact(data, out unpacked)
                : JsonSerializer.Deserialize<Image>(data, Json) ?? throw new InvalidDataException("Missing checkpoint state.");
            if (epochFormat)
            {
                if (restored.Epoch is not { Version: 1, Sequence: >= 1, FoldedObservations: >= 0, FoldedTransfers: >= 0, FoldedUses: >= 0 } ||
                    restored.Epoch.FoldedHabitatChanges is not (null or >= 1) ||
                    restored.Epoch.FoldedNeedDeltas is not (null or >= 1) ||
                    restored.Epoch.FoldedMarketSignals is not (null or >= 1) ||
                    restored.Epoch.FoldedTrades is not (null or >= 1) ||
                    restored.Epoch.FoldedObservations != (restored.Memory?.Compacted?.FoldedCount ?? 0) ||
                    restored.Epoch.FoldedTransfers != (restored.Economy?.Compacted?.FoldedTransfers ?? 0) ||
                    restored.Epoch.FoldedUses != (restored.Workday?.Compacted?.FoldedUses ?? 0) ||
                    (restored.Epoch.FoldedHabitatChanges ?? 0) != (restored.Behavior?.Autonomy?.FoldedMap?.FoldedThroughRevision ?? 0) ||
                    (restored.Epoch.FoldedNeedDeltas ?? 0) != (restored.Behavior?.CompactedNeedDeltas?.FoldedCount ?? 0) ||
                    (restored.Epoch.FoldedMarketSignals ?? 0) != MarketsBook.DroppedSignals(restored.Markets) ||
                    (restored.Epoch.FoldedTrades ?? 0) != Commerce.DroppedTrades(restored.Commerce) ||
                    restored.Economy?.Compacted?.Current != null && Commerce.DroppedTrades(restored.Commerce) == 0)
                    throw new InvalidDataException("Invalid br2 epoch metadata.");
                PublishEpochIfBr2(true, restored);
            }
            else if (restored.Epoch != null || restored.Memory?.Compacted != null || restored.Memory?.OwnOutcomes != null ||
                     restored.Memory?.RoutineSummaries != null || restored.Memory?.KeptFor != null ||
                     restored.Economy?.Compacted != null || restored.Workday?.Compacted != null ||
                     restored.Behavior?.Autonomy?.FoldedMap != null || restored.Markets?.Folded != null ||
                     restored.Behavior?.CompactedNeedDeltas != null || restored.Commerce?.State != null ||
                     Behavior.CompletionsWithoutOrder(restored.Behavior?.Autonomy?.Work).Any())
            {
                throw new InvalidDataException("Unexpected epoch metadata on non-epoch checkpoint.");
            }
            else if (NetworkBook.LeavesOutCaravans(restored.Network))
            {
                throw new InvalidDataException("Only br2 checkpoints can leave out the caravan list.");
            }
            saveBytes = data.Length;
            if (checkpointEncoding != "plain") unpackedSaveBytes = unpacked;
            return restored;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(OnlyUnknownFields(data, packed: epochFormat || compactFormat)
                ? $"This save needs a newer engine (unknown field: {FieldName(ex.Path ?? "")})."
                : "Invalid checkpoint content or encoding.", ex);
        }
    }

    private static void RefuseEmptyRows(JsonTypeInfo type)
    {
        if (type.Kind is not (JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary) || type.ElementType is { IsValueType: true }) return;
        type.OnDeserialized = static list =>
        {
            foreach (object? row in list is IDictionary map ? map.Values : (IEnumerable)list)
                if (row == null) throw new JsonException("A row is empty.");
        };
    }

    // The checksum is right, so some engine wrote this. If the rest can be read, that was a newer one.
    // The rest may still break a rule of this engine, because a newer one can have other rules. That doesn't make the save a broken one.
    private static bool OnlyUnknownFields(byte[] data, bool packed)
    {
        try { return (packed ? ReadCompact(data, out _, Tolerant) : JsonSerializer.Deserialize<Image>(data, Tolerant)) != null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    // The name comes from the file and may end up in a terminal.
    private static string FieldName(string path)
    {
        path = path[(path.StartsWith("$.", StringComparison.Ordinal) ? 2 : path.StartsWith('$') ? 1 : 0)..];
        return string.Concat(path.Take(200).Select(c => char.IsControl(c) ? '?' : c)) + (path.Length > 200 ? "..." : "");
    }

    // As long as a session has a save open, this file keeps every other one out. It goes with the session (#587). That's safe everywhere: whoever opens it like
    // this while it's being deleted gets either a new file or none. Something else that only has the same name isn't deleted.
    private static FileStream Lock(string path)
    {
        for (int tries = 0; ; tries++)
            try
            {
                bool ours = new FileInfo(path) is not { Exists: true, Length: > 0 };
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, ours ? FileOptions.DeleteOnClose : FileOptions.None);
            }
            // On Windows, a file that is being deleted can't be opened for a moment.
            catch (UnauthorizedAccessException) when (tries < 20) { Thread.Sleep(1); }
    }

    public void Dispose()
    {
        disposed = true;
        DisposeForks();
        hostedContext?.Dispose();
        hostedContext = null;
        try { writer?.GetAwaiter().GetResult(); }
        finally
        {
            lease?.Dispose();
            lease = null;
        }
    }
}
