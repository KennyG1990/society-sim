namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    public void AllowBenchPractice(string mode)
    {
        if (mode != "personal" || Academia is not {SelfDirected:true, Teaching:true} academy || hasPartialAdvance)
            throw new ArgumentException("Choose --bench-practice personal in a settled town with voluntary instruction.");
        academy.PracticeOpened ??= tick;
    }

    private BenchPlan? PlanPersonalTrial(AcademyWard ward, int district, int actor, int at)
    {
        if (Academia?.PracticeOpened is not int opened || opened > at) return null;
        foreach (var attended in ward.Lessons)
        {
            var lesson = attended.Class;
            if (lesson.Pupil != actor || lesson.End / DayMinutes >= at / DayMinutes) continue;
            if (ward.Log.Any(r => r.Plan.Actor == actor && r.Plan.Paper == lesson.Paper &&
                r.Plan.Role == "application" && r.Finished < at)) continue;
            if (ward.PersonalTrials?.Any(r => r.Plan.Actor == actor && r.Plan.Paper == lesson.Paper && r.Finished < at) == true)
                continue;
            var readings = FiledData(district,at);
            if (readings.Select(r => r.Setting).Distinct().Count() != BenchExpressions.Cases) return null;
            // Sample a setup this pupil has never tried. Only the two controls enter the choice.
            var personal = readings.Where(r => r.Actor == actor).Select(r => r.Setting).ToHashSet();
            if (ward.PersonalTrials != null)
                personal.UnionWith(ward.PersonalTrials.Where(r => r.Plan.Actor == actor && r.Finished < at).Select(r => r.Plan.Setting));
            int offset = (int)(SocialDraw(actor,district,at,8581) % BenchExpressions.Cases);
            for (int step=0; step<BenchExpressions.Cases; step++)
            {
                int setting=(offset+step)%BenchExpressions.Cases;
                if (personal.Contains(setting)) continue;
                var paper = ward.Papers.Single(p => p.Number == lesson.Paper);
                return new(actor,"practice",paper.Number,setting,at,BenchExpressions.Lookup(paper.Model).Values[setting],
                    BenchExpressions.Lookup(paper.Rival).Values[setting]);
            }
        }
        return null;
    }
}
