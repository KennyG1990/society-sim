#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class InclinationsContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world, string? encoding = null, bool withSocial = false, bool withMemory = false) =>
        new(1, world,
            withMemory ? ["actorIds", "witnesses", "opportunities", "actionOutcomes"] : ["actorIds", "opportunities", "actionOutcomes"],
            withSocial
                ? (withMemory
                    ? ["identity", "behavior", "skills", "affect", "social", "memory", "network"]
                    : ["identity", "behavior", "skills", "affect", "social", "network"])
                : ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static void TamperBehaviorAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate, Action<EngineSession>? opens = null)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            string jsonText;
            bool compressed = header != "SocietySim.Host/1\n";
            if (!compressed)
            {
                jsonText = Encoding.UTF8.GetString(body);
            }
            else
            {
                using var ms = new MemoryStream(body);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var sr = new StreamReader(br, Encoding.UTF8);
                jsonText = sr.ReadToEnd();
            }

            var root = JsonNode.Parse(jsonText)!.AsObject();
            var behaviorNode = root["behavior"]!.AsObject();
            mutate(behaviorNode);

            byte[] nextPayload;
            if (!compressed)
            {
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            }
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            byte[] framed = new byte[nl + 1 + 32 + nextPayload.Length];
            Encoding.UTF8.GetBytes(header, framed.AsSpan(0, nl + 1));
            digest.CopyTo(framed, nl + 1);
            nextPayload.CopyTo(framed, nl + 1 + 32);
            File.WriteAllBytes(slot, framed);

            string hex = Convert.ToHexStringLower(digest);
            Reject<Exception>(() =>
            {
                using var opened = EngineSession.OpenVerified(manifest, slot, hex);
                opens?.Invoke(opened);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    public static void Check(string root)
    {
        TestExplorerActionsProceduresShortagesAndOffers(root);
        TestWitnessedExperienceDiscretionaryAndReluctant(root);
        TestAuthorizedDiagnosticsDisclosureAndTamper(root);
        TestChallengerRegressions(root);
        CheckRollover(root);
        Console.WriteLine("PASS: C# #191 activity inclinations across actions, procedures, shortages, offers, #179, diagnostics, and tamper guards.");
    }

    private static void TestExplorerActionsProceduresShortagesAndOffers(string root)
    {
        // 1A: Ordinary ChooseAction + move to unfamiliar targets + br2 reload parity
        string slot = Path.Combine(root, "inclination-explorer.sim");
        var mf = MakeManifest("explorer-choose", "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-exA", "exA", "explorer"));
            s.BindActor(new("hk-exB", "exB", "explorer"));
            s.DefineNeed(new("focus", 100, 0));
            s.DefineResource(new("surveyRes", 20));
            s.DefineResource(new("analysisRes", 20));
            s.DefineAction(new("doSurvey", 1, "surveyRes", 1, 1, [new("focus", 20)]) { Family = "survey" });
            s.DefineAction(new("doAnalyze", 1, "analysisRes", 1, 1, [new("focus", 20)]) { Family = "analysis" });
            s.SupplyTarget(new("site1-survey", "surveyRes", 5, 1));
            s.SupplyTarget(new("site1-analyze", "analysisRes", 5, 1));
            s.SupplyTarget(new("site2-survey", "surveyRes", 5, 1));
            s.SupplyTarget(new("site2-analyze", "analysisRes", 5, 1));
            s.AddNeed(new("exA", "focus", 50));
            s.AddNeed(new("exB", "focus", 50));

            Require(s.SetInclination(new("exA", "survey", 80, 1, 0, "profile")), "Set exA survey failed.");
            Require(s.SetInclination(new("exA", "analysis", -80, 1, 0, "profile")), "Set exA analysis failed.");
            Require(s.SetInclination(new("exB", "survey", -80, 1, 0, "profile")), "Set exB survey failed.");
            Require(s.SetInclination(new("exB", "analysis", 80, 1, 0, "profile")), "Set exB analysis failed.");

            var decA1 = s.ChooseAction(new("exA", 1, 0, [new("site1-survey", 1), new("site1-analyze", 1)]));
            var decB1 = s.ChooseAction(new("exB", 1, 0, [new("site1-survey", 1), new("site1-analyze", 1)]));
            Require(decA1.Intent?.ActionId == "doSurvey" && decB1.Intent?.ActionId == "doAnalyze",
                $"Expected exA=doSurvey & exB=doAnalyze, got {decA1.Intent?.ActionId} & {decB1.Intent?.ActionId}.");
            s.ResolveAction(new("exA", decA1.Intent!.IntentId, 1, true));
            s.ResolveAction(new("exB", decB1.Intent!.IntentId, 1, true));
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mf, slot))
        {
            // Move both to equivalent brand-new targets after reload (keeping experience equal / same family bias)
            var decA2 = reopened.ChooseAction(new("exA", 2, 1, [new("site2-survey", 1), new("site2-analyze", 1)]));
            var decB2 = reopened.ChooseAction(new("exB", 2, 1, [new("site2-survey", 1), new("site2-analyze", 1)]));
            Require(decA2.Intent?.ActionId == "doSurvey" && decB2.Intent?.ActionId == "doAnalyze",
                $"Expected post-reload new targets exA=doSurvey & exB=doAnalyze, got {decA2.Intent?.ActionId} & {decB2.Intent?.ActionId}.");
        }

        // 1B: Equal-skill Autonomy Procedure FindWork + Autonomous Shortage Dispatch + ConsiderOffer counteroffers
        string slotAuto = Path.Combine(root, "inclination-auto-work.sim");
        var mfAuto = MakeManifest("explorer-auto", "br2", withSocial: true);
        using (var sa = EngineSession.Connect(mfAuto, slotAuto))
        {
            sa.DefineNeed(new("rest", 100, 0));
            sa.DefineResource(new("gear", 50));
            sa.DefineResource(new("contract", 50));
            sa.DefineAction(new("agreeSurvey", 1, "contract", 1, 1, [new("rest", 20)]) { AgreementOnly = true });
            sa.DefineAction(new("agreeAnalyze", 1, "contract", 1, 1, [new("rest", 20)]) { AgreementOnly = true });
            sa.SupplyTarget(new("c-survey", "contract", 10, 1));
            sa.SupplyTarget(new("c-analyze", "contract", 10, 1));

            sa.SetupAutonomy(new([
                new("camp", ["basin"], ["c-survey", "c-analyze"]),
                new("basin", ["camp"], [])
            ], Execution: "host"));

            foreach (var who in new[] { "exA", "exB", "partner" })
            {
                sa.BindActor(new($"hk-{who}", who, "explorer"));
                sa.AddNeed(new(who, "rest", 60));
                sa.EnrollActor(new(who, "camp"));
                sa.ReportFacility(new(who, "camp", "dispatch", 1, 0, true, true, []));
                sa.ReportFacility(new(who, "basin", "dispatch", 1, 0, true, true, []));
            }
            // Calibrate equal verified 'fieldcraft' proficiency across exA and exB before offers & work
            sa.DefineProcedure(new("calib", 1, [new("cOp", "raw", "done", 1)]));
            sa.OpenOrder(new("cal-A", "exA", "csub-A", 1, "raw", "calib", 1, "done", "camp", "dispatch", 40));
            sa.OpenOrder(new("cal-B", "exB", "csub-B", 1, "raw", "calib", 1, "done", "camp", "dispatch", 40));
            sa.AdvanceAutonomy(new(1, 16, 1));
            string calTokA = sa.ReadAutonomy(new("exA")).Actor!.Step!.Token;
            string calTokB = sa.ReadAutonomy(new("exB")).Actor!.Step!.Token;
            foreach (var who in new[] { "exA", "exB" })
            {
                var st = sa.ReadAutonomy(new(who)).Actor!;
                sa.RespondAutonomy(new(who, st.Step!.Token, true) { Work = new(st.Step.Work!.OrderId, st.Step.Work.SubjectId, 1, "done", st.Place, "dispatch") });
            }
            sa.AdvanceAutonomy(new(2, 16, 2));
            foreach (var who in new[] { "exA", "exB" })
            {
                var st = sa.ReadAutonomy(new(who)).Actor!;
                sa.RespondAutonomy(new(who, st.Step!.Token, true) { Work = new(st.Step.Work!.OrderId, st.Step.Work.SubjectId, 1, "done", st.Place, "dispatch") });
            }
            Require(sa.RecordSkillGain(new("sk-A", 2, "exA", "fieldcraft", "procedure", $"cal-A/{calTokA}", 50)) &&
                    sa.RecordSkillGain(new("sk-B", 2, "exB", "fieldcraft", "procedure", $"cal-B/{calTokB}", 50)),
                "Failed to record verified equal fieldcraft skill.");

            sa.SetInclination(new("exA", "survey", 80, 1, 2, "host"));
            sa.SetInclination(new("exA", "analysis", -80, 1, 2, "host"));
            sa.SetInclination(new("exB", "survey", -80, 1, 2, "host"));
            sa.SetInclination(new("exB", "analysis", 80, 1, 2, "host"));

            // Offers: same actions/costs/stock/trust -> OfferTerm.Family breaks accept vs counter!
            var propA = new Proposal("prop-A", 1, "exA", "partner", "dispatch", 10, [
                new OfferTerm("term-survey", "agreeSurvey", 1, "c-survey", 2, 10) { Family = "survey" },
                new OfferTerm("term-analysis", "agreeAnalyze", 1, "c-analyze", 2, 10) { Family = "analysis" }
            ]);
            var propB = new Proposal("prop-B", 1, "exB", "partner", "dispatch", 10, [
                new OfferTerm("term-survey", "agreeSurvey", 1, "c-survey", 2, 10) { Family = "survey" },
                new OfferTerm("term-analysis", "agreeAnalyze", 1, "c-analyze", 2, 10) { Family = "analysis" }
            ]);
            Require(sa.SubmitOffer(propA) && sa.SubmitOffer(propB), "Failed to submit explorer offers.");
            var decPropA = sa.ConsiderOffer(new("prop-A", 1, "exA", "dispatch"));
            var decPropB = sa.ConsiderOffer(new("prop-B", 1, "exB", "dispatch"));
            Require(decPropA.Decision == "accept" && decPropA.TermId == "term-survey",
                $"Expected exA accept term-survey, got {decPropA.Decision}/{decPropA.TermId}.");
            Require(decPropB.Decision == "counter" && decPropB.TermId == "term-analysis",
                $"Expected exB counter term-analysis, got {decPropB.Decision}/{decPropB.TermId}.");

            // Procedure FindWork: opposite operations selected at camp
            sa.DefineProcedure(new("study", 1, [
                new Operation("surveyOp", "raw", "done", 2) { Family = "survey" },
                new Operation("analyzeOp", "raw", "done", 2) { Family = "analysis" }
            ]));
            sa.OpenOrder(new("ord-A", "exA", "sub-A", 1, "raw", "study", 1, "done", "camp", "dispatch", 40));
            sa.OpenOrder(new("ord-B", "exB", "sub-B", 1, "raw", "study", 1, "done", "camp", "dispatch", 40));
            sa.AdvanceAutonomy(new(3, 16, 3));
            Require(sa.OrderStatus(new("ord-A")).Pending?.Operation == "surveyOp" &&
                    sa.OrderStatus(new("ord-B")).Pending?.Operation == "analyzeOp",
                $"Expected ord-A=surveyOp & ord-B=analyzeOp, got {sa.OrderStatus(new("ord-A")).Pending?.Operation} & {sa.OrderStatus(new("ord-B")).Pending?.Operation}.");

            // Confirm & deliver ord-A / ord-B so exA & exB become free for shortage claims + basin work
            sa.AdvanceAutonomy(new(4, 16, 4));
            foreach (var who in new[] { "exA", "exB" })
            {
                var st = sa.ReadAutonomy(new(who)).Actor!;
                if (st.Waiting && st.Step?.Work is { } w)
                    sa.RespondAutonomy(new(who, st.Step.Token, true)
                    {
                        Work = new(w.OrderId, w.SubjectId, w.Quantity, "done", st.Place, "dispatch")
                    });
            }
            sa.AdvanceAutonomy(new(5, 16, 5));
            foreach (var who in new[] { "exA", "exB" })
            {
                var st = sa.ReadAutonomy(new(who)).Actor!;
                if (st.Waiting && st.Step?.Work is { } w)
                    sa.RespondAutonomy(new(who, st.Step.Token, true)
                    {
                        Work = new(w.OrderId, w.SubjectId, w.Quantity, "done", st.Place, "dispatch")
                    });
            }

            // Shortage tickets at equal Importance=40 -> exA claims survey, exB claims analysis!
            sa.DefineProcedure(new("onlySurvey", 1, [new("surveyOnly", "raw", "done", 1) { Family = "survey" }]));
            sa.DefineProcedure(new("onlyAnalyze", 1, [new("analyzeOnly", "raw", "done", 1) { Family = "analysis" }]));
            sa.PostShortageOrder(new("sh-survey", "s-ord-1", "s-sub-1", 1, "raw", "onlySurvey", 1, "done", "basin", "dispatch", 40, Importance: 40));
            sa.PostShortageOrder(new("sh-analyze", "s-ord-2", "s-sub-2", 1, "raw", "onlyAnalyze", 1, "done", "basin", "dispatch", 40, Importance: 40));
            sa.AdvanceAutonomy(new(6, 16, 6));
            var shSurv = sa.ShortageStatus(new("sh-survey")).Tickets.Single();
            var shAnal = sa.ShortageStatus(new("sh-analyze")).Tickets.Single();
            Require(shSurv.Claimant == "exA" && shAnal.Claimant == "exB",
                $"Expected sh-survey->exA & sh-analyze->exB, got {shSurv.Claimant} & {shAnal.Claimant}.");
            sa.Save();
        }

        // Reload br2 checkpoint, complete shortage walk + delivery at 'basin', then open new order targeting 'basin'!
        using (var reopened = EngineSession.Connect(mfAuto, slotAuto))
        {
            static void RespondPending(EngineSession session, string actorId)
            {
                var st = session.ReadAutonomy(new(actorId)).Actor!;
                if (!st.Waiting || st.Step == null) return;
                session.RespondAutonomy(st.Step.Work is { } w
                    ? new HostResult(actorId, st.Step.Token, true) { Work = new(w.OrderId, w.SubjectId, w.Quantity, "done", st.Place, "dispatch") }
                    : new HostResult(actorId, st.Step.Token, true));
            }
            reopened.AdvanceAutonomy(new(7, 16, 7));
            foreach (var who in new[] { "exA", "exB" }) RespondPending(reopened, who);
            reopened.AdvanceAutonomy(new(8, 16, 8));
            foreach (var who in new[] { "exA", "exB" }) RespondPending(reopened, who);
            reopened.AdvanceAutonomy(new(9, 16, 9));
            foreach (var who in new[] { "exA", "exB" }) RespondPending(reopened, who);
            reopened.OpenOrder(new("ord-A-basin", "exA", "sub-A2", 1, "raw", "study", 1, "done", "basin", "dispatch", 40));
            reopened.OpenOrder(new("ord-B-basin", "exB", "sub-B2", 1, "raw", "study", 1, "done", "basin", "dispatch", 40));
            reopened.AdvanceAutonomy(new(10, 16, 10));
            Require(reopened.OrderStatus(new("ord-A-basin")).Pending?.Operation == "surveyOp" &&
                    reopened.OrderStatus(new("ord-B-basin")).Pending?.Operation == "analyzeOp",
                "Inclinations failed to persist to new unfamiliar destination after br2 reload.");
        }
    }

    private static void TestWitnessedExperienceDiscretionaryAndReluctant(string root)
    {
        // 2A: Witnessed experience shifts neutral foraging strategies; reluctant-yet-capable; hard eligibility; opt-out parity
        string slot = Path.Combine(root, "inclination-foraging.sim");
        var mf = MakeManifest("forage-exp");
        using (var s = EngineSession.Connect(mf, slot))
        {
            foreach (var who in new[] { "orgA", "orgB", "reluctant", "optOut" })
            {
                s.BindActor(new($"hk-{who}", who, "forager", Tags: ["climb"]));
                if (who == "reluctant")
                    s.BindActor(new("hk-rel2", "noTag", "forager"));
            }
            s.DefineNeed(new("food", 100, 0));
            s.DefineResource(new("canopy", 20));
            s.DefineResource(new("ground", 20));
            s.DefineAction(new("forageCanopy", 1, "canopy", 1, 1, [new("food", 20)], RequiredTag: "climb") { Family = "forage-canopy" });
            s.DefineAction(new("forageGround", 1, "ground", 1, 1, [new("food", 20)]) { Family = "forage-ground" });
            s.SupplyTarget(new("t-canopy-1", "canopy", 5, 1));
            s.SupplyTarget(new("t-ground-1", "ground", 5, 1));
            s.SupplyTarget(new("t-canopy-2", "canopy", 5, 1));
            s.SupplyTarget(new("t-ground-2", "ground", 5, 1));
            foreach (var who in new[] { "orgA", "orgB", "reluctant", "optOut", "noTag" })
                s.AddNeed(new(who, "food", 50));

            // Neutral explicit inclinations: only witnessed family experience differs!
            Require(s.RecordFamilyExperience(new("ev-A1", "orgA", "forage-canopy", 0, true, "witness", SiteId: null, Reason: "abundant-fruit", Disclosable: true)),
                "ev-A1 failed.");
            Require(s.RecordFamilyExperience(new("ev-A2", "orgA", "forage-ground", 0, false, "witness", Reason: "empty-patch", Disclosable: false)),
                "ev-A2 failed.");
            Require(s.RecordFamilyExperience(new("ev-B1", "orgB", "forage-canopy", 0, false, "witness", Reason: "slippery-branch")),
                "ev-B1 failed.");
            Require(s.RecordFamilyExperience(new("ev-B2", "orgB", "forage-ground", 0, true, "witness", Reason: "rich-tubers")),
                "ev-B2 failed.");

            var dA = s.ChooseAction(new("orgA", 1, 0, [new("t-canopy-1", 1), new("t-ground-1", 1)]));
            var dB = s.ChooseAction(new("orgB", 1, 0, [new("t-canopy-1", 1), new("t-ground-1", 1)]));
            Require(dA.Intent?.ActionId == "forageCanopy" && dB.Intent?.ActionId == "forageGround",
                $"Witnessed experience failed to separate neutral organisms: {dA.Intent?.ActionId} vs {dB.Intent?.ActionId}.");

            // Reluctant-yet-capable: -100 affinity on forageGround STILL executes when only option is ground (missing tag blocks canopy)!
            s.SetInclination(new("noTag", "forage-ground", -100, 1, 0, "habit"));
            s.SetInclination(new("noTag", "forage-canopy", 100, 1, 0, "desire"));
            var dNoTag = s.ChooseAction(new("noTag", 1, 0, [new("t-canopy-1", 1), new("t-ground-1", 1)]));
            Require(dNoTag.Intent?.ActionId == "forageGround",
                $"Disallowed preferred option should not win; expected reluctant fallback forageGround, got {dNoTag.Intent?.ActionId}.");

            // Temporary Until=2 inclination expiry: active at tick 0, neutral by tick 2!
            s.SetInclination(new("reluctant", "forage-canopy", 90, 1, 0, "season", Until: 2));
            var dR0 = s.ChooseAction(new("reluctant", 1, 0, [new("t-canopy-2", 1), new("t-ground-2", 1)]));
            Require(dR0.Intent?.ActionId == "forageCanopy", "Temporary inclination should steer tick 0 choice.");
            s.ResolveAction(new("reluctant", dR0.Intent!.IntentId, 1, true));
            var decOpt = s.ChooseAction(new("optOut", 1, 1, [new("t-canopy-2", 1), new("t-ground-2", 1)]));
            Require(decOpt.Intent?.ActionId == "forageCanopy", "Baseline deterministic tie-break check.");
            var reluctantExp = s.InclinationStatus(new("reluctant", AsOfTick: 2)).Actors.Single();
            var expCanopy = reluctantExp.Inclinations.Single(i => i.Family == "forage-canopy");
            var expSummary = reluctantExp.Factors!.Preferences.Single(p => p.Family == "forage-canopy");
            Require(!expCanopy.Active && expSummary.ExplicitBps == 10_000 &&
                    expSummary.ExperienceWins == 1 && expSummary.ExperienceBps > 10_000,
                "Until=2 expiry must neutralize explicit affinity while preserving firsthand experience.");
            s.Save();
        }
        // Check opt-out checkpoint JSON contains ZERO "inclinations" field
        string optSlot = Path.Combine(root, "inclination-optout.sim");
        var optMf = MakeManifest("opt-out-check");
        using (var so = EngineSession.Connect(optMf, optSlot))
        {
            so.BindActor(new("hk-1", "a", "worker"));
            so.DefineNeed(new("energy", 100, 0));
            so.DefineResource(new("food", 10));
            so.DefineAction(new("eat", 1, "food", 1, 1, [new("energy", 20)]));
            so.SupplyTarget(new("t1", "food", 5, 1));
            so.AddNeed(new("a", "energy", 50));
            so.ChooseAction(new("a", 1, 0, [new("t1", 1)]));
            so.Save();
        }
        byte[] rawBytes = File.ReadAllBytes(optSlot);
        int nl = Array.IndexOf(rawBytes, (byte)'\n');
        string optJson = Encoding.UTF8.GetString(rawBytes[(nl + 1 + 32)..]);
        Require(!optJson.Contains("\"inclinations\""), "Opt-out checkpoint must omit inclinations section cleanly.");

        // 2B: #179 discretionary selfMaintenance integration + shared experience counter + Until expiry
        string slotDisc = Path.Combine(root, "inclination-disc.sim");
        var mfDisc = MakeManifest("disc-inc");
        using (var sd = EngineSession.Connect(mfDisc, slotDisc))
        {
            sd.DefineNeed(new("rest", 100, 0));
            sd.DefineResource(new("hobbyA", 20));
            sd.DefineResource(new("hobbyB", 20));
            sd.DefineAction(new("discAnalyze", 1, "hobbyA", 1, 1, [new("rest", 10)]) { Discretionary = true, Family = "analysis" });
            sd.DefineAction(new("discSurvey", 1, "hobbyB", 1, 1, [new("rest", 10)]) { Discretionary = true, Family = "survey" });
            sd.SupplyTarget(new("ha", "hobbyA", 10, 1));
            sd.SupplyTarget(new("hb", "hobbyB", 10, 1));
            sd.SetupAutonomy(new([new("hub", [], ["ha", "hb"])], Execution: "sim"));
            sd.BindActor(new("hk-a", "a", "explorer"));
            sd.AddNeed(new("a", "rest", 80));
            sd.EnrollActor(new("a", "hub", Threshold: 50)
            {
                Discretionary = new DiscretionaryPolicy(Enabled: true, Cooldown: 0, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });
            sd.SetInclination(new("a", "survey", 90, 1, 0, "interest", Until: 2));
            sd.SetInclination(new("a", "analysis", -90, 1, 0, "interest", Until: 2));

            sd.AdvanceAutonomy(new(1, 16, 1));
            var stat1 = sd.DiscretionaryStatus(new("a")).Actors.Single();
            var expView = sd.InclinationStatus(new("a")).Actors.Single();
            Require(expView.FamilyExperience.Single(f => f.Family == "survey").Wins == 1 &&
                    expView.FamilyExperience.Single(f => f.Family == "survey").Losses == 0,
                $"Firsthand discretionary completion must update shared family counter once; got wins={expView.FamilyExperience.FirstOrDefault()?.Wins}.");
            Require(stat1.Preferences.Single(p => p.Key == "discSurvey").Wins == 1,
                "Discretionary preference must also update #179 action counter.");
            sd.AdvanceAutonomy(new(2, 16, 2)); // advance to Until=2
            var atExpiry = sd.InclinationStatus(new("a")).Actors.Single();
            Require(atExpiry.Inclinations.All(i => !i.Active) &&
                    atExpiry.Factors!.Preferences.All(p => p.ExplicitBps == 10_000),
                "Temporary inclination should expire at tick == Until.");
        }
    }

    private static void TestAuthorizedDiagnosticsDisclosureAndTamper(string root)
    {
        string slot = Path.Combine(root, "inclination-diag-tamper.sim");
        var mf = MakeManifest("diag-world", "br2", withSocial: true, withMemory: true);
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 1));
            s.DefineNeed(new("warmth", 80, 0));
            s.SetupAutonomy(new([new("camp", [], [])], Execution: "host"));
            foreach (var who in new[] { "alice", "bob", "eve" })
            {
                s.BindActor(new($"hk-{who}", who, "explorer", Capabilities: ["witness"]));
                s.AddNeed(new(who, "energy", 70));
                s.AddNeed(new(who, "warmth", 60));
                s.EnrollActor(new(who, "camp"));
            }

            s.ReportFacility(new("alice", "camp", "dispatch", 1, 0, true, true, []));
            s.DefineProcedure(new("calib", 1, [new("cOp", "raw", "done", 1)]));
            s.OpenOrder(new("cal-alice", "alice", "cal-sub", 1, "raw", "calib", 1, "done", "camp", "dispatch", 40));
            s.AdvanceAutonomy(new(1, 16, 1));
            var step1 = s.ReadAutonomy(new("alice")).Actor!.Step!;
            s.RespondAutonomy(new("alice", step1.Token, true) { Work = new("cal-alice", "cal-sub", 1, "done", "camp", "dispatch") });
            s.RecordSkillGain(new("sk-1", 1, "alice", "surveying", "procedure", $"cal-alice/{step1.Token}", 50));
            s.Observe(new("ev-aff", 1, "Difficult terrain at camp.", ["alice"], Site: "camp", Kind: "hardship"));
            s.RecordAffect(new("aff-1", 1, "alice", "hardship", "ev-aff", Site: "camp", Intensity: 3, Private: true));
            // Finish delivery of cal-alice at tick 2
            s.AdvanceAutonomy(new(2, 16, 2));
            var step2 = s.ReadAutonomy(new("alice")).Actor!.Step!;
            s.RespondAutonomy(new("alice", step2.Token, true) { Work = new("cal-alice", "cal-sub", 1, "done", "camp", "dispatch") });

            // Private vs selective vs public inclinations + reasons:
            Require(s.SetInclination(new("alice", "analysis", -70, 1, 2, "personality",
                Reason: "private-dislike", Disclosable: false)), "Private inclination failed.");
            Require(s.SetInclination(new("alice", "survey", 85, 1, 2, "personality",
                Reason: "told-bob-only", Disclosable: true, DiscloseTo: ["bob"])), "Selective inclination failed.");

            var expPrivate = new FamilyExperienceReport("exp-priv", "alice", "analysis", 2, false, "memory",
                SiteId: "camp", Reason: "private-setback", Disclosable: false);
            var expPrivateSurvey = new FamilyExperienceReport("exp-priv-surv", "alice", "survey", 2, false, "memory",
                SiteId: "camp", Reason: "private-survey-mishap", Disclosable: false);
            var expBob = new FamilyExperienceReport("exp-bob", "alice", "survey", 2, true, "memory",
                SiteId: "camp", OtherActorId: "bob", Reason: "shared-success", Disclosable: true, DiscloseTo: ["bob"]);
            Require(s.RecordFamilyExperience(expPrivate), "Private experience failed.");
            Require(s.RecordFamilyExperience(expPrivateSurvey), "Private survey experience failed.");
            Require(s.RecordFamilyExperience(expBob), "Selective experience failed.");

            // Conflicting revision & invalid DiscloseTo rejections:
            Reject<ArgumentException>(() => s.SetInclination(new("alice", "analysis", 50, 1, 2, "bad")));
            Reject<ArgumentException>(() => s.SetInclination(new("alice", "survey", 10, 3, 2, "bad")));
            Reject<ArgumentException>(() => s.SetInclination(new("alice", "foraging", 10, 1, 2, "bad",
                Disclosable: false, DiscloseTo: ["bob"])));

            // 1. Authorized 'world' and 'self' views keep Needs, Skills, Mood, Preferences strictly distinct!
            var worldView = s.InspectActor(new("alice", View: "world", AsOfTick: 2));
            var selfView = s.InspectActor(new("alice", View: "actor", AsOfTick: 2));
            var worldSurveyExp = worldView.Truth!.Inclinations!.FamilyExperience.Single(f => f.Family == "survey");
            var selfSurveyExp = selfView.Epistemic.Inclinations!.FamilyExperience.Single(f => f.Family == "survey");
            Require(worldView.Truth.Needs!.Length == 2 &&
                    worldView.Truth.Needs.Single(n => n.NeedId == "energy").Deficit == 32 &&
                    worldView.Truth.Skills.Single().SkillDomain == "surveying" &&
                    worldView.Truth.Inclinations.Factors!.NeedPressure.Length == 2 &&
                    worldView.Truth.Inclinations.Factors.Proficiency.Single().Level == 50 &&
                    worldView.Truth.Inclinations.Factors.Mood!.Stress > 0 &&
                    worldView.Truth.Inclinations.Factors.Preferences.Length == 2 &&
                    worldView.Truth.Inclinations.Inclinations.Length == 2 &&
                    worldSurveyExp.Wins == 1 && worldSurveyExp.Losses == 1 &&
                    selfSurveyExp.Wins == 1 && selfSurveyExp.Losses == 1,
                "World/self inspector failed to separate needs, skills, mood, preferences, and full survey counts.");
            Require(selfView.Truth == null && selfView.Epistemic.Perspective == "self" &&
                    selfView.Epistemic.Inclinations!.Factors != null &&
                    selfView.Epistemic.Inclinations.Inclinations.Length == 2,
                "Self view should expose own factors and inclinations.");

            // 2. Listener disclosure boundary: 'bob' sees ONLY 'survey' & 'shared-success' (no Factors, no DiscloseTo ACL,
            // and Wins==1/Losses==0 without leaking private survey loss); 'eve' sees NOTHING!
            var bobView = s.InspectActor(new("alice", View: "actor", ObserverId: "bob", AsOfTick: 2));
            var eveView = s.InspectActor(new("alice", View: "actor", ObserverId: "eve", AsOfTick: 2));
            var bobSurveyExp = bobView.Epistemic.Inclinations!.FamilyExperience.Single();
            Require(bobView.Truth == null && bobView.Epistemic.Perspective == "observer" &&
                    bobView.Epistemic.Inclinations!.Factors == null &&
                    bobView.Epistemic.Inclinations.Inclinations.Select(i => i.Family).SequenceEqual(["survey"]) &&
                    bobView.Epistemic.Inclinations.Inclinations[0].DiscloseTo == null &&
                    bobSurveyExp.Family == "survey" &&
                    bobSurveyExp.Wins == 1 && bobSurveyExp.Losses == 0 &&
                    bobSurveyExp.MultiplierBps > 10_000 &&
                    bobSurveyExp.WitnessedReasons.Select(r => r.Reason).SequenceEqual(["shared-success"]),
                "Observer bob did not receive exact permitted inclination subset or leaked private losses.");
            Require(eveView.Epistemic.Inclinations == null,
                "Unauthorized observer eve leaked private inclinations, reasons, or actor existence.");
            Require(s.InclinationStatus(new(ListenerId: "eve")).Actors.Length == 0,
                "Bulk observer query leaked existence of actor with zero permitted inclinations.");

            // 3. Historical AsOfTick vs revision 2 + caravan transit / NetworkTick replay idempotency
            // Advance clock cleanly from tick 2 to tick 4 via a real 2-step order for 'bob'
            s.ReportFacility(new("bob", "camp", "dispatch", 1, 2, true, true, []));
            s.OpenOrder(new("cal-bob", "bob", "cal-bob-sub", 1, "raw", "calib", 1, "done", "camp", "dispatch", 40));
            s.AdvanceAutonomy(new(3, 16, 3));
            var bobStep1 = s.ReadAutonomy(new("bob")).Actor!.Step!;
            s.RespondAutonomy(new("bob", bobStep1.Token, true) { Work = new("cal-bob", "cal-bob-sub", 1, "done", "camp", "dispatch") });
            s.AdvanceAutonomy(new(4, 16, 4));
            var bobStep2 = s.ReadAutonomy(new("bob")).Actor!.Step!;
            s.RespondAutonomy(new("bob", bobStep2.Token, true) { Work = new("cal-bob", "cal-bob-sub", 1, "done", "camp", "dispatch") });
            Require(s.SetInclination(new("alice", "survey", -25, 2, 4, "shift", Disclosable: true, DiscloseTo: ["bob"])),
                "Revision 2 update failed.");
            var histAsOf2 = s.InclinationStatus(new("alice", AsOfTick: 2)).Actors.Single();
            var liveAsOf4 = s.InclinationStatus(new("alice", AsOfTick: 4)).Actors.Single();
            Require(histAsOf2.Inclinations.Single(i => i.Family == "survey").Affinity == 85 &&
                    liveAsOf4.Inclinations.Single(i => i.Family == "survey").Affinity == -25,
                "AsOfTick failed to isolate historical revision 1 from revision 2.");

            // Caravan transit + NetworkTick: replay MUST still return false, new mutation rejects!
            s.DefineSettlement(new("st-a", 4, "alpha"));
            s.DefineSettlement(new("st-b", 4, "beta"));
            s.DefineRoute(new("rt-ab", 4, "r-ab", "alpha", "beta", 1, 4));
            s.DispatchCaravan(new("car-a", 4, "c-a", "r-ab", "alpha", "beta", "alice"));
            Require(!s.SetInclination(new("alice", "survey", -25, 2, 4, "shift", Disclosable: true, DiscloseTo: ["bob"])),
                "Replay of SetInclination failed during caravan transit.");
            Require(!s.RecordFamilyExperience(expBob),
                "Replay of RecordFamilyExperience failed during caravan transit.");
            Reject<ArgumentException>(() => s.SetInclination(new("alice", "survey", 10, 3, 4, "transit")));

            // Fork isolation: fork updates never leak to parent
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 4, MaxTickAdvance: 4)))
            {
                fork.SetInclination(new("bob", "survey", 40, 1, 4, "fork-only"));
                Require(fork.InclinationStatus(new("bob")).Actors.Single().Inclinations.Length == 1,
                    "Fork inclination missing.");
            }
            Require(s.InclinationStatus(new("bob")).Actors.Single().Inclinations.Length == 0,
                "Disposed fork leaked inclination to parent.");

            s.Save();
        }

        // Tamper rejection on br2 compressed save:
        TamperBehaviorAndExpectReject(mf, slot, b => b["inclinations"]!["history"]!.AsArray()[0]!["affinity"] = 99);
    }

    private static void TestChallengerRegressions(string root)
    {
        // A. DeltaFeed privacy (#2), firsthand AsOfTick immutability & 65-family LRU eviction parity (#4, #6)
        string privSlot = Path.Combine(root, "inclination-delta-lru.sim");
        var mfPriv = MakeManifest("inc-delta-lru", "br2");
        using (var s = EngineSession.Connect(mfPriv, privSlot))
        {
            s.BeginDeltaFeed(new(128, IncludePrivate: false));
            s.BindActor(new("hk-alice", "alice", "explorer"));
            s.BindActor(new("hk-bob", "bob", "explorer"));
            s.BindActor(new("hk-lru", "lru", "explorer"));
            s.DefineNeed(new("focus", 1000, 0));
            s.DefineResource(new("resA", 500));
            s.SupplyTarget(new("tgt-lru", "resA", 300, 1));
            s.DefineAction(new("actSurvey", 1, "resA", 1, 1, [new("focus", 5)]) { Family = "survey" });
            for (int i = 1; i <= 64; i++)
            {
                s.DefineResource(new($"res{i:D2}", 20));
                s.SupplyTarget(new($"tgt{i:D2}", $"res{i:D2}", 10, 1));
                s.DefineAction(new($"actF{i:D2}", 1, $"res{i:D2}", 1, 1, [new("focus", 5)]) { Family = $"fam-{i:D2}" });
            }
            s.AddNeed(new("alice", "focus", 10));
            s.AddNeed(new("lru", "focus", 10));

            // DeltaFeed public vs private/selective inclination + experience
            long beforeDelta = s.DeltaFeedStatus().LatestCursor;
            s.SetInclination(new("bob", "privFam", 50, 1, 0, "host", Disclosable: false));
            s.SetInclination(new("bob", "selFam", 50, 1, 0, "host", Disclosable: true, DiscloseTo: ["alice"]));
            s.SetInclination(new("bob", "pubFam", 50, 1, 0, "host", Disclosable: true));
            s.RecordFamilyExperience(new("ev-priv", "bob", "privFam", 0, true, "witness", Disclosable: false));
            s.RecordFamilyExperience(new("ev-sel", "bob", "selFam", 0, true, "witness", Disclosable: true, DiscloseTo: ["alice"]));
            s.RecordFamilyExperience(new("ev-pub", "bob", "pubFam", 0, true, "witness", Disclosable: true));

            var incDeltas = s.PollDeltas(new(beforeDelta, 64)).Entries;
            Require(incDeltas.Length == 2 &&
                    incDeltas.All(e => !e.Private && e.SubjectId == "pubFam") &&
                    incDeltas.Any(e => e.Kind == "setInclination") &&
                    incDeltas.Any(e => e.Kind == "recordFamilyExperience" && e.ReferenceId == "ev-pub"),
                $"Public DeltaFeed leaked or missed inclination/experience entries: count={incDeltas.Length}.");

            // AsOfTick immutability across multiple firsthand completions on 'alice'
            var d0 = s.ChooseAction(new("alice", 1, 0, [new("tgt-lru", 1)]));
            Require(d0.Intent?.ActionId == "actSurvey", "Expected actSurvey at tick 0.");
            s.ResolveAction(new("alice", d0.Intent!.IntentId, 1, true)); // tick=1, Wins=1
            var d1 = s.ChooseAction(new("alice", 2, 2, [new("tgt-lru", 1)]));
            s.ResolveAction(new("alice", d1.Intent!.IntentId, 4, true)); // tick=4, Wins=2

            var at2 = s.InspectActor(new("alice", View: "world", AsOfTick: 2));
            var survAt2 = at2.Truth!.Inclinations!.FamilyExperience.Single(f => f.Family == "survey");
            var at4 = s.InclinationStatus(new("alice", AsOfTick: 4)).Actors.Single();
            var survAt4 = at4.FamilyExperience.Single(f => f.Family == "survey");
            Require(survAt2.Wins == 1 && survAt2.Losses == 0 && survAt2.LastTick == 1 &&
                    survAt4.Wins == 2 && survAt4.Losses == 0 && survAt4.LastTick == 4,
                $"Historical AsOfTick lost tick-1 firsthand outcome: at2=({survAt2.Wins},{survAt2.LastTick}), at4=({survAt4.Wins},{survAt4.LastTick}).");

            // 65-family LRU eviction: record fam-00 at tick=4, then settle 64 firsthand families fam-01..fam-64 across ticks 4..68
            Require(s.RecordFamilyExperience(new("ev-f00", "lru", "fam-00", 4, true, "witness")), "fam-00 setup failed.");
            long t = 4;
            for (int i = 1; i <= 64; i++)
            {
                var dec = s.ChooseAction(new("lru", i, t, [new($"tgt{i:D2}", 1)]));
                Require(dec.Intent?.ActionId == $"actF{i:D2}", $"Expected actF{i:D2}, got {dec.Intent?.ActionId}.");
                s.ResolveAction(new("lru", dec.Intent!.IntentId, t + 1, true));
                t++;
            }
            var liveLru = s.InclinationStatus(new("lru")).Actors.Single();
            var liveWorldLru = s.InspectActor(new("lru", View: "world"));
            Require(liveLru.FamilyExperience.Length == 64 &&
                    liveLru.FamilyExperience.All(f => f.Family != "fam-00") &&
                    liveWorldLru.Truth!.Inclinations!.FamilyExperience.All(f => f.Family != "fam-00"),
                "Live view diverged from 64-family LRU eviction state.");
            var histLru = s.InclinationStatus(new("lru", AsOfTick: 10)).Actors.Single();
            Require(histLru.FamilyExperience.Any(f => f.Family == "fam-00" && f.Wins == 1),
                "Historical AsOfTick=10 failed to reconstruct pre-eviction fam-00 experience.");
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mfPriv, privSlot))
        {
            var reLru = reopened.InclinationStatus(new("lru")).Actors.Single();
            Require(reLru.FamilyExperience.Length == 64 && reLru.FamilyExperience.All(f => f.Family != "fam-00"),
                "Reloaded 64-family LRU checkpoint state mismatched.");
        }

        // B. FindWork equal-rank faster-path tie-break (#3), OfferTerm->Commitment settlement (#8), Deliberation.Extend (#7)
        string autoSlot = Path.Combine(root, "inclination-findwork-agreements-ambition.sim");
        var mfAuto = MakeManifest("inc-auto-reg", "br2", withSocial: true) with
        {
            Enable = ["identity", "behavior", "skills", "affect", "social", "deliberation", "network"]
        };
        using (var sa = EngineSession.Connect(mfAuto, autoSlot))
        {
            sa.DefineNeed(new("focus", 100, 0));
            sa.DefineNeed(new("ambNeed", 100, 0));
            sa.DefineResource(new("rAgr", 20));
            sa.DefineResource(new("rAmbA", 20));
            sa.DefineResource(new("rAmbS", 20));
            sa.SupplyTarget(new("tAgr", "rAgr", 10, 1));
            sa.SupplyTarget(new("tAmbA", "rAmbA", 10, 1));
            sa.SupplyTarget(new("tAmbS", "rAmbS", 10, 1));
            sa.DefineAction(new("agreeWork", 1, "rAgr", 1, 1, [new("focus", 20)]) { AgreementOnly = true });
            sa.DefineAction(new("agreeAlt", 1, "rAgr", 1, 1, [new("focus", 20)]) { AgreementOnly = true });
            sa.DefineAction(new("ambAnal", 1, "rAmbA", 1, 1, [new("ambNeed", 20)]) { Family = "analysis" });
            sa.DefineAction(new("ambSurv", 1, "rAmbS", 1, 1, [new("ambNeed", 20)]) { Family = "survey" });
            sa.SetupAutonomy(new([new("hub", [], ["tAgr", "tAmbA", "tAmbS"])], Execution: "host"));

            foreach (var who in new[] { "fw", "agr", "partner", "amb" })
            {
                sa.BindActor(new($"hk-{who}", who, "explorer"));
                sa.AddNeed(new(who, "focus", 80));
                sa.AddNeed(new(who, "ambNeed", 80));
                sa.EnrollActor(new(who, "hub"));
                sa.ReportFacility(new(who, "hub", "dispatch", 1, 0, true, true, []));
            }

            // #3 FindWork equal-rank tie-break: opFastDisliked (end=3, -4000 -> rank 10000),
            // opSlowLiked (listed first: end=7, +4500 -> rank 9500), opMidLiked (end=6, +2500 -> rank 9500)!
            sa.SetInclination(new("fw", "disliked", -80, 1, 0, "host"));
            sa.SetInclination(new("fw", "highLike", 90, 1, 0, "host"));
            sa.SetInclination(new("fw", "midLike", 50, 1, 0, "host"));
            sa.DefineProcedure(new("tieProc", 1, [
                new Operation("opFastDisliked", "raw", "done", 2) { Family = "disliked" },
                new Operation("opSlowLiked", "raw", "done", 6) { Family = "highLike" },
                new Operation("opMidLiked", "raw", "done", 5) { Family = "midLike" }
            ]));
            sa.OpenOrder(new("ord-fw", "fw", "sub-fw", 1, "raw", "tieProc", 1, "done", "hub", "dispatch", 30));

            // #8 OfferTerm.Family propagates into Commitment.Family and updates familyExperience when settled
            sa.SetInclination(new("agr", "fieldwork", 80, 1, 0, "host"));
            sa.SetInclination(new("agr", "deskwork", -80, 1, 0, "host"));
            var prop = new Proposal("p-fam", 1, "agr", "partner", "dispatch", 5, [
                new OfferTerm("t-field", "agreeWork", 1, "tAgr", 0, 5) { Family = "fieldwork" },
                new OfferTerm("t-desk", "agreeAlt", 1, "tAgr", 0, 5) { Family = "deskwork" }
            ]);
            Require(sa.SubmitOffer(prop), "Agreement offer submit failed.");
            var cons = sa.ConsiderOffer(new("p-fam", 1, "agr", "dispatch"));
            Require(cons.Decision == "accept" && cons.TermId == "t-field", $"Expected accept t-field, got {cons.Decision}/{cons.TermId}.");
            Require(sa.AuthorizeOffer(new("p-fam", 1, "agr", "dispatch", cons.TermId!, cons.Token!, true)), "AuthorizeOffer failed.");

            // #7 Deliberation.Extend applies FamilyPreferenceBps when wants==false (both needs at 80 >= Threshold 50)
            sa.SetInclination(new("amb", "survey", 80, 1, 0, "host"));
            sa.SetInclination(new("amb", "analysis", -80, 1, 0, "host"));
            Require(sa.SetAmbition(new("amb", "ambNeed", 1, 20, Depth: 3)
            {
                Rivals = [new Objective("focus", 20, Importance: 1)]
            }), "SetAmbition failed.");

            sa.AdvanceAutonomy(new(1, 16, 1));
            Require(sa.OrderStatus(new("ord-fw")).Pending?.Operation == "opMidLiked",
                $"FindWork equal-rank tie-break failed: expected faster opMidLiked, got {sa.OrderStatus(new("ord-fw")).Pending?.Operation}.");
            Require(sa.ReadAutonomy(new("amb")).Actor!.Step?.ActionId == "ambSurv",
                $"Deliberation.Extend failed to apply FamilyPreferenceBps: got {sa.ReadAutonomy(new("amb")).Actor!.Step?.ActionId}.");
            var agrStep = sa.ReadAutonomy(new("agr")).Actor!.Step!;
            Require(agrStep.ActionId == "agreeWork", $"Expected authorized agreeWork step, got {agrStep.ActionId}.");
            sa.RespondAutonomy(new("agr", agrStep.Token, true));
            var agrExp = sa.InclinationStatus(new("agr")).Actors.Single().FamilyExperience;
            Require(agrExp.Single(f => f.Family == "fieldwork").Wins == 1,
                "Settled agreement tagged with OfferTerm.Family must record a win in familyExperience.");
        }

        // C. Round 2 Challenger regressions: same-tick WitnessedCount halving immutability (R2-1),
        // shortage claim vs Think execution parity (R2-2), OfferTerm.Family override precedence + decline (R2-3),
        // and Deliberation.Extend multi-step first.Rule.Family accumulation (R2-4).
        string halfSlot = Path.Combine(root, "inclination-r2-halving.sim");
        var mfHalf = MakeManifest("inc-r2-half", "br2");
        using (var sh = EngineSession.Connect(mfHalf, halfSlot))
        {
            sh.BindActor(new("hk-half", "half", "explorer"));
            sh.DefineNeed(new("focus", 1000, 0));
            sh.DefineResource(new("rHalf", 20));
            sh.SupplyTarget(new("tHalf", "rHalf", 10, 1));
            sh.DefineAction(new("actHalf", 1, "rHalf", 1, 1, [new("focus", 5)]) { Family = "survey" });
            sh.AddNeed(new("half", "focus", 10));

            for (int i = 0; i < 62; i++)
                Require(sh.RecordFamilyExperience(new($"hw-{i}", "half", "survey", 0, true, "witness")), "hw failed.");
            Require(sh.RecordFamilyExperience(new("hl-0", "half", "survey", 0, false, "witness")), "hl failed.");

            var hd1 = sh.ChooseAction(new("half", 1, 0, [new("tHalf", 1)]));
            sh.ResolveAction(new("half", hd1.Intent!.IntentId, 1, true)); // (63, 1), WitnessedCount=63, tick=1
            Require(sh.RecordFamilyExperience(new("ev-half-loss", "half", "survey", 1, false, "witness")),
                "Same-tick witnessed loss failed."); // halves (63,1)->(31,0)+loss = (31,1)

            var hd2 = sh.ChooseAction(new("half", 2, 1, [new("tHalf", 1)]));
            sh.ResolveAction(new("half", hd2.Intent!.IntentId, 2, true)); // (32, 1), tick=2

            var histHalf = sh.InspectActor(new("half", View: "world", AsOfTick: 1))
                .Truth!.Inclinations!.FamilyExperience.Single(f => f.Family == "survey");
            Require(histHalf.Wins == 31 && histHalf.Losses == 1 && histHalf.LastTick == 1,
                $"Same-tick WitnessedCount halving immutability failed: got ({histHalf.Wins},{histHalf.Losses})@{histHalf.LastTick}.");
            sh.Save();
        }
        using (var shRe = EngineSession.Connect(mfHalf, halfSlot))
        {
            var reHalf = shRe.InspectActor(new("half", View: "world", AsOfTick: 1))
                .Truth!.Inclinations!.FamilyExperience.Single(f => f.Family == "survey");
            Require(reHalf.Wins == 31 && reHalf.Losses == 1,
                $"Reloaded same-tick WitnessedCount failed: got ({reHalf.Wins},{reHalf.Losses}).");
        }

        string r2AutoSlot = Path.Combine(root, "inclination-r2-auto.sim");
        var mfR2 = MakeManifest("inc-r2-auto", "br2", withSocial: true) with
        {
            Enable = ["identity", "behavior", "skills", "affect", "social", "deliberation", "network"]
        };
        using (var sr = EngineSession.Connect(mfR2, r2AutoSlot))
        {
            sr.DefineNeed(new("focus", 100, 0));
            sr.DefineNeed(new("ambNeed", 100, 0));
            sr.DefineNeed(new("fuel", 10, 0));
            sr.DefineResource(new("rNeed", 20));
            sr.DefineResource(new("rAgree", 20));
            sr.DefineResource(new("rPrepA", 20));
            sr.DefineResource(new("rPrepB", 20));
            sr.DefineResource(new("rFin", 20));
            sr.SupplyTarget(new("tNeed", "rNeed", 10, 1));
            sr.SupplyTarget(new("tAgree", "rAgree", 10, 1));
            sr.SupplyTarget(new("tPrepA", "rPrepA", 10, 1));
            sr.SupplyTarget(new("tPrepB", "rPrepB", 10, 1));
            sr.SupplyTarget(new("tFin", "rFin", 10, 1));

            sr.DefineAction(new("actNeed", 1, "rNeed", 1, 1, [new("focus", 20)]));
            sr.DefineAction(new("agreeRuleOvr", 1, "rAgree", 1, 1, [new("focus", 20)]) { AgreementOnly = true, Family = "ruleFam" });
            sr.DefineAction(new("prepBad", 1, "rPrepA", 1, 1, [new("fuel", 2)]) { Family = "analysis" });
            sr.DefineAction(new("prepGood", 1, "rPrepB", 1, 1, [new("fuel", 2)]) { Family = "survey" });
            sr.DefineAction(new("finishGoal", 1, "rFin", 1, 1, [new("fuel", -7), new("ambNeed", 20)]));

            sr.SetupAutonomy(new([new("hub", [], ["tNeed", "tAgree", "tPrepA", "tPrepB", "tFin"])], Execution: "host"));
            foreach (var who in new[] { "shPlan", "agrPre", "agrFail", "ambMulti", "partner" })
            {
                sr.BindActor(new($"hk-{who}", who, "explorer"));
                sr.AddNeed(new(who, "focus", who == "shPlan" ? 40 : who is "agrPre" or "agrFail" ? 80 : 100));
                sr.AddNeed(new(who, "ambNeed", who == "ambMulti" ? 80 : 100));
                sr.AddNeed(new(who, "fuel", who == "ambMulti" ? 5 : 10));
                sr.EnrollActor(new(who, "hub"));
                sr.ReportFacility(new(who, "hub", "dispatch", 1, 0, true, true, []));
            }

            // R2-2: Shortage Importance=18 (1800) < actNeed plan (60^2 - 40^2 = 2000), boosted to 2520 by +80 inclination:
            // must BOTH claim sh-pref AND start executing ord-sh-pref in the same turn (not execute actNeed while holding ticket)!
            sr.SetInclination(new("shPlan", "survey", 80, 1, 0, "host"));
            sr.DefineProcedure(new("shProc", 1, [new Operation("shOp", "raw", "done", 1) { Family = "survey" }]));
            sr.PostShortageOrder(new("sh-pref", "ord-sh-pref", "sub-sh-pref", 1, "raw", "shProc", 1, "done",
                "hub", "dispatch", 30, Importance: 18));

            // R2-3: OfferTerm.Family ("overrideFam") overrides ActionRule.Family ("ruleFam") on settlement (win & decline)
            foreach (var aWho in new[] { "agrPre", "agrFail" })
            {
                sr.SetInclination(new(aWho, "overrideFam", 80, 1, 0, "host"));
                sr.SetInclination(new(aWho, "ruleFam", -80, 1, 0, "host"));
                var pr = new Proposal($"p-{aWho}", 1, aWho, "partner", "dispatch", 5, [
                    new OfferTerm($"t-{aWho}", "agreeRuleOvr", 1, "tAgree", 0, 5) { Family = "overrideFam" }
                ]);
                sr.SubmitOffer(pr);
                var dec = sr.ConsiderOffer(new($"p-{aWho}", 1, aWho, "dispatch"));
                Require(dec.Decision == "accept", $"Expected accept with overrideFam for {aWho}.");
                Require(sr.AuthorizeOffer(new($"p-{aWho}", 1, aWho, "dispatch", dec.TermId!, dec.Token!, true)),
                    $"Authorize failed for {aWho}.");
            }

            // R2-4: Deliberation.Extend depth=1 must include prepBad (-80) vs prepGood (+80) on 2-step chain!
            sr.SetInclination(new("ambMulti", "survey", 80, 1, 0, "host"));
            sr.SetInclination(new("ambMulti", "analysis", -80, 1, 0, "host"));
            Require(sr.SetAmbition(new("ambMulti", "ambNeed", 1, 20, Depth: 3)
            {
                Rivals = [new Objective("fuel", 20, Importance: 1)]
            }), "ambMulti SetAmbition failed.");

            sr.AdvanceAutonomy(new(1, 32, 1));
            var shView = sr.ShortageStatus(new("sh-pref")).Tickets.Single();
            var shOrd = sr.OrderStatus(new("ord-sh-pref"));
            Require(shView.Claimant == "shPlan" && shOrd.Pending?.Operation == "shOp",
                $"R2-2 Shortage claim/Think mismatch: claimant={shView.Claimant}, pendingOp={shOrd.Pending?.Operation}.");
            var ambActor = sr.ReadAutonomy(new("ambMulti")).Actor!;
            Require(ambActor.Step?.ActionId == "prepGood" && ambActor.Search?.Depth == 2 && ambActor.Search?.Value > 800,
                $"R2-4 Multi-step Deliberation failed: step={ambActor.Step?.ActionId}, depth={ambActor.Search?.Depth}, value={ambActor.Search?.Value}.");

            var stPre = sr.ReadAutonomy(new("agrPre")).Actor!.Step!;
            var stFail = sr.ReadAutonomy(new("agrFail")).Actor!.Step!;
            sr.RespondAutonomy(new("agrPre", stPre.Token, true));
            sr.RespondAutonomy(new("agrFail", stFail.Token, false));

            var expPre = sr.InclinationStatus(new("agrPre")).Actors.Single().FamilyExperience;
            var expFail = sr.InclinationStatus(new("agrFail")).Actors.Single().FamilyExperience;
            Require(expPre.Single(f => f.Family == "overrideFam").Wins == 1 &&
                    expPre.All(f => f.Family != "ruleFam") &&
                    expFail.Single(f => f.Family == "overrideFam").Losses == 1 &&
                    expFail.All(f => f.Family != "ruleFam"),
                "R2-3 OfferTerm.Family failed to take precedence over ActionRule.Family on settlement.");
        }

        // D. Round 3 Challenger regression: Directions.Investigate applies Commitment.Family override (c.Family)
        string dirSlot = Path.Combine(root, "inclination-r3-directions.sim");
        var mfDir = MakeManifest("inc-r3-dir", "br2");
        using (var sd = EngineSession.Connect(mfDir, dirSlot))
        {
            sd.BindActor(new("hk-lead", "lead", "explorer"));
            sd.DefineNeed(new("focus", 100, 0));
            sd.DefineResource(new("rDir", 20));
            sd.SupplyTarget(new("tWest", "rDir", 10, 1));
            sd.SupplyTarget(new("tEast", "rDir", 10, 1));
            sd.DefineAction(new("actDir", 1, "rDir", 1, 1, [new("focus", 20)]) { Family = "ruleFam" });
            sd.DefineAction(new("actPlain", 1, "rDir", 1, 1, [new("focus", 20)]));
            sd.SetupAutonomy(new([
                new("hub", ["east", "west"], []),
                new("west", ["hub"], ["tWest"]),
                new("east", ["hub"], ["tEast"])
            ], Execution: "host"));
            sd.AddNeed(new("lead", "focus", 80));
            sd.EnrollActor(new("lead", "hub"));
            sd.BindActor(new("hk-overlap", "overlap", "explorer"));
            sd.AddNeed(new("overlap", "focus", 80));
            sd.EnrollActor(new("overlap", "east"));
            Require(sd.SetCommitment(new("overlap", "g-a-low", "dispatch", 1, "actPlain", 0, 10, 10, "tEast") { Family = "wrongFam" }),
                "Set g-a-low failed.");
            Require(sd.SetCommitment(new("overlap", "g-b-high", "dispatch", 1, "actPlain", 0, 10, 80, "tEast")),
                "Set g-b-high failed.");

            sd.SetInclination(new("lead", "goodFam", 80, 1, 0, "host"));
            sd.SetInclination(new("lead", "badFam", -80, 1, 0, "host"));
            Require(sd.SetCommitment(new("lead", "g-1-west", "dispatch", 1, "actDir", 0, 10, 20, "tWest") { Family = "badFam" }),
                "Set g-1-west failed.");
            Require(sd.SetCommitment(new("lead", "g-2-east", "dispatch", 1, "actDir", 0, 10, 20, "tEast") { Family = "goodFam" }),
                "Set g-2-east failed.");
            Require(sd.ReportDirection(new("lead", "g-1-west", 1, 1, 0, 10, "west", "tWest", "scout", "observed")),
                "Direction west failed.");
            Require(sd.ReportDirection(new("lead", "g-2-east", 1, 1, 0, 10, "east", "tEast", "scout", "observed")),
                "Direction east failed.");

            sd.AdvanceAutonomy(new(1, 16, 1));
            var stLead = sd.ReadAutonomy(new("lead")).Actor!;
            Require(stLead.Step?.Destination == "east" && stLead.Choice?.Reason == "investigate" &&
                    stLead.Choice?.GoalId == "g-2-east",
                $"R3-1 Directions.Investigate omitted c.Family: dest={stLead.Step?.Destination}, goal={stLead.Choice?.GoalId}.");
            var ovStep = sd.ReadAutonomy(new("overlap")).Actor!.Step!;
            Require(ovStep.ActionId == "actPlain" && sd.ReadAutonomy(new("overlap")).Actor!.Choice?.GoalId == "g-b-high",
                "Expected overlapping high-importance goal g-b-high to win.");
            sd.RespondAutonomy(new("overlap", ovStep.Token, true));
            Require(sd.InclinationStatus(new("overlap")).Actors.Single().FamilyExperience.Length == 0,
                "R4-1 Untagged winning commitment wrongly attributed settlement to overlapping goal's family.");
        }

        // E. Round 5 Challenger regression (R5-2): late decline (tick > End) on both agreement and commitment!
        string lateSlot = Path.Combine(root, "inclination-r5-late-decline.sim");
        var mfLate = MakeManifest("inc-r5-late", "br2", withSocial: true);
        using (var sl = EngineSession.Connect(mfLate, lateSlot))
        {
            sl.DefineNeed(new("focus", 100, 0));
            sl.DefineResource(new("rLate", 20));
            sl.DefineResource(new("rKeep", 20));
            sl.SupplyTarget(new("tLate", "rLate", 10, 1));
            sl.SupplyTarget(new("tKeep", "rKeep", 10, 1));
            sl.DefineAction(new("agreeLate", 1, "rLate", 1, 1, [new("focus", 20)]) { AgreementOnly = true, Family = "ruleFam" });
            sl.DefineAction(new("actCommLate", 1, "rLate", 1, 1, [new("focus", 20)]) { Family = "ruleFam" });
            sl.DefineAction(new("actKeep", 1, "rKeep", 1, 5, [new("focus", 20)]));
            sl.SetupAutonomy(new([new("hub", [], ["tLate", "tKeep"])], Execution: "host"));

            foreach (var who in new[] { "lateAgr", "lateCom", "ticker", "partner" })
            {
                sl.BindActor(new($"hk-{who}", who, "explorer"));
                sl.AddNeed(new(who, "focus", who == "ticker" ? 10 : 80));
                sl.EnrollActor(new(who, "hub"));
                sl.ReportFacility(new(who, "hub", "dispatch", 1, 0, true, true, []));
            }

            sl.SetInclination(new("lateAgr", "overrideFam", 80, 1, 0, "host"));
            sl.SetInclination(new("lateCom", "commFam", 80, 1, 0, "host"));
            var pLate = new Proposal("p-late", 1, "lateAgr", "partner", "dispatch", 3, [
                new OfferTerm("t-late", "agreeLate", 1, "tLate", 0, 3) { Family = "overrideFam" }
            ]);
            sl.SubmitOffer(pLate);
            var cLate = sl.ConsiderOffer(new("p-late", 1, "lateAgr", "dispatch"));
            Require(sl.AuthorizeOffer(new("p-late", 1, "lateAgr", "dispatch", cLate.TermId!, cLate.Token!, true)),
                "Authorize p-late failed.");
            Require(sl.SetCommitment(new("lateCom", "g-late", "dispatch", 1, "actCommLate", 0, 3, 50, "tLate") { Family = "commFam" }),
                "Set g-late failed.");

            // Tick 0 -> 1: lateAgr & lateCom start 1-tick steps (End=3) and wait at tick=1; ticker starts 5-tick actKeep (Due=5)
            sl.AdvanceAutonomy(new(1, 32, 1));
            var stAgr = sl.ReadAutonomy(new("lateAgr")).Actor!.Step!;
            var stCom = sl.ReadAutonomy(new("lateCom")).Actor!.Step!;

            // Advance to tick=5 (> End=3) via ticker's completion while lateAgr and lateCom remain Waiting
            sl.AdvanceAutonomy(new(5, 32, 2));
            Require(sl.InclinationStatus(new("lateAgr")).Tick == 5,
                $"Expected behavior clock at tick 5 > End=3, got {sl.InclinationStatus(new("lateAgr")).Tick}.");

            Reject<ArgumentException>(() => sl.RespondAutonomy(new("lateAgr", stAgr.Token, true)));
            sl.RespondAutonomy(new("lateAgr", stAgr.Token, false));
            sl.RespondAutonomy(new("lateCom", stCom.Token, false));

            var agrLateExp = sl.InclinationStatus(new("lateAgr")).Actors.Single().FamilyExperience;
            var comLateExp = sl.InclinationStatus(new("lateCom")).Actors.Single().FamilyExperience;
            Require(agrLateExp.Single(f => f.Family == "overrideFam").Losses == 1 &&
                    agrLateExp.All(f => f.Family != "ruleFam") &&
                    comLateExp.Single(f => f.Family == "commFam").Losses == 1 &&
                    comLateExp.All(f => f.Family != "ruleFam"),
                "R5-2 Late decline past End failed to record loss against OfferTerm.Family / Commitment.Family.");
        }
    }

    private const int HistoryLimit = 8192;

    // #312: both histories roll over at the limit instead of refusing for the rest of the world's life.
    public static void CheckRollover(string root)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            TestInclinationRollover(root, encoding);
            TestExperienceRollover(root, encoding);
        }
        TestAllCurrentInclinationsRefuse();
        Console.WriteLine("PASS: C# #312 inclination and witnessed-experience history rolls over without losing current state, repeat protection, same-tick order or save parity.");
    }

    private static string Row(EngineSession s, string actor, long? asOf = null) =>
        System.Text.Json.JsonSerializer.Serialize(s.InclinationStatus(new(actor, AsOfTick: asOf)).Actors.Single());

    // Changes one saved field and re-signs the section, so the structural checks are tested and not only the digest.
    private static void ResignAndExpect(HostManifest manifest, string slot, bool accepted, Action<JsonObject> mutate, Action<EngineSession>? use = null)
    {
        void Sign(JsonObject behavior)
        {
            var section = behavior["inclinations"]!.AsObject();
            mutate(section);
            section["digest"] = "";
            section["digest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(section.ToJsonString())));
        }
        if (!accepted) { TamperBehaviorAndExpectReject(manifest, slot, Sign); return; }
        bool opened = false;
        Exception? failed = null;
        try
        {
            TamperBehaviorAndExpectReject(manifest, slot, Sign, s =>
            {
                try { use?.Invoke(s); }
                catch (Exception ex) { failed = ex; }
            });
        }
        catch (Exception ex) when (ex.Message == "Expected Exception.") { opened = true; }
        Require(opened, "Control: a correctly re-signed save must open, or the tamper checks prove nothing.");
        if (failed != null) throw new Exception($"Re-signed save misbehaved: {failed.Message}", failed);
    }

    // Everything saved except the br2 save counter, which differs whenever one world was saved more often.
    private static string SavedWorld(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        byte[] body = raw[(nl + 1 + 32)..];
        if (Encoding.UTF8.GetString(raw, 0, nl + 1) == "SocietySim.Host/1\n") return Encoding.UTF8.GetString(body);
        using var decoded = new StreamReader(new BrotliStream(new MemoryStream(body), CompressionMode.Decompress), Encoding.UTF8);
        var world = JsonNode.Parse(decoded.ReadToEnd())!.AsObject();
        Require(world["epoch"]!.AsObject().Remove("sequence"), "Expected a br2 save counter.");
        return world.ToJsonString();
    }

    private static void ForagingWorld(EngineSession s, params string[] actors)
    {
        foreach (var who in actors) s.BindActor(new($"hk-{who}", who, "forager"));
        s.DefineNeed(new("food", 1_000, 0));
        s.DefineResource(new("canopy", 500));
        s.DefineResource(new("ground", 500));
        s.DefineAction(new("forageCanopy", 1, "canopy", 1, 1, [new("food", 1)]) { Family = "forage-canopy" });
        s.DefineAction(new("forageGround", 1, "ground", 1, 1, [new("food", 1)]) { Family = "forage-ground" });
        s.SupplyTarget(new("t-canopy", "canopy", 400, 1));
        s.SupplyTarget(new("t-ground", "ground", 400, 1));
        foreach (var who in actors) s.AddNeed(new(who, "food", 10));
    }

    private static void TestInclinationRollover(string root, string? encoding)
    {
        const int updates = HistoryLimit + 300;
        var mf = MakeManifest("inc-rollover", encoding);
        string Run(string name, params int[] stops)
        {
            string slot = Path.Combine(root, $"inc-rollover-{encoding ?? "plain"}-{name}.sim");
            var s = EngineSession.Connect(mf, slot);
            try
            {
                ForagingWorld(s, "keeper", "busy", "calm");
                Require(s.SetInclination(new("keeper", "forage-ground", 90, 1, 0, "upbringing")), "keeper setup failed.");
                for (int i = 0; i < updates; i++)
                {
                    string who = i % 3 == 0 ? "calm" : "busy";
                    long revision = who == "calm" ? i / 3 + 1 : i - i / 3;
                    Require(s.SetInclination(new(who, "wave", i % 201 - 100, revision, 0, "director")), $"update {i} was not applied.");
                    if (!stops.Contains(i)) continue;
                    s.Save();
                    s.Dispose();
                    s = EngineSession.Connect(mf, slot);
                }
                s.Save();
                return slot;
            }
            finally { s.Dispose(); }
        }

        string whole = Run("whole"), parts = Run("parts", 8_000, HistoryLimit - 2, HistoryLimit - 1, HistoryLimit, HistoryLimit + 150);
        Require(SavedWorld(whole) == SavedWorld(parts), "Saving during rollover changed the final checkpoint.");
        using (var s = EngineSession.Connect(mf, whole))
        {
            var view = s.InclinationStatus();
            Require(view.FoldedInclinations == updates + 1 - HistoryLimit && view.FoldedExperiences == null,
                $"Wrong folded count {view.FoldedInclinations}.");
            var heard = s.InclinationStatus(new(ListenerId: "calm"));
            Require(heard.FoldedInclinations == null, "A listener must not learn how much private history exists.");
            var busy = view.Actors.Single(a => a.ActorId == "busy").Inclinations.Single();
            Require(busy.Revision == updates - (updates + 2) / 3 && busy.Affinity == (updates - 1) % 201 - 100, "The newest inclination is wrong after rollover.");
            Require(view.Actors.Single(a => a.ActorId == "keeper").Inclinations.Single().Affinity == 90, "A current inclination was dropped.");
            Require(!s.SetInclination(new("keeper", "forage-ground", 90, 1, 0, "upbringing")), "An identical repeat must stay a no-op.");
            Reject<ArgumentException>(() => s.SetInclination(new("busy", "wave", 5, 3, 0, "director")), "next inclination revision");
            Require(s.ChooseAction(new("keeper", 1, 0, [new("t-canopy", 1), new("t-ground", 1)])).Intent?.ActionId == "forageGround",
                "The oldest inclination stopped steering choices after rollover.");
            Require(s.ChooseAction(new("calm", 1, 0, [new("t-canopy", 1), new("t-ground", 1)])).Intent?.ActionId == "forageCanopy",
                "Control: without that inclination the choice must differ.");
        }
        ResignAndExpect(mf, whole, true, _ => { });
        ResignAndExpect(mf, whole, false, x => x["foldedHistory"] = x["foldedHistory"]!.GetValue<long>() + 1);
        ResignAndExpect(mf, whole, false, x => x["foldedHistory"] = x["foldedHistory"]!.GetValue<long>() - 1);
        ResignAndExpect(mf, whole, false, x => x.Remove("foldedHistory"));
        ResignAndExpect(mf, whole, false, x => x["history"]!.AsArray().RemoveAt(HistoryLimit / 2));

        // A consistent save whose counter is close to overflow. The last accepted value must stay usable and never wrap.
        void Folded(JsonObject x, long target)
        {
            long added = target - x["foldedHistory"]!.GetValue<long>();
            x["foldedHistory"] = target;
            foreach (var u in x["history"]!.AsArray())
                if (u!["actorId"]!.GetValue<string>() == "busy") u["revision"] = checked(u["revision"]!.GetValue<long>() + added);
        }
        ResignAndExpect(mf, whole, true, x => Folded(x, long.MaxValue / 2), s =>
        {
            long next = s.InclinationStatus(new("busy")).Actors.Single().Inclinations.Single().Revision + 1;
            Reject<ArgumentException>(() => s.SetInclination(new("busy", "wave", 5, next, 0, "director")), "limit reached");
            Require(s.InclinationStatus().FoldedInclinations == long.MaxValue / 2, "A refused update changed the folded count.");
        });
        ResignAndExpect(mf, whole, false, x => Folded(x, long.MaxValue / 2 + 1));
    }

    private static void TestAllCurrentInclinationsRefuse()
    {
        using var s = EngineSession.Connect(MakeManifest("inc-all-current"));
        for (int a = 0; a <= HistoryLimit / 64; a++) s.BindActor(new($"hk-{a}", $"p{a}", "person"));
        for (int i = 0; i < HistoryLimit; i++) s.SetInclination(new($"p{i / 64}", $"f{i % 64}", 1, 1, 0, "host"));
        Reject<ArgumentException>(() => s.SetInclination(new($"p{HistoryLimit / 64}", "f0", 1, 1, 0, "host")), "limit reached");
        Require(s.InclinationStatus(new("p0")).FoldedInclinations == null, "A refused update must not drop history.");
        Require(s.SetInclination(new("p7", "f7", 2, 2, 0, "host")), "A replacement must fit when every entry is current.");
        Require(s.InclinationStatus().Actors.Sum(a => a.Inclinations.Length) == HistoryLimit, "A replacement dropped somebody's current inclination.");
    }

    private static void TestExperienceRollover(string root, string? encoding)
    {
        var mf = MakeManifest("exp-rollover", encoding);
        string[]? expected = null;
        string Run(string name, bool interrupt)
        {
            string slot = Path.Combine(root, $"exp-rollover-{encoding ?? "plain"}-{name}.sim");
            var s = EngineSession.Connect(mf, slot);
            void Pause()
            {
                if (!interrupt) return;
                s.Save();
                s.Dispose();
                s = EngineSession.Connect(mf, slot);
            }
            int noise = 0, wins = 0, losses = 0;
            void Noise(int count, long tick)
            {
                for (int i = 0; i < count; i++, noise++)
                {
                    bool win = noise % 7 < 3;
                    Require(s.RecordFamilyExperience(new($"n-{noise}", "noise", "chatter", tick, win, "witness")), $"noise {noise} was not applied.");
                    if (wins + losses >= 64) { wins /= 2; losses /= 2; }
                    if (win) wins++; else losses++;
                }
            }
            void Seen(string id, long tick, bool win) =>
                Require(s.RecordFamilyExperience(new(id, "ann", "forage-canopy", tick, win, "witness")), $"{id} was not applied.");
            try
            {
                ForagingWorld(s, "ann", "noise", "clock");
                Noise(8_000, 0);
                var held = s.ChooseAction(new("ann", 1, 0, [new("t-canopy", 1)]));
                var ticking = s.ChooseAction(new("clock", 1, 1, [new("t-ground", 1)]));
                // Same tick, and the 64-outcome halving makes the order observable: 62 seen, one own failure, 3 seen.
                for (int i = 0; i < 62; i++) Seen($"a-{i}", 1, true);
                s.ResolveAction(new("ann", held.Intent!.IntentId, 1, false));
                for (int i = 62; i < 65; i++) Seen($"a-{i}", 1, true);
                s.ResolveAction(new("clock", ticking.Intent!.IntentId, 2, true));
                Seen("a-later", 2, false);
                string before = Row(s, "ann", 1), live = Row(s, "ann");
                var past = s.InclinationStatus(new("ann", AsOfTick: 1)).Actors.Single().FamilyExperience.Single();
                Require(past.Wins == 33 && past.Losses == 0, $"Control: same-tick order gave {past.Wins}/{past.Losses}.");
                Noise(HistoryLimit - 8_066, 2);
                Require(s.InclinationStatus().FoldedExperiences == null, "Nothing may be dropped at exactly the limit.");
                Pause();
                Noise(1, 2);
                Pause();
                Noise(499, 2);
                Pause();
                var view = s.InclinationStatus();
                Require(view.FoldedExperiences == 500 && view.FoldedInclinations == null, $"Wrong folded count {view.FoldedExperiences}.");
                Require(s.InclinationStatus(new(ListenerId: "clock")).FoldedExperiences == null, "A listener must not learn how much private history exists.");
                Require(Row(s, "ann", 1) == before && Row(s, "ann") == live, "Dropping another actor's events changed this actor's history.");
                var chatter = view.Actors.Single(a => a.ActorId == "noise").FamilyExperience.Single();
                Require(chatter.Wins == wins && chatter.Losses == losses && chatter.WitnessedReasons.Length == noise - 500,
                    $"Counters {chatter.Wins}/{chatter.Losses} differ from a full replay {wins}/{losses}.");
                Reject<ArgumentException>(() => s.RecordFamilyExperience(new("n-0", "noise", "chatter", 0, true, "witness")), "tick must match");
                Require(!s.RecordFamilyExperience(new("a-later", "ann", "forage-canopy", 2, false, "witness")), "A retained repeat must stay a no-op.");
                expected ??= [Row(s, "ann"), Row(s, "noise")];
                Require(expected.SequenceEqual([Row(s, "ann"), Row(s, "noise")]), "Interrupted rollover reads differently.");
                s.Save();
                return slot;
            }
            finally { s.Dispose(); }
        }

        string whole = Run("whole", false), parts = Run("parts", true);
        Require(SavedWorld(whole) == SavedWorld(parts), "Saving during rollover changed the final checkpoint.");
        ResignAndExpect(mf, whole, true, _ => { });
        ResignAndExpect(mf, whole, false, x => x["foldedWitnessed"] = 0);
        ResignAndExpect(mf, whole, false, x => x["foldedWitnessed"] = -1);
        ResignAndExpect(mf, whole, false, x => x["witnessedEvents"]!.AsArray().RemoveAt(0));

        // Every tick accepts at most a full log of events, so the oldest retained tick limits how many can have been dropped.
        // Own outcomes are removed because they also cite the count and would hide a missing limit.
        void Dropped(JsonObject x, Func<long, long> pick)
        {
            Require(x.Remove("firsthandOutcomes"), "Expected own outcomes in this world.");
            var events = x["witnessedEvents"]!.AsArray();
            long oldest = events[0]!["tick"]!.GetValue<long>();
            x["foldedWitnessed"] = pick(HistoryLimit * (oldest + 1) - events.Count(e => e!["tick"]!.GetValue<long>() == oldest));
        }
        ResignAndExpect(mf, whole, true, x => Dropped(x, most => most), s =>
        {
            Require(s.RecordFamilyExperience(new("n-after", "noise", "chatter", 2, true, "witness")), "The highest possible count must keep working.");
            s.Save();
        });
        ResignAndExpect(mf, whole, false, x => Dropped(x, most => most + 1));
        ResignAndExpect(mf, whole, false, x => Dropped(x, _ => long.MaxValue));

        // One tick can still fill the log. Dropping an event whose tick is current would let its repeat count twice.
        string burstSlot = Path.Combine(root, $"exp-burst-{encoding ?? "plain"}.sim");
        var burstManifest = MakeManifest("exp-burst", encoding);
        using (var full = EngineSession.Connect(burstManifest, burstSlot))
        {
            ForagingWorld(full, "ann");
            for (int i = 0; i < HistoryLimit; i++) full.RecordFamilyExperience(new($"b-{i}", "ann", "chatter", 0, true, "witness"));
            full.Save();
        }
        ResignAndExpect(burstManifest, burstSlot, true, _ => { });
        ResignAndExpect(burstManifest, burstSlot, false, x => x["foldedWitnessed"] = 1);
        using var burst = EngineSession.Connect(MakeManifest("exp-burst"));
        ForagingWorld(burst, "ann");
        for (int i = 0; i < HistoryLimit; i++) burst.RecordFamilyExperience(new($"b-{i}", "ann", "chatter", 0, true, "witness"));
        Reject<ArgumentException>(() => burst.RecordFamilyExperience(new("b-over", "ann", "chatter", 0, true, "witness")), "limit reached");
        Require(!burst.RecordFamilyExperience(new("b-0", "ann", "chatter", 0, true, "witness")), "The first event of a full tick lost its repeat protection.");
        var move = burst.ChooseAction(new("ann", 1, 0, [new("t-canopy", 1)]));
        burst.ResolveAction(new("ann", move.Intent!.IntentId, 1, true));
        Require(burst.RecordFamilyExperience(new("b-next", "ann", "chatter", 1, true, "witness")), "The next tick must accept events again.");
    }
}
