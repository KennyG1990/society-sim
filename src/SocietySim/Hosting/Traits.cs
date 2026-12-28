using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record TraitNeedModifier(string? NeedId = null, int DrainBps = 10_000, int WeightBps = 10_000);

public sealed record TraitFamilyModifier(string Family, int PreferenceBps = 10_000);

public sealed record DefineTraitRequest(
    string TraitId,
    string? Category = null,
    bool Public = false,
    TraitNeedModifier[]? NeedModifiers = null,
    TraitFamilyModifier[]? FamilyModifiers = null)
{
    public bool Equals(DefineTraitRequest? other) =>
        other is not null &&
        TraitId == other.TraitId &&
        Category == other.Category &&
        Public == other.Public &&
        TraitsBook.SameArray(NeedModifiers, other.NeedModifiers) &&
        TraitsBook.SameArray(FamilyModifiers, other.FamilyModifiers);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TraitId, StringComparer.Ordinal);
        hash.Add(Category, StringComparer.Ordinal);
        hash.Add(Public);
        TraitsBook.AddArrayHash(ref hash, NeedModifiers);
        TraitsBook.AddArrayHash(ref hash, FamilyModifiers);
        return hash.ToHashCode();
    }
}

public sealed record TraitDefinition(
    string TraitId,
    string? Category = null,
    bool Public = false,
    TraitNeedModifier[] NeedModifiers = null!,
    TraitFamilyModifier[] FamilyModifiers = null!)
{
    public bool Equals(TraitDefinition? other) =>
        other is not null &&
        TraitId == other.TraitId &&
        Category == other.Category &&
        Public == other.Public &&
        TraitsBook.SameArray(NeedModifiers, other.NeedModifiers) &&
        TraitsBook.SameArray(FamilyModifiers, other.FamilyModifiers);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TraitId, StringComparer.Ordinal);
        hash.Add(Category, StringComparer.Ordinal);
        hash.Add(Public);
        TraitsBook.AddArrayHash(ref hash, NeedModifiers);
        TraitsBook.AddArrayHash(ref hash, FamilyModifiers);
        return hash.ToHashCode();
    }
}

public sealed record TraitDefinitionResult(bool Applied, TraitDefinition Definition);

public sealed record RemoveTraitRequest(string TraitId);

public sealed record TraitRemovalResult(bool Applied, string TraitId);

public sealed record TraitExclusionRequest(string TraitA, string TraitB);

public sealed record TraitExclusion(string TraitA, string TraitB);

public sealed record TraitExclusionResult(bool Applied, TraitExclusion Exclusion);

public sealed record SetTraitsRequest(string ActorId, string[] TraitIds, long? Tick = null)
{
    public bool Equals(SetTraitsRequest? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        TraitsBook.SameArray(TraitIds, other.TraitIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Tick);
        TraitsBook.AddArrayHash(ref hash, TraitIds);
        return hash.ToHashCode();
    }
}

public sealed record DrawTraitsRequest(
    string ActorId,
    long Seed,
    int MinCount,
    int MaxCount,
    string[]? RequiredCategories = null,
    long? Tick = null)
{
    public bool Equals(DrawTraitsRequest? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Seed == other.Seed &&
        MinCount == other.MinCount &&
        MaxCount == other.MaxCount &&
        Tick == other.Tick &&
        TraitsBook.SameArray(RequiredCategories, other.RequiredCategories);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Seed);
        hash.Add(MinCount);
        hash.Add(MaxCount);
        hash.Add(Tick);
        TraitsBook.AddArrayHash(ref hash, RequiredCategories);
        return hash.ToHashCode();
    }
}

public sealed record ActorTraitsResult(bool Applied, string ActorId, string[] TraitIds, long Tick)
{
    public bool Equals(ActorTraitsResult? other) =>
        other is not null &&
        Applied == other.Applied &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        TraitsBook.SameArray(TraitIds, other.TraitIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Applied);
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Tick);
        TraitsBook.AddArrayHash(ref hash, TraitIds);
        return hash.ToHashCode();
    }
}

public sealed record TraitStatusQuery(string? ActorId = null, string? ObserverId = null);

public sealed record ActorTraitsView(string ActorId, string[] TraitIds)
{
    public bool Equals(ActorTraitsView? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        TraitsBook.SameArray(TraitIds, other.TraitIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        TraitsBook.AddArrayHash(ref hash, TraitIds);
        return hash.ToHashCode();
    }
}

public sealed record TraitStatusView(
    TraitDefinition[] Definitions,
    TraitExclusion[] Exclusions,
    ActorTraitsView[] Actors)
{
    public bool Equals(TraitStatusView? other) =>
        other is not null &&
        TraitsBook.SameArray(Definitions, other.Definitions) &&
        TraitsBook.SameArray(Exclusions, other.Exclusions) &&
        TraitsBook.SameArray(Actors, other.Actors);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        TraitsBook.AddArrayHash(ref hash, Definitions);
        TraitsBook.AddArrayHash(ref hash, Exclusions);
        TraitsBook.AddArrayHash(ref hash, Actors);
        return hash.ToHashCode();
    }
}

internal sealed record ActorTraitsEntry(string ActorId, string[] TraitIds)
{
    public bool Equals(ActorTraitsEntry? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        TraitsBook.SameArray(TraitIds, other.TraitIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        TraitsBook.AddArrayHash(ref hash, TraitIds);
        return hash.ToHashCode();
    }
}

internal sealed record TraitsImage(
    int Version,
    TraitDefinition[] Definitions,
    TraitExclusion[]? Exclusions = null,
    ActorTraitsEntry[]? Actors = null)
{
    public bool Equals(TraitsImage? other) =>
        other is not null &&
        Version == other.Version &&
        TraitsBook.SameArray(Definitions, other.Definitions) &&
        TraitsBook.SameArray(Exclusions, other.Exclusions) &&
        TraitsBook.SameArray(Actors, other.Actors);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Version);
        TraitsBook.AddArrayHash(ref hash, Definitions);
        TraitsBook.AddArrayHash(ref hash, Exclusions);
        TraitsBook.AddArrayHash(ref hash, Actors);
        return hash.ToHashCode();
    }
}

internal sealed class TraitsBook
{
    internal const int MaxTraitDefinitions = 256;
    internal const int MaxTraitExclusions = 2048;
    internal const int MaxTraitCategories = 64;
    internal const int MaxTraitsPerActor = 16;
    internal const int MaxNeedModifiersPerTrait = 32;
    internal const int MaxFamilyModifiersPerTrait = 32;
    internal const int NeutralBps = 10_000;
    internal const int MinDrainBps = 0;
    internal const int MaxDrainBps = 40_000;
    internal const int MinWeightBps = 1_000;
    internal const int MaxWeightBps = 40_000;
    internal const int MinPreferenceBps = 2_500;
    internal const int MaxPreferenceBps = 25_000;
    internal const int MaxDrawBacktrackSteps = 4096;
    private static readonly Limit TraitDefinitionLimit = new("traitDefinitions", MaxTraitDefinitions);
    private static readonly Limit TraitCategoryLimit = new("traitCategories", MaxTraitCategories);
    private static readonly Limit TraitExclusionLimit = new("traitExclusions", MaxTraitExclusions);
    private static readonly Limit ActorTraitLimit = new("actorTraits", MaxTraitsPerActor, "actor");

    private readonly Dictionary<string, TraitDefinition> definitions = new(StringComparer.Ordinal);
    private readonly HashSet<(string TraitA, string TraitB)> exclusions = [];
    private readonly Dictionary<string, string[]> actorTraits = new(StringComparer.Ordinal);

    internal LimitUse[] Limits() =>
    [
        TraitDefinitionLimit.Use(definitions.Count),
        TraitCategoryLimit.Use(CountDistinctCategories(null)),
        TraitExclusionLimit.Use(exclusions.Count),
        ActorTraitLimit.Fullest(actorTraits.Select(a => (a.Key, a.Value.Length)))
    ];

    internal bool HasData => definitions.Count > 0 || exclusions.Count > 0 || actorTraits.Count > 0;

    internal static bool SameArray<T>(T[]? a, T[]? b) =>
        a == null ? b == null : b != null && a.SequenceEqual(b);

    internal static void AddArrayHash<T>(ref HashCode hash, T[]? items)
    {
        if (items == null)
        {
            hash.Add(-1);
            return;
        }
        hash.Add(items.Length);
        foreach (var item in items) hash.Add(item);
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new ArgumentException(message);
    }

    private static (string A, string B) CanonicalPair(string first, string second) =>
        string.CompareOrdinal(first, second) < 0 ? (first, second) : (second, first);

    private static int CompareNeedModifier(TraitNeedModifier a, TraitNeedModifier b)
    {
        if (a.NeedId == null && b.NeedId == null) return 0;
        if (a.NeedId == null) return -1;
        if (b.NeedId == null) return 1;
        return string.CompareOrdinal(a.NeedId, b.NeedId);
    }

    private static TraitDefinition CanonicalizeDefinition(DefineTraitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.TraitId, "traitId");
        if (request.Category != null)
            ModuleCatalog.CheckId(request.Category, "category");

        var needMods = request.NeedModifiers ?? [];
        Require(needMods.Length <= MaxNeedModifiersPerTrait,
            $"Need modifiers cannot exceed {MaxNeedModifiersPerTrait} per trait.");
        bool seenAllNeeds = false;
        var seenNeeds = new HashSet<string>(StringComparer.Ordinal);
        var cleanNeeds = new TraitNeedModifier[needMods.Length];
        for (int i = 0; i < needMods.Length; i++)
        {
            var m = needMods[i] ?? throw new ArgumentException("A row is empty.");
            if (m.NeedId != null)
            {
                ModuleCatalog.CheckId(m.NeedId, "needId");
                Require(seenNeeds.Add(m.NeedId), $"Duplicate need modifier for '{m.NeedId}'.");
            }
            else
            {
                Require(!seenAllNeeds, "Duplicate wildcard need modifier.");
                seenAllNeeds = true;
            }
            Require(m.DrainBps is >= MinDrainBps and <= MaxDrainBps,
                $"DrainBps must be between {MinDrainBps} and {MaxDrainBps}.");
            Require(m.WeightBps is >= MinWeightBps and <= MaxWeightBps,
                $"WeightBps must be between {MinWeightBps} and {MaxWeightBps}.");
            cleanNeeds[i] = m;
        }
        Array.Sort(cleanNeeds, CompareNeedModifier);

        var famMods = request.FamilyModifiers ?? [];
        Require(famMods.Length <= MaxFamilyModifiersPerTrait,
            $"Family modifiers cannot exceed {MaxFamilyModifiersPerTrait} per trait.");
        var seenFams = new HashSet<string>(StringComparer.Ordinal);
        var cleanFams = new TraitFamilyModifier[famMods.Length];
        for (int i = 0; i < famMods.Length; i++)
        {
            var m = famMods[i] ?? throw new ArgumentException("A row is empty.");
            ModuleCatalog.CheckId(m.Family, "family");
            Require(seenFams.Add(m.Family), $"Duplicate family modifier for '{m.Family}'.");
            Require(m.PreferenceBps is >= MinPreferenceBps and <= MaxPreferenceBps,
                $"PreferenceBps must be between {MinPreferenceBps} and {MaxPreferenceBps}.");
            cleanFams[i] = m;
        }
        Array.Sort(cleanFams, (a, b) => string.CompareOrdinal(a.Family, b.Family));

        return new(request.TraitId, request.Category, request.Public, cleanNeeds, cleanFams);
    }

    private static TraitDefinition CopyDefinition(TraitDefinition def) =>
        def with
        {
            NeedModifiers = [.. def.NeedModifiers],
            FamilyModifiers = [.. def.FamilyModifiers]
        };

    private int CountDistinctCategories(string? extraCategory)
    {
        var cats = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in definitions.Values)
            if (d.Category != null) cats.Add(d.Category);
        if (extraCategory != null) cats.Add(extraCategory);
        return cats.Count;
    }

    private bool HasCategory(string category)
    {
        foreach (var d in definitions.Values)
            if (d.Category == category) return true;
        return false;
    }

    internal TraitDefinitionResult DefineTrait(DefineTraitRequest request)
    {
        var normalized = CanonicalizeDefinition(request);
        if (definitions.TryGetValue(normalized.TraitId, out var prior))
        {
            Require(prior.Equals(normalized), $"Conflicting definition for trait '{normalized.TraitId}'.");
            return new(false, CopyDefinition(prior));
        }
        TraitDefinitionLimit.Require(definitions.Count);
        if (normalized.Category != null && !HasCategory(normalized.Category))
            TraitCategoryLimit.Require(CountDistinctCategories(null));
        definitions.Add(normalized.TraitId, normalized);
        return new(true, CopyDefinition(normalized));
    }

    internal TraitRemovalResult RemoveTrait(RemoveTraitRequest request, Func<string, bool>? isReferencedInHistory = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.TraitId, "traitId");
        if (!definitions.ContainsKey(request.TraitId))
            return new(false, request.TraitId);
        foreach (var kv in actorTraits)
        {
            if (Array.BinarySearch(kv.Value, request.TraitId, StringComparer.Ordinal) >= 0)
                throw new InvalidOperationException($"Cannot remove trait '{request.TraitId}' while assigned to '{kv.Key}'.");
        }
        if (isReferencedInHistory?.Invoke(request.TraitId) == true)
            throw new InvalidOperationException($"Cannot remove trait '{request.TraitId}' while referenced in behavior history.");
        definitions.Remove(request.TraitId);
        exclusions.RemoveWhere(pair => pair.TraitA == request.TraitId || pair.TraitB == request.TraitId);
        return new(true, request.TraitId);
    }

    internal TraitExclusionResult DefineExclusion(TraitExclusionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.TraitA, "traitA");
        ModuleCatalog.CheckId(request.TraitB, "traitB");
        Require(request.TraitA != request.TraitB, "A trait cannot exclude itself.");
        if (!definitions.ContainsKey(request.TraitA) || !definitions.ContainsKey(request.TraitB))
            throw new ArgumentException("Both excluded traits must be defined first.");
        var pair = CanonicalPair(request.TraitA, request.TraitB);
        var dto = new TraitExclusion(pair.A, pair.B);
        if (exclusions.Contains(pair))
            return new(false, dto);
        TraitExclusionLimit.Require(exclusions.Count);
        foreach (var kv in actorTraits)
        {
            if (Array.BinarySearch(kv.Value, pair.A, StringComparer.Ordinal) >= 0 &&
                Array.BinarySearch(kv.Value, pair.B, StringComparer.Ordinal) >= 0)
                throw new InvalidOperationException($"Actor '{kv.Key}' already has both '{pair.A}' and '{pair.B}'.");
        }
        exclusions.Add(pair);
        return new(true, dto);
    }

    internal (bool Changed, string[] SortedIds) ValidateSetTraits(string actorId, string[] traitIds)
    {
        ArgumentNullException.ThrowIfNull(traitIds);
        if (traitIds.Length > MaxTraitsPerActor)
            throw new ArgumentException(ActorTraitLimit.Reached(actorId));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string rawId in traitIds)
        {
            if (rawId == null) throw new ArgumentException("A row is empty.");
            ModuleCatalog.CheckId(rawId, "traitId");
            Require(seen.Add(rawId), $"Duplicate trait '{rawId}'.");
            Require(definitions.ContainsKey(rawId), $"Unknown trait '{rawId}'.");
        }
        var sorted = seen.Order(StringComparer.Ordinal).ToArray();
        for (int i = 0; i < sorted.Length; i++)
        {
            for (int j = i + 1; j < sorted.Length; j++)
            {
                if (exclusions.Contains((sorted[i], sorted[j])))
                    throw new ArgumentException($"Traits '{sorted[i]}' and '{sorted[j]}' are mutually exclusive.");
            }
        }
        bool changed = !ActorTraitsEqual(actorId, sorted);
        return (changed, sorted);
    }

    internal (bool Changed, string[] SortedIds) ValidateDrawTraits(DrawTraitsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        Require(request.MinCount >= 0 && request.MaxCount >= request.MinCount && request.MaxCount <= MaxTraitsPerActor,
            $"Draw trait counts must satisfy 0 <= min <= max <= {MaxTraitsPerActor}.");

        string[] reqCats = [];
        if (request.RequiredCategories != null)
        {
            Require(request.RequiredCategories.Length <= MaxTraitCategories,
                $"Required categories cannot exceed {MaxTraitCategories}.");
            var catSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (string c in request.RequiredCategories)
            {
                if (c == null) throw new ArgumentException("A row is empty.");
                ModuleCatalog.CheckId(c, "requiredCategory");
                catSet.Add(c);
            }
            reqCats = catSet.Order(StringComparer.Ordinal).ToArray();
        }
        if (reqCats.Length > request.MaxCount)
            throw new InvalidOperationException("More required trait categories than maximum draw count.");

        if (request.MaxCount == 0)
        {
            string[] empty = [];
            return (!ActorTraitsEqual(request.ActorId, empty), empty);
        }

        var defs = definitions.Values.OrderBy(d => d.TraitId, StringComparer.Ordinal).ToArray();
        int n = defs.Length;
        if (n < request.MinCount)
            throw new InvalidOperationException("Not enough trait definitions to satisfy minCount.");

        var idxById = new Dictionary<string, int>(n, StringComparer.Ordinal);
        for (int i = 0; i < n; i++) idxById.Add(defs[i].TraitId, i);

        var candsByCat = new List<int>[reqCats.Length];
        for (int c = 0; c < reqCats.Length; c++) candsByCat[c] = [];

        ulong[] orderRanks = new ulong[n];
        int[] order = new int[n];
        for (int i = 0; i < n; i++)
        {
            order[i] = i;
            orderRanks[i] = HashRank(request.Seed, request.ActorId, defs[i].TraitId);
        }
        Array.Sort(order, (a, b) =>
        {
            int cmp = orderRanks[a].CompareTo(orderRanks[b]);
            return cmp != 0 ? cmp : a.CompareTo(b);
        });

        for (int pos = 0; pos < n; pos++)
        {
            int idx = order[pos];
            if (defs[idx].Category is string cat)
            {
                int catIdx = Array.BinarySearch(reqCats, cat, StringComparer.Ordinal);
                if (catIdx >= 0) candsByCat[catIdx].Add(idx);
            }
        }
        for (int c = 0; c < reqCats.Length; c++)
        {
            if (candsByCat[c].Count == 0)
                throw new InvalidOperationException($"No traits defined for required category '{reqCats[c]}'.");
        }

        ulong[] flatMasks = new ulong[n * 4];
        for (int i = 0; i < n; i++)
            flatMasks[i * 4 + (i >> 6)] |= 1UL << (i & 63);
        foreach (var (a, b) in exclusions)
        {
            int ia = idxById[a], ib = idxById[b];
            flatMasks[ia * 4 + (ib >> 6)] |= 1UL << (ib & 63);
            flatMasks[ib * 4 + (ia >> 6)] |= 1UL << (ia & 63);
        }

        int span = request.MaxCount - request.MinCount + 1;
        int startOffset = span == 1 ? 0 : (int)(HashRank(request.Seed, request.ActorId, ":count") % (ulong)span);
        ulong allReqMask = reqCats.Length == 64 ? ulong.MaxValue : ((1UL << reqCats.Length) - 1UL);
        Span<ulong> chosenMasks = stackalloc ulong[4];
        int[] picked = new int[request.MaxCount];
        int stepsLeft = MaxDrawBacktrackSteps;
        bool budgetExhausted = false;

        bool Solve(int chosenCount, int targetK, ulong satisfiedMask, int fillCursor, Span<ulong> chosen)
        {
            if (chosenCount == targetK) return satisfiedMask == allReqMask;
            if (stepsLeft <= 0)
            {
                budgetExhausted = true;
                return false;
            }
            stepsLeft--;

            int reqLeft = reqCats.Length - BitOperations.PopCount(satisfiedMask);
            int slotsLeft = targetK - chosenCount;
            if (reqLeft > slotsLeft) return false;

            if (reqLeft > 0)
            {
                int bestCat = -1;
                int bestCompatCount = int.MaxValue;
                for (int c = 0; c < reqCats.Length; c++)
                {
                    if ((satisfiedMask & (1UL << c)) != 0) continue;
                    int compat = 0;
                    foreach (int cand in candsByCat[c])
                    {
                        if (!HasConflict(chosen, flatMasks, cand)) compat++;
                    }
                    if (compat == 0) return false;
                    if (compat < bestCompatCount)
                    {
                        bestCompatCount = compat;
                        bestCat = c;
                    }
                }
                if (bestCat < 0) return false;

                foreach (int cand in candsByCat[bestCat])
                {
                    if (HasConflict(chosen, flatMasks, cand)) continue;
                    int word = cand >> 6;
                    ulong bit = 1UL << (cand & 63);
                    chosen[word] |= bit;
                    picked[chosenCount] = cand;
                    if (Solve(chosenCount + 1, targetK, satisfiedMask | (1UL << bestCat), fillCursor, chosen))
                        return true;
                    chosen[word] &= ~bit;
                    if (budgetExhausted) return false;
                }
                return false;
            }

            if (n - fillCursor < slotsLeft) return false;
            for (int pos = fillCursor; pos < n; pos++)
            {
                int cand = order[pos];
                if (HasConflict(chosen, flatMasks, cand)) continue;
                int word = cand >> 6;
                ulong bit = 1UL << (cand & 63);
                chosen[word] |= bit;
                picked[chosenCount] = cand;
                if (Solve(chosenCount + 1, targetK, satisfiedMask, pos + 1, chosen))
                    return true;
                chosen[word] &= ~bit;
                if (budgetExhausted) return false;
            }
            return false;
        }

        for (int attempt = 0; attempt < span; attempt++)
        {
            int targetK = request.MinCount + (startOffset + attempt) % span;
            if (targetK < reqCats.Length || targetK > n) continue;
            chosenMasks.Clear();
            if (Solve(0, targetK, 0UL, 0, chosenMasks))
            {
                var sorted = new string[targetK];
                for (int i = 0; i < targetK; i++) sorted[i] = defs[picked[i]].TraitId;
                Array.Sort(sorted, StringComparer.Ordinal);
                return (!ActorTraitsEqual(request.ActorId, sorted), sorted);
            }
            if (budgetExhausted) break;
        }

        if (budgetExhausted)
            throw new InvalidOperationException("Trait draw exceeded backtracking step limit.");
        throw new InvalidOperationException("No compatible trait combination satisfies the draw constraints.");
    }

    private static bool HasConflict(Span<ulong> chosen, ulong[] flatMasks, int cand)
    {
        int baseIdx = cand * 4;
        return ((chosen[0] & flatMasks[baseIdx]) |
                (chosen[1] & flatMasks[baseIdx + 1]) |
                (chosen[2] & flatMasks[baseIdx + 2]) |
                (chosen[3] & flatMasks[baseIdx + 3])) != 0;
    }

    private static ulong HashRank(long seed, string actorId, string key)
    {
        Span<byte> scratch = stackalloc byte[512];
        int needLen = 10 + 16 + Encoding.UTF8.GetByteCount(actorId) + 1 + Encoding.UTF8.GetByteCount(key);
        byte[]? rented = needLen > scratch.Length ? new byte[needLen] : null;
        Span<byte> buf = rented ?? scratch;
        int offset = 0;
        "traits-v1\0"u8.CopyTo(buf);
        offset += 10;
        BinaryPrimitives.WriteInt64LittleEndian(buf.Slice(offset, 8), seed);
        offset += 8;
        offset += Encoding.UTF8.GetBytes(actorId, buf.Slice(offset));
        buf[offset++] = 0;
        offset += Encoding.UTF8.GetBytes(key, buf.Slice(offset));
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(buf[..offset], digest);
        return BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }

    private bool ActorTraitsEqual(string actorId, string[] sortedIds)
    {
        if (!actorTraits.TryGetValue(actorId, out var existing))
            return sortedIds.Length == 0;
        return existing.SequenceEqual(sortedIds);
    }

    internal void ApplyActorTraits(string actorId, string[] sortedIds)
    {
        if (sortedIds.Length == 0) actorTraits.Remove(actorId);
        else actorTraits[actorId] = [.. sortedIds];
    }

    internal bool HasDefinition(string traitId) => definitions.ContainsKey(traitId);

    internal bool ActorHasTraits(string actorId) =>
        actorTraits.TryGetValue(actorId, out var list) && list.Length > 0;

    internal bool IsPrivateTrait(string? traitId) =>
        traitId != null && definitions.TryGetValue(traitId, out var d) && !d.Public;

    internal bool ActorHasPrivateTrait(string actorId) =>
        actorTraits.TryGetValue(actorId, out var list) && AnyPrivate(list);

    internal bool AnyPrivate(string[] traitIds)
    {
        foreach (string id in traitIds)
        {
            if (definitions.TryGetValue(id, out var d) && !d.Public)
                return true;
        }
        return false;
    }

    internal string[] ActorTraitIds(string actorId) =>
        actorTraits.TryGetValue(actorId, out var list) ? [.. list] : [];

    internal string[]? VisibleTraitsFor(string[]? traitIds, string? observerId, string subjectActorId)
    {
        if (traitIds == null || traitIds.Length == 0) return null;
        if (observerId == null || observerId == subjectActorId) return [.. traitIds];
        var visible = new List<string>(traitIds.Length);
        foreach (string id in traitIds)
        {
            if (definitions.TryGetValue(id, out var def) && def.Public)
                visible.Add(id);
        }
        return visible.Count == 0 ? null : [.. visible];
    }

    internal string[]? VisibleActorTraitsFor(string actorId, string? observerId) =>
        actorTraits.TryGetValue(actorId, out var list)
            ? VisibleTraitsFor(list, observerId, actorId)
            : null;

    internal bool HasEffectiveFamilyModifier(string actorId, bool ignoreAll = false, string? ignoreSingle = null)
    {
        if (ignoreAll || !actorTraits.TryGetValue(actorId, out _)) return false;
        foreach (string fam in ModifiedFamilies(actorId).Distinct(StringComparer.Ordinal))
        {
            if (EffectiveFamilyPreferenceBps(actorId, fam, ignoreAll, ignoreSingle) != NeutralBps)
                return true;
        }
        return false;
    }

    internal IEnumerable<string> ActorsWithFamilyModifiers()
    {
        foreach (var kv in actorTraits)
        {
            if (HasEffectiveFamilyModifier(kv.Key))
                yield return kv.Key;
        }
    }

    internal IEnumerable<string> ModifiedFamilies(string actorId)
    {
        if (!actorTraits.TryGetValue(actorId, out var list)) yield break;
        foreach (string id in list)
        {
            foreach (var fm in definitions[id].FamilyModifiers)
                yield return fm.Family;
        }
    }

    internal int EffectiveNeedDrainBps(string actorId, string needId, bool ignoreAll = false, string? ignoreSingle = null)
    {
        if (ignoreAll || !actorTraits.TryGetValue(actorId, out var list) || list.Length == 0)
            return NeutralBps;
        long delta = 0;
        bool any = false;
        foreach (string id in list)
        {
            if (id == ignoreSingle) continue;
            var mods = definitions[id].NeedModifiers;
            for (int i = 0; i < mods.Length; i++)
            {
                var m = mods[i];
                if (m.NeedId != null && m.NeedId != needId) continue;
                if (m.DrainBps != NeutralBps)
                {
                    delta += m.DrainBps - NeutralBps;
                    any = true;
                }
            }
        }
        if (!any) return NeutralBps;
        return (int)Math.Clamp(NeutralBps + delta, MinDrainBps, MaxDrainBps);
    }

    internal int EffectiveNeedWeightBps(string actorId, string needId, bool ignoreAll = false, string? ignoreSingle = null)
    {
        if (ignoreAll || !actorTraits.TryGetValue(actorId, out var list) || list.Length == 0)
            return NeutralBps;
        long delta = 0;
        bool any = false;
        foreach (string id in list)
        {
            if (id == ignoreSingle) continue;
            var mods = definitions[id].NeedModifiers;
            for (int i = 0; i < mods.Length; i++)
            {
                var m = mods[i];
                if (m.NeedId != null && m.NeedId != needId) continue;
                if (m.WeightBps != NeutralBps)
                {
                    delta += m.WeightBps - NeutralBps;
                    any = true;
                }
            }
        }
        if (!any) return NeutralBps;
        return (int)Math.Clamp(NeutralBps + delta, MinWeightBps, MaxWeightBps);
    }

    internal int EffectiveFamilyPreferenceBps(string actorId, string family, bool ignoreAll = false, string? ignoreSingle = null)
    {
        if (ignoreAll || !actorTraits.TryGetValue(actorId, out var list) || list.Length == 0)
            return NeutralBps;
        long delta = 0;
        bool any = false;
        foreach (string id in list)
        {
            if (id == ignoreSingle) continue;
            var mods = definitions[id].FamilyModifiers;
            for (int i = 0; i < mods.Length; i++)
            {
                var m = mods[i];
                if (m.Family != family) continue;
                if (m.PreferenceBps != NeutralBps)
                {
                    delta += m.PreferenceBps - NeutralBps;
                    any = true;
                }
            }
        }
        if (!any) return NeutralBps;
        return (int)Math.Clamp(NeutralBps + delta, MinPreferenceBps, MaxPreferenceBps);
    }

    internal TraitStatusView Status(TraitStatusQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.ObserverId != null) ModuleCatalog.CheckId(query.ObserverId, "observerId");

        string? obs = query.ObserverId;
        HashSet<string>? obsOwn = obs != null && actorTraits.TryGetValue(obs, out var obsList)
            ? new HashSet<string>(obsList, StringComparer.Ordinal)
            : null;
        bool CanSeeDef(TraitDefinition def) => obs == null || def.Public || (obsOwn != null && obsOwn.Contains(def.TraitId));

        var visibleDefIds = new HashSet<string>(StringComparer.Ordinal);
        var defs = definitions.Values
            .OrderBy(d => d.TraitId, StringComparer.Ordinal)
            .Where(CanSeeDef)
            .Select(d =>
            {
                visibleDefIds.Add(d.TraitId);
                return CopyDefinition(d);
            })
            .ToArray();

        var excls = exclusions
            .Where(p => visibleDefIds.Contains(p.TraitA) && visibleDefIds.Contains(p.TraitB))
            .OrderBy(p => p.TraitA, StringComparer.Ordinal)
            .ThenBy(p => p.TraitB, StringComparer.Ordinal)
            .Select(p => new TraitExclusion(p.TraitA, p.TraitB))
            .ToArray();

        var rows = new List<ActorTraitsView>();
        if (query.ActorId != null)
        {
            if (obs == null)
            {
                var list = actorTraits.TryGetValue(query.ActorId, out var a) ? [.. a] : Array.Empty<string>();
                rows.Add(new(query.ActorId, list));
            }
            else if (VisibleActorTraitsFor(query.ActorId, obs) is { Length: > 0 } vis)
            {
                rows.Add(new(query.ActorId, vis));
            }
        }
        else
        {
            foreach (var kv in actorTraits.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (VisibleTraitsFor(kv.Value, obs, kv.Key) is { Length: > 0 } vis)
                    rows.Add(new(kv.Key, vis));
            }
        }

        return new(defs, excls, [.. rows]);
    }

    internal TraitsImage? Capture()
    {
        if (!HasData) return null;
        var defs = definitions.Values
            .OrderBy(d => d.TraitId, StringComparer.Ordinal)
            .Select(CopyDefinition)
            .ToArray();
        var excls = exclusions.Count == 0
            ? null
            : exclusions
                .OrderBy(p => p.TraitA, StringComparer.Ordinal)
                .ThenBy(p => p.TraitB, StringComparer.Ordinal)
                .Select(p => new TraitExclusion(p.TraitA, p.TraitB))
                .ToArray();
        var actors = actorTraits.Count == 0
            ? null
            : actorTraits
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new ActorTraitsEntry(kv.Key, [.. kv.Value]))
                .ToArray();
        return new(1, defs, excls, actors);
    }

    internal static TraitsBook Restore(TraitsImage image, ActorIdentities directory)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(image);
            ArgumentNullException.ThrowIfNull(directory);
            if (image.Version != 1 || image.Definitions == null || image.Definitions.Length > MaxTraitDefinitions)
                throw new ArgumentException("Invalid traits checkpoint version or definitions.");
            var book = new TraitsBook();
            string? prevDef = null;
            foreach (var rawDef in image.Definitions)
            {
                ArgumentNullException.ThrowIfNull(rawDef);
                Require(prevDef == null || string.CompareOrdinal(prevDef, rawDef.TraitId) < 0,
                    "Saved trait definitions are out of order.");
                prevDef = rawDef.TraitId;
                if (rawDef.NeedModifiers == null || rawDef.FamilyModifiers == null)
                    throw new ArgumentException("Invalid saved trait modifier arrays.");
                var canon = CanonicalizeDefinition(new(
                    rawDef.TraitId, rawDef.Category, rawDef.Public, rawDef.NeedModifiers, rawDef.FamilyModifiers));
                Require(canon.Equals(rawDef), "Saved trait definition is not canonical.");
                book.DefineTrait(new(
                    canon.TraitId, canon.Category, canon.Public, canon.NeedModifiers, canon.FamilyModifiers));
            }
            if (image.Exclusions != null)
            {
                Require(image.Exclusions.Length <= MaxTraitExclusions, "Too many saved trait exclusions.");
                (string A, string B)? prevPair = null;
                foreach (var ex in image.Exclusions)
                {
                    ArgumentNullException.ThrowIfNull(ex);
                    Require(string.CompareOrdinal(ex.TraitA, ex.TraitB) < 0, "Saved exclusion is not canonical.");
                    Require(prevPair == null ||
                        string.CompareOrdinal(prevPair.Value.A, ex.TraitA) < 0 ||
                        (prevPair.Value.A == ex.TraitA && string.CompareOrdinal(prevPair.Value.B, ex.TraitB) < 0),
                        "Saved trait exclusions are out of order.");
                    prevPair = (ex.TraitA, ex.TraitB);
                    var added = book.DefineExclusion(new(ex.TraitA, ex.TraitB));
                    Require(added.Applied, "Duplicate saved trait exclusion.");
                }
            }
            if (image.Actors != null)
            {
                string? prevActor = null;
                foreach (var entry in image.Actors)
                {
                    ArgumentNullException.ThrowIfNull(entry);
                    ModuleCatalog.CheckId(entry.ActorId, "actorId");
                    Require(prevActor == null || string.CompareOrdinal(prevActor, entry.ActorId) < 0,
                        "Saved actor trait entries are out of order.");
                    prevActor = entry.ActorId;
                    Require(directory.Known(entry.ActorId), $"Unknown actor '{entry.ActorId}' in traits checkpoint.");
                    if (entry.TraitIds == null || entry.TraitIds.Length is <= 0 or > MaxTraitsPerActor)
                        throw new ArgumentException("Invalid saved actor trait list.");
                    var (_, sorted) = book.ValidateSetTraits(entry.ActorId, entry.TraitIds);
                    Require(sorted.SequenceEqual(entry.TraitIds), "Saved actor traits are not canonically sorted.");
                    book.ApplyActorTraits(entry.ActorId, sorted);
                }
            }
            return book;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid traits checkpoint.", ex);
        }
    }
}
