#nullable enable
using SocietySim.Hosting;

/// <summary>
/// After the story nothing changes any more, and the world goes on for a while. Whoever walks to and fro between the same places all that time, always on the way to something
/// and never doing it, has turned back each time. Nobody does that for good.
/// </summary>
internal sealed class NobodyWalksInCircles : StoryRule
{
    internal override string Name => "nobody walks to and fro for good";
    private const int Turns = 24;
    private HostManifest? manifest;

    internal override void Begin(HostManifest manifest) => this.manifest = manifest;

    internal override void End(StoryGame game)
    {
        if (!game.Lives || StoryGame.Peek(() => game.Session.ReadAutonomy(new())) is null) return;
        using var later = EngineSession.OpenFromBytes(manifest!, game.Save());
        var walks = new Dictionary<string, List<LifeEvent>>(StringComparer.Ordinal);
        for (int i = 0; i < 600; i++)
        {
            var now = later.ReadAutonomy(new());
            // Whom the game plays itself only goes on if the game says so.
            var done = StoryGame.Peek(() => later.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1)));
            if (done == null) return;
            foreach (var e in done.Events) Note(e);
            foreach (string who in walks.Keys.ToArray())
                if (later.ReadAutonomy(new(who)).Actor is { Waiting: true, Step: { } step } mind && StoryGame.Peek(() => later.RespondAutonomy(new(who, step.Token, true)
                    { Work = step.Work is { } work ? new(work.OrderId, work.SubjectId, work.Quantity, work.Output, mind.Place, "guild") : null })) is { } answered) Note(answered);
        }

        void Note(LifeEvent e)
        {
            if (!walks.TryGetValue(e.ActorId, out var walk)) walks[e.ActorId] = walk = [];
            // Setting off for something and getting to the next place. Anything else they do is a reason to walk again.
            if (e.Kind is "idle" or "awaiting") return;
            if (e is not { Kind: "seek" or "arrived", Step: { Purpose: "seek", ActionId: null } }) { walk.Clear(); return; }
            if (e.Kind == "seek") walk.Add(e);
            if (walk.Count < Turns) return;
            string[] places = [.. walk.Select(w => w.Step!.Destination).Distinct(StringComparer.Ordinal)];
            Require(places.Length > 3, "somebody does", () => $"{e.ActorId} from tick {walk[0].Tick} on: {string.Join(" ", walk.Select(w => $"{w.SiteId}>{w.Step!.Destination}"))}");
            walk.RemoveAt(0);
        }
    }
}
