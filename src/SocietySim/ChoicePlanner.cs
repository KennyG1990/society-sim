namespace Brickward.CombinedLoad;

public sealed record ResponseLaw(int Gravity, int Compliance, string Scale);
public sealed record ProbeOption(string Instrument, int Setting, int Effort, int Pairs, int Distance, bool Available);
public sealed record ProbeDecision(string Purpose, ProbeOption? Selected, ProbeOption[] Options, int[] Forecasts, int LiveModels)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ArithmeticRule? Rule { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ArithmeticForecast[]? Alternatives { get; init; }
}
public sealed record ProbeReading(int? Value, CityEvent Receipt);
public sealed class ProbeStep
{
    public required ProbeDecision Decision { get; init; }
    public required CityEvent Plan { get; init; }
    public DropTrial? Flight { get; set; }
    public ProbeReading? Reading { get; set; }
}
public sealed class ChoiceStudy
{
    public required int Owner { get; init; }
    public required int Paper { get; init; }
    public required long BenchReceipt { get; init; }
    public FieldNote? PriorGauge { get; init; }
    public List<ProbeStep> Steps { get; init; } = [];
    public ProbeDecision? Closure { get; set; }
    public CityEvent? Filed { get; set; }
}
public sealed class InquiryRigs
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Arithmetic { get; init; }
    public bool ClockAvailable { get; init; }
    public required ChoiceStudy?[] Studies { get; init; }
}

// Scientific assumptions and instrument affordances. This planner receives observations, never a world.
internal static class ChoicePlanner
{
    internal const string Timer = "timed release", Gauge = "inlet gauge", Bench = "repeat support";
    internal static ResponseLaw[] StartingModels(BenchRun source, FieldNote? prior) =>
        DropMotion.Compare(source,1000).Where(a => prior?.Inlet is not {} p || p.GaugePa == p.HeadMm * a.Acceleration)
            .SelectMany(a => new[] { "constant", "proportional", "square-root" }
                .Select(curve => new ResponseLaw(a.Acceleration, a.Compliance, curve))).ToArray();

    internal static int Forecast(ResponseLaw m, string instrument, int setting, int benchReading)
    {
        if (instrument == Bench) return benchReading;
        if (instrument == Gauge) return m.Gravity * setting;
        // The three hypotheses share a one-metre time scale; their extrapolations are distinct.
        double referenceMs = Math.Sqrt(2_000_000.0 / m.Gravity);
        return m.Scale switch {
            "constant" => (int)Math.Ceiling(referenceMs),
            "proportional" => (int)Math.Ceiling(referenceMs * setting / 1000),
            "square-root" => DropMotion.Impact(setting,m.Gravity),
            _ => throw new InvalidDataException("Unknown response curve.")
        };
    }

    internal static ResponseLaw[] Survivors(BenchRun source, FieldNote? prior, IEnumerable<ProbeStep> history)
    {
        var models = StartingModels(source,prior);
        foreach (var step in history)
        {
            if (step.Reading?.Value is not int measured) continue;
            var probe = step.Decision.Selected!;
            models = models.Where(m => Forecast(m,probe.Instrument,probe.Setting,source.Measured)==measured).ToArray();
        }
        return models;
    }

    internal static ProbeDecision Decide(BenchRun source, FieldNote? prior, IReadOnlyList<ProbeStep> past, int inletHead,
        bool clockAvailable, bool hasBob)
    {
        var live = Survivors(source,prior,past);
        bool confirmed = past.Any(s => s.Decision.Purpose=="confirmation" && s.Reading?.Value != null && live.Length==1);
        if (confirmed || live.Length==0)
            return new(confirmed ? "confirmed" : "all hypotheses failed", null, [], [], live.Length);
        bool confirm = live.Length == 1;
        var reference = confirm ? StartingModels(source,prior).Where(m => m.Gravity==live[0].Gravity &&
            m.Compliance==live[0].Compliance).ToArray() : live;
        var heights = past.Where(s=>s.Decision.Selected!.Instrument==Timer && s.Reading?.Value != null)
            .Select(s=>s.Decision.Selected!.Setting).ToArray();
        var options = new List<ProbeOption>();
        void Offer(string tool, int setting, int cost, bool available)
        {
            var predictions = reference.Select(m => Forecast(m,tool,setting,source.Measured)).ToArray();
            int pairs = predictions.GroupBy(x => x).Sum(group => group.Count() * (predictions.Length - group.Count())) / 2;
            int distance = tool==Timer && heights.Length>0 ? heights.Min(h=>Math.Abs(h-setting)) : 0;
            bool used = past.Any(s=>s.Decision.Selected!.Instrument==tool && s.Decision.Selected.Setting==setting);
            options.Add(new(tool,setting,cost,pairs,distance,available && !used && (!confirm || tool==Timer && distance>0)));
        }
        Offer(Bench,source.Plan.Setting,1,true);
        Offer(Gauge,inletHead,1,true);
        for (int h=250; h<=3000; h+=250)
            Offer(Timer,h,2+(h-1)/1000,clockAvailable && hasBob);

        var selected = options.Where(o=>o.Available && o.Pairs>0)
            .OrderByDescending(o=>(decimal)o.Pairs/o.Effort)
            .ThenByDescending(o=>o.Distance).ThenBy(o=>o.Setting).FirstOrDefault();
        int[] forecasts = selected==null ? [] : live.Select(m=>Forecast(m,selected.Instrument,selected.Setting,source.Measured))
            .Distinct().Order().ToArray();
        return new(selected==null ? "no informative test available" : confirm ? "confirmation" : "discrimination",
            selected,options.ToArray(),forecasts,live.Length);
    }

    internal static string PlanWords(ProbeDecision decision)
    {
        var o=decision.Selected!;
        string unit=o.Instrument==Timer ? "mm release height" : o.Instrument==Gauge ? "mm water head" : "bench setting";
        string measuredUnit=o.Instrument==Timer ? "ms" : o.Instrument==Gauge ? "Pa" : "mm";
        return $"I chose {o.Instrument} at {o.Setting} {unit} for {decision.Purpose}. " +
            $"My predicted readings were {string.Join(" or ",decision.Forecasts)} {measuredUnit}.";
    }

    internal static string Finding(ResponseLaw[] live)
    {
        if (live.Length != 1) return $"{live.Length} candidate explanations still fit.";
        var m=live[0];
        return $"Among the tested rules, {m.Scale} time versus height, acceleration {m.Gravity} m/s² and compliance {m.Compliance} mm/N fit.";
    }
}
