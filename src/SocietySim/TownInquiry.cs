namespace Brickward.CombinedLoad;

public sealed record LocalReading(int Tick, int Tile, string Channel, int Value, bool Home);
public sealed record MeasuredStep(int Owner, LocalReading From, LocalReading Basis, LocalReading Held);
public sealed record RetainedRule(MeasuredStep First, MeasuredStep? Repeat);
public sealed record LocalForecast(int Owner, int Curiosity, int Reasoning, LocalReading Earlier,
    LocalReading Source, int Issued, int Due, int Expected, RetainedRule? Borrowed);
public sealed record ForecastTest(LocalForecast Forecast, LocalReading Seen, CityEvent Receipt);
public sealed class InquiryTally
{
    public long Samples { get; set; }
    public long HomeSamples { get; set; }
    public long Issued { get; set; }
    public long Reused { get; set; }
    public long ReuseMatches { get; set; }
    public long ReuseMisses { get; set; }
    public ForecastTest? FirstReuse { get; set; }
    public long Matched { get; set; }
    public long Missed { get; set; }
    public long Unseen { get; set; }
    public ForecastTest? FirstMatch { get; set; }
    public ForecastTest? FirstMiss { get; set; }
    public CityEvent? FirstSensation { get; set; }
}
public sealed class InquiryJournal
{
    public List<LocalReading> Recent { get; set; } = [];
    public LocalForecast? Pending { get; set; }
    public ForecastTest? LastTest { get; set; }
    public CityEvent? Reflection { get; set; }
    public long ReflectedOn { get; set; }
    public bool Cautious { get; set; }
    public SortedDictionary<string, CityEvent> Perceptions { get; set; } = [];
    public SortedDictionary<string, int> LastSampleDay { get; set; } = [];
    public SortedDictionary<string, RetainedRule> Rules { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private void Notice(int i, int tile, int companions, bool home, List<GroundShock> shocks)
    {
        var n = Nature!;
        int id = i + 1, day = tick / DayMinutes;
        int curiosity = Needs!.People[i].Curiosity;
        int reasoning = DailyDraw(i, 0, 2741);
        if (!n.Journals.TryGetValue(id, out var journal))
            n.Journals[id] = journal = new();
        if (journal.Recent.Count > 0 && journal.Recent[^1].Tick == tick) return;
        string selected = "", ordinary = "";
        int best = int.MinValue, naturalBest = int.MinValue, reading = 0;
        void Offer(string channel, int value, int salience, uint salt)
        {
            int score = salience + DailyDraw(i, day, salt) / 3 + DailyDraw(i, tick, salt+1) / 6;
            if (score > naturalBest) { ordinary = channel; naturalBest = score; }
            if (journal.Pending is {} pending && pending.Source.Channel == channel && pending.Due == tick) score += 12;
            if (score > best) { selected = channel; best = score; reading = value; }
        }
        int weather = Weather(DistrictOfTile(tile), day);
        // A projected track with a turning point, variable apparent speed and a hidden arc.
        int phase = (int)(((long)tick / ReadingInterval + (uint)n.Seed % 212) % 212);
        int arc = Math.Min(phase, 212 - phase);
        int mark = arc < 45 ? arc : 45 + 2*(arc-45);
        Offer("felt tiredness", residents[i].Fatigue, 20, 2753);
        if (!home) Offer("people nearby", companions, 22, 2767);
        if (weather >= 65) Offer("rain noise", weather, 29, 2777);
        if (n.OpenSky && weather < 52 && mark < 85) Offer("light above roofs", mark, 23, 2789);
        foreach (var shock in shocks)
        {
            int distance = DistanceBetween(tile, shock.Tile);
            if (distance <= shock.Radius)
                Offer("ground movement", shock.Radius + 1 - distance, 80, 2791);
            if (shock.Kind == "impact" && n.OpenSky && weather < 52 && distance <= 2*shock.Radius)
                Offer("brief glare", 2*shock.Radius+1-distance, 85, 2797);
        }
        if (selected != ordinary) n.ChangedAttention++;
        var sample = new LocalReading(tick, tile, selected, reading, home);
        TestLibraryReading(i, sample);
        if (!n.Channels.TryGetValue(selected, out var tally)) n.Channels[selected] = tally = new();
        tally.Samples++;
        if (home) tally.HomeSamples++;
        if (!journal.Perceptions.ContainsKey(selected) || selected is "ground movement" or "brief glare")
        {
            Emit(i, "local_reading", $"I recorded {selected} at {reading} at tile {tile}.");
            journal.Perceptions[selected] = Town.Memories[i][^1];
            tally.FirstSensation ??= Town.Memories[i][^1];
        }
        if (journal.Pending is {} forecast)
        {
            var ledger = n.Channels[forecast.Source.Channel];
            if (forecast.Due == tick && tile == forecast.Source.Tile && selected == forecast.Source.Channel)
            {
                bool matched = forecast.Expected == reading;
                if (matched) ledger.Matched++; else ledger.Missed++;
                Emit(i, "tested_expectation", $"At minute {forecast.Issued} I expected {forecast.Expected} for {selected}. At {tick} I recorded {reading}.");
                journal.LastTest = new(forecast, sample, Town.Memories[i][^1]);
                if (matched) ledger.FirstMatch ??= journal.LastTest; else ledger.FirstMiss ??= journal.LastTest;
                if (forecast.Borrowed != null)
                {
                    if (matched)
                    {
                        ledger.ReuseMatches++;
                        ledger.FirstReuse ??= journal.LastTest;
                    }
                    else
                    {
                        ledger.ReuseMisses++;
                        journal.Rules.Remove(selected);
                    }
                }
                else if (matched) RetainMeasurement(journal, forecast, sample);
            }
            else ledger.Unseen++;
            n.Awaiting.Remove(id);
            journal.Pending = null;
        }
        if (n.Inquiry && journal.Recent.Count > 0 && NextNaturePulse(tick) == tick + ReadingInterval &&
            DailyDraw(i, tick, 2801) < (curiosity + reasoning) / 2)
        {
            var prev = journal.Recent[^1];
            if (prev.Channel == selected && prev.Tile == tile && prev.Tick + ReadingInterval == tick && prev.Value != reading)
            {
                int delta = reading - prev.Value;
                bool corroborated = journal.Recent.Count >= 2 && journal.Recent[^2] is {} older &&
                    older.Tick + ReadingInterval == prev.Tick && older.Tile == tile && older.Channel == selected &&
                    prev.Value - older.Value == delta;
                if (!journal.Cautious || corroborated)
                {
                    journal.Pending = new(id, curiosity, reasoning, prev, sample, tick, tick + ReadingInterval, reading + delta, null);
                    n.Awaiting.Add(id);
                    tally.Issued++;
                }
                else n.DeferredForEvidence++;
            }
            else if (journal.LastSampleDay.GetValueOrDefault(selected, -1) < day &&
                journal.Rules.TryGetValue(selected, out var rule) && rule.Repeat is {} repeat &&
                repeat.Held.Tick / DayMinutes < day)
            {
                int step = repeat.Held.Value - repeat.Basis.Value;
                journal.Pending = new(id, curiosity, reasoning, repeat.Basis, sample, tick, tick+ReadingInterval, reading+step, rule);
                n.Awaiting.Add(id);
                tally.Issued++;
                tally.Reused++;
            }
        }
        if (journal.Recent.Count >= 8) journal.Recent.RemoveAt(0);
        journal.Recent.Add(sample);
        journal.LastSampleDay[selected] = day;
    }

    private static void RetainMeasurement(InquiryJournal journal, LocalForecast f, LocalReading held)
    {
        var trace = new MeasuredStep(f.Owner, f.Earlier, f.Source, held);
        int step = held.Value - f.Source.Value;
        if (!journal.Rules.TryGetValue(held.Channel, out var rule) || rule.First.Held.Value - rule.First.Basis.Value != step)
            journal.Rules[held.Channel] = new(trace, null);
        else if (rule.Repeat == null && rule.First.Held.Tick / DayMinutes < held.Tick / DayMinutes)
            journal.Rules[held.Channel] = rule with { Repeat = trace };
    }

    private void ReflectAtHome(int i)
    {
        var n = Nature;
        if (n?.Inquiry != true || !n.Journals.TryGetValue(i+1, out var mind) || mind.LastTest is not {} test ||
            test.Receipt.Id <= mind.ReflectedOn || residents[i].Place != residents[i].Home ||
            DailyDraw(i, tick / DayMinutes, 2803) >= Needs!.People[i].Curiosity) return;
        mind.ReflectedOn = test.Receipt.Id;
        mind.Cautious = test.Forecast.Expected != test.Seen.Value;
        string judgment = mind.Cautious ? "Why was I so sure? I'll look for another interval before guessing again."
            : "Would I have noticed the change if I hadn't been looking for it?";
        Emit(i, "inner_reflection", $"I expected {test.Forecast.Expected} for {test.Seen.Channel} and recorded {test.Seen.Value}. {judgment}");
        mind.Reflection = Town.Memories[i][^1];
        n.FirstReflection ??= mind.Reflection;
        n.Reflections++;
    }

    private IEnumerable<CityEvent> InquiryMemories(int id)
    {
        if (Nature is not {} n) yield break;
        foreach (var receipt in LibraryMemories(id)) yield return receipt;
        if (n.Journals.TryGetValue(id, out var j))
        {
            foreach (var perception in j.Perceptions.Values) yield return perception;
            if (j.Reflection is {} own) yield return own;
            if (j.LastTest is {} last) yield return last.Receipt;
        }
        if (n.FirstReflection is {} first && first.ResidentId == id) yield return first;
        if (n.FirstClosure is {} closed && closed.ResidentId == id) yield return closed;
        foreach (var tally in n.Channels.Values)
        {
            if (tally.FirstSensation is {} sensation && sensation.ResidentId == id) yield return sensation;
            if (tally.FirstReuse is {} reused && reused.Forecast.Owner == id) yield return reused.Receipt;
            if (tally.FirstMatch is {} match && match.Forecast.Owner == id) yield return match.Receipt;
            if (tally.FirstMiss is {} miss && miss.Forecast.Owner == id) yield return miss.Receipt;
        }
    }

    private static bool ValidMeasurement(MeasuredStep m, int owner, string channel)
    {
        return m.Owner == owner && m.From.Channel == channel && m.Basis.Channel == channel && m.Held.Channel == channel &&
            m.From.Tile == m.Basis.Tile && m.Basis.Tile == m.Held.Tile && m.From.Tick >= 0 &&
            m.Basis.Tick == m.From.Tick + ReadingInterval && m.Held.Tick == m.Basis.Tick + ReadingInterval &&
            m.Held.Value != m.Basis.Value && m.Held.Value - m.Basis.Value == m.Basis.Value - m.From.Value;
    }

    private static bool ValidRule(RetainedRule rule, int owner, string channel, int asOf)
    {
        if (!ValidMeasurement(rule.First, owner, channel) || rule.First.Held.Tick > asOf) return false;
        return rule.Repeat is not {} repeat || ValidMeasurement(repeat, owner, channel) && repeat.Held.Tick <= asOf &&
            rule.First.Held.Tick / DayMinutes < repeat.Held.Tick / DayMinutes &&
            repeat.Held.Value - repeat.Basis.Value == rule.First.Held.Value - rule.First.Basis.Value;
    }

    private static bool ValidForecastBasis(LocalForecast f)
    {
        if (f.Borrowed == null) return f.Earlier.Tick + ReadingInterval == f.Issued &&
            f.Earlier.Tile == f.Source.Tile && f.Expected == 2*f.Source.Value - f.Earlier.Value;
        if (f.Borrowed.Repeat is not {} repeat || repeat.Basis != f.Earlier) return false;
        return ValidRule(f.Borrowed, f.Owner, f.Source.Channel, f.Issued) &&
            repeat.Held.Tick / DayMinutes < f.Issued / DayMinutes &&
            repeat.Held.Value - repeat.Basis.Value == f.Expected - f.Source.Value;
    }

    private void CheckNature()
    {
        if (Nature is not {} n) return;
        if (Needs == null || Town.Culture == null || n.ClosedUntil.Length != DistrictCount ||
            n.ClosedUntil.Any(t => t < 0) || n.Craters.Any(t => (uint)t >= MapSize*MapSize) ||
            n.RecentShocks.Count > 32 || n.Journals.Keys.Any(id => id < 1 || id > residents.Length))
            throw new InvalidDataException("Invalid natural environment.");
        var pending = new SortedSet<int>();
        foreach (var (id, journal) in n.Journals)
        {
            if (journal.Rules.Any(pair => !ValidRule(pair.Value, id, pair.Key, tick)) ||
                journal.Perceptions.Any(pair => pair.Value.ResidentId != id || pair.Value.Tick > tick ||
                    pair.Value.Kind != "local_reading" || !n.Channels.ContainsKey(pair.Key)) ||
                journal.Recent.Count > 8 || journal.Recent.Any(r => r.Tick > tick || r.Tick < 0 ||
                (uint)r.Tile >= MapSize*MapSize || !n.Channels.ContainsKey(r.Channel)) ||
                journal.Reflection is {} r && (r.ResidentId != id || r.Tick > tick) ||
                journal.LastTest is {} test && (test.Forecast.Owner != id || test.Receipt.ResidentId != id ||
                test.Seen.Tick != test.Forecast.Due || test.Seen.Channel != test.Forecast.Source.Channel ||
                test.Seen.Tile != test.Forecast.Source.Tile || !ValidForecastBasis(test.Forecast)))
                throw new InvalidDataException("Invalid resident inquiry journal.");
            if (journal.Pending is {} p)
            {
                if (!n.Inquiry || p.Owner != id || p.Due != NextNaturePulse(tick) || p.Issued+ReadingInterval != p.Due ||
                    p.Issued > tick || p.Source.Tick != p.Issued || p.Earlier.Channel != p.Source.Channel ||
                    !ValidForecastBasis(p) || journal.Recent.LastOrDefault() != p.Source)
                    throw new InvalidDataException("Invalid prospective inquiry.");
                pending.Add(id);
            }
        }
        if (!pending.SetEquals(n.Awaiting) || n.Channels.Any(pair => pair.Value.Issued !=
            pair.Value.Matched + pair.Value.Missed + pair.Value.Unseen +
            pending.Count(id => n.Journals[id].Pending!.Source.Channel == pair.Key)))
            throw new InvalidDataException("Unbalanced resident forecasts.");
    }
}
