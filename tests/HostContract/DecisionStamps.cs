#nullable enable
using SocietySim.Hosting;

/// <summary>
/// A decision packet only looks up its evidence again if something it could come from has changed (#342).
/// Each of these changes reaches the packet in no other way, so if one isn't watched, an outdated answer gets through.
/// </summary>
internal static class DecisionStampsContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        SomebodyListeningLearnsTheCause("friend");
        SomebodyListeningLearnsTheCause("guest");
        FeelingsChangeBeforeAGroup();
        AContactChangesUnshown();
        TheTalkMovesOnInTheSameTick();
        Console.WriteLine("PASS: #342 decision packets notice what listeners learn, feelings before a group, contacts left out of the packet and a second turn in one tick.");
    }

    private static EngineSession World()
    {
        var s = EngineSession.Connect(new(1, "stamps", ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "memory", "retrieval", "behavior", "deliberation", "social", "affect", "sensors"]));
        foreach (string who in new[] { "ann", "friend", "guest", "helper", "stranger", "scout" })
            s.BindActor(new("host-" + who, who, "person", Affiliations: [who is "stranger" or "scout" ? "camp" : "town"], Capabilities: ["witness"]));
        s.DefineNeed(new("food", 100, 0));
        s.AddNeed(new("ann", "food", 100));
        return s;
    }

    private static DecisionRequest Ask(string question, bool group = true) =>
        new("ann", 0, MaxEvidence: 16, ListenerId: "friend") { Question = question, AdditionalListeners = group ? ["guest"] : null, MaxContacts = 0 };

    // Things of every kind happen to people of the other side. Each of them counts as a change for the engine, so it has to look again.
    private static void Elsewhere(EngineSession s)
    {
        s.Observe(new("cart", 0, "A cart went by.", ["stranger"]));
        s.RecordSocial(new("camp-help", 0, "scout", "help", Other: "stranger"));
        s.RecordAffect(new("camp-relief", 0, "stranger", "rescue", "camp-help", OtherActorId: "scout", Intensity: 3));
        s.ReportSensorDetection(new("camp-look", 0, "camp-track", "camp", "contact", 90, SiteId: "ridge", ObserverActorId: "scout", Summary: "Riders with a bridge in a bad mood."));
        s.ReplaceTurnContext(new(s.TurnContextStatus(new("stranger", "scout")).SessionId, "stranger", "scout", 1, 0, [new("now", "The bridge again.", "host")]));
    }

    /// <summary>The change makes the open packet outdated, and the evidence really is different afterwards. A change that is none of their business doesn't.</summary>
    private static void Outdated(EngineSession s, DecisionRequest ask, Func<Evidence, bool> about, Action change, string what)
    {
        var open = s.PrepareDecision(ask);
        Require(open.VisibleEvidence.Any(about), "Nothing about it in the packet to begin with: " + what);
        Elsewhere(s);
        Require(s.ResolveDecision(new(open.PacketId, "{\"choice\":0}")).Status == "abstained", "A packet went out of date for no reason: " + what);
        open = s.PrepareDecision(ask);
        change();
        Require(!s.PrepareDecision(ask).VisibleEvidence.SequenceEqual(open.VisibleEvidence), "The evidence didn't change: " + what);
        try { s.ResolveDecision(new(open.PacketId, "{\"choice\":0}")); }
        catch (InvalidOperationException e) when (e.Message.Contains("Stale", StringComparison.Ordinal)) { return; }
        throw new Exception("An outdated packet was still accepted: " + what);
    }

    private static bool Mood(Evidence e) => e.Kind == "affect";

    private static void SomebodyListeningLearnsTheCause(string who)
    {
        using var s = World();
        s.RecordSocial(new("helped", 0, "helper", "help", Other: "ann"));
        s.RecordAffect(new("relief", 0, "ann", "rescue", "helped", OtherActorId: "helper", Intensity: 2));
        Outdated(s, Ask("mood"), Mood, () => s.Observe(new("helped", 0, "The helper carried her home.", [who])), who + " saw what is behind her mood");
    }

    private static void FeelingsChangeBeforeAGroup()
    {
        using var s = World();
        s.Observe(new("loss", 0, "The harvest is gone.", ["ann"]));
        s.Observe(new("more", 0, "The barn is gone too.", ["ann"]));
        s.RecordAffect(new("first", 0, "ann", "hardship", "loss", Intensity: 1));
        Outdated(s, Ask("mood"), Mood, () => s.RecordAffect(new("second", 0, "ann", "hardship", "more", Intensity: 3)), "her mood got worse");
    }

    private static void AContactChangesUnshown()
    {
        foreach (bool group in new[] { true, false })
        {
            using var s = World();
            void See(string id, string text) => s.ReportSensorDetection(new(id, 0, "track", "town", "contact", 90, SiteId: "ridge", ObserverActorId: "ann", Summary: text));
            See("one", "Riders far off.");
            Outdated(s, Ask("riders", group), e => e.Text.Contains("Riders", StringComparison.Ordinal), () => See("next", "Riders close by, ten of them."), "the text of a contact, with a group: " + group);
        }
    }

    private static void TheTalkMovesOnInTheSameTick()
    {
        using var s = World();
        string talk = s.TurnContextStatus(new("ann", "friend")).SessionId;
        void Say(long revision, string text) => s.ReplaceTurnContext(new(talk, "ann", "friend", revision, 0, [new("now", text, "host")]));
        Say(1, "The friend asks about the bridge.");
        Outdated(s, Ask("bridge", group: false), e => e.Domain == "turn", () => Say(2, "The friend already knows about the bridge."), "a second turn in the same tick");
    }
}
