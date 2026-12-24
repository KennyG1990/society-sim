#nullable enable

using SocietySim.Hosting;

/// <summary>A danger on the way changes while they wait. Whoever has something to be on time for notices at once (#458).</summary>
internal static partial class DangerOnTheWayContract
{
    private const string Yard = Row + " home-yard:1";

    /// <summary>The host changes the danger. The mud in the yard stays, so there's always some danger left.</summary>
    private static void Turn(Land land, string change)
    {
        string[] where = change == "moved" ? ["yard"] : [land.Danger];
        Require(land.Game.ReportHazard(new("fire", "site", change == "smaller" ? 1 : 100, "fire", land.Now, null, 2, "watch", where, change != "over")), $"Setup: {change}.");
    }

    // People decide at least every 16 ticks. Whatever they were doing when the danger changes, they set off in the same tick.
    private static void CalledOff(string root)
    {
        foreach (string danger in new[] { "hall", "attic" })
            foreach (string change in new[] { "over", "smaller", "moved" })
                foreach (string name in new[] { "order", "delivery", "ticket", "loan" })
                    for (int after = 17; after < 33; after += 3)
                    {
                        using var land = new Land(Path.Combine(root, $"off-{danger}-{change}-{name}-{after}.sim"), Yard, execution: "host") { Danger = danger };
                        land.Learn("hall", "attic", "yard");
                        long from = land.Now;
                        Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", from, null, 1, "watch", [danger])), "Setup: danger.");
                        Require(land.Game.ReportHazard(new("mud", "site", 100, "mud", from, null, 1, "watch", ["yard"])), "Setup: more danger.");
                        Reasons.Single(r => r.Name == name).Give(land);
                        land.To(from + after);
                        Require(land.Log.All(e => e.Step == null || e.ActorId != Me), $"They wait. {name}, {danger}: {land}");
                        Turn(land, change);
                        land.To(from + after + 20);
                        string at = $"{name}, danger at the {danger}, {change} after {after}: {land}";
                        Require(land.Log.FirstOrDefault(e => e.Step != null && e.ActorId == Me) is { } first && first.Tick == from + after && first.Step!.Destination == "hall", $"They set off at once. {at}");
                        Require(Reasons.Single(r => r.Name == name).Reached(land), $"They get there. {at}");
                    }
    }

    // The job is two ticks away and has to start when it opens. They sleep when the danger changes, and only have as much time as it takes.
    private static void BeforeAJobOpens(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
            for (int after = 1; after < 34; after += 2)
            {
                foreach (string change in new[] { "over", "smaller", "moved" })
                {
                    using var land = new Land(Path.Combine(root, $"ahead-{execution}-{change}-{after}.sim"), Yard, execution: execution);
                    land.Learn("hall", "attic", "yard");
                    long from = land.Now;
                    Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", from, null, 1, "watch", ["hall"])), "Setup: danger.");
                    land.Commit("job", 50, "attic", ticks: 2, wait: after + 2);
                    land.To(from + after);
                    Require(land.Log.All(e => e.Step == null), $"They wait. {land}");
                    Turn(land, change);
                    land.To(from + after + 20);
                    Require(land.Done("job") == from + after + 2, $"{change} after {after}: they are on time. {land}");
                }
                // The other way round: now the lane is the only way worth it, and it takes six ticks.
                using var detour = new Land(Path.Combine(root, $"detour-{execution}-{after}.sim"), Row + " home-lane:3 lane-attic:3", execution: execution);
                detour.Learn("hall", "attic", "lane");
                long now = detour.Now;
                detour.Commit("job", 50, "attic", ticks: 2, wait: after + 6);
                detour.To(now + after);
                Require(detour.Log.All(e => e.Step == null), $"They wait. {detour}");
                Require(detour.Game.ReportHazard(new("fire", "site", 100, "fire", detour.Now, null, 1, "watch", ["hall"])), "Setup: danger.");
                detour.To(now + after + 20);
                Require(detour.Done("job") == now + after + 6 && !detour.Did("arrived", "hall"), $"A detour after {after}: they are on time. {detour}");
            }
    }

    // Danger comes from a place they don't know or goes there, covers everything or stops doing so, or is at a place they were only told about.
    private static void FromAfar(string root)
    {
        const string Map = Row + " home-yard:1 yard-cave:1 cave-den:1", Lane = " home-lane:3 lane-attic:3";
        foreach (string execution in new[] { "sim", "host" })
            foreach (var (before, now) in new[] { ("den", "hall"), ("den", "sky"), ("", "sky"), ("hall", "den"), ("sky", "den"), ("sky", ""), ("attic", "den"), ("attic", "") })
                for (int after = 1; after < 34; after += 4)
                {
                    // It takes two ticks through the hall. If they have to go through the lane, it takes six.
                    int way = now is "hall" or "sky" ? 6 : 2;
                    using var land = new Land(Path.Combine(root, $"afar-{execution}-{before}-{now}-{after}.sim"), way == 6 ? Map + Lane : Map, execution: execution);
                    // Everywhere but in the hall they are safe from a storm.
                    if (before == "sky" || now == "sky")
                        foreach (string place in way == 6 ? new[] { "home", "lane", "attic" } : ["home", "attic"]) land.Change("shelter", place);
                    bool told = before == "attic";
                    land.Learn(told ? ["hall"] : way == 6 ? ["hall", "lane", "attic"] : ["hall", "attic"]);
                    long from = land.Now;
                    int revision = 0;
                    void Danger(string where, bool active = true) =>
                        Require(land.Game.ReportHazard(where == "sky" ? new("fire", "global", 100, "fire", land.Now, null, ++revision, "watch", null, active)
                            : new("fire", "site", 100, "fire", land.Now, null, ++revision, "watch", [where], active)), $"Setup: danger at {where}.");
                    if (before != "") Danger(before);
                    land.Commit("job", 50, "attic", ticks: 2, wait: after + way, lead: told);
                    land.To(from + after);
                    Require(land.Log.All(e => e.Step == null), $"They wait. {before} to {now} after {after}: {land}");
                    Danger(now == "" ? before : now, now != "");
                    land.To(from + after + 20);
                    Require(land.Done("job") == from + after + way, $"{before} to {now} after {after}: they are on time. {land}");
                }
    }

    // The danger ends by itself, but not when they thought: they fell asleep before the host gave it another end. Then nobody reports that it's over.
    private static void AnotherEnd(string root)
    {
        foreach (string danger in new[] { "hall", "attic", "sky" })
            foreach (int? end in new int?[] { null, 500, 40 })
                foreach (string name in new[] { "order", "delivery", "ticket", "loan", "job" })
                    for (int after = 17; after < 33; after += 3)
                        foreach (int left in new[] { 3, 25 })
                        {
                            using var land = new Land(Path.Combine(root, $"end-{danger}-{end}-{name}-{after}-{left}.sim"), Row, execution: "host") { Danger = danger == "sky" ? "hall" : danger };
                            if (danger == "sky") land.Change("shelter", "home");
                            land.Learn("hall", "attic");
                            long from = land.Now;
                            void Fire(int revision, long? until) => Require(land.Game.ReportHazard(danger == "sky" ? new("fire", "global", 100, "fire", land.Now, until, revision, "watch")
                                : new("fire", "site", 100, "fire", land.Now, until, revision, "watch", [danger])), "Setup: danger.");
                            Fire(1, from + end);
                            if (name == "job") land.Commit("job", 50, "attic", ticks: 2, wait: after + left + 2);
                            else Reasons.Single(r => r.Name == name).Give(land);
                            land.To(from + after);
                            Fire(2, land.Now + left);
                            land.To(from + after + left);
                            string at = $"{name}, danger at the {danger} until {end}, after {after} only {left} more: {land}";
                            Require(land.Log.All(e => e.Step == null || e.ActorId != Me || e.Tick == from + after + left), $"They wait. {at}");
                            land.To(from + after + left + 20);
                            Require(land.Log.FirstOrDefault(e => e.Step != null && e.ActorId == Me) is { } first && first.Tick == from + after + left && first.Step!.Destination == "hall", $"They set off when it's over. {at}");
                            Require(name == "job" ? land.Done("job") == from + after + left + 2 : Reasons.Single(r => r.Name == name).Reached(land), $"They get there. {at}");
                        }
    }

    // The danger was over and comes back just as it was. Now the lane is the only way worth it, and it takes six ticks.
    private static void BackAgain(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
            foreach (bool cleared in new[] { false, true })
                foreach (long? until in new long?[] { null, 100 })
                    for (int after = 6; after < 34; after += 2)
                    {
                        using var land = new Land(Path.Combine(root, $"back-{execution}-{cleared}-{until}-{after}.sim"), Row + " home-lane:3 lane-attic:3", execution: execution);
                        land.Learn("hall", "attic", "lane");
                        long from = land.Now;
                        int revision = 0;
                        void Fire(long? end, bool active = true) => Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, land.Now + end, ++revision, "watch", ["hall"], active)), "Setup: danger.");
                        Fire(cleared ? null : 5);
                        land.Commit("job", 50, "attic", ticks: 2, wait: after + 6);
                        land.To(from + 5);
                        if (cleared) Fire(null, false);
                        land.To(from + after);
                        Require(land.Log.All(e => e.Step == null), $"They wait. {land}");
                        Fire(until);
                        land.To(from + after + 20);
                        Require(land.Done("job") == from + after + 6 && !land.Did("arrived", "hall"), $"{execution}, {(cleared ? "cleared" : "ran out")}, back after {after}: they are on time. {land}");
                    }
    }

    // There's danger wherever they could go, so they stay, although there's danger at home, too. Then that one moves to a place they don't know.
    private static void HomeAgain(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
            foreach (int after in new[] { 3, 8, 13, 18, 23, 28, 33 })
            {
                using var land = new Land(Path.Combine(root, $"home-{execution}-{after}.sim"), Row + " home-yard:1 attic-den:1", execution: execution);
                long from = land.Now;
                Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", from, null, 1, "watch", ["home"])), "Setup: danger.");
                Require(land.Game.ReportHazard(new("mud", "site", 100, "mud", from, null, 1, "watch", ["hall", "yard"])), "Setup: more danger.");
                land.Commit("job", 50, "home", ticks: after + 2);
                land.To(from + after);
                Require(land.Log.All(e => e.Step == null), $"They stay. {land}");
                Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, null, 2, "watch", ["den"])), "Setup: danger elsewhere.");
                land.To(from + after + 20);
                Require(land.Log.FirstOrDefault(e => e.Step != null)?.Tick == from + after && land.Done("job") != null, $"{execution}, after {after}: they start at once. {land}");
            }
    }

    // Danger gets them up from a nap, and the host hasn't said yet that they're up. When the danger changes meanwhile, nobody tells them again.
    private static void GettingUp(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            (int? Told, bool Done) Up(string what)
            {
                using var land = new Land(Path.Combine(root, $"up-{execution}-{what}.sim".Replace(' ', '-')), Row, execution: execution);
                land.Learn("hall", "attic");
                Nap(land);
                long from = land.Now, asleep = 0;
                int slept = 0, left = 0;
                int? told = null;
                land.Commit("job", 100, "home", ticks: 60, wait: 30);
                for (int i = 1; i <= 110; i++)
                {
                    land.To(from + i);
                    var nap = land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault();
                    void Say(string phase) => land.Game.ReportSustainedActivity(new("danger", $"{phase}-{i}", Me, nap!.OccurrenceId, "nap", phase, land.Now, slept));
                    if (nap?.State == "entering") { (slept, left) = (0, 12); Say("entered"); asleep = land.Now; }
                    else if (nap?.State == "occupied") { slept = (int)(land.Now - asleep); Say("occupied"); }
                    else if (nap?.State == "releasing" && left-- == 0)
                    {
                        Say("released");
                        told ??= land.Log.Count(e => e.Kind == "sustainedRelease" && e.Tick > from);
                    }
                    if (i == 14 || what != "once" && told == null && nap?.State == "releasing")
                        Require(land.Game.ReportHazard(new("fire", "site", 90 + i % 2, "fire", land.Now, what == "running out" && i > 14 ? land.Now + 1 : null, i, "watch", ["attic"])), "Setup: danger.");
                }
                return (told, land.Done("job") != null);
            }
            var once = Up("once");
            Require(once is { Told: 1, Done: true }, $"Setup: told once, and the job gets done: {once}.");
            foreach (string what in new[] { "changing", "running out" }) Require(Up(what) is var now && now == once, $"{execution}, {what}: {now} instead of {once}.");
        }
    }

    // They don't decide again for a danger that stays the same or that isn't anywhere they know, or if they have nothing to be late for.
    private static void NothingNew(string root)
    {
        int Decisions(string what, bool job, Action<Land, int>? report, bool ticket = false)
        {
            using var land = new Land(Path.Combine(root, $"same-{what}-{job}.sim".Replace(' ', '-')), Yard + " yard-cave:1 cave-den:1", execution: "host");
            land.Learn("hall", "attic");
            long from = land.Now;
            Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", from, null, 1, "watch", ["hall"])), "Setup: danger.");
            if (job) land.Commit("job", 50, "attic", ticks: 2, wait: 200);
            if (ticket)
            {
                Ticket(land);
                Require(land.Game.CancelShortageOrder(new("ticket", "guild", land.Now, "not needed")), "Setup: nobody needs it any more.");
            }
            for (int i = 1; i <= 60; i++)
            {
                land.To(from + i);
                report?.Invoke(land, i);
            }
            Require(land.Log.All(e => e.Step == null), $"They wait. {what}: {land}");
            return land.Log.Count(e => e.ActorId == Me && e.Kind == "idle");
        }
        void Fire(Land land, int i, int severity) => Require(land.Game.ReportHazard(new("fire", "site", severity, "fire", land.Now, null, 1 + i, "watch", ["hall"])), "Setup: the fire again.");
        foreach (bool job in new[] { false, true })
        {
            int quiet = Decisions("quiet", job, null);
            Require(quiet < 20, $"They sleep: {quiet} decisions in 60 ticks.");
            Require(Decisions("again", job, (land, i) => Fire(land, i, 100)) == quiet, "The same danger, reported again.");
            Require(Decisions("far away", job, (land, i) => land.Game.ReportHazard(new("mud", "site", 1 + i % 100, "mud", land.Now, null, i, "watch", ["den"]))) == quiet, "A danger at a place they don't know.");
            int changing = Decisions("changing", job, (land, i) => Fire(land, i, 100 - i % 2));
            Require(job ? changing >= 60 : changing == quiet, $"A danger that changes all the time, with a job: {job}. {changing} decisions, {quiet} without.");
            if (!job) Require(Decisions("ticket", job, (land, i) => Fire(land, i, 100 - i % 2), ticket: true) == Decisions("ticket quiet", job, null, ticket: true), "A ticket nobody can take any more.");
        }
    }
}
