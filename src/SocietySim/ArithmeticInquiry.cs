using System.Globalization;

namespace Brickward.CombinedLoad;

internal static class ArithmeticInquiry
{
    internal const string Sampling="collect height and time", Testing="test generated rule";
    internal static ProbeDecision EvaluateForecast(ProbeDecision registered,int? measured)
    {
        string outcome = measured is int observed ?
            (observed == registered.Forecasts.Single() ? "prediction matched" : "prediction missed") : "prediction interrupted";
        return new(outcome,null,[],[],registered.LiveModels) { Rule=registered.Rule };
    }

    internal static ProbeDecision Decide(IReadOnlyList<InstrumentPair> points,bool rackReady)
    {
        var fits=ArithmeticSearch.FromReadings(points);
        bool ready=points.Count>=3;
        if (!rackReady || ready && fits.Count==0)
            return new(rackReady ? "no expression fits" : "instrument unavailable",null,[],[],fits.Count);

        List<ProbeOption> options=[];
        for (int h=250;h<=3000;h+=250)
        {
            var forecasts=fits.Select(f=>f.Predict(h)).Where(n=>n.HasValue).ToArray();
            int pairs=forecasts.GroupBy(n=>n).Sum(g=>g.Count()*(forecasts.Length-g.Count()))/2;
            bool unused=points.All(p=>p.Height!=h);
            int distance=points.Count==0 ? 0 : points.Min(p=>Math.Abs(h-p.Height));
            options.Add(new(ChoicePlanner.Timer,h,2+(h-1)/1000,pairs,distance,unused && (!ready || fits[0].Predict(h)!=null)));
        }
        var best=options.Where(o=>o.Available).OrderByDescending(o=>(decimal)o.Pairs/o.Effort)
            .ThenByDescending(o=>(decimal)o.Distance/o.Effort).ThenBy(o=>o.Effort).ThenBy(o=>o.Setting).FirstOrDefault();
        if (best==null) return new("no fresh measurable height",null,options.ToArray(),[],fits.Count);
        return new(ready ? Testing : Sampling,best,options.ToArray(),ready ? [fits[0].Predict(best.Setting)!.Value] : [],fits.Count)
            {
                Rule=ready ? fits[0].Rule : null,
                Alternatives=ready ? fits.Select(f=>new ArithmeticForecast(f.Rule,f.Predict(best.Setting))).ToArray() : null
            };
    }

    private static string Formula(ArithmeticRule rule)
    {
        string output=rule.Input=="height_mm" ? "time_ms" : "height_mm";
        return $"{output} = {rule.Scale.ToString("G12",CultureInfo.InvariantCulture)} * {rule.Expression.Replace("x",rule.Input)}";
    }

    internal static string PlanWords(ProbeDecision decision) => decision.Rule is {} rule ?
        $"I found {decision.LiveModels} expressions compatible with my {rule.Samples} measurements. My simplest fit was {Formula(rule)}. At a new height of {decision.Selected!.Setting} mm I predict {decision.Forecasts.Single()} ms." :
        $"I chose {decision.Selected!.Setting} mm to collect a height and landing time. I have no registered rule yet.";

    internal static string Closure(ChoiceStudy study,ProbeDecision decision)
    {
        string prefix=$"I filed my arithmetic notebook for paper {study.Paper}.";
        if (decision.Rule==null) return $"{prefix} I have no tested rule. Stopping reason: {decision.Purpose}.";
        var test=study.Steps[^1];
        int predicted=test.Decision.Forecasts.Single();
        string result;
        if (test.Reading?.Value is int actual)
        {
            var alternatives=test.Decision.Alternatives!;
            int matched=alternatives.Count(a=>a.PredictedMs==actual);
            result=$"I measured {actual} ms, a difference of {actual-predicted} ms. " +
                $"{matched} of my {alternatives.Length} registered expressions predicted this reading.";
        }
        else result="The object was caught, so I have no landing time to check.";
        return $"{prefix} My fitted rule was {Formula(decision.Rule)}. At {test.Decision.Selected!.Setting} mm I predicted {predicted} ms. {result}";
    }
}
