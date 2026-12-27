#nullable enable
using System.Text.Json.Nodes;

// What fits into which field.
internal sealed partial class StoryWriter
{
    // Words a command knows. Anything it doesn't know is refused, so a wrong word here only wastes a step.
    private static readonly Dictionary<string, string[]> Words = new(StringComparer.Ordinal)
    {
        ["recordSocial.kind"] = ["see", "see", "see", "tell", "tell", "tell", "lie", "expose", "withdraw", "rival", "standDown", "talk", "help", "deception", "promise", "bond", "kept", "broken", "assemble", "found", "join", "support", "leave", "exit"],
        ["trade.kind"] = ["stock", "stock", "give", "consume", "produce", "barter", "shortage", "satisfied", "supplyPolicy", "retirePolicy", "offer", "venture", "close", "buy", "buy", "pickup", "move", "handover", "deliver", "deliver", "cancel", "return", "loan", "deposit", "equity",
            "repay", "default", "dividend", "tax", "wage", "inherit", "openFirm", "addBranch", "grantLease", "payRent", "payRepair", "defaultLease", "workshop", "applyWork", "withdrawWork", "shutWorkshop", "procure", "freightBid", "withdrawBid", "stopProcurement", "source", "restock"],
        ["recordLifecycle.kind"] = ["seed", "birth", "arrive", "stage", "assignGuardian", "handoffCare", "migrate", "death"],
        ["recordHousehold.kind"] = ["form", "join", "leave", "relocate", "coverCare", "releaseCare", "missCare", "dissolve"],
        ["reviseHabitat.kind"] = ["add", "retire", "connect", "connect", "disconnect", "attach", "detach", "shelter", "expose", "tag", "untag", "measure", "unmeasure"],
        ["setActionMemory.mode"] = ["all", "failed", "none"],
        ["continueActivity.decision"] = ["resume", "abandon"], ["continueOperation.decision"] = ["resume", "abandon"],
        ["recordAffect.kind"] = ["bereavement", "insolvency", "betrayal", "hardship", "rescue", "recognition"],
        ["direction"] = ["atOrBelow", "atOrAbove"], ["repeatMode"] = ["replace", "extend", "stack"],
        ["execution"] = ["sim", "host", "mixed"], ["executor"] = ["sim", "host"],
        ["reportAssetState.state"] = ["worn", "missing", "recovered"],
        ["verdict"] = ["upheld", "sanctioned", "dismissed", "remanded"], ["service"] = ["police", "fire"],
        ["formCoalition.kind"] = ["clique", "guild", "union", "bloc", "association"], ["pledgeCoalition.kind"] = ["join", "leave", "dissolve"], ["declareAction.kind"] = ["boycott", "strike", "endorse", "endBoycott", "endStrike", "endEndorse"],
        ["respondCommandOrder.outcome"] = ["acknowledged", "completed", "aborted", "refused"], ["reportCommandLink.status"] = ["connected", "degraded", "cutOff"],
        ["priority"] = ["equal", "depositsFirst"],
        ["definePostureRule.scope"] = ["affiliation", "actor", "group", "site", "region", "global"], ["setCohesionState.scope"] = ["affiliation", "actor", "group", "site", "region"],
        ["relation"] = ["neutral", "truce", "pact", "allied", "hostile", "embargoed"], ["posture"] = ["hold", "advance", "withdraw", "escort", "preserve", "patrol", "standby", "shelter", "evade", "alert", "triage"],
        ["defineDiplomaticTreaty.action"] = ["establish", "revise", "giveNotice", "cancelNotice", "suspend", "resume", "terminate"],
        ["recordEncounter.outcome"] = ["victory", "draw", "stalemate", "repelled", "withdrawn", "aborted", "incident"], ["result"] = ["win", "loss", "draw", "withdrew", "repelled", "hold", "incident"],
        ["evaluateDiplomacyAccess.actionKind"] = ["transit", "trade", "support", "sharedAccess", "mutualDefense"], ["evaluateRegionAccess.actionKind"] = ["operation", "facility", "transit"],
        ["manageQueueItem.action"] = ["pause", "resume", "cancel", "reprioritize"], ["bindRegionSite.action"] = ["bind", "unbind"],
        ["setCapabilityGrant.scope"] = ["global", "affiliation", "actor", "site", "facility"], ["grantsScope"] = ["global", "affiliation", "actor", "site", "facility"], ["setFacilityRate.scope"] = ["global", "affiliation", "region", "site", "facility"],
        ["presentation"] = ["account", "spoken", "sourced"], ["intent"] = ["auto", "compare", "confirm"], ["provider"] = ["openrouter", "player2"], ["order"] = ["newest", "oldest"], ["ranking"] = ["hybrid", "rrf"],
        ["respondHelp.result"] = ["acknowledged", "declined", "delivered", "deferred"],
        ["recordMarketSignal.kind"] = ["shortage", "surplus"],
        ["subjectKind"] = ["actor", "target", "entity"], ["fidelity"] = ["contact", "signature", "classified", "identified"], ["minFidelity"] = ["contact", "signature", "classified", "identified"],
        ["defineSettlement.kind"] = ["settlement", "outpost", "port", "depot", "camp"], ["setSettlementRelation.kind"] = ["neutral", "treaty", "embargo"], ["defineRoute.status"] = ["open", "blocked"], ["supplyKind"] = ["food", "fuel"], ["facilityKind"] = ["smithy"],
        ["floorMode"] = ["none", "fixed", "tier", "milestones"], ["sourceKind"] = ["workday", "procedure"], ["manageApprenticeship.kind"] = ["terminate", "reassign", "absence"], ["manageCrewProject.kind"] = ["refund", "cancel"],
        ["skill"] = ["baking", "sewing"], ["skillDomain"] = ["baking", "sewing"], ["skillId"] = ["baking", "sewing"], ["discipline"] = ["baking", "sewing"],
        ["defineSupplyNode.kind"] = ["source", "relay", "depot"], ["setSupplyRegime.scope"] = ["global", "affiliation", "region", "site", "consumer"],
        ["reportSustainedActivity.phase"] = ["entered", "entryDenied", "occupied", "released", "releaseBlocked"],
        ["advanceWorkday.phase"] = ["hauling", "paused", "producing", "awaitingPay"],
        ["disposition"] = ["transient", "structural"], ["view"] = ["world", "actor"], ["windowPolicy"] = ["exclusiveThroughEnd", "releaseOnFulfillment"],
        ["condition"] = ["raw", "cut", "done"], ["input"] = ["raw", "cut"], ["output"] = ["cut", "done"], ["final"] = ["done"], ["tool"] = ["saw"],
        ["stage"] = ["child", "adult", "elder"],
        ["currency"] = ["coin"],
        ["scope"] = ["site", "global"],
        ["basis"] = ["observed", "reported", "canon"],
        ["domain"] = ["lore", "skill", "rules", "faction"],
        ["visibility"] = ["public", "witnessed"],
        ["affiliation"] = ["north", "south"], ["affiliationId"] = ["north", "south"], ["fromAffiliationId"] = ["north", "south"], ["toAffiliationId"] = ["north", "south"], ["otherAffiliationId"] = ["north", "south"],
        ["version"] = ["1"],
        // What a group lacks, and what it could do about it.
        ["lackId"] = ["food", "rest"], ["close"] = ["food", "rest"], ["attribute"] = ["meals", "places"],
        ["offerProject.projectId"] = ["gather", "build"], ["reportProject.projectId"] = ["gather", "build"], ["reportProject.outcome"] = ["done", "failed", "refused"]
    };

    // Numbers that have to go together, such as a lowest and a highest price.
    private static readonly Dictionary<string, long[]> Numbers = new(StringComparer.Ordinal)
    {
        ["maxInfluence"] = [100], ["captureThreshold"] = [80], ["holdThreshold"] = [50], ["contestThreshold"] = [30], ["spilloverBps"] = [0, 500], ["decayPerTick"] = [0, 2],
        ["minPrice"] = [1], ["basePrice"] = [5, 8], ["maxPrice"] = [10], ["stepBps"] = [500], ["capacityPerTick"] = [1, 5, 20], ["cost"] = [1, 2], ["congestionBps"] = [0, 500],
        ["baseConsumptionPerTick"] = [1, 3], ["bufferCapacity"] = [30], ["initialBuffer"] = [0, 20], ["targetBuffer"] = [25], ["refillRatePerTick"] = [2], ["strainThreshold"] = [0, 10],
        ["latencyTicks"] = [0, 2], ["travelTicks"] = [1, 4], ["riskBps"] = [0, 500], ["tariffBps"] = [0, 500], ["targetShifts"] = [1, 3], ["minSkillLevel"] = [0], ["minMasterLevel"] = [0],
        ["concurrencySlots"] = [1, 2], ["maxQueueDepth"] = [4, 16], ["baseRateBps"] = [5_000, 10_000], ["rateBps"] = [0, 500, 5_000], ["workRequired"] = [1, 10], ["priority"] = [1, 100],
        ["noticeTicks"] = [0, 5], ["intervalTicks"] = [1, 2], ["minDuration"] = [1, 4], ["maxDuration"] = [8, 20], ["checkInterval"] = [1], ["period"] = [0], ["strength"] = [-20, 20], ["durationTicks"] = [5, 40],
        ["enough"] = [4, 10], ["each"] = [1, 3], ["safe"] = [0, 4], ["safeEach"] = [0, 1], ["points"] = [30, 60, 90], ["effort"] = [0, 5, 40], ["stay"] = [0, 20],
        ["maxStacks"] = [1, 3], ["delay"] = [0, 3], ["below"] = [30, 60], ["minimumTrust"] = [0, 50], ["cooldown"] = [0, 5], ["linkDepth"] = [0, 1, 2], ["budget"] = [512, 4_096], ["maxEvidence"] = [0, 4, 16],
        ["drainBps"] = [0, 5_000, 10_000, 15_000], ["weightBps"] = [5_000, 10_000, 20_000], ["preferenceBps"] = [5_000, 10_000, 15_000], ["minCount"] = [0, 1, 2], ["maxCount"] = [2, 3]
    };

    private static readonly string[] Sentences = ["The well is dry.", "Somebody left the gate open.", "There was a fight at the market.", "It smells of rain.", "The road is closed."];

    private JsonNode Text(string field, string where)
    {
        if (Words.TryGetValue($"{where}.{field}", out var words) || Words.TryGetValue(field, out words)) return One(words);
        if (field == "world") return Manifest.World;
        if (field == "token") return "@token";
        if (field == "sessionId") return "@session";
        if (field is "source" or "authority" or "issuer" or "by") return Often(90) ? "guild" : "rival-guild";
        if (field is "text" or "summary" or "reason" or "question" or "note" or "description" or "title") return One(Sentences);
        if (field is "predicate" or "key") return One(["state", "stock"]);
        if (field is "value") return One(["low", "full", "open"]);
        if (Ends(field, "need")) return One(needs);
        if (Ends(field, "resource") || Ends(field, "good")) return One(goods);
        if (Ends(field, "action")) return One(actions);
        if (Ends(field, "site") || Ends(field, "place") || field is "home" or "from" or "to" or "origin" or "destination" or "neighbor") return field is "from" or "to" && where == "transfer" ? One(people) : One(places);
        if (Ends(field, "actor") || field is "other" or "account" or "knownTo" or "discloseTo" or "witness" or "recipient" || Person.Any(p => Ends(field, p))) return One(people);
        // A name of its own, or one that has been used. What "reference" and others mean can be anything.
        string kind = field.EndsWith("Id", StringComparison.Ordinal) && field.Length > 2 ? field[..^2] : field;
        if (kind.LastIndexOfAny([.. "ABCDEFGHIJKLMNOPQRSTUVWXYZ"]) is > 0 and var last) kind = Camel.ConvertName(kind[last..]);
        if (kind is "reference" or "ref" or "evidence" or "cause" or "origin" && used.Count > 0) return One(One([.. used.Values]));
        return used.GetValueOrDefault(kind) is { Count: > 0 } known && Often(field == "eventId" ? 5 : where.StartsWith("define", StringComparison.Ordinal) ? 50 : 85) ? One(known) : Name(kind);
    }

    private static readonly string[] Person = ["coordinator", "issuer", "offender", "participant", "supporter", "victim", "sponsor", "apprentice", "commander", "claimant", "respondent", "escort", "migrant", "candidate", "voter", "instructor", "successor", "initiator", "lender", "founder", "permittedRecipient", "speaker", "listener", "teacher", "learner", "observer", "guardian", "dependent", "caregiver", "owner", "holder", "worker", "buyer", "seller", "heir", "debtor", "leader", "member", "master", "apprentice", "viewer", "target actor", "founder", "tenant", "landlord", "sender", "receiver"];

    private static bool Ends(string field, string word) => field == word || field == word + "Id" || field.EndsWith(char.ToUpperInvariant(word[0]) + word[1..] + "Id", StringComparison.Ordinal) || field.EndsWith(char.ToUpperInvariant(word[0]) + word[1..], StringComparison.Ordinal);

    private JsonNode Number(string field, string where)
    {
        if (field.EndsWith("evision", StringComparison.Ordinal))
        {
            if (where == "reviseHabitat") return Often(90) ? ++roads : dice.Next(0, 5);
            return dice.Next(0, 4);
        }
        if (Numbers.TryGetValue(field, out var fitting)) return One(fitting);
        if (field is "batch") return "@batch";
        if (field is "tick" or "at" or "asOfTick" or "observedTick" or "now") return When(Often(90) ? 0 : dice.Next(-3, 3));
        if (field is "start" or "startTick" or "from" or "opensAt") return When(dice.Next(0, 8));
        if (field is "end" or "until" or "due" or "deadline" or "expires" or "validUntil" || field.EndsWith("Until", StringComparison.Ordinal) || field.EndsWith("Tick", StringComparison.Ordinal)) return When(dice.Next(1, 60));
        if (field is "limit") return dice.Next(1, 17);
        if (field is "units" or "quantity" or "amount") return dice.Next(1, 12);
        if (field is "version") return 1;
        if (field is "severity") return dice.Next(0, 101);
        if (field is "confidence" or "importance" or "weight" or "level" or "intensity") return dice.Next(0, 101);
        if (field.EndsWith("Bps", StringComparison.Ordinal)) return One([0, 500, 5_000, 10_000]);
        if (field.EndsWith("Bytes", StringComparison.Ordinal)) return 4_096;
        return dice.Next(0, Often(80) ? 6 : 101);
    }

    /// <summary>The same step with something wrong: a value that's missing, too big, negative or meant for something else.</summary>
    private Step Broken(Step step)
    {
        var data = step.Data.DeepClone().AsObject();
        if (data.Count == 0) return step;
        Break(data);
        return step with { Data = data };
    }

    // One value is wrong and all others are right. That's when a command is most likely to have changed something before it refuses.
    private void Break(JsonObject data)
    {
        string field = data.ElementAt(dice.Next(data.Count)).Key;
        var value = data[field];
        if (value is JsonObject { Count: > 0 } inside && Often(60)) { Break(inside); return; }
        if (value is JsonArray { Count: > 0 } several && Often(70))
        {
            int which = dice.Next(several.Count);
            if (several[which] is JsonObject { Count: > 0 } one) Break(one);
            else if (several[which]?.GetValueKind() == System.Text.Json.JsonValueKind.String) several[which] = "nobody";
            else several[which] = null;
            return;
        }
        switch (dice.Next(5))
        {
            case 0: data.Remove(field); break;
            case 1: data[field] = null; break;
            case 2 when value is JsonArray { Count: > 0 } list: list.Add(list[dice.Next(list.Count)]?.DeepClone()); break;
            case 2 when value is JsonArray list: list.Add(null); break;
            case 3 when value is JsonObject row && row.Count > 0: row.Remove(row.ElementAt(dice.Next(row.Count)).Key); break;
            default:
                if (value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number) data[field] = One([-1L, 0L, int.MaxValue, long.MaxValue, long.MinValue]);
                else if (value is JsonValue && value.GetValueKind() == System.Text.Json.JsonValueKind.String) data[field] = One(["", " ", new string('x', 300), "nobody", One(people), One(places)]);
                else data[field] = null;
                break;
        }
    }
}
