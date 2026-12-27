#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SocietySim.Hosting;

/// <summary>Full lists of entitlements and outside permissions forget what ended longest ago, so a world can keep reporting them (#361).</summary>
internal static class PermissionRolloverContract
{
    private const int MaxRights = 4_096, MaxFences = 65_536;
    private const string FullRights = "The limit 'entitlements' is reached: 4096.", FullFences = "The limit 'externalObservations' is reached: 65536.",
        Stale = "Stale tick, invalid revision or mismatched owner metadata.", NextRevision = "Use the next observation revision. Reconnect requires fresh evidence.",
        BadExpiry = "Invalid saved permission expiry.";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "permits", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    private static EngineSession Start(string slot, string? encoding = null)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        game.DefineNeed(new("pay", 100, 1));
        game.DefineNeed(new("access", 100, 1));
        game.DefineResource(new("slot", 1_000_000));
        game.DefineResource(new("bed", 2));
        game.DefineAction(new("shift", 1, "slot", 1, 1, [new("pay", 5)]) { AgreementOnly = true, Family = "work" });
        game.DefineAction(new("useLab", 1, "slot", 1, 1, [new("access", 5)]) { AgreementOnly = true, Family = "study" });
        game.DefineAction(new("rest", 1, "bed", 2, 6, [new("access", 60)]));
        game.SupplyTarget(new("bay", "slot", 1_000_000, 1));
        game.SupplyTarget(new("cot", "bed", 1, 1));
        game.SetupAutonomy(new([new("home", [], ["bay", "cot"])], Execution: "host"));
        foreach (string who in new[] { "ada", "bob" })
        {
            game.BindActor(new(who, who, "worker"));
            game.AddNeed(new(who, "pay", 40));
            game.AddNeed(new(who, "access", 40));
            game.EnrollActor(new(who, "home"));
        }
        game.BindActor(new("outside", "guest", "visitor"));
        return game;
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding = null)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(Manifest(encoding), slot);
    }

    private static long Now(EngineSession game) => game.ReadAutonomy(new()).Tick;
    private static PendingStep? StepOf(EngineSession game, string actor = "ada") => game.ReadAutonomy(new(actor)).Actor!.Step;

    // Every step that comes due fails, so the actors stay free.
    private static void To(EngineSession game, long tick)
    {
        while (Now(game) < tick)
        {
            foreach (string who in new[] { "ada", "bob" })
                if (StepOf(game, who) is { ActionId: not null } step && step.DueTick <= Now(game)) game.RespondAutonomy(new(who, step.Token, false));
            game.AdvanceAutonomy(new(Now(game) + 1, 512, game.ReadAutonomy(new()).Batch + 1));
        }
    }

    private static EntitlementReport Right(string id, long tick, long until, long revision = 1) =>
        new("permits", id, "office", revision, tick, until, true, SiteId: "home", TargetId: "bay");

    /// <summary>An offer of access that names some entitlements, with an optional duty.</summary>
    private static Proposal Bundle(string id, long now, long expires, long until, string[] names, long? duty = null, string actor = "ada", long right = 1) =>
        new(id, 1, actor, actor == "ada" ? "bob" : "ada", "office", expires, [new("t")
        {
            Duties = duty is long at ? [new("d", "shift", 1, "bay", at, at + 1)] : null,
            Rights = [.. names.Select((name, i) => new LinkedRight($"r{i}", name, now, now + right, false, "useLab", 1, "bay"))],
            ValidUntil = until
        }]);

    private static void Agree(EngineSession game, Proposal offer)
    {
        Require(game.SubmitOffer(offer), $"Setup: {offer.ProposalId} was not submitted.");
        var answer = game.ConsiderOffer(new(offer.ProposalId, 1, offer.ActorId, "office"));
        Require(answer.Token != null && game.AuthorizeOffer(new(offer.ProposalId, 1, offer.ActorId, "office", answer.TermId!, answer.Token, true)),
            $"Setup: {offer.ProposalId} was not agreed ({answer.Decision}, {answer.Reason}).");
    }

    private static OfferPermit Permit(string id, long now, long expires, long revision = 1, bool permitted = true) =>
        new("permits", new(id, 1, "ada", "guest", "office", expires, [new("t", "shift", 1, "bay", now, expires + 1)]) { IdentityRevision = 1 },
            revision, now, Math.Min(expires, now + 2), permitted);

    private static string Answer(Func<bool> call)
    {
        try { return call() ? "applied" : "repeat"; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException) { return ex.Message; }
    }

    private static string[] Rights(EngineSession game, char first = '\0') =>
        [.. game.EntitlementStatus(new()).Entitlements.Select(e => e.Report.EntitlementId).Where(id => first == '\0' || id[0] == first)];

    private static bool Held(EngineSession game, string id, string actor = "ada") => Answer(() => game.OfferStatus(new(id, 1, actor, "office")) != null) == "applied";

    private static JsonObject Autonomy(string slot) =>
        JsonNode.Parse(RuntimeLongevityContract.ExtractJsonPayload(slot))!["behavior"]!["autonomy"]!.AsObject();

    // Reads the few records that aren't filler straight from the text, because parsing a full list takes long.
    private static JsonObject[] Fences(string slot) =>
        [.. Regex.Matches(RuntimeLongevityContract.ExtractJsonPayload(slot), """\{"kind":"(?:offer|reach)","scope":"(?!live)[^{}]*\}""").Select(m => JsonNode.Parse(m.Value)!.AsObject())];

    /// <summary>Fills the list of outside permissions in the save, apart from a few places.</summary>
    private static void FillFences(string slot, string? encoding, int places, long? expires = 1_000_000)
    {
        RuntimeLongevityContract.WriteTamperedCheckpoint(slot, encoding, slot, save =>
        {
            var autonomy = save["behavior"]!["autonomy"]!.AsObject();
            var fences = autonomy["fences"]?.AsArray() ?? [];
            for (int i = 0, count = MaxFences - places - fences.Count; i < count; i++)
            {
                var row = new JsonObject { ["kind"] = "offer", ["scope"] = $"live{i:D5}", ["other"] = "guest", ["revision"] = 1, ["digest"] = new string('0', 64) };
                if (expires is long end) row["expires"] = end;
                fences.Add(row);
            }
            autonomy["fences"] = fences.DeepClone();
        });
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("long run", LongRun), ("rights in use", RightsInUse), ("last duties", LastDuties), ("busy actor", BusyActor), ("no right ended", NoRightEnded),
        ("any revision", AnyRevision), ("permissions", Permissions), ("no permission ended", NoPermissionEnded), ("retired actor", RetiredActor),
        ("older saves", OlderSaves), ("edited saves", EditedSaves), ("reopened", Reopened)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: PermissionRollover (#361) entitlements and outside permissions can be reported forever, and nothing in use is forgotten.");
    }

    private static void LongRun(string root)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"permits-long-{encoding ?? "plain"}.sim");
            var game = Start(slot, encoding);
            var sizes = new List<long>();
            try
            {
                for (int tick = 0, made = 0; tick < 13; tick++)
                {
                    To(game, tick);
                    for (int i = 0; i < 1_000; i++, made++) Require(game.ReportEntitlement(Right($"right{made:D6}", tick, tick + 1)), $"Report {made} must be taken.");
                    if (tick is not (5 or 8 or 12)) continue;
                    game = Reopen(game, slot, encoding);
                    sizes.Add(new FileInfo(slot).Length);
                    Require(Rights(game).SequenceEqual(Enumerable.Range(made - MaxRights, MaxRights).Select(i => $"right{i:D6}")), $"Tick {tick}: the newest {MaxRights} must be kept.");
                }
                Require(sizes.Max() < sizes.Min() * 1.02, $"The save must stop growing: {string.Join(", ", sizes)} bytes.");
            }
            finally { game.Dispose(); }
        }
    }

    private static void RightsInUse(string root)
    {
        string slot = Path.Combine(root, "permits-use.sim");
        var game = Start(slot);
        try
        {
            foreach (var (id, until) in new[] { ("a-open", 2L), ("b-done", 2L), ("c-both", 3L), ("d-free", 4L), ("e-none", 5L), ("f-mix", 1L) }) Require(game.ReportEntitlement(Right(id, 0, until)), "Setup.");
            Agree(game, Bundle("signed", 0, 1, 50, ["a-open"]));                 // In force until 50.
            Require(game.SubmitOffer(Bundle("ended1", 0, 3, 6, ["b-done", "c-both"])), "Setup.");
            Require(game.SubmitOffer(Bundle("ended2", 0, 4, 6, ["b-done"], actor: "bob")), "Setup.");
            Require(game.SubmitOffer(Bundle("ended3", 0, 3, 6, ["f-mix"])), "Setup.");
            // The last one names f-mix only in its second option.
            var later = Bundle("later", 0, 9, 12, ["c-both"], actor: "bob");
            Require(game.SubmitOffer(later with { Terms = [later.Terms[0], Bundle("x", 0, 9, 12, ["f-mix"]).Terms[0] with { TermId = "u" }] }), "Setup.");
            for (int i = 0; i < MaxRights - 6; i++) Require(game.ReportEntitlement(Right($"z{i:D5}", 0, 90)), "Setup.");
            To(game, 7);
            string[] Left() => [.. Rights(game).Where(id => id[1] == '-')];
            void Next(int number, string left, string offers)
            {
                Require(game.ReportEntitlement(Right($"n{number}", Now(game), 90)), $"Report {number} must be taken.");
                game = Reopen(game, slot);
                string held = string.Join(" ", new[] { ("signed", "ada"), ("ended1", "ada"), ("ended2", "bob"), ("ended3", "ada"), ("later", "bob") }.Where(o => Held(game, o.Item1, o.Item2)).Select(o => o.Item1));
                Require(string.Join(" ", Left()) == left && held == offers, $"After report {number}: rights {string.Join(" ", Left())}, offers {held}.");
            }
            LimitProbe.Room(game, "entitlements", 3);
            // Those nobody names go first, though they ended last. Then one with both offers that name it.
            Next(1, "a-open b-done c-both e-none f-mix", "signed ended1 ended2 ended3 later");
            Next(2, "a-open b-done c-both f-mix", "signed ended1 ended2 ended3 later");
            Next(3, "a-open c-both f-mix", "signed ended3 later");
            LimitProbe.Room(game, "entitlements", 0);
            Require(Answer(() => game.ReportEntitlement(Right("n4", 7, 90))) == FullRights, "Rights named by an open offer or an agreement in force must stay.");
            To(game, 9);
            LimitProbe.Room(game, "entitlements", 0);
            Require(Answer(() => game.ReportEntitlement(Right("n4", 9, 90))) == FullRights, "An offer that ends in this tick must keep its rights.");
            To(game, 10);
            LimitProbe.Room(game, "entitlements", 2);
            Next(4, "a-open c-both", "signed");
            Next(5, "a-open", "signed");
            LimitProbe.Room(game, "entitlements", 0);
            To(game, 51);
            LimitProbe.Room(game, "entitlements", 1);
            Next(6, "", "");
        }
        finally { game.Dispose(); }
    }

    // Two agreements can hold an actor's last two duties. Neither is the last one alone, but both would go together.
    private static void LastDuties(string root)
    {
        string slot = Path.Combine(root, "permits-last.sim");
        var game = Start(slot);
        try
        {
            foreach (string id in new[] { "a-pair", "b-bob" }) Require(game.ReportEntitlement(Right(id, 0, id == "a-pair" ? 3 : 4)), "Setup.");
            Agree(game, Bundle("one", 0, 1, 6, ["a-pair"], duty: 3));
            Agree(game, Bundle("two", 0, 1, 6, ["a-pair"], duty: 5));
            Require(game.SubmitOffer(Bundle("spare", 0, 2, 6, ["b-bob"], actor: "bob")), "Setup.");
            for (int i = 0; i < MaxRights - 2; i++) Require(game.ReportEntitlement(Right($"z{i:D5}", 0, 90)), "Setup.");
            To(game, 9);
            Require(game.ReadAutonomy(new("ada")).Actor!.Goals?.Length == 2, "Setup: ada must have two duties.");
            game = Reopen(game, slot);
            LimitProbe.Room(game, "entitlements", 2);
            Require(game.ReportEntitlement(Right("n1", 9, 90)) && Rights(game, 'a').Length == 1 && Rights(game, 'b').Length == 0 && Held(game, "one") && Held(game, "two"),
                "An entitlement that takes an actor's last duties must go after the others.");
            LimitProbe.Room(game, "entitlements", 1);
            Require(game.ReportEntitlement(Right("n2", 9, 90)) && Rights(game, 'a').Length == 0 && !Held(game, "one") && !Held(game, "two") &&
                game.ReadAutonomy(new("ada")).Actor!.Goals == null, "It must go when no other can, with both agreements and duties.");
            game = Reopen(game, slot);
            LimitProbe.Room(game, "entitlements", 0);
            Require(Answer(() => game.ReportEntitlement(Right("n3", 9, 90))) == FullRights, "Nothing else has ended.");
        }
        finally { game.Dispose(); }
    }

    private static void BusyActor(string root)
    {
        string slot = Path.Combine(root, "permits-busy.sim");
        var game = Start(slot);
        try
        {
            Require(game.ReportEntitlement(Right("a-pair", 0, 3)), "Setup.");
            Agree(game, Bundle("one", 0, 1, 6, ["a-pair"], duty: 3));
            Agree(game, Bundle("two", 0, 1, 6, ["a-pair"], duty: 5));
            for (int i = 0; i < MaxRights - 1; i++) Require(game.ReportEntitlement(Right($"z{i:D5}", 0, 90)), "Setup.");
            To(game, 8);
            game.SupplyTarget(new("cot", "bed", 1, 2));
            while (StepOf(game)?.ActionId != "rest")
            {
                Require(Now(game) < 60, "Setup: ada must take an ordinary step.");
                To(game, Now(game) + 1);
            }
            Require(StepOf(game)!.RightProposalId == null, "Setup: an ordinary step.");
            for (int pass = 0; pass < 2; pass++)
            {
                LimitProbe.Room(game, "entitlements", 0);
                Require(Answer(() => game.ReportEntitlement(Right("new", Now(game), 90))) == FullRights && Held(game, "one") && Held(game, "two"),
                    "A busy actor must keep its last duties, also when two agreements share them.");
                game = Reopen(game, slot);
            }
            // A step that has failed leaves the actor free until the clock moves on.
            To(game, StepOf(game)!.DueTick);
            game.RespondAutonomy(new("ada", StepOf(game)!.Token, false));
            Require(StepOf(game) == null, "Setup: ada must be free.");
            LimitProbe.Room(game, "entitlements", 1);
            Require(game.ReportEntitlement(Right("new", Now(game), 90)) && !Held(game, "one") && !Held(game, "two"), "An idle actor's last duties must be free to go.");
            Reopen(game, slot).Dispose();
        }
        finally { game.Dispose(); }
    }

    private static void NoRightEnded(string root)
    {
        string slot = Path.Combine(root, "permits-none.sim");
        using var game = Start(slot);
        for (int i = 0; i < MaxRights; i++) Require(game.ReportEntitlement(Right($"r{i:D5}", 0, i < 2 ? 10 : 90)), "Setup.");
        void Refused(string when)
        {
            game.Save();
            string before = Autonomy(slot).ToJsonString();
            LimitProbe.Room(game, "entitlements", 0);
            Require(Answer(() => game.ReportEntitlement(Right("more", Now(game), 95))) == FullRights, when + " A new entitlement must be refused.");
            Require(Answer(() => game.ReportEntitlement(Right("r00005", 0, 90))) == "repeat", when + " A repeat must still be recognised.");
            game.Save();
            Require(Autonomy(slot).ToJsonString() == before, when + " A refusal must change nothing.");
        }
        Refused("All in force.");
        To(game, 10);
        Refused("Ended in this tick.");
        Require(game.ReportEntitlement(Right("r00000", 10, 80, 2)), "A full list must still take a new revision.");
        To(game, 11);
        Require(Answer(() => game.ReportEntitlement(Right("late", 10, 95))) == Stale && Rights(game).Contains("r00001"), "A report that can't be taken must drop nothing.");
        Require(game.ReportEntitlement(Right("extra", 11, 95)) && !Rights(game).Contains("r00001"), "The ended one must go.");
        Refused("All in force again.");
    }

    private static void AnyRevision(string root)
    {
        string slot = Path.Combine(root, "permits-revision.sim");
        var game = Start(slot);
        try
        {
            Require(game.ReportEntitlement(Right("a", 0, 1)) && game.ReportEntitlement(Right("a", 0, 2, 2)), "Setup.");
            for (int i = 0; i < MaxRights - 1; i++) Require(game.ReportEntitlement(Right($"z{i:D5}", 0, 90)), "Setup.");
            To(game, 3);
            Require(Answer(() => game.ReportEntitlement(Right("a", 0, 2, 2))) == "repeat" && Answer(() => game.ReportEntitlement(Right("a", 3, 9, 4))) == Stale, "A kept entitlement needs its next revision.");
            Require(game.ReportEntitlement(Right("new", 3, 4)) && !Rights(game).Contains("a"), "Setup: a must be dropped.");
            for (int pass = 0; pass < 2; pass++)
            {
                Require(Answer(() => game.ReportEntitlement(Right("a", 0, 1))) == Stale && Answer(() => game.ReportEntitlement(Right("a", 0, 2, 2))) == Stale, "A dropped report must not come back.");
                game = Reopen(game, slot);
            }
            To(game, 5);
            Require(Answer(() => game.ReportEntitlement(Right("a", 5, 9, 0))) == "Invalid entitlement revision or interval.", "Revision 0 stays invalid.");
            Require(game.ReportEntitlement(Right("a", 5, 9, 7)) && Answer(() => game.ReportEntitlement(Right("a", 5, 9, 7))) == "repeat", "A host may carry on with its own count.");
            game = Reopen(game, slot);
            Require(Answer(() => game.ReportEntitlement(Right("a", 5, 8, 7))) == "Conflicting entitlement revision." && Answer(() => game.ReportEntitlement(Right("a", 5, 8, 9))) == Stale &&
                game.ReportEntitlement(Right("a", 5, 8, 8)), "From there on revisions must follow each other.");
        }
        finally { game.Dispose(); }
    }

    private static void Permissions(string root)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            string slot = Path.Combine(root, $"permits-fences-{encoding ?? "plain"}.sim");
            var game = Start(slot, encoding);
            try
            {
                Require(game.PermitOffer(Permit("a", 0, 9)) && game.PermitOffer(Permit("a", 0, 2, 2)) && game.PermitOffer(Permit("b", 0, 2)) && game.PermitOffer(Permit("c", 0, 3)), "Setup.");
                game.Save();
                game.Dispose();
                FillFences(slot, encoding, 0);
                game = EngineSession.Connect(Manifest(encoding), slot);
                To(game, 2);
                LimitProbe.Room(game, "externalObservations", 0);
                Require(Answer(() => game.PermitOffer(Permit("new", 2, 20))) == FullFences, "A permission that ends in this tick must stay.");
                To(game, 4);
                string Left() { game.Save(); return string.Join(" ", Fences(slot).Select(f => $"{f["scope"]}/{f["revision"]}")); }
                Require(Answer(() => game.PermitOffer(Permit("a", 4, 9, 2))) == NextRevision && Answer(() => game.PermitOffer(Permit("n1", 4, 9, 0))) == NextRevision && Left() == "a/2 b/1 c/1",
                    "A refused permission must drop nothing.");
                // The longer of the two permissions for a counts.
                LimitProbe.Room(game, "externalObservations", 2);
                Require(game.PermitOffer(Permit("n1", 4, 20, 6)) && Left() == "a/2 c/1 n1/6", $"b must go first: {Left()}.");
                game = Reopen(game, slot, encoding);
                LimitProbe.Room(game, "externalObservations", 1);
                Require(game.PermitOffer(Permit("n2", 4, 20)) && Left() == "a/2 n1/6 n2/1", $"Then c: {Left()}.");
                LimitProbe.Room(game, "externalObservations", 0);
                Require(Answer(() => game.PermitOffer(Permit("n3", 4, 20))) == FullFences, "The others are in force.");
                Require(Answer(() => game.PermitOffer(Permit("b", 0, 2))) == "Expected live external offer authority.", "A dropped permission must not come back.");
                Require(Answer(() => game.PermitOffer(Permit("n1", 4, 21, 6))) == NextRevision && game.PermitOffer(Permit("n1", 4, 21, 7)), "From there on revisions must follow each other.");
                To(game, 10);
                LimitProbe.Room(game, "externalObservations", 1);
                Require(game.PermitOffer(Permit("b", 10, 20, 3)) && Left() == "b/3 n1/7 n2/1", $"The ID of a dropped permission must be free: {Left()}.");
                var offer = Permit("b", 10, 20).Proposal;
                Require(game.SubmitOffer(offer), "The new permission must work.");
            }
            finally { game.Dispose(); }
        }
    }

    private static void NoPermissionEnded(string root)
    {
        string slot = Path.Combine(root, "permits-full.sim");
        using (var game = Start(slot)) game.Save();
        FillFences(slot, null, 1);
        using (var game = EngineSession.Connect(Manifest(), slot))
        {
            var last = Permit("last", 0, 50);
            Require(game.PermitOffer(last), "The last place must be free.");
            game.Save();
            string before = Autonomy(slot).ToJsonString();
            Require(Answer(() => game.PermitOffer(Permit("extra", 0, 50))) == FullFences && Answer(() => game.PermitOffer(last)) == "repeat", "A full list must refuse a new one and recognise a repeat.");
            game.Save();
            Require(Autonomy(slot).ToJsonString() == before, "A refusal must change nothing.");
            Require(game.PermitOffer(Permit("last", 0, 50, 2, false)), "A full list must still take a withdrawal.");
        }
    }

    // Reach reports stay as long as the actor does. They share the list with offer permissions.
    private static void RetiredActor(string root)
    {
        string slot = Path.Combine(root, "permits-retired.sim");
        var game = Start(slot);
        try
        {
            foreach (string who in new[] { "ada", "bob" })
            {
                game.SetHelpConcern(new(who, "tired", 1, 0, 9_000, 1, "assist", [new("guest", "assist", true) { IdentityRevision = 1 }], NeedId: "pay", Below: 10));
                ContactReach Reach(long revision) => new("permits", who, "guest", 1, revision, 0, 50, "home", "assist", true, true);
                Require(Answer(() => game.ReportReach(Reach(2))) == NextRevision && game.ReportReach(Reach(1)), "The first reach report must be revision 1.");
            }
            // An offer with the ID of the actor must not be mixed up with it.
            Require(game.PermitOffer(Permit("bob", 0, 60)), "Setup.");
            game.Save();
            game.Dispose();
            FillFences(slot, null, 0);
            game = EngineSession.Connect(Manifest(), slot);
            To(game, 3);
            LimitProbe.Room(game, "externalObservations", 0);
            Require(Answer(() => game.PermitOffer(Permit("n1", 3, 20))) == FullFences, "Reach reports of present actors must stay.");
            Require(game.PermitOffer(Permit("bob", 3, 60, 2)), "Setup: a live permission.");
            while (StepOf(game, "bob") is { } step)
            {
                Require(step.ActionId != null && Now(game) < 40, "Setup: bob must become idle.");
                game.RespondAutonomy(new("bob", step.Token, false));
                if (StepOf(game, "bob") != null) To(game, Now(game) + 1);
            }
            long left = Now(game);
            Require(game.RetireActor(new("permits", "gone", "bob", 1, 0, left, "left")), "Setup: bob must leave.");
            LimitProbe.Room(game, "externalObservations", 0);
            Require(Answer(() => game.PermitOffer(Permit("n1", left, 60))) == FullFences, "An actor that leaves in this tick must keep its reports.");
            To(game, left + 1);
            LimitProbe.Room(game, "externalObservations", 1);
            Require(game.PermitOffer(Permit("n1", left + 1, 60)), "The reports of a lost actor must go.");
            game.Save();
            string kept = string.Join(" ", Fences(slot).Select(f => $"{f["kind"]}/{f["scope"]}"));
            Require(kept == "offer/bob offer/n1 reach/ada", $"Only bob's reach must go: {kept}.");
            Require(left > 4 || game.SubmitOffer(Permit("bob", 3, 60).Proposal), "The permission with the same ID must still work.");
            Reopen(game, slot).Dispose();
        }
        finally { game.Dispose(); }
    }

    // Older saves don't say when a permission ends. It counts as ended when the save is opened, unless its offer is still held.
    private static void OlderSaves(string root)
    {
        string slot = Path.Combine(root, "permits-older.sim");
        var game = Start(slot);
        try
        {
            var held = Permit("held", 0, 8);
            Require(game.PermitOffer(held) && game.SubmitOffer(held.Proposal) && game.PermitOffer(Permit("b", 0, 9)) && game.PermitOffer(Permit("c", 0, 1)), "Setup.");
            To(game, 5);
            game.Save();
            game.Dispose();
            RuntimeLongevityContract.WriteTamperedCheckpoint(slot, null, slot, save =>
            {
                foreach (var fence in save["behavior"]!["autonomy"]!["fences"]!.AsArray()) Require(fence!.AsObject().Remove("expires"), "Setup.");
            });
            FillFences(slot, null, 0);
            game = EngineSession.Connect(Manifest(), slot);
            game.Save();
            Require(string.Join(" ", Fences(slot).Select(f => $"{f["scope"]}/{f["expires"]}")) == "b/5 c/5 held/8", "Wrong ends for an older save.");
            LimitProbe.Room(game, "externalObservations", 0);
            Require(Answer(() => game.PermitOffer(Permit("n1", 5, 90))) == FullFences, "They must stay for the tick in which the save is opened.");
            To(game, 6);
            LimitProbe.Room(game, "externalObservations", 2);
            Require(game.PermitOffer(Permit("n1", 6, 90)) && game.PermitOffer(Permit("n2", 6, 90)) && Answer(() => game.PermitOffer(Permit("n3", 6, 90))) == FullFences, "Two must go in the next tick.");
            game = Reopen(game, slot);
            Require(string.Join(" ", Fences(slot).Select(f => f["scope"])) == "held n1 n2", "The permission of a held offer must stay.");
            To(game, 9);
            Require(game.PermitOffer(Permit("n3", 9, 90)), "It must go when the offer has expired.");
        }
        finally { game.Dispose(); }
    }

    private static void EditedSaves(string root)
    {
        string slot = Path.Combine(root, "permits-edit.sim"), edited = slot + ".edited";
        using (var game = Start(slot))
        {
            game.SetHelpConcern(new("ada", "tired", 1, 0, 9_000, 1, "assist", [new("guest", "assist", true) { IdentityRevision = 1 }], NeedId: "pay", Below: 10));
            Require(game.ReportReach(new("permits", "ada", "guest", 1, 1, 0, 50, "home", "assist", true, true)), "Setup: reach.");
            var held = Permit("held", 0, 8);
            Require(game.PermitOffer(held) && game.SubmitOffer(held.Proposal) && game.PermitOffer(Permit("free", 0, 8)), "Setup.");
            game.Save();
        }
        void Try(string what, bool opens, string scope, long? expires)
        {
            RuntimeLongevityContract.WriteTamperedCheckpoint(edited, null, slot, save =>
                save["behavior"]!["autonomy"]!["fences"]!.AsArray().Single(f => (string?)f!["scope"] == scope)!["expires"] = expires);
            string answer = "opened";
            try { EngineSession.Connect(Manifest(), edited).Dispose(); }
            catch (InvalidDataException ex) { answer = ex.Message + " " + ex.InnerException?.Message; }
            Require(opens ? answer == "opened" : answer.Contains(BadExpiry, StringComparison.Ordinal), $"{what}: {answer}");
        }
        Try("A later end", true, "held", 9);
        Try("No end", true, "held", null);
        Try("An end before the held offer's", false, "held", 7);
        Try("An earlier end without an offer", true, "free", 1);
        Try("End 0", false, "free", 0);
        Try("The last possible end", true, "free", 1_000_000_000_000);
        Try("An end past the last tick", false, "free", 1_000_000_000_001);
        Try("An end for a reach report", false, "ada", 9);
    }

    internal static int Seed = 1;
    internal static (int Rights, int Offers, int Permissions, int Refused, int Agreed) Seen;

    // One world runs on, one is reopened all the time, and a separate model says what must be left.
    private static void Reopened(string root)
    {
        var random = new Random(Seed);
        string slotA = Path.Combine(root, "permits-play-a.sim"), slotB = Path.Combine(root, "permits-play-b.sim");
        const int Free = 8;
        using (var game = Start(slotA))
        {
            for (int i = 0; i < MaxRights - Free; i++) Require(game.ReportEntitlement(Right($"z{i:D5}", 0, 1_000_000)), "Setup.");
            game.Save();
        }
        FillFences(slotA, null, Free);
        File.Copy(slotA, slotB, true);
        using var steady = EngineSession.Connect(Manifest(), slotA);
        var reopened = EngineSession.Connect(Manifest(), slotB);
        try
        {
            var rights = new Dictionary<string, (long Until, long Revision)>(StringComparer.Ordinal);
            var offers = new Dictionary<string, (long End, string[] Names, string Actor)>(StringComparer.Ordinal);
            var fences = new Dictionary<string, (long End, long Revision)>(StringComparer.Ordinal);
            int agreed = 0, droppedRights = 0, droppedOffers = 0, droppedFences = 0, refused = 0;
            long tick = 0;
            // The overview must say whether there's room for something new.
            void Space(string limit, bool any)
            {
                foreach (var g in new[] { steady, reopened })
                {
                    var row = LimitProbe.Row(g, limit);
                    Require(row.Used < row.Allowed == any, $"Seed {Seed}, tick {tick}: {row}, but {(any ? "there is" : "there's no")} room.");
                }
            }
            void Both(Func<EngineSession, bool> call, string expected, string what)
            {
                string a = Answer(() => call(steady)), b = Answer(() => call(reopened));
                Require(a == expected && b == expected, $"Seed {Seed}, tick {tick}: {what} gave {a} and {b}, expected {expected}.");
            }
            for (int i = 0; i < 260; i++)
            {
                if (random.Next(3) == 0)
                {
                    tick += random.Next(1, 3);
                    To(steady, tick);
                    To(reopened, tick);
                }
                int roll = random.Next(10);
                if (roll < 4)
                {
                    string id = random.Next(4) == 0 && rights.Count > 0 ? rights.Keys.ElementAt(random.Next(rights.Count)) : $"r{random.Next(40):D2}";
                    long until = tick + random.Next(1, 9), revision = random.Next(1, 5);
                    bool known = rights.TryGetValue(id, out var prior);
                    if (known && random.Next(5) > 0) revision = prior.Revision + 1;
                    string expected = "applied";
                    if (known && revision == prior.Revision) expected = "Conflicting entitlement revision.";
                    else if (known && revision != prior.Revision + 1) expected = Stale;
                    else if (!known && rights.Count >= Free)
                    {
                        bool Named(string right) => offers.Values.Any(o => o.Names.Contains(right));
                        var order = rights.Where(r => r.Value.Until < tick).OrderBy(r => r.Value.Until).ThenBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Key).ToArray();
                        string? drop = order.FirstOrDefault(r => !Named(r)) ?? order.FirstOrDefault(r => offers.Values.All(o => !o.Names.Contains(r) || o.End < tick));
                        Space("entitlements", drop != null);
                        if (drop == null) { expected = FullRights; refused++; }
                        else
                        {
                            rights.Remove(drop);
                            droppedRights++;
                            foreach (string gone in offers.Where(o => o.Value.Names.Contains(drop)).Select(o => o.Key).ToArray()) { offers.Remove(gone); droppedOffers++; }
                        }
                    }
                    if (known && revision == prior.Revision) until = prior.Until + 1_000;
                    Both(g => g.ReportEntitlement(Right(id, tick, until, revision)), expected, $"entitlement {id}/{revision}");
                    if (expected == "applied") rights[id] = (until, revision);
                }
                else if (roll < 6)
                {
                    string[] names = [.. rights.Where(r => r.Value.Until > tick).Select(r => r.Key).OrderBy(_ => random.Next()).Take(random.Next(1, 3)).Order(StringComparer.Ordinal)];
                    if (names.Length == 0) continue;
                    long end = tick + random.Next(1, 7);
                    string actor = random.Next(2) == 0 ? "ada" : "bob";
                    Both(g => g.SubmitOffer(Bundle($"o{i}", tick, end, end + 2, names, actor: actor)), "applied", $"offer o{i}");
                    // An offer that is agreed to lasts until its term ends.
                    if (random.Next(2) == 0)
                    {
                        var key = new ProposalRef($"o{i}", 1, actor, "office");
                        var (a, b) = (steady.ConsiderOffer(key), reopened.ConsiderOffer(key));
                        Require(a.Token == b.Token && a.Decision == b.Decision, $"Seed {Seed}, tick {tick}: different answers to offer o{i}.");
                        if (a.Token != null)
                        {
                            Both(g => g.AuthorizeOffer(new(key.ProposalId, 1, actor, "office", a.TermId!, a.Token, true)), "applied", $"agreement o{i}");
                            end += 2;
                            agreed++;
                        }
                    }
                    offers[$"o{i}"] = (end, names, actor);
                }
                else
                {
                    string id = $"p{random.Next(30):D2}";
                    long end = tick + random.Next(1, 9), revision = random.Next(1, 4);
                    bool known = fences.TryGetValue(id, out var prior);
                    if (known) revision = random.Next(5) > 0 ? prior.Revision + 1 : prior.Revision + 2;
                    string expected = known && revision != prior.Revision + 1 ? NextRevision : "applied";
                    if (!known && fences.Count >= Free)
                    {
                        string? drop = fences.Where(f => f.Value.End < tick).OrderBy(f => f.Value.End).ThenBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key).FirstOrDefault();
                        Space("externalObservations", drop != null);
                        if (drop == null) { expected = FullFences; refused++; }
                        else { fences.Remove(drop); droppedFences++; }
                    }
                    Both(g => g.PermitOffer(Permit(id, tick, end, revision)), expected, $"permission {id}/{revision}");
                    if (expected == "applied") fences[id] = (known ? Math.Max(end, prior.End) : end, revision);
                }
                if (random.Next(30) == 0)
                {
                    reopened = Reopen(reopened, slotB);
                    string left = string.Join(" ", Fences(slotB).Select(f => $"{f["scope"]}/{f["expires"]}/{f["revision"]}"));
                    string model = string.Join(" ", fences.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}/{f.Value.End}/{f.Value.Revision}"));
                    Require(left == model, $"Seed {Seed}, tick {tick}: permissions {left}, expected {model}.");
                }
                foreach (var g in new[] { steady, reopened })
                {
                    string left = string.Join(" ", Rights(g, 'r')), model = string.Join(" ", rights.Keys.Order(StringComparer.Ordinal));
                    Require(left == model, $"Seed {Seed}, tick {tick}: rights {left}, expected {model}.");
                    foreach (var (id, offer) in offers) Require(Held(g, id, offer.Actor), $"Seed {Seed}, tick {tick}: offer {id} is gone.");
                }
            }
            steady.Save();
            reopened.Save();
            Require(Autonomy(slotA).ToJsonString() == Autonomy(slotB).ToJsonString(), $"Seed {Seed}: the two saves differ.");
            Require(Autonomy(slotA)["agreements"]!["entries"]?.AsArray().Count == offers.Count, $"Seed {Seed}: wrong number of offers.");
            Seen = (droppedRights, droppedOffers, droppedFences, refused, agreed);
            Require(Seed != 1 || droppedRights > 10 && droppedOffers > 5 && droppedFences > 10 && refused > 3 && agreed > 5, $"Setup: {Seen}.");
        }
        finally { reopened.Dispose(); }
    }
}
