using SocietySim.Hosting;

[RunsAlone]
internal static class SourcedContract
{
    public static void Check(string directory)
    {
        var manifest = new HostManifest(1, "dialogue/test", ["actorIds","witnesses"], ["memory","retrieval"]);
        using var session = EngineSession.Connect(manifest);
        session.RegisterActor("clerk");
        session.Learn(new("r1", "report", "reported", "Ari", 1, "The notice was blue.", ["clerk"]));
        session.Learn(new("r2", "report", "reported", "Zev", 2, "The notice was green.", ["clerk"]));
        var query = new ContextQuery("clerk", "What did Ari and Zev report about the notice?", 5);
        var ticket = session.BeginContext(new(query with { RecordId = "r1" }, "player2-desktop"));
        if (!SpinWait.SpinUntil(() => session.ContextStatus(ticket).State == "ready", TimeSpan.FromSeconds(30)))
            throw new TimeoutException("Exact context job did not complete.");
        var packet = session.ContextStatus(ticket).Packet!;
        var forged = packet.Evidence[0] with { Text = "Changed outside the engine." };
        packet.Evidence[0] = forged;
        var captured = session.PrepareReply(new(ContextTicket:ticket, Presentation:"sourced"));
        if (captured.Options[0].Account.Text != "The notice was blue.") throw new Exception("Caller changed the captured source.");
        var turn = session.PrepareReply(new(query, Presentation:"sourced") { Intent = "compare" });
        turn.Options[0] = new(1, forged);
        const string draft = """{"outcome":"accounts","choices":[1,2]}""";
        const string verdict = """{"choices":[1,2],"disagree":true,"direct":false}""";
        var pending = session.ResolveReply(new(turn.Turn,draft));
        if (pending.Status != "needs-review" || pending.Clauses != null) throw new Exception("Exposed provisional claims.");
        pending.ReviewMessages![0] = new("user", "changed");
        if (session.ResolveReply(new(turn.Turn,draft)).ReviewMessages![0].Role != "system") throw new Exception("Mutable review instructions.");
        var reply = session.ConfirmReply(new(turn.Turn,verdict));
        if (reply.Status != "disagreement" || reply.Clauses?.Length != 2 || reply.Text.Contains(forged.Text))
            throw new Exception("Expected two original cited accounts.");
        reply.Clauses[0] = new("changed", forged);
        if (session.ResolveReply(new(turn.Turn,draft)).Clauses![0].Text == "changed" ||
            session.ConfirmReply(new(turn.Turn,verdict)).Clauses![0].Text == "changed")
            throw new Exception("Caller changed a cached receipt.");
        string[] domains = ["location","event"];
        session.Configure(manifest with { RetrievalDomains = domains });
        domains[0] = "other";
        ContextRef[] links = [new("event","bell")];
        session.Learn(new("visit","location","reported","clerk",3,"A sundial.",["clerk"]) { Links = links });
        session.Learn(new("bell","event","reported","clerk",2,"A chime rang.",["clerk"]));
        links[0] = new("event","wrong");
        var scoped = new ContextQuery("clerk","sundial",5) { LinkDepth = 1, Domains = ["location","event"] };
        if (session.CompileContext(scoped).Links?.Single().To.Id != "bell")
            throw new Exception("Mutation of caller-owned inputs changed the saved profile or link.");
        // Force the offline hosted path regardless of credentials present in the developer's environment.
        var oldKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", null);
            var linkedTicket = session.BeginContext(new(scoped, "openrouter"));
            scoped.Domains[0] = "other";
            if (!SpinWait.SpinUntil(() => session.ContextStatus(linkedTicket).State == "ready", TimeSpan.FromSeconds(30)))
                throw new TimeoutException("Offline context did not finish.");
            session.ContextStatus(linkedTicket).Packet!.Links![0] = new(new("x","x"), new("y","y"));
            if (session.ContextStatus(linkedTicket).Packet!.Links!.Single().To.Id != "bell" ||
                session.PrepareReply(new(ContextTicket:linkedTicket)).Options.Length != 2)
                throw new Exception("Caller changed the hosted link snapshot.");
        }
        finally { Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", oldKey); }
        Console.WriteLine("PASS: in-process public C# API, immutable evidence, links, domain selection, prompts and replay receipts.");
    }
}
