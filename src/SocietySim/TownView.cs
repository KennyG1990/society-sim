namespace Brickward.CombinedLoad;

public sealed record TownPoint(int Node, int X, int Y);
public sealed record TownActor(int ResidentId, string Activity, bool Detailed, TownPoint LastConfirmedPlace,
    TownPoint? TravelDestination, int? ArrivalTick);
public sealed record TownFrame(int Schema, int Tick, int Population, int GridWidth, int GridHeight,
    bool CenterBridgeClosed, IReadOnlyList<TownActor> Residents);
public sealed record MapArea(int X, int Y, int Width, int Height);
public sealed record AreaFrame(MapArea Area, int TotalResidents, int After, int? NextAfter, TownFrame Frame);
public sealed record PersonalIntention(string Intention, int AsOfTick, int AgeMinutes, bool Fresh, CityEvent Source);
public sealed record ResidentAnswer(int ResidentId, int Tick, string Answer, CityEvent[] Evidence,
    PersonalIntention? Detail);

public sealed partial class CitySimulation
{
    public const int MapSize = Roads.Size;
    // Derived from the last confirmed place in the authoritative roster. Only the simulation
    // owner queries or updates this index. Renderer clients receive immutable frame copies.
    private SortedSet<int>?[]? occupants;
    public int LastResidentId => residents.Length + (Families?.Children.Count ?? 0);
    public int TownPopulation => LastResidentId - (Nutrition?.Deaths.Count ?? 0);
    public int TownTick => tick;

    private IEnumerable<int> FoundersAt(int tile)
    {
        EnsureOccupants();
        var present = occupants[tile];
        if (present == null) return [];
        return present.Count > 0 && present.Max > FoundingPopulation ? present.GetViewBetween(1, FoundingPopulation) : present;
    }

    private int ResidentIndex(int residentId)
    {
        if (residentId < 1 || residentId > residents.Length)
            throw new ArgumentOutOfRangeException(nameof(residentId), $"Choose a resident from 1 to {residents.Length}.");
        return residentId - 1;
    }

    private static TownPoint PointAt(int node) => new(node, node % Roads.Size, node / Roads.Size);

    partial void IndexResidentMove(int residentId, int from, int to)
    {
        if (occupants is null || from == to) return;
        if (ChildOf(residentId) is {} child && child.With == residentId)
        {
            occupants[from]!.Remove(child.Id);
            (occupants[to] ??= []).Add(child.Id);
        }
        occupants[from]!.Remove(residentId);
        (occupants[to] ??= []).Add(residentId);
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(occupants))]
    private void EnsureOccupants()
    {
        if (occupants != null) return;
        occupants = new SortedSet<int>?[MapSize * MapSize];
        foreach (var person in residents) (occupants[person.Place] ??= []).Add(person.Id);
        if (Families is {} f) foreach (var child in f.Children.Where(c => !IsDeceased(c.Id))) (occupants[ChildPlace(child)] ??= []).Add(child.Id);
    }

    public AreaFrame FrameArea(MapArea area, int after = 0)
    {
        const int side = Roads.Size;
        if (area.X < 0 || area.Y < 0 || area.X >= side || area.Y >= side ||
            area.Width <= 0 || area.Width > side - area.X || area.Height <= 0 || area.Height > side - area.Y)
            throw new ArgumentException("The viewport must be a positive rectangle inside the town map.");
        if (after < 0 || after > LastResidentId)
            throw new ArgumentOutOfRangeException(nameof(after), "Use the preceding page's last resident ID.");
        EnsureOccupants();

        // Merge the sorted residents of occupied tiles until the page is full. Even
        // a full-map query does not sort the roster or rescan every resident per page.
        var iterators = new List<IEnumerator<int>>();
        var queue = new PriorityQueue<IEnumerator<int>, int>();
        var page = new List<int>(64);
        int total = 0;
        try
        {
            for (int y = area.Y; y < area.Y + area.Height; y++)
                for (int x = area.X; x < area.X + area.Width; x++)
                {
                    var bucket = occupants[y * side + x];
                    if (bucket is null) continue;
                    total += bucket.Count;
                    if (bucket.Count == 0 || bucket.Max <= after) continue;
                    var iterator = bucket.GetViewBetween(after + 1, int.MaxValue).GetEnumerator();
                    IEnumerator<int> cursor = iterator;
                    iterators.Add(cursor);
                    if (cursor.MoveNext()) queue.Enqueue(cursor, cursor.Current);
                }
            while (page.Count < 64 && queue.TryDequeue(out var cursor, out int id))
            {
                page.Add(id);
                if (cursor.MoveNext()) queue.Enqueue(cursor, cursor.Current);
            }
            return new AreaFrame(area, total, after, queue.Count > 0 ? page[^1] : null, Frame(page));
        }
        finally { foreach (var cursor in iterators) cursor.Dispose(); }
    }

    // Reads have no side effects. A renderer can inspect a stable ID outside the rotating cohort
    // without waking that person or gaining access to their money or their private journal.
    public TownFrame Frame(IReadOnlyList<int>? requestedIds = null)
    {
        var town = Town ?? throw new InvalidOperationException("Town mode is required for projection.");
        IReadOnlyList<int> ids = requestedIds ?? town.ActiveIds.Take(8).ToArray();
        if (ids.Count > 64)
            throw new ArgumentException("A frame accepts up to 64 resident IDs.", nameof(requestedIds));
        if (ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("Each requested resident ID must be unique.", nameof(requestedIds));

        var active = town.ActiveIds.ToHashSet();
        if (Nutrition?.Deaths.Count > 0) ids = ids.Where(id => !IsDeceased(id)).ToArray();
        var actors = new TownActor[ids.Count];
        for (int i = 0; i < ids.Count; i++)
        {
            if (BornResident(ids[i]) is {} child) { actors[i] = ChildActor(child, active.Contains(child.Id)); continue; }
            int index = ResidentIndex(ids[i]);
            int destination = town.Destination[index];
            actors[i] = new TownActor(ids[i], town.Activity[index], active.Contains(ids[i]),
                PointAt(residents[index].Place), destination >= 0 ? PointAt(destination) : null,
                destination >= 0 ? town.NextDue[index] : null);
        }
        return new TownFrame(1, tick, TownPopulation, Roads.Size, Roads.Size, roads.CenterBridgeClosed, Array.AsReadOnly(actors));
    }

    public ResidentAnswer Ask(int residentId, long? eventId = null, string? kind = null)
    {
        var town = Town ?? throw new InvalidOperationException("Town mode is required for recall.");
        if (BornResident(residentId) is {} child)
        {
            if (IsDeceased(child.Id)) return new(child.Id, tick, "This resident has died.", [], null);
            var own = LearningMemories(child, child.Id).Concat(FamilyStores!=null ? StoreMemories(child.Id) : [])
                .Where(e => (!eventId.HasValue || e.Id == eventId) && (kind == null || e.Kind == kind))
                .DistinctBy(e => e.Id).OrderByDescending(e => e.Id).Take(4).ToArray();
            return new(child.Id, tick, own.Length > 0 ? own[0].Summary : "There is no spoken account from this resident.", own, null);
        }
        int index = ResidentIndex(residentId);
        var memory = town.Memories[index];
        // A witnessed visit may outlive the ordinary commute history. It is still one
        // specific experience owned by this resident, never a lookup in someone else's history.
        IEnumerable<CityEvent> known = memory;
        if (FamilyStores!=null) known=known.Concat(StoreMemories(residentId)).DistinctBy(e=>e.Id);
        if (Nutrition != null) known = known.Concat(Nutrition.Deaths.Values.Where(d => d.Witness.ResidentId == residentId).Select(d => d.Witness));
        if (GuardianFood!=null) known=known.Concat(GuardianMemories(residentId)).Concat(ShoppingMoneyMemories(residentId)).DistinctBy(e=>e.Id);
        if (PeerSchool!=null) known=known.Concat(OutsideTeacherMemories(residentId));
        if (Families != null) known = known.Concat(FamilyMemories(residentId)).DistinctBy(e => e.Id);
        if (CounterWork?.OffDuty?.LastDecline.TryGetValue(residentId, out var declined) == true)
            known = known.Append(declined);
        if (Ventures?.Owners.GetValueOrDefault(residentId) is {} venture)
        {
            known=known.Append(venture.SawEmpty).Append(venture.OpenReceipt);
            if (venture.CloseReceipt is {} closed) known=known.Append(closed);
            known=known.DistinctBy(e=>e.Id);
        }
        if (LocalTrade?.LastPaidWork?.TryGetValue(residentId, out var ownWork) == true)
            known = known.Append(ownWork).DistinctBy(e => e.Id);
        if (Law?.Personal.TryGetValue(residentId, out var legal) == true) known = known.Concat(legal.Values);
        if (Creativity?.People[index].Latest is {} piece) known = known.Append(CreativeReceipt(piece));
        if (town.LastPlayerHelp[index] is { } help && !memory.Any(e => e.Id == help.Id))
            known = known.Prepend(help);
        if (town.Social != null) known = known.Concat(SocialMemories(index)).DistinctBy(e => e.Id);
        if (town.Culture?.Learnt[index] is { } lesson) known = known.Append(lesson).DistinctBy(e => e.Id);
        if (town.EmployerServices is { } services)
        {
            if (services.LastReceipt[index] is { } service) known = known.Append(service);
            if (services.FirstSale is { } first && first.BuyerId == residentId) known = known.Append(first.Receipt);
            known = known.DistinctBy(e => e.Id);
        }
        if (HasFoodPickup) known = known.Concat(FoodPickupMemories(index)).DistinctBy(e => e.Id);
        if (town.District != null && (eventId.HasValue || kind != null))
            known = known.Concat(AcademicEvidence(residentId).Select(e=>e.Source)).Concat(InquiryMemories(residentId)).Concat(PersonalResearchReceipts(residentId)).Concat(VehicleMemories(residentId))
                .Concat(PersonalFoodReceipts(residentId)).Concat(PersonalWaitReceipts(residentId))
                .Concat(PersonalRepairReceipts(residentId)).DistinctBy(e => e.Id);
        var evidence = known.Where(e => e.ResidentId == residentId && e.Tick <= tick &&
            (!eventId.HasValue || e.Id == eventId.Value) && (kind is null || e.Kind == kind))
            .OrderByDescending(e => e.Tick).ThenByDescending(e => e.Id).Take(4).ToArray();
        PersonalIntention? intention = null;
        if (!eventId.HasValue && kind is null && town.ActiveIds.Contains(residentId))
        {
            foreach (var detail in town.Details)
            {
                if (detail.ResidentId != residentId || detail.Tick > tick) continue;
                foreach (var source in known)
                {
                    if (source.ResidentId != residentId || source.Id != detail.EvidenceId || source.Tick > detail.Tick)
                        continue;
                    bool fresh = detail.Tick == tick && detail.Activity == town.Activity[index];
                    intention = new PersonalIntention(detail.Intention, detail.Tick, tick - detail.Tick, fresh, source);
                    break;
                }
                break;
            }
        }
        string answer = evidence.Length == 0 ? "I have no personal record of that." : evidence[0].Summary;
        if (intention is { Fresh: true }) answer = intention.Intention;
        return new ResidentAnswer(residentId, tick, answer, evidence, intention);
    }

    public object OperatorResident(int residentId)
    {
        if (BornResident(residentId) is {} child) return ChildProfile(child);
        int index = ResidentIndex(residentId);
        var person = residents[index];
        return new { person.Id, person.Cash, person.Hunger, person.Fatigue,
            lastPlayerHelp = Town.LastPlayerHelp[index], care = Ask(residentId, kind: "care"),
            covered = Ask(residentId, kind: "care_covered"), wages = Ask(residentId, kind: "wage"),
            restock = Ask(residentId, kind: "stock"), recent = Ask(residentId) };
    }

    public object TownSummary()
    {
        var state = Snapshot();
        var town = Town!;
        return new { state.Tick, population = TownPopulation,
            residentCash = state.Residents.Sum(r => r.Cash), state.EmployerCash, state.ShopCash,
            state.ShopStock, state.Counters, town.PlayerCovers, town.HouseholdCare, town.PlayerCare,
            town.RestockShifts, town.RestockUnits, town.ProducedUnits, town.ChangedGrocers, town.UnfundedShifts,
            town.TemporaryShifts, town.TemporaryUnits, town.ShopWages, town.PostedPortions,
            backroom = town.Backroom.Sum() };
    }
}
