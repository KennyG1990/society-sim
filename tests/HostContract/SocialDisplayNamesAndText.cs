#nullable enable
using System.Diagnostics;
using SocietySim.Hosting;

[RunsAlone]
internal static class SocialDisplayNamesAndTextContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.Ordinal))
                throw new Exception($"Expected '{contains}' in {typeof(T).Name}, got '{ex.Message}'.");
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"Expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"Expected {typeof(T).Name}, but call succeeded.");
    }

    public static void Check(string root)
    {
        CheckCapabilities();
        CheckRenameLeavesRevisionAndHelpContactIntact(root);
        CheckAttributionGuardsAndRenames(root);
        CheckTextValidationPropagationAndNetwork(root);
        CheckAlreadyObservedBehaviorAndRecall(root);
        CheckTellRefusalsAndTellableScaling(root);
        CheckDecisionPacketAndForkIsolation(root);
        CheckNoDisplayNameBaselineParity(root);
        CheckByteIdenticalSavesWhenUnused(root);
        Console.WriteLine("PASS: #372 Part 2 display names, social text, alreadyObserved, attribution guards, tellable O(N), and byte-identical saves.");
    }

    private static void CheckCapabilities()
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["displayName"].Module == "identity" && caps["displayName"].Version == 1, "Missing displayName capability v1.");
        Require(caps["socialText"].Module == "social" && caps["socialText"].Version == 1, "Missing socialText capability v1.");
        var ok = ModuleCatalog.Check(new(1, "w-caps", ["actorIds"], ["identity", "social"])
        {
            RequiresCapabilities = new Dictionary<string, int> { ["displayName"] = 1, ["socialText"] = 1 }
        });
        Require(ok.Ready, "Manifest requiring displayName and socialText should be ready.");
    }

    private static void CheckRenameLeavesRevisionAndHelpContactIntact(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"rename-help-{tag}.sim");
            var mf = new HostManifest(1, $"w-rename-{tag}", ["actorIds", "opportunities", "actionOutcomes"],
                ["identity", "behavior", "social"])
            { CheckpointEncoding = enc };

            using (var s = EngineSession.Connect(mf, slot))
            {
                Require(s.BindActor(new("h-seeker", "seeker", "person", Capabilities: ["witness"])
                { DisplayName = "Seeker" }), "Bind seeker failed.");
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"])
                { DisplayName = "Helper One" }), "Bind helper failed.");

                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("bed", 2));
                s.DefineAction(new("sleep", 1, "bed", 1, 2, [new("rest", 50)]));
                s.SetupAutonomy(new([new("camp", [], ["b1"])], Execution: "host"));
                s.AddNeed(new("seeker", "rest", 5));
                s.EnrollActor(new("seeker", "camp"));

                // Bind active HelpPolicy pinned to helper's IdentityRevision == 1
                s.SetHelpPolicy(new("seeker", 1, 0, 50, "rest", 20, 1, "camp-rest",
                    [new("helper", "camp-rest", true) { IdentityRevision = 1 }]));
                s.ReportReach(new($"w-rename-{tag}", "seeker", "helper", IdentityRevision: 1, Revision: 1,
                    Tick: 0, Until: 20, SiteId: "camp", Outcome: "camp-rest", Available: true, Permitted: true));

                // Display-name-only rename keeps Revision == 1 and leaves HelpPolicy contact working
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Chief Helper" }), "Rename helper failed.");
                var resolved = s.ResolveActor(new(ActorId: "helper"));
                Require(resolved != null && resolved.Revision == 1 && resolved.DisplayName == "Chief Helper",
                    "Display-name rename should preserve Revision == 1.");

                // Replay of identical rename returns applied: false
                Require(!s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Chief Helper" }), "Identical rename replay must return false.");

                // Invalid display names rejected cleanly
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Line1\nLine2" }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Line1\u2028Line2" }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "   " }), "displayName");
                Reject<ArgumentException>(() => s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = new string('x', 257) }), "displayName");

                // 256 chars accepted
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = new string('n', 256) }), "256-char display name should be accepted.");
                // Rename back cleanly to "Renamed Helper" before saving; also verify case-only rename + ApplyHostFrame atomic rollback/commit
                Require(s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "RENAMED HELPER" }), "Display name rename to RENAMED HELPER failed.");
                Require(s.ResolveActor(new(ActorId: "helper"))?.Revision == 1, "Pure display name rename must keep Revision == 1.");
                Require(!s.BindActor(new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "RENAMED HELPER" }), "Identical DisplayName replay must return false.");
                Reject<InvalidOperationException>(() => s.ApplyHostFrame(new(0, BindActors:
                [
                    new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Frame Rolled Back" },
                    new("h-bad", "helper", "person", ExpectedRevision: 1) { DisplayName = "Mismatch HostKey" }
                ])));
                Require(s.ResolveActor(new(ActorId: "helper"))?.DisplayName == "RENAMED HELPER",
                    "Failed ApplyHostFrame Phase 1 must roll back DisplayName cleanly.");
                var frameRes = s.ApplyHostFrame(new(0, BindActors:
                [
                    new("h-helper", "helper", "person", Roles: ["aid"], Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Renamed Helper" }
                ]));
                Require(frameRes.ActorsBound == 1 && s.ResolveActor(new(ActorId: "helper")) is { Revision: 1, DisplayName: "Renamed Helper" },
                    "ApplyHostFrame DisplayName update failed or unexpectedly raised Revision.");

                s.AdvanceAutonomy(new(2, 20, 1));
                var intent = s.ReadHelpIntent(new("seeker"));
                Require(intent != null && intent.Recipient == "helper" && intent.Outcome == "camp-rest",
                    $"Help contact pinned to IdentityRevision=1 failed after pure DisplayName rename ({tag}).");
                Require(s.RespondHelp(new("seeker", intent!.EpisodeId, intent.Revision, "helper", 2, "delivered")),
                    $"Help delivery failed after pure DisplayName rename ({tag}).");
                s.Save();
            }

            using (var re = EngineSession.Connect(mf, slot))
            {
                var helper = re.ResolveActor(new(ActorId: "helper"));
                Require(helper != null && helper.Revision == 1 && helper.DisplayName == "Renamed Helper",
                    $"Saved DisplayName/Revision did not survive reopen ({tag}).");
                // Structural role change still bumps Revision to 2
                Require(re.BindActor(new("h-helper", "helper", "person", Roles: ["leader"], Capabilities: ["witness"], ExpectedRevision: 1)
                { DisplayName = "Renamed Helper" }), "Role change failed.");
                Require(re.ResolveActor(new(ActorId: "helper"))?.Revision == 2, "Structural update must increment Revision.");
                // Clearing DisplayName to null preserves Revision while updating directory state
                Require(re.BindActor(new("h-helper", "helper", "person", Roles: ["leader"], Capabilities: ["witness"], ExpectedRevision: 2)
                { DisplayName = null }), "Clearing DisplayName failed.");
                var cleared = re.ResolveActor(new(ActorId: "helper"));
                Require(cleared != null && cleared.Revision == 2 && cleared.DisplayName == null,
                    "Clearing DisplayName should keep Revision == 2 and set DisplayName == null.");
            }
        }

        // Tampered displayName in saved snapshot throws InvalidDataException cleanly
        string badSlot = Path.Combine(root, "rename-tampered.sim");
        var badMf = new HostManifest(1, "w-rename-tamper", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(badMf, badSlot))
        {
            s.BindActor(new("h-a", "a", "person") { DisplayName = "Ada" });
            s.Save();
        }
        SaveEdits.Refuse(badMf, badSlot, "saved actor identity", doc =>
        {
            foreach (var actor in doc["identities"]!.AsArray())
                actor!["displayName"] = "Bad\nName";
        });
    }

    private static void CheckAttributionGuardsAndRenames(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"attrib-{tag}.sim");
            var mf = new HostManifest(1, $"w-attrib-{tag}", ["actorIds", "witnesses"],
                ["identity", "memory", "retrieval", "social"])
            { CheckpointEncoding = enc };

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("h-listener", "listener", "person", Capabilities: ["witness"]));
                s.BindActor(new("h-visitor", "visitor", "person", Capabilities: ["witness"]));
                s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"]) { DisplayName = "Ada" });
                s.BindActor(new("h-bob", "bob", "person", Capabilities: ["witness"]) { DisplayName = "Guard" });
                s.BindActor(new("h-carl", "carl", "person", Capabilities: ["witness"]) { DisplayName = "Guard" });
                s.BindActor(new("h-dan", "dan", "person", Capabilities: ["witness"]) { DisplayName = "visitor" }); // Collides with another actor's ID case-insensitively
                s.BindActor(new("h-self", "selfname", "person", Capabilities: ["witness"]) { DisplayName = "SelfName" }); // Matches only own ID -> allowed

                s.RecordSocial(new("s-ada", 1, "actor-ada", "see", Subject: "mill", Predicate: "wheel", Value: "fixed", Until: 30)
                { Text = "The mill wheel turns cleanly." });
                s.RecordSocial(new("t-ada", 1, "actor-ada", "tell", Other: "listener", Reference: "s-ada"));

                s.RecordSocial(new("s-bob", 1, "bob", "see", Subject: "gate", Predicate: "state", Value: "north-shut", Until: 30)
                { Text = "North gate is bolted." });
                s.RecordSocial(new("t-bob", 1, "bob", "tell", Other: "listener", Reference: "s-bob"));

                s.RecordSocial(new("s-carl", 1, "carl", "see", Subject: "gate", Predicate: "state", Value: "north-open", Until: 30)
                { Text = "North gate stands wide open." });
                s.RecordSocial(new("t-carl", 1, "carl", "tell", Other: "listener", Reference: "s-carl"));

                s.RecordSocial(new("s-dan", 1, "dan", "see", Subject: "dam", Predicate: "level", Value: "high", Until: 30)
                { Text = "River dam level is high." });
                s.RecordSocial(new("t-dan", 1, "dan", "tell", Other: "listener", Reference: "s-dan"));

                s.RecordSocial(new("s-self", 1, "selfname", "see", Subject: "pier", Predicate: "deck", Value: "dry", Until: 30)
                { Text = "Pier deck is dry." });
                s.RecordSocial(new("t-self", 1, "selfname", "tell", Other: "listener", Reference: "s-self"));

                // SearchContext indexes SourceName cleanly even when text uses different terms
                var byName = s.SearchContext(new("listener", "Ada wheel", 1, ListenerId: "visitor"));
                Require(byName.Hits.Any(h => h.Evidence.Source == "actor-ada" && h.Evidence.SourceName == "Ada" &&
                        h.Evidence.Text == "Ada told me The mill wheel turns cleanly."),
                    "Search by DisplayName failed to find Ada's report.");

                // Case A: Unique unambiguous DisplayName works in account, spoken, and sourced modes
                var uniqSourced = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var uniqRes = s.ResolveReply(new(uniqSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(uniqRes.Text == "Ada told me The mill wheel turns cleanly.",
                    $"Unique DisplayName sourced reply mismatch: {uniqRes.Text}");

                var uniqSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var uniqPending = s.ResolveReply(new(uniqSpoken.Turn, """{"choice":1,"line":"Ada told me the wheel turns cleanly."}"""));
                Require(uniqPending.Status == "needs-review", "Valid DisplayName attribution should reach review.");
                var uniqConf = s.ConfirmReply(new(uniqSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(uniqConf.Text == "Ada told me the wheel turns cleanly.",
                    $"Unique DisplayName spoken confirm failed: {uniqConf.Text}");

                // Case B (Failure test #3): Two sources with same DisplayName "Guard" in one packet -> rejected in favor of ActorId
                var dupTurn = s.PrepareReply(new(new("listener", "gate bolted open", 1, ListenerId: "visitor"), Presentation: "sourced"));
                Require(dupTurn.Options.Length == 2 && dupTurn.Options.All(o => o.Account.SourceName == "Guard"),
                    "Expected two Guard reports in duplicate-name packet.");
                var dupPending = s.ResolveReply(new(dupTurn.Turn, """{"outcome":"accounts","choices":[1,2]}"""));
                var dupConf = s.ConfirmReply(new(dupTurn.Turn, """{"choices":[1,2],"disagree":true,"direct":false}"""));
                Require(dupConf.Text.Contains("My source was bob:", StringComparison.Ordinal) &&
                        dupConf.Text.Contains("My source was carl:", StringComparison.Ordinal),
                    $"Duplicate DisplayName 'Guard' must fall back to actorIds bob/carl, got: {dupConf.Text}");

                var dupSpoken = s.PrepareReply(new(new("listener", "gate bolted open", 1, ListenerId: "visitor"), Presentation: "spoken"));
                int guardChoice = Array.FindIndex(dupSpoken.Options, o => o.Account.Source == "bob") + 1;
                var dupSpokenPending = s.ResolveReply(new(dupSpoken.Turn, $"{{\"choice\":{guardChoice},\"line\":\"Guard told me the north gate is bolted.\"}}"));
                Require(dupSpokenPending.Status == "needs-review",
                    $"Expected pending-support review in spoken mode, got {dupSpokenPending.Status}/{dupSpokenPending.Reason}");
                var dupSpokenConf = s.ConfirmReply(new(dupSpoken.Turn, """{"supported":true,"quote":"North gate is bolted."}"""));
                Require(dupSpokenConf.Reason == "selected-account" && dupSpokenConf.Text.StartsWith("My source was bob:", StringComparison.Ordinal),
                    $"Duplicate DisplayName prose in spoken mode must not be trusted without actorId: {dupSpokenConf.Text}");

                // Case C (Failure test #4): DisplayName colliding with another actor's ID ("visitor") is refused; ActorId works
                var idCollideSourced = s.PrepareReply(new(new("listener", "dam level", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var idCollideRes = s.ResolveReply(new(idCollideSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(idCollideRes.Text.StartsWith("My source was dan:", StringComparison.Ordinal),
                    $"Colliding DisplayName must fall back to actorId 'dan': {idCollideRes.Text}");

                var idCollideSpoken = s.PrepareReply(new(new("listener", "dam level", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var idCollidePending = s.ResolveReply(new(idCollideSpoken.Turn, """{"choice":1,"line":"visitor told me river dam is high."}"""));
                Require(idCollidePending.Status == "needs-review",
                    $"Expected pending-support review in spoken mode, got {idCollidePending.Status}/{idCollidePending.Reason}");
                var idCollideConf = s.ConfirmReply(new(idCollideSpoken.Turn, """{"supported":true,"quote":"River dam level is high."}"""));
                Require(idCollideConf.Reason == "selected-account" && idCollideConf.Text.StartsWith("My source was dan:", StringComparison.Ordinal),
                    $"Colliding DisplayName spoken prose must fall back to 'dan': {idCollideConf.Text}");

                // Case C2: SelfName matching only its own ActorId works cleanly; when renamed, case-fold to own ID must NOT bypass fallback!
                var selfTurn = s.PrepareReply(new(new("listener", "pier deck", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var selfRes = s.ResolveReply(new(selfTurn.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(selfRes.Text == "SelfName told me Pier deck is dry.", $"Own-ID case-variant DisplayName should be accepted: {selfRes.Text}");
                var selfRenameSourced = s.PrepareReply(new(new("listener", "pier deck", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var selfRenameSpoken = s.PrepareReply(new(new("listener", "pier deck", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var selfPendingWhileValid = s.ResolveReply(new(selfRenameSpoken.Turn, """{"choice":1,"line":"SelfName told me the pier deck is dry."}"""));
                Require(selfPendingWhileValid.Status == "needs-review", "Expected review before selfname rename.");

                // Substring DisplayName ("pref smith" vs ActorId "pref") + identical exact DisplayName/ActorId ("exact" / "exact") guards
                s.BindActor(new("h-pref", "pref", "person", Capabilities: ["witness"]) { DisplayName = "Pref Smith" });
                s.BindActor(new("h-exact", "exact", "person", Capabilities: ["witness"]) { DisplayName = "exact" });
                s.BindActor(new("h-exact2", "exact2", "person", Capabilities: ["witness"]) { DisplayName = "exact" });
                s.RecordSocial(new("s-pref", 1, "pref", "see", Subject: "quarry", Predicate: "slate", Value: "split", Until: 30)
                { Text = "The quarry slate split cleanly." });
                s.RecordSocial(new("t-pref", 1, "pref", "tell", Other: "listener", Reference: "s-pref"));
                s.RecordSocial(new("s-exact", 1, "exact", "see", Subject: "tower", Predicate: "bell", Value: "cracked", Until: 30)
                { Text = "Tower bell is cracked." });
                s.RecordSocial(new("t-exact", 1, "exact", "tell", Other: "listener", Reference: "s-exact"));
                s.RecordSocial(new("s-exact2", 1, "exact2", "see", Subject: "tower", Predicate: "bell", Value: "sound", Until: 30)
                { Text = "Tower bell rings true." });
                s.RecordSocial(new("t-exact2", 1, "exact2", "tell", Other: "listener", Reference: "s-exact2"));

                var prefRenameSpoken = s.PrepareReply(new(new("listener", "quarry slate", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.ResolveReply(new(prefRenameSpoken.Turn, """{"choice":1,"line":"pref smith said the quarry slate split."}"""));
                Require(s.BindActor(new("h-pref", "pref", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Renamed Pref" }),
                    "Rename pref failed.");
                Require(s.BindActor(new("h-self", "selfname", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "RenamedSelf" }),
                    "Rename selfname failed.");

                var selfAfterSourced = s.ResolveReply(new(selfRenameSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(selfAfterSourced.Text == "My source was selfname: SelfName told me Pier deck is dry.",
                    $"Case-folded DisplayName/ActorId must still fall back after rename in sourced mode: {selfAfterSourced.Text}");
                var selfAfterSpoken = s.ConfirmReply(new(selfRenameSpoken.Turn, """{"supported":true,"quote":"Pier deck is dry."}"""));
                Require(selfAfterSpoken.Reason == "review-selected-account" &&
                        selfAfterSpoken.Text == "My source was selfname: SelfName told me Pier deck is dry.",
                    $"Case-folded DisplayName/ActorId must still fall back after rename in spoken mode: {selfAfterSpoken.Text}");
                var prefAfterSpoken = s.ConfirmReply(new(prefRenameSpoken.Turn, """{"supported":true,"quote":"The quarry slate split cleanly."}"""));
                Require(prefAfterSpoken.Reason == "review-selected-account" &&
                        prefAfterSpoken.Text == "My source was pref: Pref Smith told me The quarry slate split cleanly.",
                    $"Substring DisplayName prose must fall back to 'My source was pref:', got: {prefAfterSpoken.Text}");

                var exactDupSourced = s.PrepareReply(new(new("listener", "tower bell", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var exactDupRes = s.ResolveReply(new(exactDupSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(exactDupRes.Text == "My source was exact: exact told me Tower bell is cracked.",
                    $"Duplicate exact DisplayName==ActorId must fall back to 'My source was exact:', got: {exactDupRes.Text}");
                var exactDupSpoken = s.PrepareReply(new(new("listener", "tower bell", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.ResolveReply(new(exactDupSpoken.Turn, """{"choice":1,"line":"exact said the tower bell is cracked."}"""));
                var exactDupConf = s.ConfirmReply(new(exactDupSpoken.Turn, """{"supported":true,"quote":"Tower bell is cracked."}"""));
                Require(exactDupConf.Reason == "selected-account" &&
                        exactDupConf.Text == "My source was exact: exact told me Tower bell is cracked.",
                    $"Duplicate exact DisplayName==ActorId spoken prose must fall back safely: {exactDupConf.Text}");

                // Case D (Failure test #2): Rename between PrepareReply and ResolveReply / ConfirmReply
                var renameBeforeResolveSourced = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                var renameBeforeResolveSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                var renameBeforeConfirmSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                // Advance ResolveReply on renameBeforeConfirmSpoken WHILE DisplayName is still "Ada", then rename before ConfirmReply!
                var pendingWhileAda = s.ResolveReply(new(renameBeforeConfirmSpoken.Turn, """{"choice":1,"line":"Ada told me wheel works."}"""));
                Require(pendingWhileAda.Status == "needs-review", "Expected pending review before rename.");

                Require(s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Clara" }),
                    "Rename Ada->Clara failed.");

                var afterRenameSourced = s.ResolveReply(new(renameBeforeResolveSourced.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(afterRenameSourced.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker in sourced ResolveReply must fall back to 'actor-ada': {afterRenameSourced.Text}");

                s.ResolveReply(new(renameBeforeResolveSpoken.Turn, """{"choice":1,"line":"Ada told me the wheel turns."}"""));
                var afterRenameSpoken = s.ConfirmReply(new(renameBeforeResolveSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(afterRenameSpoken.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker in spoken ResolveReply must fall back to 'actor-ada': {afterRenameSpoken.Text}");

                var afterRenameMidReview = s.ConfirmReply(new(renameBeforeConfirmSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(afterRenameMidReview.Reason == "review-selected-account" &&
                        afterRenameMidReview.Text.StartsWith("My source was actor-ada:", StringComparison.Ordinal),
                    $"Renamed speaker between ResolveReply and ConfirmReply must fall back to 'actor-ada': {afterRenameMidReview.Text}");

                // ActorId always works even after rename (both explicit "actor-ada" standalone and when SourceName "Ada" was a substring of ActorId!)
                var renameUsesIdSpoken = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.ResolveReply(new(renameUsesIdSpoken.Turn, """{"choice":1,"line":"Clara (actor-ada) told me wheel turns."}"""));
                var okWithId = s.ConfirmReply(new(renameUsesIdSpoken.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(okWithId.Text == "Clara (actor-ada) told me wheel turns.", "Authoritative actorId must always pass attribution.");

                // Hyphen lookalike "actor-ada-2" must NOT satisfy "actor-ada" attribution check (both when canUseName=true and canUseName=false)
                s.BindActor(new("h-ada2", "actor-ada-2", "person", Capabilities: ["witness"]) { DisplayName = "Ada Two" });
                var lookalikePreRename = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Clara Two" });
                s.ResolveReply(new(lookalikePreRename.Turn, """{"choice":1,"line":"actor-ada-2 told me the wheel turns."}"""));
                var lookalikeFalseConf = s.ConfirmReply(new(lookalikePreRename.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(lookalikeFalseConf.Reason == "selected-account" &&
                        lookalikeFalseConf.Text == "My source was actor-ada: Clara told me The mill wheel turns cleanly.",
                    $"Lookalike 'actor-ada-2' must not bypass canUseName=false fallback: {lookalikeFalseConf.Text}");

                var lookalikeTurn = s.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.ResolveReply(new(lookalikeTurn.Turn, """{"choice":1,"line":"actor-ada-2 told me the wheel turns."}"""));
                var lookalikeConf = s.ConfirmReply(new(lookalikeTurn.Turn, """{"supported":true,"quote":"The mill wheel turns cleanly."}"""));
                Require(lookalikeConf.Reason == "selected-account" && lookalikeConf.Text == "Clara Two told me The mill wheel turns cleanly.",
                    $"Lookalike hyphenated ID 'actor-ada-2' must not pass as 'actor-ada': {lookalikeConf.Text}");
                s.BindActor(new("h-ada", "actor-ada", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Clara" });

                // Word-splitting "Goldsmith" must NOT match "smith" when SourceName="Gold" and canUseName=false
                s.BindActor(new("h-smith", "smith", "person", Capabilities: ["witness"]) { DisplayName = "Gold" });
                s.RecordSocial(new("s-smith", 1, "smith", "see", Subject: "anvil", Predicate: "crack", Value: "welded", Until: 30)
                { Text = "The forge anvil is welded." });
                s.RecordSocial(new("t-smith", 1, "smith", "tell", Other: "listener", Reference: "s-smith"));
                var smithSplitTurn = s.PrepareReply(new(new("listener", "forge anvil welded", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.BindActor(new("h-smith", "smith", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Silver" });
                s.ResolveReply(new(smithSplitTurn.Turn, """{"choice":1,"line":"Goldsmith told me forge anvil is welded."}"""));
                var smithWordSplitConf = s.ConfirmReply(new(smithSplitTurn.Turn, """{"supported":true,"quote":"The forge anvil is welded."}"""));
                Require(smithWordSplitConf.Reason == "selected-account" &&
                        smithWordSplitConf.Text == "My source was smith: Gold told me The forge anvil is welded.",
                    $"Word-split 'Goldsmith' must not pass as 'smith': {smithWordSplitConf.Text}");

                s.BindActor(new("h-sub", "sub-subname", "person", Capabilities: ["witness"]) { DisplayName = "subname" });
                s.RecordSocial(new("s-sub", 1, "sub-subname", "see", Subject: "lathe", Predicate: "belt", Value: "tight", Until: 30)
                { Text = "The lathe belt is tight." });
                s.RecordSocial(new("t-sub", 1, "sub-subname", "tell", Other: "listener", Reference: "s-sub"));
                var subPrepared = s.PrepareReply(new(new("listener", "lathe belt tight", 1, ListenerId: "visitor"), Presentation: "spoken"));
                s.BindActor(new("h-sub", "sub-subname", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "UpdatedSub" });
                s.ResolveReply(new(subPrepared.Turn, """{"choice":1,"line":"sub-subname told me lathe belt holds tight."}"""));
                var subOk = s.ConfirmReply(new(subPrepared.Turn, """{"supported":true,"quote":"The lathe belt is tight."}"""));
                Require(subOk.Reason == "model-wording-reviewed" && subOk.Text == "sub-subname told me lathe belt holds tight.",
                    $"Standalone ActorId containing refused DisplayName must pass: {subOk.Text}");

                // Sibling actor renamed to duplicate DisplayName AFTER PrepareReply triggers fallback on ResolveReply/ConfirmReply
                s.BindActor(new("h-sib1", "sib1", "person", Capabilities: ["witness"]) { DisplayName = "Warden" });
                s.BindActor(new("h-sib2", "sib2", "person", Capabilities: ["witness"]) { DisplayName = "Scout" });
                s.RecordSocial(new("s-sib1", 1, "sib1", "see", Subject: "weir", Predicate: "sluice", Value: "shut", Until: 30)
                { Text = "Upper weir sluice is shut." });
                s.RecordSocial(new("t-sib1", 1, "sib1", "tell", Other: "listener", Reference: "s-sib1"));
                s.RecordSocial(new("s-sib2", 1, "sib2", "see", Subject: "weir", Predicate: "sluice", Value: "open", Until: 30)
                { Text = "Lower weir sluice stands open." });
                s.RecordSocial(new("t-sib2", 1, "sib2", "tell", Other: "listener", Reference: "s-sib2"));
                var sibTurn = s.PrepareReply(new(new("listener", "weir sluice", 1, ListenerId: "visitor"), Presentation: "sourced"));
                Require(sibTurn.Options.Length == 2, "Expected both weir sluice accounts in sibling packet.");
                s.BindActor(new("h-sib2", "sib2", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Warden" });
                int sib1Choice = Array.FindIndex(sibTurn.Options, o => o.Account.Source == "sib1") + 1;
                var sibRes = s.ResolveReply(new(sibTurn.Turn, $"{{\"outcome\":\"accounts\",\"choices\":[{sib1Choice}]}}"));
                Require(sibRes.Text == "My source was sib1: Warden told me Upper weir sluice is shut.",
                    $"Sibling renamed to duplicate 'Warden' mid-turn must force ActorId fallback: {sibRes.Text}");

                // Sibling renamed between ResolveReply and ConfirmReply (both spoken and sourced)
                Require(s.BindActor(new("h-sib1", "sib1", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Harbor" }),
                    "Rename sib1 failed.");
                Require(s.BindActor(new("h-sib2", "sib2", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "HarborTwo" }),
                    "Rename sib2 failed.");
                var sibSpokenMid = s.PrepareReply(new(new("listener", "weir sluice", 1, ListenerId: "visitor"), Presentation: "spoken"));
                int sib2Choice = Array.FindIndex(sibSpokenMid.Options, o => o.Account.Source == "sib2") + 1;
                s.ResolveReply(new(sibSpokenMid.Turn, $"{{\"choice\":{sib2Choice},\"line\":\"HarborTwo said the lower weir sluice stands open.\"}}"));
                var sibSourcedMid = s.PrepareReply(new(new("listener", "weir sluice", 1, ListenerId: "visitor"), Presentation: "sourced"));
                s.ResolveReply(new(sibSourcedMid.Turn, """{"outcome":"accounts","choices":[1,2]}"""));
                Require(s.BindActor(new("h-sib2", "sib2", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Harbor" }),
                    "Rename sib2 to duplicate 'Harbor' mid-review failed.");
                var sibSpokenMidConf = s.ConfirmReply(new(sibSpokenMid.Turn, """{"supported":true,"quote":"Lower weir sluice stands open."}"""));
                Require(sibSpokenMidConf.Reason == "review-selected-account" &&
                        sibSpokenMidConf.Text == "My source was sib2: HarborTwo told me Lower weir sluice stands open.",
                    $"Mid-review sibling duplicate in spoken ConfirmReply must fall back: {sibSpokenMidConf.Text}");
                var sibSourcedMidConf = s.ConfirmReply(new(sibSourcedMid.Turn, """{"choices":[1,2],"disagree":true,"direct":false}"""));
                Require(sibSourcedMidConf.Text.Contains("My source was sib1:", StringComparison.Ordinal) &&
                        sibSourcedMidConf.Text.Contains("My source was sib2:", StringComparison.Ordinal),
                    $"Mid-review sibling duplicate in sourced ConfirmReply must fall back: {sibSourcedMidConf.Text}");

                s.Save();
            }

            // Reopen after save sees updated DisplayName "Clara" and no stale "Ada"
            using (var re = EngineSession.Connect(mf, slot))
            {
                var turn = re.PrepareReply(new(new("listener", "mill wheel", 1, ListenerId: "visitor"), Presentation: "sourced"));
                Require(turn.Options[0].Account.SourceName == "Clara" && turn.Options[0].Account.Text.StartsWith("Clara told me ", StringComparison.Ordinal),
                    $"Post-reopen DisplayName mismatch ({tag}).");
                var res = re.ResolveReply(new(turn.Turn, """{"outcome":"accounts","choices":[1]}"""));
                Require(res.Text == "Clara told me The mill wheel turns cleanly.", $"Post-reopen sourced reply mismatch ({tag}).");
            }
        }
    }

    private static void CheckTextValidationPropagationAndNetwork(string root)
    {
        string slot = Path.Combine(root, "social-text.sim");
        var mf = new HostManifest(1, "w-social-text", ["actorIds", "witnesses"],
            ["identity", "memory", "retrieval", "social", "network"]);

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"]) { DisplayName = "Ari" });
            s.BindActor(new("h-b", "b", "person", Capabilities: ["witness"]) { DisplayName = "Bryn" });
            s.BindActor(new("h-c", "c", "person", Capabilities: ["witness"]) { DisplayName = "Corin" });
            s.BindActor(new("h-liar", "liar", "person", Capabilities: ["witness"]) { DisplayName = "Liar" });

            // Text validation rejections
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-nl", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Line 1\nLine 2" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ls", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Line 1\u2029Line 2" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ctrl", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = "Bad\ttab" }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-len", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear")
            { Text = new string('t', 513) }), "text");
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-kind", 0, "a", "talk", Value: "on")
            { Text = "Unsupported text kind" }));

            // True observation with 512-char boundary text + 2-hop relay + DisplayNames
            string edgeText = "courieredge " + new string('a', 500);
            s.RecordSocial(new("see-edge", 0, "a", "see", Subject: "ridge", Predicate: "path", Value: "clear", Until: 30) { Text = edgeText });
            s.RecordSocial(new("see-story", 1, "a", "see", Subject: "bridge", Predicate: "state", Value: "out", Until: 30)
            { Text = "The west bridge washed out at dawn." });
            s.RecordSocial(new("tell-ab", 1, "a", "tell", Other: "b", Reference: "see-story"));
            s.RecordSocial(new("tell-bc", 1, "b", "tell", Other: "c", Reference: "see-story"));

            var aCtx = s.SearchContext(new("a", "bridge washed out", 1, Domain: "intelligence"));
            Require(aCtx.Hits.Any(h => h.Evidence.Basis == "witnessed" && h.Evidence.SourceName == null &&
                    h.Evidence.Text == "The west bridge washed out at dawn."),
                "Firsthand witnessed text must keep SourceName null.");

            var bCtx = s.SearchContext(new("b", "bridge washed out", 1, Domain: "intelligence"));
            Require(bCtx.Hits.Any(h => h.Evidence.Text == "Ari told me The west bridge washed out at dawn."),
                "1-hop text + DisplayName formatting mismatch.");

            var cCtx = s.SearchContext(new("c", "bridge washed out", 1, Domain: "intelligence"));
            Require(cCtx.Hits.Any(h => h.Evidence.Text == "Bryn told me (via 2 hops from Ari) The west bridge washed out at dawn."),
                "2-hop text + DisplayName formatting mismatch.");

            // Multi-hop observer DisplayName colliding with another actor's ID or sharing duplicate DisplayName falls back to Observer ActorId
            s.BindActor(new("h-obs-col", "obs-col", "person", Capabilities: ["witness"]) { DisplayName = "c" });
            s.BindActor(new("h-obs-dup1", "obs-dup1", "person", Capabilities: ["witness"]) { DisplayName = "EchoName" });
            s.BindActor(new("h-obs-dup2", "obs-dup2", "person", Capabilities: ["witness"]) { DisplayName = "EchoName" });
            s.RecordSocial(new("see-obs-col", 1, "obs-col", "see", Subject: "canal", Predicate: "lock", Value: "clear", Until: 30)
            { Text = "Canal lock is clear." });
            s.RecordSocial(new("tell-obs-col-1", 1, "obs-col", "tell", Other: "b", Reference: "see-obs-col"));
            s.RecordSocial(new("tell-obs-col-2", 1, "b", "tell", Other: "c", Reference: "see-obs-col"));
            var obsColCtx = s.SearchContext(new("c", "canal lock", 1, Domain: "intelligence"));
            Require(obsColCtx.Hits.Any(h => h.Evidence.Text == "Bryn told me (via 2 hops from obs-col) Canal lock is clear."),
                "2-hop colliding observer DisplayName must fall back to observer ActorId.");

            s.RecordSocial(new("see-obs-dup", 1, "obs-dup1", "see", Subject: "cistern", Predicate: "depth", Value: "full", Until: 30)
            { Text = "South cistern is full." });
            s.RecordSocial(new("tell-obs-dup-1", 1, "obs-dup1", "tell", Other: "b", Reference: "see-obs-dup"));
            s.RecordSocial(new("tell-obs-dup-2", 1, "b", "tell", Other: "c", Reference: "see-obs-dup"));
            var obsDupCtx = s.SearchContext(new("c", "cistern", 1, Domain: "intelligence"));
            Require(obsDupCtx.Hits.Any(h => h.Evidence.Text == "Bryn told me (via 2 hops from obs-dup1) South cistern is full."),
                "2-hop duplicate observer DisplayName must fall back to observer ActorId.");

            // Custom Text on explicit lie (and null on spontaneous lie)
            s.RecordSocial(new("pers-liar", 1, "liar", "personality")
            {
                Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10)
            });
            s.RecordSocial(new("lie-custom", 1, "liar", "lie", Other: "b", Subject: "bridge", Predicate: "state", Value: "intact", Until: 30)
            { Text = "The bridge timbers are freshly tarred." });
            var lieCtx = s.SearchContext(new("liar", "freshly tarred", 1, ListenerId: "b", Domain: "intelligence"));
            Require(lieCtx.Hits.Any(h => h.Evidence.Basis == "deception" &&
                    h.Evidence.SourceName == "Liar" &&
                    h.Evidence.Text == "The bridge timbers are freshly tarred."),
                "VisibleDeceptions failed to project custom lie text and SourceName.");

            // SettlementNetwork delayed courier preserves Text across sites
            s.DefineSettlement(new("def-west", 1, "west"));
            s.DefineSettlement(new("def-east", 1, "east"));
            s.DefineRoute(new("def-route", 1, "road", "west", "east", 2, 2));
            s.SendDelayedMessage(new("courier-msg", 1, "a", "c", "west", "east", RouteId: "road", SourceEventId: "see-edge"));
            s.DeliverDelayedMessages(new("deliver-ok", 3));
            var cCourier = s.SearchContext(new("c", "courieredge", 3, Domain: "intelligence"));
            Require(cCourier.Hits.Any(h => h.Evidence.Text == $"Ari told me {edgeText}"),
                "Courier delivery failed to preserve 512-char custom Text.");

            // Multi-hop observer mid-turn mutations (rename, clear, duplicate, ActorId collision) between PrepareReply and Resolve/Confirm
            var obsRenSrc = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "sourced"));
            var obsRenAcct = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "account"));
            var obsRenSpkBefore = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "spoken"));
            var obsRenSpkMid = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "spoken"));
            var obsSourcedMid = s.PrepareReply(new(new("c", "bridge canal", 1), Presentation: "sourced"));
            s.ResolveReply(new(obsRenSpkMid.Turn, """{"choice":1,"line":"Bryn told me via Ari the west bridge washed out."}"""));
            var obsSourcedMidPending = s.ResolveReply(new(obsSourcedMid.Turn, """{"outcome":"accounts","choices":[1,2]}"""));
            Require(obsSourcedMidPending.Status == "needs-review" && obsSourcedMidPending.ReviewMessages is { Length: 2 } &&
                    obsSourcedMidPending.ReviewMessages![1].Content.Contains("\"relayObserver\":\"a\"", StringComparison.Ordinal) &&
                    obsSourcedMidPending.ReviewMessages![1].Content.Contains("\"relayObserverName\":\"Ari\"", StringComparison.Ordinal) &&
                    obsSourcedMidPending.ReviewMessages![1].Content.Contains("(via 2 hops from obs-col)", StringComparison.Ordinal) &&
                    !obsSourcedMidPending.ReviewMessages![1].Content.Contains("\"relayObserver\":\"obs-col\"", StringComparison.Ordinal) &&
                    !obsSourcedMidPending.ReviewMessages![1].Content.Contains("\"relayObserverName\":\"c\"", StringComparison.Ordinal),
                $"Multi-clause 2-hop sourced reply should reach review with masked relayObserver metadata only: {obsSourcedMidPending.ReviewMessages?.LastOrDefault()?.Content}");

            Require(s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Ari Two" }),
                "Observer rename Ari->Ari Two failed.");

            var obsRenSrcRes = s.ResolveReply(new(obsRenSrc.Turn, """{"outcome":"accounts","choices":[1]}"""));
            Require(obsRenSrcRes.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Mid-turn renamed observer in sourced mode must fall back to observer ID 'a': {obsRenSrcRes.Text}");
            var obsRenAcctRes = s.ResolveReply(new(obsRenAcct.Turn, """{"choice":1}"""));
            Require(obsRenAcctRes.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Mid-turn renamed observer in account mode must fall back to observer ID 'a': {obsRenAcctRes.Text}");

            var obsRenSpkBeforeRes = s.ResolveReply(new(obsRenSpkBefore.Turn, """{"choice":1,"line":"Bryn told me via Ari that the west bridge washed out."}"""));
            Require(obsRenSpkBeforeRes.Status == "needs-review" && obsRenSpkBeforeRes.ReviewMessages is { Length: 2 } &&
                    obsRenSpkBeforeRes.ReviewMessages![1].Content.Contains("\"relayObserver\":\"a\"", StringComparison.Ordinal) &&
                    obsRenSpkBeforeRes.ReviewMessages![1].Content.Contains("\"relayObserverName\":\"Ari\"", StringComparison.Ordinal) &&
                    obsRenSpkBeforeRes.ReviewMessages![1].Content.Contains("\"proposed\":\"Bryn told me (via 2 hops from a) The west bridge washed out at dawn.\"", StringComparison.Ordinal),
                $"Spoken review input must preserve relayObserver/relayObserverName metadata on mid-turn fallback: {obsRenSpkBeforeRes.ReviewMessages?.LastOrDefault()?.Content}");
            var obsRenSpkBeforeConf = s.ConfirmReply(new(obsRenSpkBefore.Turn, """{"supported":true,"quote":"The west bridge washed out at dawn."}"""));
            Require(obsRenSpkBeforeConf.Reason == "selected-account" &&
                    obsRenSpkBeforeConf.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Mid-turn renamed observer in spoken Resolve must fall back to observer ID 'a' via AccountLine: {obsRenSpkBeforeConf.Text}");

            var obsRenSpkMidConf = s.ConfirmReply(new(obsRenSpkMid.Turn, """{"supported":true,"quote":"The west bridge washed out at dawn."}"""));
            Require(obsRenSpkMidConf.Reason == "selected-account" &&
                    obsRenSpkMidConf.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Mid-review renamed observer in spoken Confirm must fall back via recomputed AccountLine: {obsRenSpkMidConf.Text}");

            var obsSourcedMidConf = s.ConfirmReply(new(obsSourcedMid.Turn, """{"choices":[1,2],"disagree":false,"direct":false}"""));
            Require(obsSourcedMidConf.Reason == "source-selection-reviewed" &&
                    obsSourcedMidConf.Text.Contains("(via 2 hops from a)", StringComparison.Ordinal) &&
                    !obsSourcedMidConf.Text.Contains("Ari", StringComparison.Ordinal),
                $"Mid-review renamed observer in sourced Confirm must fall back to observer ID 'a': {obsSourcedMidConf.Text}");

            // Clear observer DisplayName to null mid-turn
            Require(s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Ari" }),
                "Restore Ari failed.");
            var obsClearTurn = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "sourced"));
            Require(s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = null }),
                "Clear Ari failed.");
            var obsClearRes = s.ResolveReply(new(obsClearTurn.Turn, """{"outcome":"accounts","choices":[1]}"""));
            Require(obsClearRes.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Cleared observer DisplayName mid-turn must fall back to observer ID: {obsClearRes.Text}");

            // Duplicate observer DisplayName bound mid-turn & duplicate cleared on EchoName
            Require(s.BindActor(new("h-a", "a", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Ari" }),
                "Restore Ari before dup test failed.");
            var obsDupMidTurn = s.PrepareReply(new(new("c", "bridge washed out", 1), Presentation: "sourced"));
            s.BindActor(new("h-ari-dup", "ari-dup", "person", Capabilities: ["witness"]) { DisplayName = "Ari" });
            var obsDupMidRes = s.ResolveReply(new(obsDupMidTurn.Turn, """{"outcome":"accounts","choices":[1]}"""));
            Require(obsDupMidRes.Text == "Bryn told me (via 2 hops from a) The west bridge washed out at dawn.",
                $"Duplicate observer DisplayName bound mid-turn must fall back: {obsDupMidRes.Text}");

            Require(s.BindActor(new("h-obs-dup2", "obs-dup2", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = null }),
                "Clearing EchoName duplicate failed.");
            var echoNowUnique = s.SearchContext(new("c", "cistern", 1, Domain: "intelligence"));
            Require(echoNowUnique.Hits.Any(h => h.Evidence.Text == "Bryn told me (via 2 hops from EchoName) South cistern is full."),
                "Clearing duplicate DisplayName on obs-dup2 must make obs-dup1 EchoName safe & unique.");

            // New actor binding with ActorId colliding with observer DisplayName mid-turn
            var obsColMidTurn = s.PrepareReply(new(new("c", "cistern", 1), Presentation: "sourced"));
            s.BindActor(new("h-echo-col", "EchoName", "person", Capabilities: ["witness"]));
            var obsColMidRes = s.ResolveReply(new(obsColMidTurn.Turn, """{"outcome":"accounts","choices":[1]}"""));
            Require(obsColMidRes.Text == "Bryn told me (via 2 hops from obs-dup1) South cistern is full.",
                $"Colliding ActorId bound mid-turn must force observer fallback: {obsColMidRes.Text}");

            // Exact identifier queries (e.g., field-41, Scout-2) still match masked Source, RelayObserver, and deception SourceName
            s.BindActor(new("h-f41", "field-41", "person", Capabilities: ["witness"]) { DisplayName = "North Scout" });
            s.BindActor(new("h-liar-id", "liar-42", "person", Capabilities: ["witness"]) { DisplayName = "Scout-2" });
            s.RecordSocial(new("see-f41-1", 3, "field-41", "see", Subject: "millrace", Predicate: "flow", Value: "clear", Until: 30)
            { Text = "The millrace flow is clear." });
            s.RecordSocial(new("tell-f41-1", 3, "field-41", "tell", Other: "c", Reference: "see-f41-1"));
            var f41Direct = s.SearchContext(new("c", "What did field-41 say?", 3, Domain: "intelligence"));
            Require(f41Direct.Hits.Any(h => h.Evidence.Source == "field-41" && h.Evidence.SourceName == "North Scout" &&
                    h.Evidence.Text == "North Scout told me The millrace flow is clear."),
                "Exact-identifier query for masked Source 'field-41' must match.");

            s.RecordSocial(new("see-f41-2", 3, "field-41", "see", Subject: "sluice", Predicate: "gate", Value: "shut", Until: 30)
            { Text = "The upper sluice is shut." });
            s.RecordSocial(new("tell-f41-2a", 3, "field-41", "tell", Other: "b", Reference: "see-f41-2"));
            s.RecordSocial(new("tell-f41-2b", 3, "b", "tell", Other: "c", Reference: "see-f41-2"));
            var f41Relay = s.SearchContext(new("c", "What did field-41 report about sluice?", 3, Domain: "intelligence"));
            Require(f41Relay.Hits.Any(h => h.Evidence.OriginId == "see-f41-2" &&
                    h.Evidence.Text == "Bryn told me (via 2 hops from North Scout) The upper sluice is shut."),
                "Exact-identifier query for masked 2-hop RelayObserver 'field-41' must match.");
            var f41Prep = s.PrepareReply(new(new("c", "What did field-41 report about sluice?", 3, Domain: "intelligence"), Presentation: "sourced"));
            Require(f41Prep.NeedsModel && f41Prep.Messages is { Length: 2 } &&
                    f41Prep.Messages[1].Content.Contains("\"relayObserver\":\"field-41\"", StringComparison.Ordinal) &&
                    f41Prep.Messages[1].Content.Contains("\"relayObserverName\":\"North Scout\"", StringComparison.Ordinal),
                $"PrepareReply must expose relayObserver/relayObserverName for masked 2-hop query: {f41Prep.Messages.LastOrDefault()?.Content}");
            var f41Compiled = s.CompileContext(new("c", "What did field-41 report about sluice?", 3, Domain: "intelligence"));
            Require(f41Compiled.Messages is { Length: 2 } &&
                    f41Compiled.Messages[1].Content.Contains("\"relayObserver\":\"field-41\"", StringComparison.Ordinal) &&
                    f41Compiled.Messages[1].Content.Contains("\"relayObserverName\":\"North Scout\"", StringComparison.Ordinal),
                $"CompileContext must expose relayObserver/relayObserverName for masked 2-hop query: {f41Compiled.Messages.LastOrDefault()?.Content}");
            var obsColCompiled = s.CompileContext(new("c", "canal lock", 3, Domain: "intelligence"));
            Require(obsColCompiled.Messages is { Length: 2 } &&
                    obsColCompiled.Messages[1].Content.Contains("(via 2 hops from obs-col)", StringComparison.Ordinal) &&
                    !obsColCompiled.Messages[1].Content.Contains("\"relayObserver\"", StringComparison.Ordinal) &&
                    !obsColCompiled.Messages[1].Content.Contains("\"relayObserverName\"", StringComparison.Ordinal),
                $"CompileContext must display unmasked obs-col in text without redundant relayObserver metadata: {obsColCompiled.Messages.LastOrDefault()?.Content}");

            s.RecordSocial(new("pers-liar42", 3, "liar-42", "personality")
            {
                Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10)
            });
            s.RecordSocial(new("lie-s2", 3, "liar-42", "lie", Other: "b", Subject: "dam", Predicate: "wall", Value: "dry", Until: 30)
            { Text = "The western wall holds dry." });
            var scout2Lie = s.SearchContext(new("liar-42", "What did Scout-2 claim?", 3, ListenerId: "b", Domain: "intelligence"));
            Require(scout2Lie.Hits.Any(h => h.Evidence.Basis == "deception" && h.Evidence.SourceName == "Scout-2" &&
                    h.Evidence.Text == "The western wall holds dry."),
                "Exact-identifier query for deception SourceName 'Scout-2' must match.");

            s.Save();
        }

        // Tampered checkpoint Text on SocialEvent rejected cleanly
        SaveEdits.Refuse(mf, slot, "social history", doc =>
        {
            foreach (var ev in doc["social"]!["events"]!.AsArray())
                if ((string?)ev!["eventId"] == "see-story")
                    ev["text"] = "Bad\nMultiline";
        });
    }

    private static void CheckAlreadyObservedBehaviorAndRecall(string root)
    {
        string slot = Path.Combine(root, "already-observed.sim");
        var mf = new HostManifest(1, "w-already-obs", ["actorIds", "witnesses"],
            ["identity", "memory", "retrieval", "social"])
        {
            CheckpointEncoding = "br2",
            Compaction = new(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1)
        };

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("h-w", "w", "person", Capabilities: ["witness"]) { DisplayName = "Witness" });
            s.BindActor(new("h-l", "l", "person", Capabilities: ["witness"]) { DisplayName = "Listener" });

            // AlreadyObserved allowed ONLY on see with value true (null or true)
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ao-false", 0, "w", "see", Subject: "granary", Predicate: "stock", Value: "full") { AlreadyObserved = false }));
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ao-talk", 0, "w", "talk", Value: "on") { AlreadyObserved = true }));
            s.RecordSocial(new("s-ref", 0, "w", "see", Subject: "granary", Predicate: "stock", Value: "full", Until: 30));
            Reject<ArgumentException>(() => s.RecordSocial(new("bad-ao-tell", 0, "w", "tell", Other: "l", Reference: "s-ref") { AlreadyObserved = true }));

            // Witness records observation in memory + deduplicated see in social
            s.Observe(new("mem-1", 1, "The granary is half full.", ["w"], Site: "granary", Kind: "audit", Subject: "granary"));
            s.RecordSocial(new("soc-1", 1, "w", "see", Subject: "granary", Predicate: "store", Value: "half", Until: 40)
            { Text = "The granary holds half stock.", AlreadyObserved = true });

            // Witness does NOT get duplicate intelligence entry (only the memory observation), yet Beliefs and socialTellable include soc-1!
            var wSearch = s.SearchContext(new("w", "granary", 1));
            Require(wSearch.Hits.All(h => !(h.Evidence.Domain == "intelligence" && h.Evidence.OriginId == "soc-1")),
                "AlreadyObserved=true must suppress hops==0 projection from witness's Social.Visible.");
            Require(s.ReadSocial(new("w", Subject: "granary")).Beliefs.Any(b => b.Predicate == "store" && b.Value == "half"),
                "AlreadyObserved=true must still update witness Beliefs.");
            var tellable = s.ReadTellable(new("w", "l"));
            Require(tellable.Reports.Any(r => r.Origin == "soc-1"),
                "AlreadyObserved=true report must still appear in socialTellable.");

            // Tell clears AlreadyObserved so listener sees it in intelligence, then fill memory so br2 folds mem-1
            Require(s.RecordSocial(new("tell-soc-1", 2, "w", "tell", Other: "l", Reference: "soc-1")),
                "Tell of AlreadyObserved report failed.");
            var lSearch = s.SearchContext(new("l", "granary", 2, Domain: "intelligence"));
            Require(lSearch.Hits.Any(h => h.Evidence.OriginId == "soc-1" &&
                    h.Evidence.Text == "Witness told me The granary holds half stock."),
                "Relayed AlreadyObserved report must be visible to listener.");

            // Newer memory pushes out mem-1 on br2 compaction; after reopen, witness cannot recall mem-1 yet can still tell soc-1 to m
            s.Observe(new("mem-2", 3, "Lantern oil was delivered.", ["w"], Site: "gate", Kind: "delivery", Subject: "oil"));
            s.BindActor(new("h-m", "m", "person", Capabilities: ["witness"]));
            s.Save();
        }

        using (var re = EngineSession.Connect(mf, slot))
        {
            // Recall shows mem-1 was folded by br2 RetainObservations=1
            Require(re.Recall("w", limit: 10).All(e => e.EventId != "mem-1"),
                "Setup: mem-1 should be folded under RetainObservations=1.");
            // Witness still has no direct intelligence recall of soc-1, yet can still tell it to m
            Require(re.SearchContext(new("w", "granary", 4)).Hits.All(h => h.Evidence.Id != "mem-1" && h.Evidence.OriginId != "soc-1"),
                "Witness should neither recall folded observation nor receive duplicate Social.Visible entry.");
            Require(re.RecordSocial(new("tell-after-fold", 4, "w", "tell", Other: "m", Reference: "soc-1")),
                "Witness must still be able to tell soc-1 after memory dropped mem-1.");
            Require(re.SearchContext(new("m", "granary", 4, Domain: "intelligence")).Hits.Any(h => h.Evidence.OriginId == "soc-1"),
                "Third actor m should receive relayed report.");
        }

        // Tampered checkpoint JSON with AlreadyObserved=true on tell must be rejected
        string badSlot = Path.Combine(root, "already-obs-tampered.sim");
        var badMf = new HostManifest(1, "w-ao-tamper", ["actorIds"], ["identity", "social"]);
        using (var s = EngineSession.Connect(badMf, badSlot))
        {
            s.BindActor(new("ha", "a", "person", Capabilities: ["witness"]));
            s.BindActor(new("hb", "b", "person", Capabilities: ["witness"]));
            s.RecordSocial(new("e1", 0, "a", "see", Subject: "s", Predicate: "p", Value: "v"));
            s.RecordSocial(new("e2", 0, "a", "tell", Other: "b", Reference: "e1"));
            s.Save();
        }
        SaveEdits.Refuse(badMf, badSlot, "social history", doc =>
        {
            foreach (var ev in doc["social"]!["events"]!.AsArray())
                if ((string?)ev!["eventId"] == "e1")
                    ev["alreadyObserved"] = false;
        });
        SaveEdits.Refuse(badMf, badSlot, "social history", doc =>
        {
            foreach (var ev in doc["social"]!["events"]!.AsArray())
                if ((string?)ev!["eventId"] == "e2")
                    ev["alreadyObserved"] = true;
        });

        // Instruction and archive study relays must clear AlreadyObserved on copied SocialReport rows
        string instSlot = Path.Combine(root, "already-obs-inst.sim");
        var instMf = new HostManifest(1, "w-ao-inst", ["actorIds", "accountIds", "openingBalances"],
            ["identity", "social", "economy", "institutions"]);
        using (var si = EngineSession.Connect(instMf, instSlot))
        {
            si.BindActor(new("ht", "teacher", "person", Capabilities: ["witness"]));
            si.BindActor(new("hp", "pupil", "person", Capabilities: ["witness"]));
            si.BindActor(new("hs2", "student2", "person", Capabilities: ["witness"]));
            si.OpenAccount(new("teacher", "coin", 50));
            si.OpenAccount(new("pupil", "coin", 50));
            si.OpenAccount(new("student2", "coin", 50));
            si.OpenAccount(new("treasury", "coin", 0));

            si.RecordSocial(new("g-f", 0, "teacher", "found", Subject: "acad"));
            si.RecordSocial(new("g-j1", 0, "pupil", "join", Subject: "acad"));
            si.RecordSocial(new("g-j2", 0, "student2", "join", Subject: "acad"));
            si.RecordSocial(new("g-sup1", 0, "pupil", "support", Other: "teacher", Subject: "acad"));
            si.RecordSocial(new("g-sup2", 0, "student2", "support", Other: "teacher", Subject: "acad"));
            si.Govern(new("c-ch", 0, "acad", "teacher", "charter", Site: "hall", Account: "treasury"));
            si.Govern(new("c-vol", 0, "acad", "teacher", "volunteer"));
            si.Govern(new("c-pay", 0, "acad", "pupil", "contribute", Amount: 20));

            si.RecordSocial(new("see-lesson", 1, "teacher", "see", Subject: "kiln", Predicate: "heat", Value: "steady", Until: 50)
            { Text = "Kiln heat is steady.", AlreadyObserved = true });
            si.Govern(new("c-arch", 1, "acad", "teacher", "archive", Reference: "see-lesson"));
            si.Govern(new("c-study", 1, "acad", "pupil", "study", Reference: "c-arch"));
            si.Govern(new("c-inst", 2, "acad", "teacher", "instruct", Site: "hall", Other: "teacher",
                Reference: "student2", Amount: 5, Service: "craft") { Origin = "see-lesson" });

            var studySocial = si.ReadSocial(new("pupil")).Reports.Single(r => r.Origin == "see-lesson");
            var studyLesson = si.ReadInstitution(new("acad", "pupil")).Lessons.Single(r => r.Origin == "see-lesson");
            var instSocial = si.ReadSocial(new("student2")).Reports.Single(r => r.Origin == "see-lesson");
            var instLesson = si.ReadInstitution(new("acad", "student2")).Lessons.Single(r => r.Origin == "see-lesson");
            Require(studySocial.AlreadyObserved == null && studyLesson.AlreadyObserved == null &&
                    instSocial.AlreadyObserved == null && instLesson.AlreadyObserved == null,
                "Instruction and archive study must clear AlreadyObserved on derived SocialReport copies.");
        }
    }

    private static void CheckTellRefusalsAndTellableScaling(string root)
    {
        string slot = Path.Combine(root, "tell-reasons-scale.sim");
        var mf = new HostManifest(1, "w-tell-scale", ["actorIds"], ["identity", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("ha", "a", "person", Capabilities: ["witness"]));
        s.BindActor(new("hb", "b", "person", Capabilities: ["witness"]));
        s.BindActor(new("hc", "c", "person", Capabilities: ["witness"]));

        s.RecordSocial(new("see-1", 0, "a", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 100));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-self", 0, "a", "tell", Other: "a", Reference: "see-1")),
            "cannot tell a social report to themselves");

        s.RecordSocial(new("exit-c", 0, "c", "exit"));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-to-gone", 0, "a", "tell", Other: "c", Reference: "see-1")),
            "Recipient has exited");
        s.RecordSocial(new("tell-ab", 0, "a", "tell", Other: "b", Reference: "see-1"));
        s.RecordSocial(new("exit-b", 0, "b", "exit"));
        Reject<ArgumentException>(() => s.RecordSocial(new("tell-from-gone", 0, "b", "tell", Other: "a", Reference: "see-1")),
            "Speaker has exited");

        // O(N) scaling check on socialTellable with 2,500 reports + withdrawals (was quadratic on v6)
        s.BindActor(new("hs1", "s1", "person", Capabilities: ["witness"]));
        s.BindActor(new("hs2", "s2", "person", Capabilities: ["witness"]));
        for (int i = 0; i < 2500; i++)
        {
            string id = $"m-{i}";
            s.RecordSocial(new(id, 1, "s1", "see", Subject: $"sub-{i}", Predicate: "p", Value: "v", Until: 5000));
            if ((i & 1) == 0)
                s.RecordSocial(new($"wd-{i}", 1, "s1", "withdraw", Reference: id));
        }
        var sw = Stopwatch.StartNew();
        var view = s.ReadTellable(new("s1", "s2", Limit: 16));
        sw.Stop();
        Require(view.TotalEligible == 1250 && view.Reports.Length == 16,
            $"Expected 1250 eligible reports after withdrawals, got {view.TotalEligible}.");
        Require(sw.ElapsedMilliseconds < 2000,
            $"socialTellable over 2500 reports + 1250 withdrawals took {sw.ElapsedMilliseconds}ms (expected O(N) < 2000ms).");
    }

    private static void CheckDecisionPacketAndForkIsolation(string root)
    {
        var mf = new HostManifest(1, "w-pkt-fork", ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
            ["identity", "memory", "retrieval", "social", "behavior", "deliberation"]);
        using var s = EngineSession.Connect(mf);
        s.BindActor(new("hl", "l", "person", Capabilities: ["witness"]));
        s.BindActor(new("hv", "v", "person", Capabilities: ["witness"]));
        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"]) { DisplayName = "InitialName" });
        s.DefineNeed(new("rest", 100, 1));
        s.DefineResource(new("bench", 2));
        s.DefineAction(new("sit", 1, "bench", 1, 1, [new("rest", 20)]));
        s.SetupAutonomy(new([new("plaza", [], ["b1"])]));
        s.SupplyTarget(new("b1", "bench", 2, 1));
        s.AddNeed(new("l", "rest", 40));

        s.RecordSocial(new("s-msg", 0, "src", "see", Subject: "bench", Predicate: "status", Value: "clear", Until: 20)
        { Text = "The plaza bench is dry." });
        s.RecordSocial(new("t-msg", 0, "src", "tell", Other: "l", Reference: "s-msg"));

        // PrepareDecision -> rename source DisplayName -> ResolveDecision detects stale EvidenceStamp via DisplayNameVersion
        var pkt = s.PrepareDecision(new("l", 0, MaxEvidence: 4) { Question = "bench dry", ListenerId = "v" });
        Require(pkt.LegalMoves.Length == 1, "Expected 1 legal move in DecisionPacket.");
        Require(pkt.VisibleEvidence.Any(e => e.SourceName == "InitialName" &&
                e.Text == "InitialName told me The plaza bench is dry."),
            "DecisionPacket missing DisplayName projection.");

        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "UpdatedName" });
        Reject<InvalidOperationException>(() =>
            s.ResolveDecision(new(pkt.PacketId, """{"choice":1,"reason":"Rest"}""")), "Stale decision packet");

        // Fork isolation check
        using (var fork = s.Fork())
        {
            Require(fork.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "ForkName" }),
                "Fork BindActor rename failed.");
            Require(fork.ResolveActor(new(ActorId: "src"))?.DisplayName == "ForkName",
                "Fork did not see renamed DisplayName.");
            Require(s.ResolveActor(new(ActorId: "src"))?.DisplayName == "UpdatedName",
                "Fork DisplayName mutation leaked into parent session.");
        }

        // Case-only DisplayName change & clearing to null both invalidate DecisionPacket EvidenceStamp
        var pktCase = s.PrepareDecision(new("l", 0, MaxEvidence: 4) { Question = "bench dry", ListenerId = "v" });
        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "UPDATEDNAME" });
        Reject<InvalidOperationException>(() =>
            s.ResolveDecision(new(pktCase.PacketId, """{"choice":1,"reason":"Rest"}""")), "Stale decision packet");

        var pktClear = s.PrepareDecision(new("l", 0, MaxEvidence: 4) { Question = "bench dry", ListenerId = "v" });
        s.BindActor(new("hs", "src", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = null });
        Reject<InvalidOperationException>(() =>
            s.ResolveDecision(new(pktClear.PacketId, """{"choice":1,"reason":"Rest"}""")), "Stale decision packet");

        // Binding a brand-new actor with DisplayName=null whose ActorId collides with an active 2-hop observer's DisplayName invalidates DecisionPacket
        s.BindActor(new("h-2obs", "obs-2hop", "person", Capabilities: ["witness"]) { DisplayName = "CisternEcho" });
        s.BindActor(new("h-2rel", "rel-2hop", "person", Capabilities: ["witness"]) { DisplayName = "RelayOne" });
        s.RecordSocial(new("s-2hop-pkt", 0, "obs-2hop", "see", Subject: "cistern", Predicate: "flow", Value: "steady", Until: 20)
        { Text = "Cistern flow is steady." });
        s.RecordSocial(new("t-2hop-1", 0, "obs-2hop", "tell", Other: "rel-2hop", Reference: "s-2hop-pkt"));
        s.RecordSocial(new("t-2hop-2", 0, "rel-2hop", "tell", Other: "l", Reference: "s-2hop-pkt"));
        var pktCol = s.PrepareDecision(new("l", 0, MaxEvidence: 4) { Question = "cistern flow steady", ListenerId = "v" });
        Require(pktCol.VisibleEvidence.Any(e => e.Text.Contains("(via 2 hops from CisternEcho)", StringComparison.Ordinal)),
            "Expected 2-hop observer DisplayName in prepared DecisionPacket.");
        s.BindActor(new("h-c-col", "CisternEcho", "person"));
        Reject<InvalidOperationException>(() =>
            s.ResolveDecision(new(pktCol.PacketId, """{"choice":1,"reason":"Rest"}""")), "Stale decision packet");
    }

    private static void CheckByteIdenticalSavesWhenUnused(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slotA = Path.Combine(root, $"bytes-a-{tag}.sim");
            string slotB = Path.Combine(root, $"bytes-b-{tag}.sim");
            var mf = new HostManifest(1, $"w-bytes", ["actorIds", "witnesses"],
                ["identity", "memory", "retrieval", "social", "network"])
            { CheckpointEncoding = enc };

            static void Populate(string path, HostManifest manifest, bool explicitNulls)
            {
                using var s = EngineSession.Connect(manifest, path);
                s.BindActor(explicitNulls
                    ? new("ha", "a", "person", Capabilities: ["witness"]) { DisplayName = null }
                    : new("ha", "a", "person", Capabilities: ["witness"]));
                s.BindActor(explicitNulls
                    ? new("hb", "b", "person", Capabilities: ["witness"]) { DisplayName = null }
                    : new("hb", "b", "person", Capabilities: ["witness"]));
                s.Observe(new("m1", 0, "Plain observation text.", ["a"]));
                s.RecordSocial(explicitNulls
                    ? new("s1", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 20)
                    { Text = null, AlreadyObserved = null }
                    : new("s1", 0, "a", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 20));
                s.RecordSocial(new("t1", 0, "a", "tell", Other: "b", Reference: "s1"));
                s.DefineSettlement(new("ns1", 0, "west"));
                s.DefineSettlement(new("ns2", 0, "east"));
                s.DefineRoute(new("nr1", 0, "road", "west", "east", 1, 1));
                s.SendDelayedMessage(new("nm1", 0, "a", "b", "west", "east", RouteId: "road", SourceEventId: "s1"));
                s.DeliverDelayedMessages(new("nd1", 1));
                s.Save();
            }

            Populate(slotA, mf, explicitNulls: false);
            Populate(slotB, mf, explicitNulls: true);
            byte[] aBytes = File.ReadAllBytes(slotA);
            byte[] bBytes = File.ReadAllBytes(slotB);
            Require(aBytes.AsSpan().SequenceEqual(bBytes), $"Saves differ when Part 2 fields are omitted/null ({tag}).");

            // Verify checkpoint JSON omits displayName, text, alreadyObserved, sourceName when unused
            var savedDoc = SaveEdits.Read(slotA);
            Require(savedDoc["identities"]!.ToJsonString().Contains("\"displayName\"") == false &&
                    !savedDoc["social"]!.ToJsonString().Contains("\"text\"", StringComparison.Ordinal) &&
                    !savedDoc["social"]!.ToJsonString().Contains("\"alreadyObserved\"", StringComparison.Ordinal) &&
                    !savedDoc["network"]!.ToJsonString().Contains("\"text\"", StringComparison.Ordinal),
                $"Unused nullable Part 2 fields must be omitted from saved checkpoint JSON ({tag}).");
        }
    }

    private static void CheckNoDisplayNameBaselineParity(string root)
    {
        string slot = Path.Combine(root, "baseline-no-names.sim");
        var mf = new HostManifest(1, "w-baseline-no-names", ["actorIds", "witnesses"],
            ["identity", "memory", "retrieval", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hb-annab", "annab", "person", Capabilities: ["witness"]));
        s.BindActor(new("hb-u2", "unit-2", "person", Capabilities: ["witness"]));
        s.BindActor(new("hb-l", "listener", "person", Capabilities: ["witness"]));

        // Distractor memories so idf("annab") is positive and nontrivial in baseline lexical scoring.
        s.Observe(new("mem-rain", 0, "rain fell on east field", ["listener"], Site: "east-field", Kind: "weather"));
        s.Observe(new("mem-cart", 0, "cart arrived at south yard", ["listener"], Site: "south-yard", Kind: "delivery"));

        // Firsthand memory vs 2-hop report in a world without DisplayNames: RelayObserver is not double-scored,
        // and no redundant relayObserver/relayObserverName metadata enters CompileContext or PrepareReply prompts.
        s.Observe(new("mem-gate", 0, "annab inspected the east rampart near gate-1 and found it broken", ["listener"], Site: "gate-1", Kind: "inspect", Subject: "gate-1"));
        s.RecordSocial(new("see-gate", 0, "annab", "see", Subject: "gate-1", Predicate: "state", Value: "broken", Until: 30));
        s.RecordSocial(new("tell-g1", 0, "annab", "tell", Other: "unit-2", Reference: "see-gate"));
        s.RecordSocial(new("tell-g2", 0, "unit-2", "tell", Other: "listener", Reference: "see-gate"));

        var sr = s.SearchContext(new("listener", "annab gate-1 broken", 1));
        string hitDump = string.Join(" | ", sr.Hits.Select((h, i) => $"[{i}] {h.Evidence.Basis}/{h.Lexical:F3}: {h.Evidence.Text}"));
        Require(sr.Hits.Length >= 2 &&
                sr.Hits[0].Evidence.Basis == "witnessed" &&
                sr.Hits[1].Evidence.Basis == "reported" &&
                sr.Hits[1].Evidence.Text == "unit-2 told me (via 2 hops from annab) gate-1 state broken (confidence 64%)",
            $"Without DisplayNames, firsthand observation must outrank 2-hop hearsay under 'annab gate-1 broken': {hitDump}");

        var compiled = s.CompileContext(new("listener", "annab gate-1 broken", 1));
        Require(compiled.Evidence.Length >= 2 &&
                compiled.Evidence[0].Basis == "witnessed" &&
                compiled.Evidence[1].Basis == "reported" &&
                compiled.Evidence[1].Text == "unit-2 told me (via 2 hops from annab) gate-1 state broken (confidence 64%)" &&
                compiled.Messages is { Length: 2 } &&
                !compiled.Messages[1].Content.Contains("\"relayObserver\"", StringComparison.Ordinal) &&
                !compiled.Messages[1].Content.Contains("\"relayObserverName\"", StringComparison.Ordinal),
            $"CompileContext without DisplayNames must preserve rank and omit relayObserver metadata: {compiled.Messages.LastOrDefault()?.Content}");

        var prepAcct = s.PrepareReply(new(new("listener", "annab gate-1 broken", 1), Presentation: "account"));
        Require(prepAcct.NeedsModel && prepAcct.Options.Length >= 2 &&
                prepAcct.Options[0].Account.Basis == "witnessed" &&
                prepAcct.Options[1].Account.Basis == "reported" &&
                prepAcct.Options[1].Account.Text == "unit-2 told me (via 2 hops from annab) gate-1 state broken (confidence 64%)" &&
                !prepAcct.Messages[1].Content.Contains("\"relayObserver\"", StringComparison.Ordinal) &&
                !prepAcct.Messages[1].Content.Contains("\"relayObserverName\"", StringComparison.Ordinal),
            $"PrepareReply without DisplayNames must preserve option order and omit relayObserver metadata: {prepAcct.Messages.LastOrDefault()?.Content}");

        // Unnamed 1-hop / 2-hop account reply avoids duplicating "My source was <source>: "
        int twoHopChoice = prepAcct.Options[1].Choice;
        var resolvedReported = s.ResolveReply(new(prepAcct.Turn, $$"""{"choice":{{twoHopChoice}}}"""));
        Require(resolvedReported.Text == "unit-2 told me (via 2 hops from annab) gate-1 state broken (confidence 64%)",
            $"Unnamed reported account reply should use shorter attribution: {resolvedReported.Text}");

        // Canon/notes without SourceName do not gain Source into exact identifier matching
        s.Learn(new("lore-well7", "lore", "canon", "manual-7", 0, "The well-7 basin holds rain water.", ["listener"]));
        var canonSearch = s.SearchContext(new("listener", "What does manual-7 say about well-7?", 1));
        Require(canonSearch.Hits.Length == 0,
            "Unnamed canon note without 'manual-7' in Text must not match exact-ID query for 'manual-7'.");
        var canonPrep = s.PrepareReply(new(new("listener", "What does manual-7 say about well-7?", 1), Presentation: "account"));
        Require(!canonPrep.NeedsModel && canonPrep.Options.Length == 0,
            "Unnamed canon PrepareReply for 'manual-7' must not treat unmentioned Source ID as matched.");
        var canonRes = s.ResolveReply(new(canonPrep.Turn, """{"choice":0}"""));
        Require(canonRes.Status == "unknown" && canonRes.Reason == "no-account" && canonRes.Text == "I don't know.",
            $"Unnamed canon ResolveReply must remain unknown: {canonRes.Reason}/{canonRes.Text}");
    }
}
