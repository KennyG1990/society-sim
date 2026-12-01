namespace Brickward.CombinedLoad;

// Pages are public once filed. A reader's card and its experiment remain private until a return visit.
public sealed record FieldPage(int Number, int Ward, int Site, CityEvent Deposit, MeasuredStep Evidence,
    string Title, string Manuscript)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Step => Evidence.Held.Value - Evidence.Basis.Value;
}
public sealed record ReaderTest(LocalReading Start, int Expected, int Unchanged, int Due,
    LocalReading? Observed, CityEvent? Result);
public sealed class ReaderCard
{
    public required CityEvent Read { get; set; }
    public ReaderTest? Trial { get; set; }
}
public sealed record MarginNote(int Reader, int Filed, ReaderTest Trial);
public sealed class ShelfVolume
{
    public required FieldPage Page { get; set; }
    public List<MarginNote> Margins { get; set; } = [];
}
public sealed class WardLibrary
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AcademyState? Academy { get; set; }
    public bool Open { get; set; }
    public SortedDictionary<int, ShelfVolume> Volumes { get; set; } = [];
    public SortedDictionary<int, SortedDictionary<int, ReaderCard>> Cards { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const int ShelfSize = 12;
    private WardLibrary? Library => Nature?.Library;

    public void EnableLibrary(string mode, bool founding)
    {
        if (!founding || Nature == null || !Nature.Inquiry || mode is not ("open" or "sealed"))
            throw new ArgumentException("Found a new inquiry town with --nature on|quiet and --library open|sealed.");
        Nature.Library = new() { Open = mode == "open" };
    }

    private static string WhenRead(int at) =>
        $"day {at / DayMinutes + 1}, {at % DayMinutes / 60:00}:{at % 60:00}";
    private static string LocationOf(LocalReading r) =>
        $"{(r.Home ? "home" : "the plaza")} (tile {r.Tile})";
    private static string Subject(string channel) => channel switch {
        "light above roofs" => "A light above the roofs",
        "people nearby" => "The plaza headcount",
        "felt tiredness" => "How tired I felt",
        "rain noise" => "The sound of rain",
        "ground movement" => "Movement underfoot",
        "brief glare" => "A flash of light",
        _ => throw new InvalidDataException("Unknown subject on the shelf.")
    };
    private static string DescribeChannel(string channel) => channel == "people nearby" ? "people at the plaza, including me" : channel;
    private static string Manuscript(MeasuredStep m)
    {
        string observations = string.Join("\n", new[] {m.From, m.Basis, m.Held}
            .Select(r => $"- {WhenRead(r.Tick)} | {r.Value}"));
        int step = m.Held.Value - m.Basis.Value;
        string unit = m.From.Channel == "people nearby" ? (Math.Abs(step) == 1 ? "person" : "people")
            : (Math.Abs(step) == 1 ? "mark" : "marks");
        return $"I was at {LocationOf(m.From)}. In my notes I called this “{DescribeChannel(m.From.Channel)}.”\n\n" +
            observations + $"\n\nOver each five-minute interval my reading changed by {step:+0;-0;0} {unit}. " +
            "I wonder whether the next interval will do the same. These three readings are all I put forward here.";
    }

    private static string DepositText(int number, string title, int ward) =>
        $"I filed field page {number}, “{title}”, at the ward {ward} shelf.";
    private static string ReadingText(FieldPage page) =>
        $"I read resident {page.Evidence.Owner}'s “{page.Title}” (field page {page.Number}) at the ward {page.Ward} shelf.";

    private void VisitLibrary(int i, int ward)
    {
        if (Library is not {} shelf || residents[i].Place != Town.Culture!.Venue[ward]) return;
        int id = i + 1, site = residents[i].Place;
        var cards = shelf.Cards.GetValueOrDefault(id);
        // One contribution or reading per completed plaza stay. A signed margin requires a later return.
        if (cards != null)
        {
            foreach (var (number, card) in cards)
            {
                var volume = shelf.Volumes[number];
                if (volume.Page.Ward != ward || card.Trial is not { Observed: {} seen } t || seen.Tick >= tick - PlazaMinutes) continue;
                if (volume.Margins.Any(m => (m.Trial.Expected == m.Trial.Observed!.Value) == (t.Expected == seen.Value))) continue;
                volume.Margins.Add(new(id, tick, t));
                return;
            }
        }
        int first = ward*ShelfSize + 1;
        if (Nature!.Journals.TryGetValue(id, out var mind))
        {
            foreach (var rule in mind.Rules.Values)
            {
                var m = rule.First;
                if (m.Held.Tick >= tick) continue;
                int pos = first;
                bool alreadyFiled = false;
                for (; pos < first+ShelfSize && shelf.Volumes.TryGetValue(pos, out var v); pos++)
                    if (v.Page.Evidence.From.Channel == m.From.Channel && v.Page.Step == m.Held.Value - m.Basis.Value)
                        alreadyFiled = true;
                if (alreadyFiled || pos >= first+ShelfSize) continue;
                string title = Subject(m.From.Channel);
                Emit(i, "library_deposit", DepositText(pos, title, ward));
                shelf.Volumes[pos] = new() { Page = new(pos, ward, site, Town.Memories[i][^1], m, title, Manuscript(m)) };
                return;
            }
        }
        if (!shelf.Open) return;
        for (int number=first; number<first+ShelfSize && shelf.Volumes.TryGetValue(number, out var volume); number++)
        {
            var page = volume.Page;
            if (page.Deposit.Tick >= tick || page.Evidence.Owner == id || cards?.ContainsKey(number) == true) continue;
            Emit(i, "library_read", ReadingText(page));
            if (cards == null) shelf.Cards[id] = cards = [];
            cards[number] = new() { Read = Town.Memories[i][^1] };
            return;
        }
    }

    private void TestLibraryReading(int i, LocalReading sample)
    {
        if (Library is not {} shelf || !shelf.Cards.TryGetValue(i+1, out var cards)) return;
        // A single attended cue can test one advance prediction. Missing the deadline stays unobserved.
        foreach (var (number, card) in cards)
        {
            if (card.Trial is not { Observed: null } trial || trial.Due != tick || trial.Start.Channel != sample.Channel ||
                trial.Start.Tile != sample.Tile) continue;
            Emit(i, "library_test", $"I used field page {number} to predict {trial.Expected}. Keeping my previous " +
                $"reading gave {trial.Unchanged}. My next reading was {sample.Value}.");
            card.Trial = trial with { Observed = sample, Result = Town.Memories[i][^1] };
            return;
        }
        if (NextNaturePulse(tick) != tick + ReadingInterval) return;
        foreach (var (number, card) in cards)
        {
            var page = shelf.Volumes[number].Page;
            if (card.Trial != null || card.Read.Tick / DayMinutes >= tick / DayMinutes || page.Evidence.From.Channel != sample.Channel) continue;
            card.Trial = new(sample, sample.Value + page.Step, sample.Value, tick+ReadingInterval, null, null);
            return;
        }
    }

    private IEnumerable<CityEvent> LibraryMemories(int id)
    {
        if (Library is not {} shelf) yield break;
        if (shelf.Cards.TryGetValue(id, out var cards))
            foreach (var card in cards.Values)
            {
                yield return card.Read;
                if (card.Trial?.Result is {} r) yield return r;
            }
        foreach (var v in shelf.Volumes.Values)
            if (v.Page.Evidence.Owner == id) yield return v.Page.Deposit;
    }

    private void CheckLibrary()
    {
        if (Library is not {} shelf) return;
        bool Person(int id) => id > 0 && id <= residents.Length;
        bool Receipt(CityEvent r, int id, string kind) => r.ResidentId == id && r.Kind == kind && r.Id > 0 &&
            r.Id <= residents[id-1].LastEventId && r.Tick >= 0 && r.Tick <= tick;
        foreach (var (number, volume) in shelf.Volumes)
        {
            var p = volume.Page;
            var m = p.Evidence;
            if (p.Number != number || (uint)p.Ward >= DistrictCount || number < 1 || (number-1)/ShelfSize != p.Ward ||
                p.Site != Town.Culture!.Venue[p.Ward] || !Person(m.Owner) || (uint)m.From.Tile >= MapSize*MapSize ||
                !ValidMeasurement(m, m.Owner, m.From.Channel) || m.Held.Tick >= p.Deposit.Tick ||
                !Receipt(p.Deposit,m.Owner,"library_deposit") || p.Title != Subject(m.From.Channel) || p.Manuscript != Manuscript(m) ||
                p.Deposit.Summary != DepositText(number,p.Title,p.Ward))
                throw new InvalidDataException("Invalid library manuscript or provenance.");
            if (volume.Margins.Count > 2 || volume.Margins.Any(note => !shelf.Cards.TryGetValue(note.Reader, out var cards) ||
                !cards.TryGetValue(number, out var card) || card.Trial != note.Trial || note.Trial.Observed is not {} seen ||
                note.Filed - PlazaMinutes <= seen.Tick || note.Filed > tick))
                throw new InvalidDataException("Invalid public margin.");
        }
        foreach (var (id, cards) in shelf.Cards)
        {
            if (!Person(id) || !shelf.Open || cards.Count > shelf.Volumes.Count) throw new InvalidDataException("Invalid reader.");
            foreach (var (number, card) in cards)
            {
                if (!shelf.Volumes.TryGetValue(number, out var v) || v.Page.Evidence.Owner == id ||
                    !Receipt(card.Read,id,"library_read") || card.Read.Tick <= v.Page.Deposit.Tick || card.Read.Summary != ReadingText(v.Page))
                    throw new InvalidDataException("Invalid library citation.");
                if (card.Trial is not {} t) continue;
                if (t.Start.Tick / DayMinutes <= card.Read.Tick / DayMinutes || t.Start.Tick > tick ||
                    t.Start.Channel != v.Page.Evidence.From.Channel || t.Due != t.Start.Tick+ReadingInterval ||
                    (uint)t.Start.Tile >= MapSize*MapSize || t.Unchanged != t.Start.Value || t.Expected != t.Unchanged + v.Page.Step ||
                    (t.Observed == null) != (t.Result == null) || t.Observed is {} seen && (seen.Tick != t.Due ||
                        seen.Tile != t.Start.Tile || seen.Channel != t.Start.Channel || !Receipt(t.Result!.Value,id,"library_test") ||
                        t.Result.Value.Tick != seen.Tick))
                    throw new InvalidDataException("Invalid reader experiment.");
            }
        }
    }
}
