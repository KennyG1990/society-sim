#nullable enable
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// One line that a game sends to the engine. "@now", "@now+5", "@batch" and "@token" stand for what's right when it's sent,
/// so a story still works when other steps are left out.
/// </summary>
internal sealed record Step(string Op, JsonObject Data)
{
    internal static Step Of<T>(string op, T data) => new(op, JsonSerializer.SerializeToNode(data, EngineSession.Json)!.AsObject());
    public override string ToString() => $"{{\"op\":\"{Op}\",\"data\":{Data.ToJsonString(Story.Plain)}}}";
}

/// <summary>A world and everything that happens in it. Printed, it's what <c>connect</c> reads from its input, one line for each step.</summary>
internal sealed record Story(HostManifest Manifest, Step[] Steps)
{
    internal static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static Story Parse(string text)
    {
        string[] lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return new(JsonSerializer.Deserialize<HostManifest>(lines[0], EngineSession.Json)!,
            [.. lines.Skip(1).Select(l => JsonNode.Parse(l)!).Select(l => new Step((string)l["op"]!, l["data"]!.DeepClone().AsObject()))]);
    }

    public override string ToString() => string.Join('\n', [JsonSerializer.Serialize(Manifest, EngineSession.Json), .. Steps.Select(s => s.ToString())]);
}

/// <summary>What the engine said to one line.</summary>
internal sealed record Answer(string Line, string Text, bool Accepted)
{
    private JsonNode? result;
    internal JsonNode? Result => result ??= JsonNode.Parse(Text)!["result"];
    /// <summary>It was accepted and didn't say that nothing changed.</summary>
    internal bool Worked => Accepted && !(Result is JsonObject r && r["applied"]?.GetValueKind() == JsonValueKind.False);
}

/// <summary>A rule that didn't hold. The name and the reason stay the same while the story gets shorter.</summary>
internal sealed class BrokenRule(string rule, string reason, string details = "") : Exception($"{rule}: {reason} {details}")
{
    internal string Rule => rule;
    internal string Reason => reason;
}

/// <summary>A session that is told a story through the same lines a game uses.</summary>
internal sealed class StoryGame(HostManifest manifest) : IDisposable
{
    private delegate (string Text, bool Accepted) Reader(EngineSession session, string line);
    private static readonly Reader Reply = Assembly.Load("SocietySim.Cli").GetType("SocietySim.Cli.ModuleCommands", throwOnError: true)!
        .GetMethod("Reply", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Reader>();

    private long lines;
    internal EngineSession Session { get; private set; } = EngineSession.Connect(manifest);
    internal bool Lives => manifest.Enable.Contains("behavior");
    internal long Now => Clock?.Tick ?? 0;
    // Nothing before the world has places and people.
    private AutonomyView? Clock => Look(null);

    private AutonomyView? Look(string? who) => Lives ? Peek(() => Session.ReadAutonomy(new(who))) : null;

    /// <summary>Somebody has promised something.</summary>
    internal bool Promised => Peek(() => Session.ExportCheckpointBytes()) is { } save && SaveEdits.Text(save)["behavior"]?["autonomy"]?["minds"] is JsonArray minds && minds.Any(m => m!["goals"] != null);

    /// <summary>What a question brings, or nothing if the world refuses it.</summary>
    internal static T? Peek<T>(Func<T> look) where T : class
    {
        try { return look(); }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>The line as it's sent: with a number, and with the right batch and token.</summary>
    internal string Line(Step step)
    {
        string data = step.Data.ToJsonString(Story.Plain);
        if (data.Contains("\"@", StringComparison.Ordinal))
        {
            var filled = step.Data.DeepClone().AsObject();
            Fill(filled, step.Data);
            data = filled.ToJsonString(Story.Plain);
        }
        return $"{{\"id\":{++lines},\"op\":\"{step.Op}\",\"data\":{data}}}";
    }

    private void Fill(JsonNode? node, JsonObject step)
    {
        if (node is JsonObject row)
            foreach (var (key, value) in row.ToArray())
                if (Mark(value) is { } mark) row[key] = Meaning(mark, step);
                else Fill(value, step);
        else if (node is JsonArray list)
            for (int i = 0; i < list.Count; i++)
                if (Mark(list[i]) is { } mark) list[i] = Meaning(mark, step);
                else Fill(list[i], step);
    }

    private static string? Mark(JsonNode? value) => value is JsonValue v && v.TryGetValue(out string? text) && text.StartsWith('@') ? text : null;

    private JsonNode Meaning(string mark, JsonObject step)
    {
        if (mark.StartsWith("@now", StringComparison.Ordinal)) return Now + (mark.Length == 4 ? 0 : long.Parse(mark[4..], System.Globalization.CultureInfo.InvariantCulture));
        if (mark == "@batch") return (Clock?.Batch ?? 0) + 1;
        if (mark == "@lastbatch") return Clock?.Batch ?? 0;
        if (mark == "@session") return Peek(() => Session.ReadExecution(new()))?.SessionId ?? "none";
        if (mark != "@token") return mark;
        return step["actorId"] is JsonValue v && v.TryGetValue(out string? who) && Look(who)?.Actor is { Waiting: true, Step.Token: { } token } ? token : "none";
    }

    /// <summary>What the world said last.</summary>
    internal Answer? Last { get; private set; }

    internal Answer Tell(string line)
    {
        saved = null;
        try
        {
            var (text, accepted) = Reply(Session, line);
            return Last = new(line, text, accepted);
        }
        catch (Exception e)
        {
            throw Crash(e, $"{e.Message} for {line}");
        }
    }

    // The reason is only what went wrong and where. Names and numbers are details, or the same mistake would have another reason each time.
    internal static BrokenRule Crash(Exception e, string details) => new("the engine never crashes",
        $"{e.GetType().Name} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("SocietySim.Hosting", StringComparison.Ordinal))?.Trim().Split(" in ")[0]}".TrimEnd(), details);

    /// <summary>What the engine says to a question. It isn't part of the story.</summary>
    internal string Ask(string op, string data) => Reply(Session, $"{{\"id\":0,\"op\":\"{op}\",\"data\":{data}}}").Text;

    internal byte[] Save() => Session.ExportCheckpointBytes();

    private string? saved;
    /// <summary>A save as text, without the number of times a "br2" world has been saved.</summary>
    internal string Saved() => saved ??= Read();

    private string Read()
    {
        byte[] bytes = Save();
        if (manifest.CheckpointEncoding == null) return Encoding.UTF8.GetString(bytes, 18 + 32, bytes.Length - 50);
        var save = SaveEdits.Text(bytes);
        save.Remove("epoch");
        return save.ToJsonString();
    }

    internal void Reopen()
    {
        byte[] bytes = Save();
        saved = null;
        Session.Dispose();
        Session = EngineSession.OpenFromBytes(manifest, bytes);
    }

    public void Dispose() => Session.Dispose();
}

/// <summary>Something that has to be true in every world. It sees each step before and after it happens.</summary>
internal abstract class StoryRule : IDisposable
{
    internal abstract string Name { get; }
    internal virtual void Begin(HostManifest manifest) { }
    internal virtual void Before(Step step, StoryGame game) { }
    internal virtual void After(Step step, Answer answer, StoryGame game) { }
    internal virtual void End(StoryGame game) { }
    public virtual void Dispose() { }

    protected void Require(bool ok, string reason, Func<string>? details = null)
    {
        if (!ok) throw new BrokenRule(Name, reason, details?.Invoke() ?? "");
    }

    /// <summary>Two texts around the place where they begin to differ.</summary>
    protected static string Difference(string a, string b)
    {
        int at = 0;
        while (at < a.Length && at < b.Length && a[at] == b[at]) at++;
        string Around(string s) => s[Math.Max(0, at - 160)..Math.Min(s.Length, at + 120)];
        return $"\n  …{Around(a)}…\n  …{Around(b)}…";
    }
}

internal static class StoryTeller
{
    /// <summary>Tells a story from the start. A writer makes up steps as it goes on, and they are noted in the list.</summary>
    internal static void Tell(HostManifest manifest, Func<StoryGame, IEnumerable<Step>> steps, IEnumerable<StoryRule> rules, Action<Step, Answer>? told = null)
    {
        var all = rules.ToArray();
        try
        {
            using var game = new StoryGame(manifest);
            foreach (var rule in all) rule.Begin(manifest);
            foreach (var step in steps(game))
            {
                foreach (var rule in all) rule.Before(step, game);
                var answer = game.Tell(game.Line(step));
                told?.Invoke(step, answer);
                foreach (var rule in all) rule.After(step, answer, game);
            }
            foreach (var rule in all) rule.End(game);
        }
        catch (Exception e) when (e is not BrokenRule) { throw StoryGame.Crash(e, $"\n{e}"); }
        finally { foreach (var rule in all) rule.Dispose(); }
    }

    /// <summary>Leaves out as much as possible while the same rule breaks for the same reason.</summary>
    internal static Story Shorten(Story story, Func<StoryRule[]> rules, BrokenRule wrong, int tries = 4_000)
    {
        bool Breaks(Step[] steps)
        {
            if (tries-- <= 0) return false;
            try { Tell(story.Manifest, _ => steps, rules()); }
            catch (BrokenRule e) { return e.Rule == wrong.Rule && e.Reason == wrong.Reason; }
            return false;
        }
        var left = story.Steps;
        int Size() => left.Length + left.Sum(s => s.Data.ToJsonString().Length);
        // With fewer fields in it, a step can turn out to be superfluous, and the other way round.
        for (int before = 0; before != Size();)
        {
            before = Size();
            left = FewerFields(FewerSteps(left));
        }
        return story with { Steps = left };

        // Half of it, then quarters, and so on down to single steps, until nothing more can go.
        Step[] FewerSteps(Step[] steps)
        {
            for (int size = Math.Max(1, steps.Length / 2); ; size = Math.Max(1, size / 2))
            {
                bool less = false;
                for (int at = steps.Length - size; at > -size; at -= size)
                {
                    int from = Math.Max(0, at);
                    Step[] without = [.. steps[..from], .. steps[Math.Min(steps.Length, at + size)..]];
                    if (without.Length == steps.Length || !Breaks(without)) continue;
                    (steps, less) = (without, true);
                }
                if (size == 1 && !less) return steps;
            }
        }

        // What the steps list: places, ways, targets and whatever else.
        Step[] FewerFields(Step[] steps)
        {
            for (int i = 0; i < steps.Length; i++)
                for (bool less = true; less;)
                {
                    less = false;
                    foreach (var smaller in Smaller(steps[i].Data))
                    {
                        Step[] with = [.. steps[..i], steps[i] with { Data = smaller }, .. steps[(i + 1)..]];
                        if (!Breaks(with)) continue;
                        (steps, less) = (with, true);
                        break;
                    }
                }
            return steps;
        }
    }

    // The same data without one of its fields or without one row of a list.
    private static IEnumerable<JsonObject> Smaller(JsonObject data)
    {
        foreach (var path in Paths(data).ToArray())
        {
            var copy = data.DeepClone().AsObject();
            JsonNode at = copy;
            foreach (object key in path[..^1]) at = key is int i ? at[i]! : at[(string)key]!;
            if (path[^1] is int row) at.AsArray().RemoveAt(row);
            else at.AsObject().Remove((string)path[^1]);
            yield return copy;
        }
    }

    private static IEnumerable<object[]> Paths(JsonNode? node)
    {
        IEnumerable<(object Key, JsonNode? Child)> parts = node switch
        {
            JsonObject o => o.Select(p => ((object)p.Key, p.Value)),
            JsonArray a => a.Select((v, i) => ((object)i, v)),
            _ => []
        };
        foreach (var (key, child) in parts)
        {
            yield return [key];
            foreach (var more in Paths(child)) yield return [key, .. more];
        }
    }
}
