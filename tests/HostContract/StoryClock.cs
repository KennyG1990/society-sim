#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>One long step and many short ones lead to the same world.</summary>
internal sealed class StepSizeChangesNothing : StoryRule
{
    internal override string Name => "step size changes nothing";
    private StoryGame? twin;

    internal override void Begin(HostManifest manifest) => twin = new(manifest);

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        // Whoever only asks for a few events gets no further than that, so there's nothing to compare.
        bool whole = step.Op == "advanceAutonomy" && step.Data["budget"]?.ToJsonString() == "512" && step.Data["until"] is JsonValue v && v.TryGetValue(out string? until) && until.StartsWith("@now+", StringComparison.Ordinal);
        if (!whole || !answer.Worked || answer.Result!["events"]!.AsArray().Count >= 512)
        {
            twin!.Tell(twin.Line(step));
            return;
        }
        long end = (long)answer.Result!["tick"]!;
        var events = new JsonArray();
        // Something can be left to do in this tick, so it begins with that.
        for (long at = twin!.Now; at <= end; at++)
        {
            var small = step.Data.DeepClone().AsObject();
            small["until"] = at;
            var part = twin.Tell(twin.Line(step with { Data = small }));
            Require(part.Accepted, "a short step is refused where a long one works", () => $"{answer.Line}\n  {part.Line}\n  {part.Text}");
            foreach (var e in part.Result!["events"]!.AsArray()) events.Add(e!.DeepClone());
        }
        string one = answer.Result["events"]!.ToJsonString(), two = events.ToJsonString();
        Require(one == two, "different things happen in short steps", () => $"{answer.Line}{Difference(one, two)}");
        (one, two) = (WithoutBatches(game), WithoutBatches(twin));
        Require(one == two, "the world is different after short steps", () => $"{answer.Line}{Difference(one, two)}");
    }

    // How often somebody has asked is different, of course.
    private static string WithoutBatches(StoryGame game)
    {
        var save = JsonNode.Parse(game.Saved())!;
        Clean(save);
        return save.ToJsonString();
    }

    private static void Clean(JsonNode? node)
    {
        if (node is JsonArray list) foreach (var row in list) Clean(row);
        if (node is not JsonObject o) return;
        foreach (string name in new[] { "batch", "lastBatch", "lastRequest" }) o.Remove(name);
        foreach (var (_, child) in o) Clean(child);
    }

    public override void Dispose() => twin?.Dispose();
}
