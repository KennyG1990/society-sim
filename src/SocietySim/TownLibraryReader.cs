using System.Text;

namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private static string MarginText(MarginNote m) =>
        $"Resident {m.Reader}, filed {WhenRead(m.Filed)}. I tested this at {LocationOf(m.Trial.Start)}. " +
        $"On {WhenRead(m.Trial.Start.Tick)} I recorded {m.Trial.Start.Value}. The page predicted {m.Trial.Expected}, " +
        $"and an unchanged reading would be {m.Trial.Unchanged}. On {WhenRead(m.Trial.Due)} I recorded {m.Trial.Observed!.Value}.";

    private static string PageText(ShelfVolume v)
    {
        var p = v.Page;
        var text = new StringBuilder().AppendLine($"# {p.Title}").AppendLine()
            .AppendLine($"Field page {p.Number} · Resident {p.Evidence.Owner} · Ward {p.Ward} plaza shelf, tile {p.Site}")
            .AppendLine($"Filed {WhenRead(p.Deposit.Tick)}").AppendLine().AppendLine(p.Manuscript);
        text.AppendLine().AppendLine("## Signed margins").AppendLine();
        if (v.Margins.Count == 0) text.AppendLine("No reader has filed a follow-up here.");
        foreach (var m in v.Margins) text.AppendLine(MarginText(m)).AppendLine();
        return text.ToString().TrimEnd();
    }

    private string TrialText(ReaderTest t) => $"My reading at {LocationOf(t.Start)} on {WhenRead(t.Start.Tick)} was {t.Start.Value}. " +
        $"I wrote down {t.Expected} from the page and {t.Unchanged} if the reading stayed still. " +
        (t.Observed is {} r ? $"At {WhenRead(r.Tick)} I recorded {r.Value}."
        : t.Due <= tick ? "I have no follow-up reading at the promised time." : $"I will check at {WhenRead(t.Due)}.");

    public object ReadLibrary(int? resident, int? number, bool structured)
    {
        var shelf = Library;
        if (resident is {} id)
        {
            var journal = Nature?.Journals.GetValueOrDefault(id);
            var recent = journal?.Recent.ToArray() ?? [];
            var memories = Town.Memories[id-1].TakeLast(4).ToArray();
            var papers = shelf?.Volumes.Values.Where(v => v.Page.Evidence.Owner == id)
                .Select(v => new { v.Page.Number, v.Page.Title, v.Page.Deposit, v.Page.Manuscript }).ToArray() ?? [];
            var cards = shelf?.Cards.GetValueOrDefault(id);
            var citations = cards?.Select(pair => {
                var p = shelf!.Volumes[pair.Key].Page;
                return new { p.Number, p.Title, author = p.Evidence.Owner, p.Step, channel = p.Evidence.From.Channel, pair.Value.Read, pair.Value.Trial };
            }).ToArray() ?? [];
            var text = new StringBuilder().AppendLine($"# Resident {id}'s notebook").AppendLine()
                .AppendLine($"Through {WhenRead(tick)}").AppendLine().AppendLine("## What I noticed").AppendLine();
            foreach (var r in recent)
                text.AppendLine($"- {WhenRead(r.Tick)}, {LocationOf(r)}. My reading for {DescribeChannel(r.Channel)} was {r.Value}.");
            if (recent.Length == 0) text.AppendLine("I have no retained sensory samples.");
            if (papers.Length > 0) text.AppendLine().AppendLine("## Pages I filed").AppendLine();
            foreach (var p in papers) text.AppendLine($"- Field page {p.Number}, “{p.Title}”. Filed {WhenRead(p.Deposit.Tick)}.");
            text.AppendLine().AppendLine("## What I read").AppendLine();
            if (citations.Length == 0) text.AppendLine("I have no recorded library visits with a reading.");
            foreach (var c in citations)
            {
                text.AppendLine($"- {WhenRead(c.Read.Tick)}. {c.Read.Summary} The author reported {c.Step:+0;-0;0} per five minutes for {DescribeChannel(c.channel)}.");
                if (c.Trial != null) text.AppendLine($"  {TrialText(c.Trial)}");
            }
            text.AppendLine().AppendLine("## What I thought").AppendLine();
            text.AppendLine(journal?.Reflection is {} thought ? $"{WhenRead(thought.Tick)}. {thought.Summary}" : "I have no recorded reflection.");
            text.AppendLine().AppendLine("## Recent events I remember").AppendLine();
            foreach (var m in memories) text.AppendLine($"- {WhenRead(m.Tick)}. {m.Summary}");
            string markdown = text.ToString().TrimEnd();
            return structured ? new { resident = id, asOf = tick, recent, memories, papers, citations, reflection = journal?.Reflection, markdown } : markdown;
        }
        if (shelf == null) throw new ArgumentException("This town has no public field shelf.");
        if (number is {} index)
        {
            if (AcademicPapers().FirstOrDefault(p => p.Paper.Number == index) is { Paper: not null } academic)
            {
                string manuscript = TheoryText(academic.Ward,academic.Paper) + FiledDropNote((index-1001)/MaxPapers, index);
                return structured ? new { paper=academic.Paper, evidence=FiledData((index-1001)/MaxPapers,academic.Paper.Filed), markdown=manuscript } : manuscript;
            }
            if (!shelf.Volumes.TryGetValue(index, out var volume)) throw new ArgumentException("No such field page has been filed.");
            string markdown = PageText(volume);
            return structured ? new { volume.Page, volume.Margins, markdown } : markdown;
        }
        var catalogue = shelf.Volumes.Values.Select(v => new { v.Page.Number, v.Page.Title, author = v.Page.Evidence.Owner,
            v.Page.Ward, v.Page.Site, filed = v.Page.Deposit.Tick, channel = v.Page.Evidence.From.Channel, v.Page.Step, margins = v.Margins.Count }).ToArray();
        var list = new StringBuilder().AppendLine("# Ward field library").AppendLine().AppendLine($"Catalogue at {WhenRead(tick)}.").AppendLine();
        foreach (var p in catalogue) list.AppendLine($"- Page {p.Number} · {p.Title} ({p.Step:+0;-0;0} per five minutes) · Resident {p.author} · Ward {p.Ward} · {p.margins} signed margins");
        var studies = AcademicPapers().Select(s => new { number=s.Paper.Number, author=s.Paper.Author, title="A rule for beam deflection" }).ToArray();
        foreach (var study in studies) list.AppendLine($"- Paper {study.number} · {study.title} · Resident {study.author}");
        if (studies.Length == 0 && catalogue.Length == 0) list.AppendLine("The shelves are empty.");
        if (Academia != null && structured) return new { asOf=tick, open=shelf.Open, catalogue, studies };
        return structured ? new { asOf = tick, open = shelf.Open, catalogue } : list.ToString().TrimEnd();
    }
}
