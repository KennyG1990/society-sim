namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private static bool SameDecision(ProbeDecision? actual,ProbeDecision expected) => actual != null &&
        actual.Rule==expected.Rule && (actual.Alternatives==null ? expected.Alternatives==null :
            expected.Alternatives!=null && actual.Alternatives.SequenceEqual(expected.Alternatives)) && actual.Purpose==expected.Purpose && actual.Selected==expected.Selected && actual.LiveModels==expected.LiveModels &&
        actual.Options.SequenceEqual(expected.Options) && actual.Forecasts.SequenceEqual(expected.Forecasts);

    private bool ChoiceReceipt(CityEvent receipt,int owner,int time,string kind,string summary,long after) =>
        (uint)(owner-1)<residents.Length && receipt.ResidentId==owner && receipt.Tick==time && time<=tick &&
        receipt.Id>after && receipt.Id<=residents[owner-1].LastEventId && receipt.Kind==kind && receipt.Summary==summary;

    private void CheckChoiceStudies(DropLab rig)
    {
        var inquiry=rig.Inquiry!;
        if (inquiry.Arithmetic && !inquiry.ClockAvailable || inquiry.Studies.Length!=DistrictCount || rig.Wards.Any(t=>t!=null))
            throw new InvalidDataException("Invalid experiment stations.");
        for (int ward=0; ward<DistrictCount; ward++)
        {
            if (inquiry.Studies[ward] is not {} study) continue;
            var academy=Academia!.Wards[ward];
            var source=academy.Log.Find(r=>r.Receipt.Id==study.BenchReceipt && r.Plan.Actor==study.Owner &&
                r.Plan.Role=="review" && r.Plan.Paper==study.Paper && Passed(r));
            int firstVisit=study.Steps.FirstOrDefault()?.Plan.Tick ?? study.Filed?.Tick ?? -1;
            if (source==null || (uint)(study.Owner-1)>=residents.Length || study.Steps.Count>14 ||
                source.Finished>=firstVisit || inquiry.Arithmetic && study.PriorGauge!=null || study.PriorGauge is {} n && (n.AuthorId!=study.Owner ||
                (uint)n.Ward>=DistrictCount || n.Tick<0 || n.Tick>=firstVisit || n.Inlet==null || n.Inlet!=ReadInlet(n.Ward) ||
                n.HouseholdWaterUnits<0 || (Needs!.People[study.Owner-1].SurveyedWards & (1<<n.Ward))==0))
                throw new InvalidDataException("Invalid experiment source or private field note.");
            List<ProbeStep> history=[];
            bool bob=true, pending=false;
            int lastTick=source.Finished;
            long lastId=source.Receipt.Id;
            ProbeDecision Next() => inquiry.Arithmetic ? ArithmeticDecision(history,inquiry.ClockAvailable && bob) : ChoicePlanner.Decide(source,study.PriorGauge,history,WorldPhysics.InletHeadMm(ward),inquiry.ClockAvailable,bob);
            foreach (var step in study.Steps)
            {
                var expected=Next();
                if (pending || expected.Selected is not {} probe || !SameDecision(step.Decision,expected) || step.Plan.Tick<=lastTick ||
                    !ChoiceReceipt(step.Plan,study.Owner,step.Plan.Tick,"choice_plan",inquiry.Arithmetic ? ArithmeticInquiry.PlanWords(expected) : ChoicePlanner.PlanWords(expected),lastId))
                    throw new InvalidDataException("Invalid experiment decision or prospective forecast.");
                pending=step.Reading==null;
                if (probe.Instrument==ChoicePlanner.Timer)
                {
                    ValidateChoiceFlight(study,step,ward,rig);
                    bob=step.Flight!.Outcome is not { Holder: >0 };
                }
                else
                {
                    int value=probe.Instrument==ChoicePlanner.Gauge ? ReadInlet(ward)!.GaugePa : source.Measured;
                    if (step.Flight!=null || (step.Reading is {} r ?
                        r.Value!=value || !ChoiceReceipt(r.Receipt,study.Owner,step.Plan.Tick+PlazaMinutes,"choice_reading",ReadingWords(probe,value),step.Plan.Id) :
                        tick>=step.Plan.Tick+PlazaMinutes || !AtRig(study.Owner,ward) ||
                        academy.OccupiedUntil.GetValueOrDefault(study.Owner)!=step.Plan.Tick+PlazaMinutes))
                        throw new InvalidDataException("Invalid instrument reading or unfinished visit.");
                }
                history.Add(step);
                lastTick=step.Reading?.Receipt.Tick ?? step.Plan.Tick;
                lastId=step.Reading?.Receipt.Id ?? step.Plan.Id;
            }
            if (study.Filed is {} filed)
            {
                var expected=Next();
                if (pending || expected.Selected!=null || !SameDecision(study.Closure,expected) || filed.Tick<=lastTick ||
                    !ChoiceReceipt(filed,study.Owner,filed.Tick,"choice_filed",ChoiceClosure(source,study,expected,inquiry.Arithmetic),lastId))
                    throw new InvalidDataException("Invalid filed experiment conclusion.");
            }
            else if (study.Closure!=null || history.Count==0) throw new InvalidDataException("Missing experiment history.");
        }
    }

    private void ValidateChoiceFlight(ChoiceStudy study,ProbeStep step,int ward,DropLab rig)
    {
        var trial=step.Flight;
        if (trial==null) throw new InvalidDataException("Missing experiment flight.");
        var s=trial.Release;
        int height=step.Decision.Selected!.Setting;
        if (s.Observer!=study.Owner || s.Paper!=study.Paper || s.Minute!=step.Plan.Tick || s.HeightMm!=height ||
            s.BenchReceipt!=study.BenchReceipt || s.Receipt!=step.Plan || s.Alternatives.Length!=0 ||
            s.Witness!=0 && ((uint)(s.Witness-1)>=residents.Length || s.Witness==study.Owner) ||
            trial.ImpactMs!=DropMotion.Impact(height,Physics!.Gravity) || trial.Filed!=null)
            throw new InvalidDataException("Invalid chosen release.");
        if (trial.Outcome is not {} result)
        {
            if (step.Reading!=null || tick!=s.Minute || rig.OffsetMs>=trial.ImpactMs ||
                !AtRig(study.Owner,ward) || s.Witness!=0 && !AtRig(s.Witness,ward))
                throw new InvalidDataException("Invalid pending chosen release.");
            (airborneWards ??= []).Add(ward);
            return;
        }
        int ms=result.ElapsedMs, holder=result.Holder;
        string words=OutcomeWords(ward,ms,holder,null);
        bool separateCatcher=holder>0 && holder!=s.Observer && holder!=s.Witness;
        bool inReach=(uint)(holder-1)<residents.Length && ms>=0 && ms<trial.ImpactMs && Reachable(DropMotion.Height(height,Physics.Gravity,ms));
        if ((holder==0 ? ms!=trial.ImpactMs : !inReach) || tick==s.Minute && ms>rig.OffsetMs ||
            result.Inferred!=null || !ChoiceReceipt(result.Observation,s.Observer,s.Minute,"drop_result",words,s.Receipt.Id) ||
            (s.Witness!=0 ? result.WitnessRecord is not {} w || !ChoiceReceipt(w,s.Witness,s.Minute,"drop_witness",words,result.Observation.Id) : result.WitnessRecord!=null) ||
            (separateCatcher ? result.CatcherRecord is not {} c || !ChoiceReceipt(c,holder,s.Minute,"drop_catch",words,(result.WitnessRecord??result.Observation).Id) : result.CatcherRecord!=null) ||
            step.Reading==null || step.Reading.Receipt!=result.Observation || step.Reading.Value!=(holder==0 ? ms : (int?)null))
            throw new InvalidDataException("Invalid chosen release observation.");
    }
}
