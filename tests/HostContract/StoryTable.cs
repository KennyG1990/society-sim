#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// What does a module change? The same worlds are played with it and without it, and the sums are put side by side.
/// Set STORYWITHOUT to a module, for example <c>STORYWITHOUT=social STORIES=100</c>.
/// </summary>
internal static class StoryTable
{
    internal static void Print(string module, int from, int to)
    {
        var specs = ModuleCatalog.Describe().ToDictionary(s => s.Id, s => s.RequiresModules ?? [], StringComparer.Ordinal);
        if (!specs.ContainsKey(module)) throw new ArgumentException($"There is no module '{module}'.");
        // Whatever builds on it goes as well.
        var gone = new HashSet<string>(StringComparer.Ordinal) { module };
        for (int before = 0; before != gone.Count;)
        {
            before = gone.Count;
            foreach (var (id, needs) in specs) if (needs.Any(gone.Contains)) gone.Add(id);
        }
        var sums = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        int worlds = 0, differ = 0;
        for (int seed = from; seed < to; seed++)
        {
            var writer = new StoryWriter(seed, modules: null, with: module);
            var steps = new List<Step>();
            var with = Play(writer.Manifest, writer.People, game => writer.Tell(game).Select(s => { steps.Add(s); return s; }));
            var without = Play(writer.Manifest with { Enable = [.. writer.Manifest.Enable.Where(m => !gone.Contains(m))] }, writer.People, _ => steps);
            worlds++;
            if (with.Acts != without.Acts) differ++;
            foreach (string what in with.Sums.Keys.Union(without.Sums.Keys))
            {
                if (!sums.TryGetValue(what, out var both)) sums[what] = both = new long[2];
                both[0] += without.Sums.GetValueOrDefault(what);
                both[1] += with.Sums.GetValueOrDefault(what);
            }
        }
        Console.WriteLine($"{worlds} worlds without and with {string.Join(", ", gone.Order(StringComparer.Ordinal))}. People act differently in {differ} of them.");
        Console.WriteLine("| | without | with |\n| --- | --- | --- |");
        foreach (var (what, both) in sums) Console.WriteLine($"| {what} | {both[0]} | {both[1]} |");
    }

    private static (Dictionary<string, long> Sums, string Acts) Play(HostManifest manifest, string[] people, Func<StoryGame, IEnumerable<Step>> steps)
    {
        var sums = new Dictionary<string, long>(StringComparer.Ordinal);
        var acts = new System.Text.StringBuilder();
        void Add(string what, long much) => sums[what] = sums.GetValueOrDefault(what) + much;
        StoryTeller.Tell(manifest, steps, [new AtTheEnd(game =>
        {
            foreach (string who in people)
            {
                if (game.Lives)
                    foreach (var level in StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels ?? []) Add(level.Level == 0 ? "needs at 0" : level.Level < 30 ? "needs below 30" : "needs of 30 and more", 1);
                if (manifest.Enable.Contains("social")) Add("news somebody has heard", StoryGame.Peek(() => game.Session.ReadSocial(new(who)))?.Reports.Length ?? 0);
            }
            if (StoryGame.Peek(() => game.Session.LifecycleStatus(new())) is { } life) Add("people who died", life.Actors.Count(a => a.Status is "dead" or "died"));
        })], (step, answer) =>
        {
            Add(answer.Accepted ? "calls that worked" : "calls that were refused", 1);
            if (step.Op != "advanceAutonomy" || !answer.Accepted) return;
            foreach (var e in answer.Result!["events"]!.AsArray())
            {
                string kind = (string)e!["kind"]!;
                if (kind is "idle" or "awaiting") continue;
                Add("people: " + kind, 1);
                acts.Append(e["tick"]).Append(kind).Append(e["actorId"]).Append(' ');
            }
        });
        return (sums, acts.ToString());
    }

    private sealed class AtTheEnd(Action<StoryGame> look) : StoryRule
    {
        internal override string Name => "none";
        internal override void End(StoryGame game) => look(game);
    }
}
