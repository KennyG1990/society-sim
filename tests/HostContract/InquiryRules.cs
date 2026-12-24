#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: limits, saves and everything else that has to hold while people find out.</summary>
internal static partial class InquiryContract
{
    private static void SameWhenReopened(string directory)
    {
        foreach (var (encoding, host, fold) in new (string?, bool, bool)[] { (null, true, false), ("br1", false, false), ("br2", false, false), ("br2", true, false), ("br2", false, true), ("br2", true, true) })
            {
                // Everything that can be folded is folded as early as possible.
                var folding = fold ? new CompactionPolicy(1, 1, 1) { RetainHabitatChanges = 1, RetainNeedDeltas = 1, RetainSettledOrders = 1, RetainSettledHazards = 1, RetainSustainedEvents = 1 } : null;
                Town New(string? slot) => new(4, 20, new(1, 6, 12), people: 2, slot: slot, encoding: encoding, host: host, compaction: folding);
                using var steady = New(null).Run(260);
                using var reopened = New(Path.Combine(directory, $"reopened-{encoding}-{host}-{fold}.sim"));
                reopened.Reopens = true;
                reopened.Run(260);
                Require(steady.Book() is { Failures.Length: >= 0, Remedies.Length: > 1, Last: not null }, "Setup: there must be something to save.");
                Require(steady.Story() == reopened.Story(), $"Reopening at every tick must change nothing ({encoding ?? "plain"}, {(host ? "host" : "engine")}).");
            }
    }

    // The shelf fills by itself, so the game doesn't have to do anything between two calls.
    private static void SameForAnyClock()
    {
        string Minds(int step, int budget = 7)
        {
            using var town = new Town(6, 10, Usual, people: 3) { After = null };
            town.Game.SupplyTarget(new(town.Shelf, "meal", 1, 2) { RegenUnits = 2, RegenIntervalTicks = 40, RegenCap = 4 });
            long batch = 0;
            for (long to = step; to <= 600; to += step)
                while (!town.Game.AdvanceAutonomy(new(to, budget, ++batch)).CaughtUp) { }
            Require(town.People.Select((_, i) => town.Book(i)!).All(b => b.Waits.Sum(w => w.Better) + b.Remedies.Sum(r => r.Better) > 0), "Setup: they must see that the shelf fills.");
            return JsonSerializer.Serialize(town.People.Select((_, i) => town.Mind(i)));
        }
        string once = Minds(600);
        foreach (int step in new[] { 1, 3, 50 }) Require(Minds(step) == once, $"The clock must not matter (steps of {step}).");
        foreach (int budget in new[] { 1, 16, 512 })
            foreach (int step in new[] { 1, 600 }) Require(Minds(step, budget) == once, $"It must not matter how much is done per call (steps of {step}, {budget} at a time).");
    }

    private static void TheLimitsHold()
    {
        using var town = new Town(2, 8, new(1, 7, 12));
        while (town.Tick < 1_500)
        {
            town.Run(town.Tick + 1);
            if (town.Book() is { } b)
                Require(b.Remedies.Length <= 7 && b.Failures.Length <= 7 && b.Waits.Length <= 7 && b.Questions.Length <= 8, $"Too many findings at tick {town.Tick}.");
        }
        Require(Remedy(town.Book(), town.Carry, "short:meal") is { Better: >= 5 }, "What was proven most often must stay.");
        Require(town.Starving(700) < 10, "A few findings are enough for two steps.");
        // Of two with the same evidence, the newer one stays.
        var kept = town.Book()!.Remedies.Where(r => r.Better > 0).OrderBy(r => r.Better + r.Same).Last();
        Require(town.Game.SetInquiry(new(2, 1, 12)), "A lower limit must apply.");
        Require(town.Book() is { Remedies.Length: 1, Waits.Length: <= 1, Failures.Length: <= 1 } less && less.Remedies[0] == kept, "Of what helped, the finding with the most evidence stays.");
        Require(town.Game.SetInquiry(new(3, 64, 12)) && town.Book()!.Remedies.Length == 1, "A higher limit brings nothing back.");
        town.Run(3_000);
        Require(town.Book()!.Remedies.All(r => r.Better + r.Same <= 16) && town.Book()!.Failures.All(f => f.FailedWith + f.WorkedWith + f.FailedWithout + f.WorkedWithout <= 64) &&
            town.Book()!.Waits.All(w => w.Better <= 64 && w.Ticks <= 16 * 12), "Counts must stay small, so newer experience matters.");
    }

    private static void TheSetting()
    {
        using var town = new Town(1);
        string before = JsonSerializer.Serialize(town.Game.ReadBehavior(new()));
        void Refused(InquiryRule? rule)
        {
            try { town.Game.SetInquiry(rule!); }
            catch (ArgumentException)
            {
                Require(JsonSerializer.Serialize(town.Game.ReadBehavior(new())) == before, $"A refused {rule} changed something.");
                return;
            }
            throw new Exception($"Expected {rule} to be refused.");
        }
        void RefusedWork()
        {
            try { town.Game.DefineAction(new("tidy", 1, "dirt", 1, 1, [new("rest", -1)])); }
            catch (ArgumentException ex) when (ex.Message.Contains("positive effect", StringComparison.Ordinal)) { return; }
            throw new Exception("Without the setting an action must be good for something.");
        }
        Refused(null);
        foreach (var bad in new InquiryRule[] { new(0, 8, 8), new(2, 8, 8), new(1, 0, 8), new(1, 65, 8), new(1, -1, 8), new(1, 8, 0), new(1, 8, -1), new(1, 8, 1_000_001) }) Refused(bad);
        RefusedWork();
        Require(before.Contains("inquiry", StringComparison.OrdinalIgnoreCase) == (town.Game.ReadBehavior(new()).Inquiry != null) || town.Game.ReadBehavior(new()).Inquiry == null, "Nothing is set yet.");
        Require(town.Game.SetInquiry(new(1, 64, 1_000_000)) && !town.Game.SetInquiry(new(1, 64, 1_000_000)), "The same setting twice changes nothing.");
        before = JsonSerializer.Serialize(town.Game.ReadBehavior(new()));
        Refused(new(1, 8, 8));
        Refused(new(3, 8, 8));
        Require(town.Game.ReadBehavior(new()).Inquiry == new InquiryRule(1, 64, 1_000_000), "The setting must be readable.");
        Require(town.Game.DefineAction(new("tidy", 1, "dirt", 1, 1, [new("rest", -1)])).Applied, "With the setting an action can be good for nothing they feel.");
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior") is { InquiryVersion: 1 } module && module.Operations.Contains("setInquiry"), "Hosts must be able to see that it's there.");
    }

    // A world that never asked for it keeps its saves as they were.
    private static void OffIsOff(string directory)
    {
        string slot = Path.Combine(directory, "off.sim");
        using (var town = new Town(5, slot: slot, host: true))
        {
            town.Works = (t, what) => what != t.Eat || t.Tick > 40;
            town.Run(300);
            Require(town.Done.Any(d => !d.Ok) && town.Book() == null, "Setup: something must have failed, and nobody may wonder why.");
            town.Game.Save();
        }
        string text = SaveEdits.Read(slot).ToJsonString();
        Require(!text.Contains("\"inquiry\"", StringComparison.Ordinal) && !text.Contains("\"noticed\"", StringComparison.Ordinal), "A save must not mention what isn't used.");
    }

    // They lack what an action asks for, and the game gives it to whoever applies.
    private static void TheyFindOutWhatTheyLack()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            using var game = EngineSession.Connect(new(1, $"permit-{seed}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            game.SetInquiry(Usual);
            game.DefineNeed(new("food", 100, 1));
            foreach (string r in new[] { "meal", "form", "dirt" }) game.DefineResource(new(r, 1_000_000));
            game.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 50)], RequiredTag: "permit"));
            string apply = seed % 2 == 0 ? "a" : "z", sweep = seed % 2 == 0 ? "z" : "a";
            game.DefineAction(new(apply, 1, "form", 1, 1, [new("food", -1)]));
            game.DefineAction(new(sweep, 1, "dirt", 1, 1, [new("food", -1)]));
            foreach (var (target, resource) in new[] { ("kitchen", "meal"), ("desk", "form"), ("broom", "dirt") }) game.SupplyTarget(new(target, resource, 1_000_000, 1));
            game.SetupAutonomy(new([new("home", ["office", "canteen"], []), new("office", ["home"], ["desk", "broom"]), new("canteen", ["home"], ["kitchen"])]));
            string who = $"ann{seed}";
            game.BindActor(new(who, who, "person"));
            game.AddNeed(new(who, "food", 70));
            game.EnrollActor(new(who, "home"));
            long batch = 0;
            int applied = 0, ate = 0, hungry = 0;
            long revision = 1;
            for (long t = 1; t <= 900; t++)
            {
                // After a while the permit runs out.
                if (t == 500) game.BindActor(new(who, who, "person", ExpectedRevision: revision++));
                for (bool more = true; more;)
                {
                    var now = game.AdvanceAutonomy(new(t, 64, ++batch));
                    more = !now.CaughtUp;
                    foreach (var e in now.Events.Where(e => e.Kind == "completed"))
                    {
                        if (e.Step?.ActionId == "eat") ate++;
                        if (e.Step?.ActionId != apply) continue;
                        applied++;
                        if (!game.ResolveActor(new(ActorId: who))!.Tags.Contains("permit")) game.BindActor(new(who, who, "person", Tags: ["permit"], ExpectedRevision: revision++));
                    }
                }
                if (t > 200 && game.ReadBehavior(new(who)).Levels!.Single().Level == 0) hungry++;
            }
            Require(ate >= 8 && applied is >= 2 and <= 6 && hungry < 40, $"They must find out how to get a permit, twice (seed {seed}): applied {applied}, ate {ate}, {hungry} ticks without food.");
            Require(Remedy(game.ReadAutonomy(new(who)).Actor!.Inquiry, apply, "without:permit") is { Better: >= 2 }, $"They must know what got them the permit (seed {seed}).");
        }
    }

    // Trying things out has to leave time for a job that is worth more.
    private static void GuessesLeaveTimeForTheJob()
    {
        for (int seed = 1; seed <= 6; seed++)
        {
            using var town = new Town(seed, 20, Usual);
            string who = town.People[0];
            var usual = town.After!;
            town.Game.SetCommitment(new(who, "job", "boss", 1, town.Pile, 30, 34, 100, TargetId: town.Stones, Period: 40));
            town.Run(1_190);
            var shifts = Enumerable.Range(0, 29).Select(i => 30L + 40 * i).ToList();
            int missed = shifts.Count(s => !town.Done.Any(d => d.What == town.Pile && d.Tick > s && d.Tick <= s + 4));
            Require(missed == 0, $"They missed {missed} of {shifts.Count} shifts (seed {seed}).");
            Require(town.Times(town.Carry) > 3 && town.Starving(500) < 5, $"They must still find out how to fill the shelf (seed {seed}): {town.Starving(500):0.0}% without food.");
        }
    }

    private static void NobodyTriesThingsInDanger()
    {
        for (int seed = 1; seed <= 4; seed++)
        {
            foreach (bool danger in new[] { false, true })
            {
                using var town = new Town(seed, rule: Usual);
                while (town.Times(town.Carry) < 1 && town.Tick < 600) town.Run(town.Tick + 1);
                Require(town.Mind().Sightings.Any(s => s.SiteId == town.Field), $"Setup: they must know the field (seed {seed}).");
                long from = town.Tick;
                if (danger) town.Game.ReportHazard(new("storm", "site", 100, "storm", from, from + 2_000, 1, "sky", [town.Field], true));
                town.Run(from + 600);
                Require(town.Times(town.Harvest, from) > 0 == !danger, $"They must {(danger ? "stay out of the storm" : "find the second step")} (seed {seed}).");
            }
        }
    }

    // What counts is how it was when they did it, not when the game says how it went.
    private static void LateOutcomesKnowHowItWas()
    {
        using var town = new Town(1, rule: Usual, meals: 100, host: true);
        string who = town.People[0];
        town.Mark(town.Shop, "cold", true);
        long batch = 0;
        string? late = null;
        for (long t = 1; t <= 200 && late == null; t++)
            for (bool more = true; more;)
            {
                more = !town.Game.AdvanceAutonomy(new(t, 64, ++batch)).CaughtUp;
                if (town.Mind() is not { Waiting: true, Step: { } step }) continue;
                more = true;
                bool eats = step.ActionId == town.Eat;
                town.Game.RespondAutonomy(new(who, step.Token, true) { OutcomePending = eats ? true : null });
                if (!eats) continue;
                late = step.Token;
                break;
            }
        Require(late != null && town.Mind().Delayed!.Pending.Single().Noticed is { } noticed && noticed.Contains("tag:cold") && town.Book()?.Failures is null or [], "Setup: the outcome must be open.");
        town.Mark(town.Shop, "cold", false);
        town.Game.ReportActionOutcome(new(who, late!, town.Game.ReadAutonomy(new()).Tick, false));
        Require(town.Book()!.Failures.Any(f => f is { Condition: "tag:cold", FailedWith: 1 } && f.ActionId == town.Eat), "It was cold when they ate.");
    }

    // Before they start they note what they expect, and later how it went. The host can read both, and which need it's for.
    private static void TheHostSeesWhy()
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            using var town = new Town(seed, rule: Usual);
            var seen = new List<string>();
            (string Action, string Condition, int Expected)? started = null;
            while (town.Tick < 900)
            {
                town.Run(town.Tick + 1);
                var mind = town.Mind();
                if (started is { } was && mind.Step == null && mind.LastResult is { Kind: "completed" } done && done.Tick == town.Tick)
                {
                    var open = mind.Inquiry!.Questions.Where(q => q.Trial is { Aside: null } t && t.ActionId == was.Action && q.Condition == was.Condition).ToArray();
                    Require(open.All(q => q.Trial!.DoneAt is not null && q.Trial.ExpectedBps == was.Expected), $"What they expected must stay as it was (seed {seed}).");
                    started = null;
                }
                if (mind.Choice is not { Reason: "trial" or "remedy" or "check" } choice || choice.Tick != town.Tick || mind.Step is not { } step) continue;
                seen.Add(choice.Reason);
                Require(choice.GoalId is "short:meal" or "short:crate" && choice.Value > 0, $"The host must see what they do something about, not {choice}.");
                Require(step.Attribution is { PrimaryKind: "need", PrimaryId: "food" }, $"In the end it's for food, not for {step.Attribution?.PrimaryId} (seed {seed}).");
                if (choice.Reason == "check") continue;
                var question = mind.Inquiry!.Questions[0];
                string action = step.ActionId ?? step.NextAction!;
                Require(question.Condition == choice.GoalId && question.Trial is { DoneAt: null, Aside: null } trial && trial.ActionId == action && trial.ChosenAt <= town.Tick, $"What they try must be noted before they start (seed {seed}).");
                var known = mind.Inquiry.Remedies.SingleOrDefault(r => r.ActionId == action && r.Condition == question.Condition && r.Elsewhere == question.Trial!.Elsewhere);
                Require(question.Trial!.ExpectedBps == 10_000 * ((known?.Better ?? 0) + 1) / ((known?.Better ?? 0) + (known?.Same ?? 0) + 2), $"What they expect follows from what they counted (seed {seed}).");
                Require(choice.Reason == "remedy" == (known?.Better > 0), $"Only what has helped before is a remedy (seed {seed}).");
                if (step.ActionId != null) started = (action, question.Condition, question.Trial.ExpectedBps);
            }
            Require(seen.Contains("trial") && seen.Contains("remedy") && town.Book()!.Last is { Better: true } last && last.ActionId == town.Carry && last.ExpectedBps > 5_000,
                $"The host must see trials, remedies and how the last one went (seed {seed}): {string.Join(" ", seen.Distinct())}, {town.Book()!.Last}.");
        }
    }

    private static void TheHostGetsCopies()
    {
        using var town = new Town(7, 8, Usual).Run(500);
        string before = JsonSerializer.Serialize(town.Book());
        var book = town.Book()!;
        Require(book.Questions.Length + book.Remedies.Length + book.Waits.Length > 3, "Setup: there must be something to change.");
        Array.Clear(book.Questions);
        Array.Clear(book.Failures);
        Array.Clear(book.Remedies);
        Array.Clear(book.Waits);
        Require(JsonSerializer.Serialize(town.Book()) == before, "Whatever the host does with it, people keep their own.");
    }

    private static void WhoLeavesStopsWondering()
    {
        using var town = new Town(8, rule: Usual, host: true).Run(200);
        string who = town.People[0];
        while (town.Mind().Step != null) town.Run(town.Tick + 1);
        Require(town.Book() is { Remedies.Length: > 0 }, "Setup: they must have found something out.");
        Require(town.Game.RetireActor(new(town.Manifest.World, "gone", who, 1, 0, town.Tick, "left")), "Setup: they must be able to leave.");
        Require(town.Book() == null, "Whoever has left wonders about nothing.");
    }

    // Every checksum is recomputed, so each edit reaches the check it was made for.
    private static int DamagedSaves(string directory)
    {
        string slot = Path.Combine(directory, "damaged.sim");
        var town = new Town(9, 8, new(1, 8, 12), slot: slot, host: true);
        town.Works = (t, what) => what != t.Eat || t.Tick % 5 != 0;
        town.Mark(town.Shop, "cold", true);
        bool Ready(InquiryState? b) => b is { Failures.Length: > 1, Remedies.Length: > 1, Waits.Length: > 0, Last: not null } && b.Questions.Any(q => q.Trial?.DoneAt != null && q.Condition.StartsWith("short:", StringComparison.Ordinal)) && town.Tick > 300;
        while (!Ready(town.Book()) && town.Tick < 3_000) town.Run(town.Tick + 1);
        Require(Ready(town.Book()), "Setup: every kind of finding must be there.");
        int question = Array.FindIndex(town.Book()!.Questions, q => q.Trial?.DoneAt != null && q.Condition.StartsWith("short:", StringComparison.Ordinal));
        var manifest = town.Manifest;
        long now = town.Tick;
        string eat = town.Eat;
        town.Game.Save();
        town.Dispose();
        int n = 0;
        void Refuse(string reason, Action<JsonObject> edit)
        {
            n++;
            SaveEdits.Refuse(manifest, slot, reason, save => edit(save["behavior"]!["autonomy"]!["minds"]![0]!["inquiry"]!.AsObject()));
        }
        void Setting(Action<JsonObject> edit)
        {
            n++;
            SaveEdits.Refuse(manifest, slot, "Invalid inquiry revision or limits.", save => edit(save["behavior"]!["inquiry"]!.AsObject()));
        }
        Setting(r => r["revision"] = 0);
        Setting(r => r["maxFindings"] = 0);
        Setting(r => r["maxFindings"] = 65);
        Setting(r => r["withinTicks"] = 0);
        n++;
        SaveEdits.Refuse(manifest, slot, "positive effect", save => save["behavior"]!.AsObject().Remove("inquiry"));

        JsonObject Q(JsonObject b) => b["questions"]![question]!.AsObject();
        JsonObject T(JsonObject b) => Q(b)["trial"]!.AsObject();
        JsonNode Copy(JsonNode? node) => node!.DeepClone();
        const string BadQuestion = "Invalid saved question.", BadTrial = "Invalid saved trial.", Limits = "Invalid saved inquiry limits.";
        Refuse(Limits, b => { var many = b["questions"]!.AsArray(); while (many.Count < 9) many.Add(Copy(many[question])); });
        Refuse(BadQuestion, b => b["questions"]!.AsArray().Add(Copy(b["questions"]![question])));
        n++;
        SaveEdits.Refuse(manifest, slot, BadQuestion, save =>
        {
            // There's enough of it, so there's nothing to wonder about.
            var mind = save["behavior"]!["autonomy"]!["minds"]![0]!;
            var q = mind["inquiry"]!["questions"]![question]!;
            foreach (var t in mind["sightings"]!.AsArray().SelectMany(s => s!["targets"]!.AsArray()).Where(t => "short:" + (string)t!["resourceId"]! == (string)q["condition"]!)) t!["available"] = (int)q["needed"]!;
            q["seen"] = (int)q["needed"]!;
        });
        foreach (var (field, value) in new (string, JsonNode?)[] { ("condition", "short:gold"), ("condition", "tag:wet"), ("condition", "short:"), ("condition", "low:food"), ("condition", "meal"),
            ("siteId", "nowhere"), ("siteId", null), ("needed", 0), ("needed", 1_000_001), ("seen", 7_777), ("seen", -1),
            ("seenAt", now + 1), ("seenAt", -1), ("since", now + 1), ("since", -1) })
            try { Refuse(BadQuestion, b => Q(b)[field] = value?.DeepClone()); }
            catch (Exception ex) { throw new Exception($"{field} = {value}: {ex.Message}", ex); }
        foreach (var (field, value) in new (string, JsonNode?)[] { ("actionId", "fly"), ("targetId", "nothing"), ("expectedBps", 0), ("expectedBps", 10_000), ("chosenAt", now + 1), ("chosenAt", -1),
            ("elsewhere", false), ("doneAt", now + 1), ("doneAt", 0), ("doneAt", null), ("seenAt", null), ("seenAt", -1) })
            Refuse(BadTrial, b => T(b)[field] = value?.DeepClone());
        Refuse(BadTrial, b => (T(b)["doneAt"], T(b)["seenAt"]) = ((long)T(b)["chosenAt"]! - 1, 0));
        // Once there's enough, there's nothing to wonder about. And nobody tries something before they wonder about it.
        Refuse(BadQuestion, b => Q(b)["seen"] = Copy(Q(b)["needed"]));
        Refuse(BadTrial, b => Q(b)["since"] = (long)T(b)["chosenAt"]! + 1);
        // It can't have helped elsewhere before they did it.
        Refuse(BadTrial, b => { foreach (string field in new[] { "doneAt", "seenAt", "aside" }) T(b).Remove(field); T(b)["helped"] = false; });
        // Whatever they lack is with them everywhere. So a remedy for that can't be elsewhere.
        foreach (bool elsewhere in new[] { false, true })
        {
            void Lack(JsonObject b)
            {
                var trial = Copy(Q(b)["trial"]).AsObject();
                trial.Remove("elsewhere");
                if (elsewhere) trial["elsewhere"] = true;
                trial["seenAt"] = 0;
                var questions = b["questions"]!.AsArray();
                while (questions.Count > 7) questions.RemoveAt(7);
                questions.Add(new JsonObject { ["condition"] = "without:pass", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = now, ["since"] = 0, ["trial"] = trial });
            }
            if (elsewhere) Refuse(BadTrial, Lack);
            else SaveEdits.Open(manifest, slot, save => Lack(save["behavior"]!["autonomy"]!["minds"]![0]!["inquiry"]!.AsObject()), _ => { });
        }

        const string BadFailure = "Invalid saved failure finding.", BadRemedy = "Invalid saved remedy finding.", BadWait = "Invalid saved wait finding.", BadResult = "Invalid saved trial result.";
        // The list may be full already.
        void More(JsonObject b, string list, JsonNode row)
        {
            var rows = b[list]!.AsArray();
            if (rows.Count > 1) rows.RemoveAt(rows.Count - 1);
            rows.Add(row);
        }
        JsonObject Row(JsonObject b, string list) => b[list]![0]!.AsObject();
        void Rows(string list, string reason, params (string, JsonNode?)[] edits)
        {
            foreach (var (field, value) in edits) Refuse(reason, b => Row(b, list)[field] = value?.DeepClone());
            Refuse(reason, b => More(b, list, Copy(b[list]![0])));
            Refuse(Limits, b => { var many = b[list]!.AsArray(); while (many.Count < 9) many.Add(Copy(many[0])); });
        }
        Rows("failures", BadFailure, ("actionId", "fly"), ("condition", "short:meal"), ("condition", "low:gold"), ("condition", "tag:"), ("failedWith", -1), ("workedWith", -1), ("failedWithout", -1),
            ("workedWithout", -1), ("failedWith", 65), ("workedWithout", 65), ("tick", now + 1), ("tick", -1));
        Refuse(BadFailure, b => { foreach (string f in new[] { "failedWith", "workedWith", "failedWithout", "workedWithout" }) Row(b, "failures")[f] = 0; });
        Refuse(BadFailure, b => { Row(b, "failures")["failedWith"] = int.MaxValue; Row(b, "failures")["workedWith"] = int.MaxValue; Row(b, "failures")["failedWithout"] = 2; });
        Rows("remedies", BadRemedy, ("actionId", "fly"), ("condition", "low:food"), ("condition", "short:gold"), ("better", -1), ("same", -1), ("better", 17), ("same", 17), ("tick", now + 1), ("elsewhere", false), ("ticks", -1), ("ticks", 65 * now));
        // What they lack themselves is the same everywhere.
        foreach (bool elsewhere in new[] { true, false })
        {
            void Pass(JsonObject b)
            {
                var row = new JsonObject { ["actionId"] = eat, ["condition"] = "without:pass", ["better"] = 0, ["same"] = 1, ["ticks"] = 0, ["tick"] = 1 };
                if (elsewhere) row["elsewhere"] = true;
                More(b, "remedies", row);
            }
            if (elsewhere) Refuse(BadRemedy, Pass);
            else SaveEdits.Open(manifest, slot, save => Pass(save["behavior"]!["autonomy"]!["minds"]![0]!["inquiry"]!.AsObject()), _ => { });
        }
        Refuse(BadRemedy, b => { Row(b, "remedies")["better"] = 0; Row(b, "remedies")["same"] = 0; });
        Refuse(BadRemedy, b => More(b, "remedies", new JsonObject { ["condition"] = "tag:cold", ["better"] = 1, ["same"] = 0, ["ticks"] = 0, ["tick"] = 1 }));
        Refuse(BadRemedy, b => More(b, "remedies", new JsonObject { ["condition"] = "short:corn", ["better"] = 1, ["same"] = 0, ["ticks"] = 0, ["tick"] = 1, ["elsewhere"] = true }));
        Refuse(BadRemedy, b => More(b, "remedies", new JsonObject { ["condition"] = "short:corn", ["better"] = 1, ["same"] = 0, ["ticks"] = 1, ["tick"] = 1 }));
        Refuse(BadRemedy, b => More(b, "remedies", new JsonObject { ["actionId"] = eat, ["condition"] = "short:corn", ["better"] = 1, ["same"] = 2, ["ticks"] = 3, ["tick"] = 2 }));
        Refuse(BadWait, b => (Row(b, "waits")["better"], Row(b, "waits")["ticks"]) = (0, 0));
        Rows("waits", BadWait, ("condition", "low:food"), ("condition", "gold"), ("better", -1), ("better", 65), ("ticks", -1), ("ticks", 16_000_001), ("tick", now + 1));
        foreach (var (field, value) in new (string, JsonNode?)[] { ("actionId", "fly"), ("targetId", "nothing"), ("condition", "low:food"), ("expectedBps", 0), ("expectedBps", 10_000), ("tick", now + 1) })
            Refuse(BadResult, b => b["last"]!.AsObject()[field] = value?.DeepClone());
        n++;
        SaveEdits.Refuse(manifest, slot, Limits, save => { save["behavior"]!.AsObject().Remove("inquiry"); foreach (var a in save["behavior"]!["definitions"]!["actions"]!.AsArray()) a!["effects"]![0]!["delta"] = 1; });
        return n;
    }
}
