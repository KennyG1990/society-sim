namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private void CheckDrops()
    {
        if (Physics?.Drops is not {} rig) return;
        if (Academia == null || rig.Wards.Length != DistrictCount || rig.OffsetMs is < 0 or >= 60000 || rig.SoftSupports && Physics.Gravity != 10)
            throw new InvalidDataException("Invalid timing rig profile.");

        if (rig.Inquiry != null)
        {
            CheckChoiceStudies(rig);
            return;
        }
        bool Person(int id) => (uint)(id-1) < residents.Length;
        bool Receipt(CityEvent? e, int id, int when, string kind, string words) =>
            e is {} record && Person(id) && record.ResidentId == id && record.Tick == when && record.Kind == kind &&
            record.Id > 0 && record.Id <= residents[id-1].LastEventId && record.Summary == words;
        for (int ward = 0; ward < rig.Wards.Length; ward++)
        {
            var t = rig.Wards[ward];
            if (t == null) continue;
            var s = t.Release;
            var source = Academia.Wards[ward].Log.Find(r => r.Receipt.Id == s.BenchReceipt && r.Plan.Paper == s.Paper &&
                r.Plan.Actor == s.Observer && r.Plan.Role == "review" && Passed(r) && r.Finished < s.Minute);
            if (source == null || s.Minute > tick || s.HeightMm != DropHeightMm ||
                s.Witness != 0 && (!Person(s.Witness) || s.Witness == s.Observer))
                throw new InvalidDataException("Invalid timed drop source or observer.");
            var expected = DropMotion.Compare(source, s.HeightMm);
            if (expected.Length < 2 || !expected.SequenceEqual(s.Alternatives) ||
                !Receipt(s.Receipt, s.Observer, s.Minute, "drop_release", ForecastWords(s.Paper, s.HeightMm, expected)) ||
                s.Receipt.Id <= source.Receipt.Id || t.ImpactMs != DropMotion.Impact(s.HeightMm, Physics.Gravity))
                throw new InvalidDataException("Invalid timed drop forecast or trajectory.");
            if (t.Outcome == null)
            {
                if (s.Minute != tick || t.ImpactMs <= rig.OffsetMs || t.Filed != null || !AtRig(s.Observer,ward) || s.Witness != 0 && !AtRig(s.Witness,ward))
                    throw new InvalidDataException("Invalid airborne drop or witness.");
                (airborneWards ??= []).Add(ward);
                continue;
            }
            var e = t.Outcome;
            var inferred = e.Holder == 0 ? DropMotion.Infer(s,e.ElapsedMs) : null;
            bool validStop = e.Holder == 0 ? e.ElapsedMs == t.ImpactMs : Person(e.Holder) && e.ElapsedMs >= 0 &&
                e.ElapsedMs < t.ImpactMs && Reachable(DropMotion.Height(s.HeightMm,Physics.Gravity,e.ElapsedMs));
            string seen = OutcomeWords(ward,e.ElapsedMs,e.Holder,null);
            bool extraCatcher = e.Holder > 0 && e.Holder != s.Observer && e.Holder != s.Witness;
            if (!validStop || s.Minute == tick && e.ElapsedMs > rig.OffsetMs || e.Inferred != inferred || e.Observation.Id <= s.Receipt.Id ||
                !Receipt(e.Observation,s.Observer,s.Minute,"drop_result",OutcomeWords(ward,e.ElapsedMs,e.Holder,inferred)) ||
                (s.Witness == 0 ? e.WitnessRecord != null : !Receipt(e.WitnessRecord,s.Witness,s.Minute,"drop_witness",seen) ||
                    e.WitnessRecord!.Value.Id <= e.Observation.Id) ||
                (extraCatcher ? !Receipt(e.CatcherRecord,e.Holder,s.Minute,"drop_catch",seen) ||
                    e.CatcherRecord!.Value.Id <= (e.WitnessRecord ?? e.Observation).Id : e.CatcherRecord != null) ||
                t.Filed is {} f && (f.Tick <= s.Minute || f.Tick > tick || f.Id <= e.Observation.Id ||
                    !Receipt(f,s.Observer,f.Tick,"drop_filed",$"I filed my timed drop result for paper {s.Paper} at the ward shelf.")))
                throw new InvalidDataException("Invalid timed drop outcome or witness account.");
        }
    }
}
