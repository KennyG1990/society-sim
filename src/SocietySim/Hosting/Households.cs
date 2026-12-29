namespace SocietySim.Hosting;

public sealed record HouseholdEvent(string EventId, long Tick, string HouseholdId, string Kind,
    string? ActorId = null, string? Site = null, string? Account = null,
    string? DependentId = null, string? CaregiverId = null, long? UntilTick = null);

public sealed record HouseholdQuery(string? HouseholdId = null, string? ActorId = null, long? AsOfTick = null);

public sealed record CareShiftView(string DependentId, string CaregiverId, long StartTick, long UntilTick, bool Active);

public sealed record HouseholdRecordView(string HouseholdId, string Site, string? Account, string[] Members,
    CareShiftView[] CareShifts, int MissedCareCount, bool Dissolved);

public sealed record HouseholdView(HouseholdRecordView[] Households);

internal sealed record HouseholdImage(HouseholdEvent[] Events);

internal sealed class HouseholdBook
{
    private sealed class CareShiftState(string dependentId, string caregiverId, long startTick, long untilTick)
    {
        internal readonly string DependentId = dependentId;
        internal readonly string CaregiverId = caregiverId;
        internal readonly long StartTick = startTick;
        internal readonly long UntilTick = untilTick;
        internal bool Active = true;
        internal CareShiftView View(long cutoff) =>
            new(DependentId, CaregiverId, StartTick, UntilTick, Active && StartTick <= cutoff && UntilTick > cutoff);
    }

    private sealed class HouseholdState(string householdId, string site, string? account)
    {
        internal readonly string HouseholdId = householdId;
        internal string Site = site;
        internal readonly string? Account = account;
        internal readonly HashSet<string> Members = new(StringComparer.Ordinal);
        internal readonly List<CareShiftState> Shifts = [];
        internal int MissedCareCount;
        internal bool Dissolved;

        internal HouseholdRecordView View(long cutoff) => new(
            HouseholdId,
            Site,
            Account,
            Members.Order(StringComparer.Ordinal).ToArray(),
            Shifts.OrderBy(s => s.StartTick).ThenBy(s => s.DependentId, StringComparer.Ordinal).Select(s => s.View(cutoff)).ToArray(),
            MissedCareCount,
            Dissolved);
    }

    private readonly Dictionary<string, HouseholdState> households = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> memberHousehold = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HouseholdEvent> history = new(StringComparer.Ordinal);
    private readonly List<HouseholdEvent> ordered = [];
    internal long LastTick { get; private set; }

    internal bool HasEvent(string id) => history.ContainsKey(id);

    internal bool HasActiveAccount(string account) =>
        households.Values.Any(h => !h.Dissolved && h.Account == account);

    /// <summary>Returns active co-members in non-dissolved households containing the given actor.</summary>
    internal HashSet<string> CoMembersOf(string actor)
    {
        var peers = new HashSet<string>(StringComparer.Ordinal);
        if (!memberHousehold.TryGetValue(actor, out var hhId) ||
            !households.TryGetValue(hhId, out var hh) || hh.Dissolved)
            return peers;
        foreach (string member in hh.Members)
            if (member != actor)
                peers.Add(member);
        return peers;
    }

    internal bool HasActiveCaregiverDuty(string actor, long? asOfTick = null)
    {
        long cutoff = asOfTick ?? LastTick;
        return households.Values.Any(h => !h.Dissolved &&
            h.Shifts.Any(s => s.Active && s.UntilTick > cutoff && s.CaregiverId == actor));
    }

    internal bool HasActiveMembershipOrShift(string actor, long? asOfTick = null)
    {
        if (memberHousehold.ContainsKey(actor)) return true;
        long cutoff = asOfTick ?? LastTick;
        return households.Values.Any(h => !h.Dissolved &&
            h.Shifts.Any(s => s.Active && s.UntilTick > cutoff && (s.CaregiverId == actor || s.DependentId == actor)));
    }

    internal string? ActiveHouseholdIdOf(string actorId) =>
        memberHousehold.TryGetValue(actorId, out var hhId) &&
        households.TryGetValue(hhId, out var hh) &&
        !hh.Dissolved
            ? hhId
            : null;

    internal string? HouseholdSiteOf(string householdId) =>
        households.TryGetValue(householdId, out var hh) && !hh.Dissolved ? hh.Site : null;

    internal string[] ActiveMembersOf(string householdId) =>
        households.TryGetValue(householdId, out var hh) && !hh.Dissolved
            ? hh.Members.Order(StringComparer.Ordinal).ToArray()
            : [];

    internal HouseholdEvent[] EventsSnapshot() => ordered.ToArray();

    private static void Check(bool ok, string msg = "Invalid household event, membership, or care assignment.")
    {
        if (!ok) throw new ArgumentException(msg);
    }

    private static bool IsShiftActive(CareShiftState s, long tick) => s.Active && s.UntilTick > tick;

    private bool HasActiveShift(string actor, long tick) =>
        households.Values.Any(h => !h.Dissolved &&
            h.Shifts.Any(s => IsShiftActive(s, tick) && (s.CaregiverId == actor || s.DependentId == actor)));

    public bool Record(HouseholdEvent e, ActorIdentities ids, LifecycleBook? lifecycle = null,
        AccountLedger? economy = null, bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(e);
        ModuleCatalog.CheckId(e.EventId, "eventId");
        ModuleCatalog.CheckId(e.HouseholdId, "householdId");
        if (e.ActorId != null) ModuleCatalog.CheckId(e.ActorId, "actorId");
        if (e.Site != null) ModuleCatalog.CheckId(e.Site, "site");
        if (e.Account != null) ModuleCatalog.CheckId(e.Account, "account");
        if (e.DependentId != null) ModuleCatalog.CheckId(e.DependentId, "dependentId");
        if (e.CaregiverId != null) ModuleCatalog.CheckId(e.CaregiverId, "caregiverId");
        Check(e.Site == null || e.Kind is "form" or "relocate", "Site is only valid for form or relocate.");
        Check(e.Account == null || e.Kind == "form", "Account is only valid for form.");
        Check(e.UntilTick == null || e.Kind == "coverCare", "UntilTick is only valid for coverCare.");
        Check(e.DependentId == null || e.Kind is "coverCare" or "releaseCare" or "missCare", "DependentId is not valid for this household event kind.");
        Check(e.CaregiverId == null || e.Kind is "coverCare" or "releaseCare", "CaregiverId is only valid for coverCare or releaseCare.");
        Check(e.ActorId == null || e.Kind is "form" or "join" or "leave" or "relocate" or "dissolve", "ActorId is not valid for care events.");

        if (history.TryGetValue(e.EventId, out var prior))
        {
            Check(prior == e, "Household event ID already identifies a different record.");
            return false;
        }
        Check(e.Tick >= LastTick && e.Tick <= 1_000_000_000_000, "Household tick cannot move backward.");

        void RequireBound(string? id) => Check(id != null && ids.Resolve(new(ActorId: id)) != null, "Register actor identity first.");

        switch (e.Kind)
        {
            case "form":
            {
                RequireBound(e.ActorId);
                Check(e.Site != null && !households.ContainsKey(e.HouseholdId) && !memberHousehold.ContainsKey(e.ActorId!),
                    "Household already exists, missing site, or founder belongs to an active household.");
                if (e.Account != null)
                {
                    Check(!HasActiveAccount(e.Account), "Household account already assigned to an active household.");
                    if (!restore && economy != null)
                    {
                        _ = economy.Balance(e.Account);
                        Check(!economy.Protected(e.Account), "Cannot bind a protected treasury account to a household.");
                    }
                }
                var h = new HouseholdState(e.HouseholdId, e.Site!, e.Account);
                h.Members.Add(e.ActorId!);
                households.Add(e.HouseholdId, h);
                memberHousehold.Add(e.ActorId!, e.HouseholdId);
                break;
            }

            case "join":
            {
                RequireBound(e.ActorId);
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h.Dissolved &&
                    !memberHousehold.ContainsKey(e.ActorId!), "Actor must join an active household without prior membership.");
                h!.Members.Add(e.ActorId!);
                memberHousehold.Add(e.ActorId!, e.HouseholdId);
                break;
            }

            case "leave":
            {
                RequireBound(e.ActorId);
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h.Dissolved && h.Members.Contains(e.ActorId!),
                    "Actor does not belong to active household.");
                Check(!HasActiveShift(e.ActorId!, e.Tick), "Release active care shifts before leaving household.");
                if (h!.Members.Count == 1)
                    Check(!h.Shifts.Any(s => IsShiftActive(s, e.Tick)), "Release remaining care shifts before emptying household.");
                h.Members.Remove(e.ActorId!);
                memberHousehold.Remove(e.ActorId!);
                break;
            }

            case "relocate":
            {
                RequireBound(e.ActorId);
                HouseholdState? h = null;
                Check(e.Site != null && households.TryGetValue(e.HouseholdId, out h) && !h!.Dissolved &&
                    h.Members.Contains(e.ActorId!), "Only an active household member can relocate the household.");
                h!.Site = e.Site!;
                break;
            }

            case "coverCare":
            {
                RequireBound(e.DependentId);
                RequireBound(e.CaregiverId);
                Check(e.DependentId != e.CaregiverId && e.UntilTick is { } until && until > e.Tick && until - e.Tick <= 1_000_000,
                    "Supply a distinct caregiver and bounded future untilTick.");
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h!.Dissolved && h.Members.Contains(e.DependentId!),
                    "Dependent must belong to an active household.");
                if (lifecycle != null)
                {
                    Check(lifecycle.NeedsCare(e.DependentId!), "Dependent must currently need care in lifecycle state.");
                    Check(!lifecycle.NeedsCare(e.CaregiverId!), "Caregiver cannot themselves require care.");
                }
                Check(!h!.Shifts.Any(s => s.DependentId == e.DependentId! && IsShiftActive(s, e.Tick)),
                    "Dependent already has an active care shift.");
                Check(!HasActiveShift(e.CaregiverId!, e.Tick), "Caregiver already covers another active care shift.");
                h.Shifts.Add(new(e.DependentId!, e.CaregiverId!, e.Tick, e.UntilTick!.Value));
                break;
            }

            case "releaseCare":
            {
                RequireBound(e.DependentId);
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h.Dissolved, "Household is inactive or unknown.");
                var shift = h!.Shifts.LastOrDefault(s => s.DependentId == e.DependentId! && IsShiftActive(s, e.Tick));
                Check(shift != null && (e.CaregiverId == null || shift!.CaregiverId == e.CaregiverId),
                    "No matching active care shift for dependent.");
                shift!.Active = false;
                break;
            }

            case "missCare":
            {
                RequireBound(e.DependentId);
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h.Dissolved && h.Members.Contains(e.DependentId!),
                    "Dependent must belong to an active household.");
                if (lifecycle != null) Check(lifecycle.NeedsCare(e.DependentId!), "Dependent must need care to record missed care.");
                Check(!h!.Shifts.Any(s => s.DependentId == e.DependentId! && IsShiftActive(s, e.Tick)),
                    "Cannot record missed care while an active care shift covers the dependent.");
                h.MissedCareCount++;
                break;
            }

            case "dissolve":
            {
                if (e.ActorId != null) RequireBound(e.ActorId);
                Check(households.TryGetValue(e.HouseholdId, out var h) && !h.Dissolved &&
                    !h.Shifts.Any(s => IsShiftActive(s, e.Tick)) && h.Members.Count <= 1,
                    "Release active care shifts and keep at most one remaining member before dissolving.");
                if (h!.Members.Count == 1)
                {
                    RequireBound(e.ActorId);
                    Check(h.Members.Contains(e.ActorId!), "Sole remaining member must confirm household dissolution.");
                    h.Members.Remove(e.ActorId!);
                    memberHousehold.Remove(e.ActorId!);
                }
                h.Dissolved = true;
                break;
            }

            default:
                throw new ArgumentException("Unknown household event kind.");
        }

        history.Add(e.EventId, e);
        ordered.Add(e);
        LastTick = e.Tick;
        return true;
    }

    public HouseholdView View(HouseholdQuery? query = null)
    {
        IEnumerable<HouseholdState> items = households.Values;
        if (query?.HouseholdId != null)
        {
            ModuleCatalog.CheckId(query.HouseholdId, "householdId");
            items = households.TryGetValue(query.HouseholdId, out var one) ? [one] : [];
        }
        if (query?.ActorId != null)
        {
            ModuleCatalog.CheckId(query.ActorId, "actorId");
            items = items.Where(h => h.Members.Contains(query.ActorId) ||
                h.Shifts.Any(s => s.CaregiverId == query.ActorId || s.DependentId == query.ActorId));
        }
        long cutoff = query?.AsOfTick ?? LastTick;
        if (query?.AsOfTick is < 0) throw new ArgumentException("asOfTick must be nonnegative.");
        return new(items.OrderBy(h => h.HouseholdId, StringComparer.Ordinal).Select(h => h.View(cutoff)).ToArray());
    }

    public HouseholdImage? Capture() => ordered.Count == 0 ? null : new([.. ordered]);

    public static HouseholdBook Restore(HouseholdImage image, ActorIdentities ids)
    {
        var book = new HouseholdBook();
        foreach (var ev in image.Events ?? [])
            if (!book.Record(ev, ids, restore: true))
                throw new InvalidDataException("Duplicate household event in checkpoint.");
        return book;
    }
}
