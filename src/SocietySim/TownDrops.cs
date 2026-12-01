namespace Brickward.CombinedLoad;

public sealed record DropHypothesis(int Acceleration, int Compliance, int PredictedMs);
public sealed record DropRelease(int Observer, int Witness, int Minute, int HeightMm, int Paper, long BenchReceipt,
    DropHypothesis[] Alternatives, CityEvent Receipt);
public sealed record DropOutcome(int ElapsedMs, int Holder, DropHypothesis? Inferred, CityEvent Observation,
    CityEvent? WitnessRecord, CityEvent? CatcherRecord);
public sealed class DropTrial
{
    public required DropRelease Release { get; init; }
    public required int ImpactMs { get; init; }
    public DropOutcome? Outcome { get; set; }
    public CityEvent? Filed { get; set; }
}
public sealed class DropLab
{
    public bool SoftSupports { get; init; }
    public int OffsetMs { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InquiryRigs? Inquiry { get; init; }

    public DropTrial? CurrentFlight(int ward) => Inquiry == null ? Wards[ward] :
        Inquiry.Studies[ward]?.Steps.LastOrDefault(s=>s.Flight != null)?.Flight;
    public required DropTrial?[] Wards { get; init; }
}

internal static class DropMotion
{
    // For x in millimetres and t in milliseconds, x = g*t*t / 2000.
    internal static int Height(int heightMm, int acceleration, int elapsedMs) =>
        (int)Math.Max(0L, heightMm - (long)acceleration * elapsedMs * elapsedMs / 2000);

    internal static int Impact(int heightMm, int acceleration)
    {
        int ms = (int)Math.Sqrt(2000L * heightMm / (double)acceleration);
        return (long)acceleration * ms * ms >= 2000L * heightMm ? ms : ms + 1;
    }

    // The thinker can use the marked mass, known series geometry and its own prior gauge reading.
    // No world, preset, hidden coefficient or other resident's private records enter this search.
    internal static DropHypothesis[] Compare(BenchRun source, int heightMm)
    {
        int load = BenchExpressions.Load(source.Plan.Setting);
        int elements = 2 + BenchExpressions.Flexible(source.Plan.Setting);
        var candidates = new List<DropHypothesis>();
        for (int g = 5; g <= 25; g++)
            for (int compliance = 1; compliance <= 4; compliance++)
                if (g * load * elements * compliance == 10 * source.Measured)
                    candidates.Add(new(g, compliance, Impact(heightMm, g)));
        return candidates.ToArray();
    }

    internal static DropHypothesis? Infer(DropRelease release, int elapsedMs)
    {
        var matches = release.Alternatives.Where(a => a.PredictedMs == elapsedMs).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}

public sealed partial class CitySimulation
{
    private const int DropHeightMm = 2450;
    private SortedSet<int>? airborneWards;

    private static string ForecastWords(int paper, int height, DropHypothesis[] candidates) =>
        $"My bench reading for paper {paper} fits several causes. From {height} mm I predict " +
        string.Join(" or ", candidates.Select(a => $"{a.PredictedMs} ms at {a.Acceleration} m/s² with compliance {a.Compliance} mm/N")) + ".";

    private bool VisitTimingRig(int i, int ward)
    {
        if (Physics?.Drops is not {} rig) return false;
        int id = i + 1;
        if (rig.Inquiry != null) return VisitChoiceRig(i,ward,rig);
        if (rig.Wards[ward] is {} previous)
        {
            if (previous.Outcome != null && previous.Filed == null && previous.Release.Observer == id && tick > previous.Release.Minute)
            {
                previous.Filed = AcademicReceipt(id, "drop_filed", $"I filed my timed drop result for paper {previous.Release.Paper} at the ward shelf.");
                return true;
            }
            return false;
        }
        var earlier = Academia!.Wards[ward].Log.Find(r => r.Plan.Actor == id && r.Plan.Role == "review" && Passed(r) && r.Finished < tick);
        if (earlier == null) return false;
        var guesses = DropMotion.Compare(earlier, DropHeightMm);
        if (guesses.Select(g => g.PredictedMs).Distinct().Count() < 2) return false;
        int witness = Town.Culture!.Present[ward].Where(p => p != id && Town.NextDue[p-1] > tick &&
            !Academia.Wards[ward].OccupiedUntil.ContainsKey(p)).Order().FirstOrDefault();
        var receipt = AcademicReceipt(id, "drop_release", ForecastWords(earlier.Plan.Paper, DropHeightMm, guesses));
        rig.Wards[ward] = new DropTrial {
            Release = new(id, witness, tick, DropHeightMm, earlier.Plan.Paper, earlier.Receipt.Id, guesses, receipt),
            ImpactMs = DropMotion.Impact(DropHeightMm, Physics.Gravity)
        };
        (airborneWards ??= []).Add(ward);
        return true;
    }

    // Sub-second outcomes settle in their release minute before the city leaves it.
    // No tick or trajectory work is scheduled for an idle rig.
    partial void BeforeClockMoves()
    {
        if (Physics?.Drops is not {} rig) return;
        SettleThrough(rig, 59999);
        rig.OffsetMs = 0;
    }

    private void SettleThrough(DropLab rig, int elapsedMs)
    {
        if (airborneWards is not { Count: > 0 } active) return;
        var due = active.Where(d => rig.CurrentFlight(d)!.ImpactMs <= elapsedMs)
            .OrderBy(d => rig.CurrentFlight(d)!.ImpactMs).ThenBy(d => d).ToArray();
        foreach (int ward in due)
        {
            var trial = rig.CurrentFlight(ward)!;
            FinishDrop(ward, trial, trial.ImpactMs, 0);
        }
    }

    public void AdvanceDropClock(int elapsedMs)
    {
        var rig = Physics?.Drops ?? throw new ArgumentException("This town has no timed-drop rig.");
        if (hasPartialAdvance || elapsedMs < rig.OffsetMs || elapsedMs >= 60000)
            throw new ArgumentException("The timing rig clock cannot run backward or outside this minute.");
        SettleThrough(rig, elapsedMs);
        rig.OffsetMs = elapsedMs;
    }

    private static bool Reachable(int heightMm) => heightMm is > 0 and <= 1800;
    private bool AtRig(int id, int ward) => (uint)(id-1) < residents.Length && Town.Culture!.Present[ward].Contains(id) &&
        residents[id-1].Place == Town.Culture.Venue[ward];

    public void CatchDrop(int actor, int ward, int elapsedMs)
    {
        if (hasPartialAdvance || Physics?.Drops?.CurrentFlight(ward) is not {} trial || trial.Outcome != null ||
            trial.Release.Minute != tick) throw new ArgumentException("No airborne object is available in this ward.");
        if (!AtRig(actor, ward)) throw new ArgumentException("The catcher must be at this plaza.");
        if (elapsedMs < 0 || elapsedMs >= trial.ImpactMs || !Reachable(DropMotion.Height(trial.Release.HeightMm, Physics.Gravity, elapsedMs)))
            throw new ArgumentException("The object is out of reach or has reached the ground.");
        AdvanceDropClock(elapsedMs);
        FinishDrop(ward, trial, elapsedMs, actor);
    }

    private static string OutcomeWords(int ward, int ms, int holder, DropHypothesis? inferred)
    {
        if (holder > 0) return $"Resident {holder} caught plumb bob {ward+1} at {ms} ms. I have no landing time for this trial.";
        string observation = $"Plumb bob {ward+1} reached the ground after {ms} ms.";
        return inferred == null ? observation : observation +
            $" Of the explanations I tested, acceleration {inferred.Acceleration} m/s² and compliance {inferred.Compliance} mm/N fit both of my readings.";
    }

    private void FinishDrop(int ward, DropTrial trial, int ms, int holder)
    {
        var start = trial.Release;
        bool elective = Physics?.Drops?.Inquiry != null;
        var inferred = holder == 0 && !elective ? DropMotion.Infer(start, ms) : null;
        var observation = AcademicReceipt(start.Observer, "drop_result", OutcomeWords(ward, ms, holder, inferred));
        CityEvent? witness = start.Witness == 0 ? null :
            AcademicReceipt(start.Witness, "drop_witness", OutcomeWords(ward, ms, holder, null));
        CityEvent? catchRecord = holder != 0 && holder != start.Observer && holder != start.Witness ?
            AcademicReceipt(holder, "drop_catch", OutcomeWords(ward, ms, holder, null)) : null;
        trial.Outcome = new(ms, holder, inferred, observation, witness, catchRecord);
        if (elective) RecordChosenReading(ward, holder==0 ? ms : null, observation);
        airborneWards!.Remove(ward);
    }

    private string FiledDropNote(int ward, int paper)
    {
        if (Physics?.Drops?.Inquiry is {} inquiry) return ChoiceNote(inquiry.Studies[ward],paper);
        var t = Physics?.Drops?.Wards[ward];
        return t?.Filed != null && t.Release.Paper == paper ?
            $"\n\n## Timed drop filed by resident {t.Release.Observer}\n\n{t.Release.Receipt.Summary}\n\n{t.Outcome!.Observation.Summary}" : "";
    }

    private IEnumerable<(string Basis, CityEvent Source)> DropEvidence(int id)
    {
        if (Physics?.Drops is not {} rig) yield break;
        if (rig.Inquiry != null)
        {
            foreach (var e in ChoiceEvidence(rig.Inquiry,id)) yield return e;
            yield break;
        }
        foreach (var t in rig.Wards)
        {
            if (t == null) continue;
            if (t.Release.Observer == id)
            {
                yield return ("my prediction", t.Release.Receipt);
                if (t.Outcome != null) yield return ("my measurement", t.Outcome.Observation);
                if (t.Filed is {} filed) yield return ("filed by me", filed);
            }
            if (t.Outcome?.WitnessRecord is {} w && w.ResidentId == id) yield return ("I witnessed", w);
            if (t.Outcome?.CatcherRecord is {} c && c.ResidentId == id) yield return ("my catch", c);
        }
    }

    public object DropView(int ward, int? sampleMs)
    {
        var rig = Physics?.Drops ?? throw new ArgumentException("This town has no timed-drop rig.");
        var trial = rig.CurrentFlight(ward);
        var end = trial?.Outcome;
        int elapsedMs = sampleMs ?? (trial != null && tick != trial.Release.Minute ? end!.ElapsedMs : rig.OffsetMs);
        string state = trial == null ? "on rack" : end == null ? "airborne" : end.Holder == 0 ? "ground" : "held";
        int site = Town.Culture!.Venue[ward];
        int tile = end is { Holder: > 0 } ? residents[end.Holder-1].Place : site;
        // This is read-only render data. A held object's post-catch pose belongs to its holder.
        int? height = trial == null || (end is { Holder: > 0 } && elapsedMs > end.ElapsedMs) ? null :
            DropMotion.Height(trial.Release.HeightMm, Physics!.Gravity, elapsedMs);
        var projection = new { objectId = ward+1, ward, site, tile, state, holder = end?.Holder ?? 0, asOfMinute = tick, asOfOffsetMs = rig.OffsetMs,
            pendingLandingMs = trial != null && end == null ? (int?)trial.ImpactMs : null,
            sample = new { elapsedMs, heightMm = height }, trajectory = trial == null ? null :
            new { releaseMinute = trial.Release.Minute, initialHeightMm = trial.Release.HeightMm, acceleration = Physics!.Gravity,
                uninterruptedImpactMs = trial.ImpactMs, stoppedMs = end?.ElapsedMs }, trial };
        if (rig.Inquiry != null) return new { projection, study = rig.Inquiry.Studies[ward] };
        return projection;
    }
}
