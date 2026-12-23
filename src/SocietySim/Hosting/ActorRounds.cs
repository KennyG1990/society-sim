namespace SocietySim.Hosting;

// Free time and hazards both ask about every actor before every event. The answer for an actor can only change when
// time moves or when that actor's own rows change, so each check runs in full once per tick and then only over the
// actors that changed since. Whatever another actor's step means for them wakes them, which changes their row:
// someone who can take a borrowed item back arrives, or work opens up.
internal sealed partial class Behavior
{
    /// <summary>Rows by actor. While an advance runs, it also lists the actors whose row was replaced or removed.</summary>
    private sealed class ActorTable<T>() : Dictionary<string, T>(StringComparer.Ordinal)
    {
        internal List<string>? Changed { get; set; }

        public new T this[string id]
        {
            get => base[id];
            set { base[id] = value; Changed?.Add(id); }
        }

        public new void Add(string id, T row)
        {
            base.Add(id, row);
            Changed?.Add(id);
        }

        public new bool TryAdd(string id, T row)
        {
            if (!base.TryAdd(id, row)) return false;
            Changed?.Add(id);
            return true;
        }

        public new bool Remove(string id)
        {
            if (!base.Remove(id)) return false;
            Changed?.Add(id);
            return true;
        }
    }

    private sealed class ActorRound
    {
        private readonly Dictionary<string, long> nextByActor = new(StringComparer.Ordinal);
        private readonly SortedSet<(long Tick, string ActorId)> nextInOrder = new(Comparer<(long Tick, string ActorId)>.Create(
            (a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : string.CompareOrdinal(a.ActorId, b.ActorId)));

        internal long Tick { get; set; } = -1;
        internal int Seen { get; set; }

        internal long Next => nextInOrder.Count == 0 ? long.MaxValue : nextInOrder.Min.Tick;

        internal void SetNext(string actorId, long next)
        {
            if (nextByActor.Remove(actorId, out long previous)) nextInOrder.Remove((previous, actorId));
            if (next == long.MaxValue) return;
            nextByActor.Add(actorId, next);
            nextInOrder.Add((next, actorId));
        }

        internal void Clear()
        {
            nextByActor.Clear();
            nextInOrder.Clear();
        }
    }

    private readonly List<string> changedActors = [];
    private readonly ActorRound preemptRound = new(), nextPreemptRound = new(), hazardRound = new(), nextHazardRound = new();
    private bool advancing;

    private void BeginRounds()
    {
        changedActors.Clear();
        minds.Changed = actors.Changed = carrying.Changed = activeSustainedByActor.Changed = changedActors;
        preemptRound.Tick = nextPreemptRound.Tick = hazardRound.Tick = nextHazardRound.Tick = -1;
        advancing = true;
    }

    private void EndRounds()
    {
        advancing = false;
        minds.Changed = null;
        actors.Changed = null;
        carrying.Changed = null;
        activeSustainedByActor.Changed = null;
    }

    /// <summary>The actors this round has to look at, in ID order.</summary>
    private string[] ActorsToCheck(ActorRound round, IEnumerable<string> everyone)
    {
        bool all = !advancing || round.Tick != tick;
        int seen = round.Seen;
        round.Tick = tick;
        round.Seen = changedActors.Count;
        if (all)
        {
            round.Clear();
            return [.. everyone.Order(StringComparer.Ordinal)];
        }
        return [.. changedActors.Skip(seen).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }
}
