#nullable enable
using System.Text.RegularExpressions;
using SocietySim.Hosting;

/// <summary>A refused call leaves everything as it was, and so does one that says it changed nothing. Asking changes nothing either.</summary>
internal sealed class RefusedChangesNothing : StoryRule
{
    internal override string Name => "refused changes nothing";
    private string? before;

    internal override void Before(Step step, StoryGame game) => before ??= game.Saved();

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        string after = game.Saved();
        if (after != before)
        {
            Require(answer.Accepted, $"{step.Op} was refused, but it changed something", () => $"{answer.Line}\n  {answer.Text}{Difference(before!, after)}");
            Require(!Asks(step.Op), $"{step.Op} only asks, but it changed something", () => $"{answer.Line}{Difference(before!, after)}");
            Require(answer.Worked, $"{step.Op} says it changed nothing, but it did", () => $"{answer.Line}{Difference(before!, after)}");
        }
        before = after;
    }

    internal static bool Asks(string op) => op.EndsWith("Status", StringComparison.Ordinal) || op.EndsWith("Statuses", StringComparison.Ordinal) || op.StartsWith("evaluate", StringComparison.Ordinal) ||
        op.StartsWith("plan", StringComparison.Ordinal) || op.StartsWith("preview", StringComparison.Ordinal) || op.StartsWith("recall", StringComparison.Ordinal) || op.StartsWith("query", StringComparison.Ordinal) ||
        op is "balance" or "socialVeracity" or "socialTellable" or "helpIntent" or "explainChronicle" or "knownSite" or "choosePlace" or "checkCommitmentConflict" or "regionRoute" or "settlementSignals" or "searchContext" or "compileContext" or
            "readAccount" or "behaviorDefinitions" or "resolveActor" or "orderFact";
}

/// <summary>
/// A game that's saved and opened again after every step goes on just like one that never was. That also shows when a refused call has changed something
/// that no save has in it: only the game that wasn't opened again still knows.
/// </summary>
internal sealed partial class SavingChangesNothing : StoryRule
{
    internal override string Name => "saving changes nothing";
    private StoryGame? twin;
    private bool folds, numbered, tips;
    private string[] questions = [];
    private readonly SortedSet<string> people = new(StringComparer.Ordinal);
    private int steps;

    internal override void Begin(HostManifest manifest)
    {
        twin = new(manifest);
        folds = manifest.Compaction is { } policy && (policy.RetainObservations < 1_000 || policy.RetainTrades != null);
        numbered = manifest.CheckpointEncoding == "br2";
        tips = folds && manifest.Enable.Contains("memory");
        questions = [.. ModuleCatalog.Describe().Where(m => manifest.Enable.Contains(m.Id)).SelectMany(m => m.Operations)
            .Where(o => o.EndsWith("Status", StringComparison.Ordinal) && o is not ("contextStatus" or "deltaFeedStatus")).Distinct().Order(StringComparer.Ordinal)];
    }

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        if (twin == null) return;
        var other = twin.Tell(twin.Line(step));
        // Whoever refers to a memory that a save has left out is refused once the game has been opened again. From then on, the two go their own ways.
        if (folds && Remembers.Contains(step.Op) && answer.Worked != other.Worked)
        {
            twin.Dispose();
            twin = null;
            return;
        }
        // In their free time, what somebody remembers of a place can tip the scales. If a save has left that out, the two go their own ways from then on as well.
        if (tips && step.Op == "advanceAutonomy" && answer.Text.Contains("\"discretionary\"", StringComparison.Ordinal) != other.Text.Contains("\"discretionary\"", StringComparison.Ordinal))
        {
            twin.Dispose();
            twin = null;
            return;
        }
        // A question for a language model belongs to the running game, and so does its ticket. Memories a save leaves out can't be asked for any more.
        if (step.Op is not ("beginContext" or "contextStatus" or "prepareReply") && !(folds && Remembers.Contains(step.Op)))
            Require(SameWords(other.Text, answer.Text), $"{step.Op} is answered differently after opening a save", () => $"{answer.Line}{Difference(answer.Text, other.Text)}");
        try { twin.Reopen(); }
        catch (InvalidDataException e) { throw new BrokenRule(Name, $"the save doesn't open after {step.Op}: {Plain().Replace(e.Message, "…")}", answer.Line); }
        if (step.Op == "bindActor" && step.Data["actorId"] is { } id) people.Add(id.ToString());
        if (!folds && (!answer.Accepted || ++steps % 10 == 0))
            foreach (string op in questions)
                foreach (string about in people.Select(p => $"{{\"actorId\":\"{p}\"}}").Prepend("{}"))
                {
                    string a = game.Ask(op, about), b = twin.Ask(op, about);
                    Require(SameWords(a, b), $"{op} says something else once the game has been opened again, after {step.Op}{(answer.Accepted ? "" : " was refused")}", () => $"{answer.Line}\n  {about}{Difference(a, b)}");
                }
        // A "br2" save leaves out old things, and which ones depends on when it was saved.
        if (folds) return;
        string one = game.Saved(), two = twin.Saved();
        if (numbered) (one, two) = (Epoch().Replace(one, ""), Epoch().Replace(two, ""));
        Require(one == two, $"the save is different after opening it, after {step.Op}", () => $"{answer.Line}{Difference(one, two)}");
    }

    private static readonly string[] Remembers = ["recall", "recallSummaries", "inspectActor", "recordAffect", "supportAffect", "recordMoodCause", "reportFromMemory", "readAccount", "searchContext", "compileContext", "prepareDecision", "resolveDecision"];

    // Tickets are made up anew every time.
    private static bool SameWords(string a, string b) => a == b || Ticket().Replace(a, "") == Ticket().Replace(b, "");

    [GeneratedRegex("\"[0-9a-f]{32}\"")] private static partial Regex Ticket();
    // Such a save counts how often it was written.
    [GeneratedRegex("\"epoch\":{[^{}]*}")] private static partial Regex Epoch();
    [GeneratedRegex("'[^']*'|[a-z]+-[a-z]{6}|[0-9]+")] private static partial Regex Plain();

    public override void Dispose() => twin?.Dispose();
}
