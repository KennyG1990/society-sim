using System.Diagnostics.CodeAnalysis;

namespace SocietySim.Hosting;

// Free time and hazards both ask about every actor before every event. The answer for an actor can only change when
// time moves or when that actor's own rows change, so each check runs in full once per tick and then only over the
// actors that changed since. Whatever another actor's step means for them wakes them, which changes their row:
// someone who can take a borrowed item back arrives, or work opens up.
internal sealed partial class Behavior
{
    /// <summary>Rows by actor. While an advance runs, it also lists the actors whose row was replaced or removed.</summary>
    private sealed class ActorTable<T> : IReadOnlyDictionary<string, T>
    {
        // Private, so that no call can change a row without listing its actor.
        private readonly Dictionary<string, T> rows = new(StringComparer.Ordinal);

        internal List<string>? Changed { get; set; }

        public int Count => rows.Count;
        public Dictionary<string, T>.KeyCollection Keys => rows.Keys;
        public Dictionary<string, T>.ValueCollection Values => rows.Values;

        public T this[string id]
        {
            get => rows[id];
            set { rows[id] = value; Changed?.Add(id); }
        }

        public bool ContainsKey(string id) => rows.ContainsKey(id);
        public bool TryGetValue(string id, [MaybeNullWhen(false)] out T row) => rows.TryGetValue(id, out row);
        public T? GetValueOrDefault(string id) => rows.GetValueOrDefault(id);
        public Dictionary<string, T>.Enumerator GetEnumerator() => rows.GetEnumerator();

        public void Add(string id, T row)
        {
            rows.Add(id, row);
            Changed?.Add(id);
        }

        public bool TryAdd(string id, T row)
        {
            if (!rows.TryAdd(id, row)) return false;
            Changed?.Add(id);
            return true;
        }

        public bool Remove(string id)
        {
            if (!rows.Remove(id)) return false;
            Changed?.Add(id);
            return true;
        }

        IEnumerable<string> IReadOnlyDictionary<string, T>.Keys => rows.Keys;
        IEnumerable<T> IReadOnlyDictionary<string, T>.Values => rows.Values;
        IEnumerator<KeyValuePair<string, T>> IEnumerable<KeyValuePair<string, T>>.GetEnumerator() => rows.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => rows.GetEnumerator();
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
        if (seen == changedActors.Count) return [];
        return [.. changedActors.Skip(seen).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }
}
