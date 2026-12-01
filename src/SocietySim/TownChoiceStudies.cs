namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private static ProbeDecision ArithmeticDecision(IReadOnlyList<ProbeStep> history,bool rackReady)
    {
        if (history.LastOrDefault() is { Decision.Purpose: ArithmeticInquiry.Testing } test)
            return ArithmeticInquiry.EvaluateForecast(test.Decision,test.Reading?.Value);
        // The learner only receives completed settings and readings from the owner's notebook.
        var points=history.Where(s=>s.Reading?.Value!=null)
            .Select(s=>new InstrumentPair(s.Decision.Selected!.Setting,s.Reading!.Value!.Value)).ToArray();
        return ArithmeticInquiry.Decide(points,rackReady);
    }

    private static string ChoiceClosure(BenchRun source, ChoiceStudy study, ProbeDecision decision, bool arithmetic) =>
        arithmetic ? ArithmeticInquiry.Closure(study,decision) :
        $"I filed my tests for paper {study.Paper}. Reason for stopping: {decision.Purpose}. " +
        ChoicePlanner.Finding(ChoicePlanner.Survivors(source,study.PriorGauge,study.Steps));

    private bool VisitChoiceRig(int i, int ward, DropLab rig)
    {
        var inquiry = rig.Inquiry!;
        var study = inquiry.Studies[ward];
        int id = i+1;
        if (study != null && (study.Owner != id || study.Filed != null ||
            study.Steps.LastOrDefault() is { Reading: null })) return false;
        var academy = Academia!.Wards[ward];
        var source = academy.Log.Find(r => r.Plan.Actor==id && r.Plan.Role=="review" &&
            Passed(r) && r.Finished<tick && (study==null || r.Receipt.Id==study.BenchReceipt));
        if (source == null) return false;
        if (study == null)
        {
            var prior = inquiry.Arithmetic ? null : Needs!.People[i].LastFieldNote;
            study = inquiry.Studies[ward] = new() { Owner=id, Paper=source.Plan.Paper, BenchReceipt=source.Receipt.Id,
                PriorGauge=prior?.Inlet != null && prior.Tick<tick ? prior : null };
        }
        bool bobOnSite = rig.CurrentFlight(ward)?.Outcome is not { Holder: >0 };
        var choice = inquiry.Arithmetic ? ArithmeticDecision(study.Steps,inquiry.ClockAvailable && bobOnSite) : ChoicePlanner.Decide(source,study.PriorGauge,study.Steps,WorldPhysics.InletHeadMm(ward),inquiry.ClockAvailable,bobOnSite);
        if (choice.Selected is not {} probe)
        {
            study.Closure = choice;
            study.Filed = AcademicReceipt(id,"choice_filed",ChoiceClosure(source,study,choice,inquiry.Arithmetic));
            return true;
        }

        var plan = AcademicReceipt(id,"choice_plan",inquiry.Arithmetic ? ArithmeticInquiry.PlanWords(choice) : ChoicePlanner.PlanWords(choice));
        var step = new ProbeStep { Decision=choice, Plan=plan };
        study.Steps.Add(step);
        if (probe.Instrument == ChoicePlanner.Timer)
        {
            int witness = Town.Culture!.Present[ward].Where(p => p!=id && Town.NextDue[p-1]>tick &&
                !academy.OccupiedUntil.ContainsKey(p)).Order().FirstOrDefault();
            step.Flight = new() { Release=new(id,witness,tick,probe.Setting,study.Paper,study.BenchReceipt,[],plan),
                ImpactMs=DropMotion.Impact(probe.Setting,Physics!.Gravity) };
            (airborneWards ??= []).Add(ward);
        }
        return true;
    }

    private void FinishChoiceReading(int i,int ward)
    {
        var study = Physics?.Drops?.Inquiry?.Studies[ward];
        if (study?.Owner != i+1 || study.Steps.LastOrDefault() is not { Reading: null } step ||
            step.Plan.Tick+PlazaMinutes != tick) return;
        var probe = step.Decision.Selected!;
        if (probe.Instrument==ChoicePlanner.Timer) return;
        int value = probe.Instrument==ChoicePlanner.Gauge ? ReadInlet(ward)!.GaugePa :
            MeasureBeam(8-BenchExpressions.Flexible(probe.Setting),BenchExpressions.Load(probe.Setting));
        step.Reading = new(value,AcademicReceipt(i+1,"choice_reading",ReadingWords(probe,value)));
    }

    private static string ReadingWords(ProbeOption probe,int value) => probe.Instrument==ChoicePlanner.Gauge ?
        $"I measured {value} Pa at {probe.Setting} mm water head." : $"I measured {value} marks at bench setting {probe.Setting}.";

    private void RecordChosenReading(int ward,int? value,CityEvent receipt) =>
        Physics!.Drops!.Inquiry!.Studies[ward]!.Steps[^1].Reading = new(value,receipt);

    private static string ChoiceNote(ChoiceStudy? study,int paper)
    {
        if (study?.Filed is not {} filed || study.Paper!=paper) return "";
        var paragraphs = study.Steps.Select(s => s.Plan.Summary+" "+s.Reading!.Receipt.Summary);
        return $"\n\n## Experiments filed by resident {study.Owner}\n\n"+
            string.Join("\n\n",paragraphs.Append(filed.Summary));
    }

    private static IEnumerable<(string Basis,CityEvent Source)> ChoiceEvidence(InquiryRigs inquiry,int id)
    {
        foreach (var study in inquiry.Studies)
        {
            if (study == null) continue;
            foreach (var step in study.Steps)
            {
                if (study.Owner==id)
                {
                    yield return ("my prediction",step.Plan);
                    if (step.Reading is {} reading) yield return ("my measurement",reading.Receipt);
                }
                if (step.Flight?.Outcome?.WitnessRecord is {} w && w.ResidentId==id) yield return ("I witnessed",w);
                if (step.Flight?.Outcome?.CatcherRecord is {} c && c.ResidentId==id) yield return ("my catch",c);
            }
            if (study.Owner==id && study.Filed is {} filed) yield return ("filed by me",filed);
        }
    }
}
