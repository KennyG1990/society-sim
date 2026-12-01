namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void ValidateInquiryTrip(FamilyFieldTrip trip, CityChild child)
    {
        if (PeerSchool is not {} school || trip.Invitation.Tick<school.Opened || !trip.Testing ||
            trip.Invitation.Summary!=$"I offered to accompany resident {child.Id} to test a reading at our ward bench." ||
            trip.Accepted.Summary!="I chose to test my prediction on the ward bench.")
            throw new InvalidDataException("Invalid child investigation or consent.");
        var notes=school.Pupils.GetValueOrDefault(child.Id);
        bool valid;
        if (trip.Inquiry=="unaided")
        {
            var room=Academia!.Wards[trip.Ward];
            valid=trip.Arrived<0 ? trip.Paper==0 && trip.Source==0 :
                room.Log.LastOrDefault(r=>r.Plan.Role=="review" && Passed(r) && r.Finished<trip.Arrived) is {} reading &&
                reading.Plan.Paper==trip.Paper && reading.Receipt.Id==trip.Source && reading.Plan.Setting!=trip.Setting;
        }
        else if (notes?.First is {} first && first.Trip.Prediction!=first.Measured && first.Trip.Paper==trip.Paper &&
                 first.Trip.Ward==trip.Ward && first.Learner.Tick/DayMinutes<trip.Invitation.Tick/DayMinutes)
        {
            valid=trip.Inquiry switch {
                "retry" => trip.Source==first.Learner.Id && trip.Setting==(first.Trip.Setting+9)%BenchExpressions.Cases,
                "independent" => notes.Retry is {} retry && trip.Source==retry.Learner.Id &&
                    retry.Learner.Tick/DayMinutes<trip.Invitation.Tick/DayMinutes &&
                    (notes.Lesson==null || notes.Lesson.Learner.Tick>trip.Invitation.Tick) &&
                    trip.Setting==(first.Trip.Setting+2)%BenchExpressions.Cases,
                "application" => notes.Lesson is {} l && trip.Source==l.Learner.Id &&
                    l.Learner.Tick/DayMinutes<trip.Invitation.Tick/DayMinutes &&
                    trip.Setting==(first.Trip.Setting+(notes.Independent==null ? 2 : 3))%BenchExpressions.Cases,
                _=>false
            };
        }
        else valid=false;
        if (!valid || trip.Prediction!=(trip.Arrived<0 ? (int?)null : ChildForecast(trip)))
            throw new InvalidDataException("Child forecast lacks its own earlier reading or heard explanation.");
    }

    private void VerifyPeerSchool()
    {
        if (PeerSchool is not {} school) return;
        if (FamilyField is not {Outings:true} field || school.Opened<field.Opened || school.Opened>tick || school.Share && !school.FamilyTeaching)
            throw new InvalidDataException("Invalid school opening.");

        bool Visit(StudyVisit v,CityChild c,ChildInquiry p)
        {
            if (p.Question is not {} q || p.First==null || q.Shop!=v.Shop || v.Child!=c.Id ||
                v.Actor<1 || v.Actor>residents.Length || v.Arrival.Tick<q.Posted.Tick || v.Arrival.Tick>tick ||
                v.Until!=v.Arrival.Tick+CounterMinutes || v.Arrival.Id<=v.QuestionSeen.Id ||
                v.QuestionSeen.Id<q.Posted.Id || v.QuestionSeen.ResidentId!=c.Id || v.QuestionSeen.Kind!="child_question" ||
                v.QuestionSeen.Summary!=QuestionText(p.First,v.Shop) || v.Arrival.Tick<v.QuestionSeen.Tick ||
                v.Arrival.Tick-v.QuestionSeen.Tick>=QuestionLifetime ||
                !ValidTrailEvent(v.Arrival,v.Actor,"study_counter",v.Arrival.Tick)) return false;
            return v.Tutor ? c.Parent!=v.Actor && c.OtherParent!=v.Actor && v.Arrival.Tick>q.Posted.Tick &&
                TeacherSource(p.First,v.Actor,v.Arrival.Tick)?.Id==v.Source :
                (c.Parent==v.Actor || c.OtherParent==v.Actor) && v.Source==v.QuestionSeen.Id;
        }
        bool Session(PeerSession m,CityChild c,ChildInquiry p) =>
            m.Family.Child==m.Teacher.Child && !m.Family.Tutor && m.Teacher.Tutor && Visit(m.Family,c,p) && Visit(m.Teacher,c,p) &&
            m.Start==Math.Max(m.Family.Arrival.Tick,m.Teacher.Arrival.Tick) && m.End==Math.Min(m.Family.Until,m.Teacher.Until) &&
            m.End-m.Start>=MinimumTeachingMinutes;
        foreach (var (id,p) in school.Pupils)
        {
            if (BornResident(id) is not {} child || !field.Pupils.ContainsKey(id) || p.First?.Trip.Inquiry!="unaided" ||
                p.Retry!=null && p.Retry.Trip.Inquiry!="retry" || p.Applied!=null && p.Applied.Trip.Inquiry!="application" ||
                p.Independent!=null && p.Independent.Trip.Inquiry!="independent" ||
                !school.Share && (p.Question!=null || p.Pending!=null || p.Lesson!=null) ||
                p.Renewal is {} renewal && (p.Question==null || renewal.Tick-p.Question.Posted.Tick<QuestionLifetime ||
                    renewal.Tick>tick || renewal.Id<=p.Question.Posted.Id || renewal.Id>eventId || renewal.ResidentId!=id ||
                    renewal.Summary!=p.Question.Posted.Summary || renewal.Kind!="child_question") ||
                p.Question is {} q && ((uint)q.Shop>=ShopCount || q.Posted.ResidentId!=id || q.Posted.Kind!="child_question" ||
                    q.Posted.Id<=p.First.Learner.Id || q.Posted.Id>eventId || q.Posted.Tick<p.First.Learner.Tick || q.Posted.Tick>tick ||
                    q.Posted.Summary!=QuestionText(p.First,q.Shop) || p.First.Trip.Prediction==p.First.Measured))
                throw new InvalidDataException("Invalid pupil history or shop question.");
            if (p.Pending is {} session && (p.Lesson!=null || !Session(session,child,p) || session.End<=tick ||
                school.Waiting.GetValueOrDefault(session.Family.Actor)!=session.Family ||
                school.Waiting.GetValueOrDefault(session.Teacher.Actor)!=session.Teacher))
                throw new InvalidDataException("Peer lesson lacks two concurrent appointments.");
            if (p.FamilyStops<0 || (p.FamilyStops>0)!=(p.FirstFamilyStop!=null) ||
                p.TeacherStops<0 || (p.TeacherStops>0)!=(p.FirstTeacherStop!=null) ||
                p.FirstFamilyStop is {} family && (family.Tutor || !Visit(family,child,p)) ||
                p.FirstTeacherStop is {} tutor && (!tutor.Tutor || !Visit(tutor,child,p)))
                throw new InvalidDataException("Invalid observations at the study counter.");
            if (p.Lesson is {} lesson && (!Session(lesson.Session,child,p) || lesson.Learner.ResidentId!=id ||
                lesson.Learner.Kind!="neighbor_lesson" || lesson.Learner.Summary!=PeerLessonText(p.First,lesson.Session.Teacher.Actor) ||
                lesson.Learner.Tick!=lesson.Session.End || lesson.Learner.Tick>tick ||
                lesson.Learner.Id<=Math.Max(lesson.Session.Family.Arrival.Id,lesson.Session.Teacher.Arrival.Id) ||
                lesson.Teacher.Id!=lesson.Learner.Id+1 || lesson.Guardian.Id!=lesson.Teacher.Id+1 ||
                !ValidTrailEvent(lesson.Teacher,lesson.Session.Teacher.Actor,"neighbor_teaching",lesson.Session.End) ||
                !ValidTrailEvent(lesson.Guardian,lesson.Session.Family.Actor,"neighbor_witness",lesson.Session.End)))
                throw new InvalidDataException("Peer lesson lacks a teacher, witness or completion.");
        }
        var occupied=new HashSet<(int,bool)>();
        foreach (var (id,v) in school.Waiting)
            if (id!=v.Actor || !occupied.Add((v.Child,v.Tutor)) || BornResident(v.Child) is not {} child || !school.Pupils.TryGetValue(v.Child,out var pupil) ||
                !Visit(v,child,pupil) || v.Until<=tick || Town.NextDue[id-1]!=v.Until || Town.Activity[id-1]!=PeerCounterActivity ||
                residents[id-1].Place!=shops[v.Shop] || Town.HeldWage[id-1]!=0 || !v.Tutor && child.With!=id)
                throw new InvalidDataException("School contact lost its shop or resident's time.");
    }
}
