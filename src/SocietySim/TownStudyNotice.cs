namespace Brickward.CombinedLoad;

public sealed record StudyNotice(int Founder, int Paper, int At, int StartHour, int[] Requests, long Practice, CityEvent Receipt);

public sealed partial class CitySimulation
{
    private const int MeetingHours = 3;

    private static bool MeetingWindow(StudyNotice notice, int when) =>
        when/DayMinutes > notice.At/DayMinutes && when%DayMinutes/60/MeetingHours == notice.StartHour/MeetingHours;

    private static string InvitationText(int paper,int hour) =>
        $"I posted a standing invitation at the ward shelf to practise paper {paper}, from {hour:00}:00 to {hour+MeetingHours:00}:00.";

    private static int[] OpenRequests(AcademyWard w,int paper,int when) =>
        w.Requests.Where(pair=>pair.Value<when && MistakeBefore(w,pair.Key,paper,pair.Value) &&
            !w.Lessons.Any(l=>l.Class.Paper==paper && l.Class.Pupil==pair.Key && l.Class.End<when))
            .Select(pair=>pair.Key).ToArray();

    private static int RequestedHour(AcademyWard w,int[] demand) =>
        demand.GroupBy(id=>w.Requests[id]%DayMinutes/60/MeetingHours).OrderByDescending(g=>g.Count())
            .ThenBy(g=>g.Key).First().Key*MeetingHours;

    private bool VisitStudyNotice(AcademyWard w,int ward,int visitor,SciencePaper paper,BenchRun review)
    {
        if (w.Notice is {} notice)
            return notice.Paper==paper.Number && MeetingWindow(notice,tick) &&
                TryClass(w,ward,visitor,paper,review,notice.Receipt.Id);
        // Someone who has used the technique may spend this visit organizing future meetings.
        var proof=AppliedEvidence(w,visitor,paper.Number,tick-1);
        if (proof==null || DailyDraw(visitor-1,tick/DayMinutes,8243)>=Math.Clamp(SharingPreference(visitor-1),5,90)) return false;
        var demand=OpenRequests(w,paper.Number,tick);
        if (demand.Length<2) return false;
        int hour=RequestedHour(w,demand);
        var receipt=AcademicReceipt(visitor,"study_notice",InvitationText(paper.Number,hour));
        w.Notice=new(visitor,paper.Number,tick,hour,demand,proof.Receipt.Id,receipt);
        w.OccupiedUntil[visitor]=Town.NextDue[visitor-1];
        return true;
    }

    private static bool ValidStudyNotice(AcademyWard w,StudyNotice n)
    {
        var demand=OpenRequests(w,n.Paper,n.At);
        return demand.Length>=2 && demand.SequenceEqual(n.Requests) && RequestedHour(w,demand)==n.StartHour &&
            n.Receipt.Summary==InvitationText(n.Paper,n.StartHour) && AppliedEvidence(w,n.Founder,n.Paper,n.At-1)?.Receipt.Id==n.Practice;
    }
}
