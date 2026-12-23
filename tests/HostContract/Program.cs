using SocietySim;
using SocietySim.Hosting;

static void Require(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void Reject<T>(Action attempt) where T : Exception
{
    try { attempt(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}

if (args is ["replay-context", var fixture])
{
    ContextValidation.Replay(fixture);
    return;
}

if (args is ["profile-ram", var workload, var slot])
{
    MemoryProfile.Run(workload, slot);
    return;
}

var directory = Directory.CreateTempSubdirectory();
try
{
    var hosting = new HostManifest(1,"crossing",["actorIds","opportunities","actionOutcomes"],["identity","behavior"]);
    string crossing = Path.Combine(directory.FullName,"crossing.sim");
    JourneyStop observed;
    var loss = new ActorLoss("crossing","end","unit",1,0,1,"offline");
    using (var s = EngineSession.Connect(hosting,crossing))
    {
        s.DefineNeed(new("n",100,0));
        s.BindActor(new("body","unit","carrier"));
        s.AddNeed(new("unit","n",5));
        s.SetupAutonomy(new([new("a",["b"],[]),new("b",[],[])],Execution:"host"));
        s.EnrollActor(new("unit","a"));
        var trip = s.AdvanceAutonomy(new(0,8,1)).Events.Single().Step!;
        s.ReviseHabitat(new(1,"add","c"));
        s.ReviseHabitat(new(2,"connect","a","c"));
        s.ReviseHabitat(new(3,"connect","c","b"));
        s.AdvanceAutonomy(new(1,8,2));
        observed = new("crossing","stop","unit",0,trip.Token,"a","b","c",1,3,"delay",1);
        Require(s.StopJourney(observed) && s.RetireActor(loss),"Missing handoff at c.");
        s.Save();
    }
    using (var s = EngineSession.Connect(hosting,crossing))
    {
        Require(!s.StopJourney(observed) && !s.RetireActor(loss),"Duplicate terminal effect.");
        Require(s.ReadAutonomy(new("unit")).Actor is { Place:"c",RetiredAt:1 } &&
            s.AdvanceAutonomy(new(10,8,3)).Events.Length==0,"Unexpected revival.");
    }
    string checkpoint = Path.Combine(directory.FullName, "host.town");
    var world = GameWorld.FoundTown(96, 71, [1, 7]);
    world.Save(checkpoint);
    byte[] original = File.ReadAllBytes(checkpoint);
    var first = world.AdvanceSlice(720, 1);
    Require(!first.Complete && first.Events == 1 && world.LatestFrame.Tick == 0, "Partial time was published.");
    Reject<InvalidOperationException>(() => world.Save(checkpoint));
    Reject<InvalidOperationException>(() => world.Ask(1));
    Reject<InvalidOperationException>(() => world.AdvanceSlice(721));
    Require(original.SequenceEqual(File.ReadAllBytes(checkpoint)), "An unfinished slice replaced a good save.");
    while (!world.AdvanceSlice(720).Complete) { }
    Require(world.LatestFrame.Tick == 720 && world.Ask(7).ResidentId == 7, "Resident or clock changed.");
    world.Save(checkpoint);
    byte[] expected = File.ReadAllBytes(checkpoint);
    var replay = GameWorld.FoundTown(96, 71);
    while (!replay.AdvanceSlice(720, 512, 20).Complete) { }
    replay.Save(checkpoint);
    Require(expected.SequenceEqual(File.ReadAllBytes(checkpoint)), "Host frame budget changed the save.");
    Require(GameWorld.Open(checkpoint).LatestFrame.Tick == 720, "Could not reopen a completed save.");
    // Read a real city receipt through the old host API. The receiving game
    // supplies only a witness and an identity; it creates no second town.
    var receipt = world.Ask(1).Evidence.Last();
    string nativeId = receipt.ResidentId.ToString();
    using var memory = EngineSession.Connect(new(1, "receipt-fixture", ["actorIds", "witnesses"], ["memory"]));
    memory.RegisterActor(nativeId);
    memory.RegisterActor("absent");
    memory.Observe(new(receipt.Id.ToString(), receipt.Tick, receipt.Summary, [nativeId]));
    Require(memory.Recall(nativeId).Single().Text == receipt.Summary && memory.Recall("absent").Length == 0,
        "The observed town receipt did not survive the game-to-module boundary.");
    expected[^1] ^= 1;
    File.WriteAllBytes(checkpoint, expected);
    Reject<InvalidDataException>(() => GameWorld.Open(checkpoint));
    ContextValidation.TransportChecks();
    var settlementSlot = Path.Combine(directory.FullName,"claims.sim");
    HostManifest financial = new(1,"plans",["accountIds","openingBalances"],["economy","commerce"]);
    var request = new SettlementRequest("workout","studio",2,"equal","ledger-grant");
    Trade settle;
    using (var session=EngineSession.Connect(financial,settlementSlot))
    {
        session.OpenAccount(new("studio","unit",0));
        session.OpenAccount(new("saver","unit",8));
        session.Trade(new("balance","deposit","saver",0,Other:"studio",Price:8,Due:1,InterestBps:2500));
        var preview=session.PreviewSettlement(request);
        preview.Claims[0]=preview.Claims[0] with { Paid=0 };
        Require(session.PreviewSettlement(request).Claims.Single().Paid==8,"Caller altered engine claims.");
        settle=new("workout","settleDebts","studio",2) { Settlement=new("equal","ledger-grant",preview.Token) };
        Require(session.Trade(settle) && session.Balance("studio").Amount==0,"Missing cash settlement.");
        session.Save();
    }
    using (var restored=EngineSession.Connect(financial,settlementSlot))
    {
        var claim=restored.ReadTrade().Agreements.Single();
        Require(!restored.Trade(settle) && claim.Settlement is { Paid:8, Loss:2 } &&
            restored.Balance("saver").Amount==8,"Discharge lost or duplicated.");
    }
    Console.WriteLine("PASS: isolated preview, paid claims, loss and C# retry.");
    var supplySlot = Path.Combine(directory.FullName,"supply.sim");
    var pulse = new Trade("delivery","source","purchaser",0,"mandate");
    using (var session=EngineSession.Connect(financial,supplySlot))
    {
        foreach (var owner in new[]{"purchaser","seller","runner"})
            session.OpenAccount(new(owner,"coin",owner=="purchaser"?20:0));
        session.Trade(new("lot","stock","seller",0,Site:"a",Good:"part",Units:2));
        session.Trade(new("quote","offer","seller",0,"lot",Units:2,Price:3));
        session.Trade(new("mandate","procure","purchaser",0,Site:"b",Good:"part",Units:2,Price:5,Wage:2,Due:5));
        session.Trade(new Trade("consent","freightBid","runner",0,Site:"a",Good:"part",Units:2,Wage:1,Due:5)
            { Destination="b",Transit=1 });
        session.ReadTrade().FreightBids![0]=pulse;
        Require(session.Trade(pulse) && session.ReadTrade().Held==10,"No funded procurement.");
        session.Trade(new("disrupted","supplierFailed","purchaser",1,"delivery"));
        session.ReadTrade().Procurement![0].ExcludedSellers[0]="unrelated";
        Require(session.ReadTrade().Procurement![0].ExcludedSellers.Single()=="seller","Mutable sourcing history.");
        session.Save();
    }
    using (var session=EngineSession.Connect(financial,supplySlot))
    {
        Require(!session.Trade(pulse) && session.ReadTrade().Held==0 && session.Balance("purchaser").Amount==20,
            "Old dispatch replayed after supplier failure.");
    }
    Console.WriteLine("PASS: C# buyer mandate, one-shot bid, source isolation, refund and receipt replay.");
    SourcedContract.Check();
    BackgroundCheckpoint.Check(directory.FullName);
    Console.WriteLine("PASS: one background writer, frozen capture, live reads/writes and byte-identical snapshot.");
    ModularLoad.Check(directory.FullName);
    Console.WriteLine("PASS: partial tick isolation, save protection, resident identity, deterministic slices, reload, corruption rejection and town-to-memory handover.");
    HostErgonomics.Check(directory.FullName);
    TargetReconciliationContract.Check(directory.FullName);
    NeedDeltasContract.Check(directory.FullName);
    BomShortageDispatchContract.Check(directory.FullName);
    TransientHazardsContract.Check(directory.FullName);
    DiscretionaryContract.Check(directory.FullName);
    HelpArbitrationContract.Check(directory.FullName);
    ReusableCapacityContract.Check(directory.FullName);
    SkillsOrderCleanupContract.Check(directory.FullName);
    PassiveChangesContract.Check(directory.FullName);
    ActionMemoryContract.Check(directory.FullName);
    NewsKeepsMovingContract.Check(directory.FullName);
    InclinationsContract.Check(directory.FullName);
    LinkedAgreementsContract.Check(directory.FullName);
    DeliveryEndpointsContract.Check(directory.FullName);
    ProcedureProgressContract.Check(directory.FullName);
    BorrowedAssetsContract.Check(directory.FullName);
    BorrowedAssetLimitsContract.Check(directory.FullName);
    WindowReleaseContract.Check(directory.FullName);
    SustainedActivitiesContract.Check(directory.FullName);
    CommandChainsContract.Check(directory.FullName);
    SpatialRegionsContract.Check(directory.FullName);
    SensorContactsContract.Check(directory.FullName);
    SupplyLinesContract.Check(directory.FullName);
    FacilityQueuesContract.Check(directory.FullName);
    SaveCompressionContract.Check(directory.FullName);
    RuntimeLongevityContract.Check(directory.FullName);
    StepControlAndSponsorship.Check(directory.FullName);
    HostThroughputAndBatching.Check(directory.FullName);
    PersistentWorldResilience.Check(directory.FullName);
    WorkdayCatchUpContract.Check(directory.FullName);
    DelayedOutcomesContract.Check(directory.FullName);
    MarketPricingContract.Check(directory.FullName);
    MarketHistoryContract.Check(directory.FullName);
    JourneyStopRolloverContract.Check(directory.FullName);
    HistoryRolloverContract.Check(directory.FullName);
    HabitatRolloverContract.Check(directory.FullName);
    NeedChangeRolloverContract.Check(directory.FullName);
    AgreementRolloverContract.Check(directory.FullName);
    PermissionRolloverContract.Check(directory.FullName);
    CommitmentRolloverContract.Check(directory.FullName);
    SearchForWorkContract.Check(directory.FullName);
    ExploreInTimeContract.Check(directory.FullName);
    WorkBeforeMealContract.Check(directory.FullName);
    InTimeForLaterContract.Check(directory.FullName);
    EndedCommandRecordsContract.Check(directory.FullName);
    RetrievalOrderAndRecallFiltersContract.Check(directory.FullName);
    LeftVisitsContract.Check(directory.FullName);
    ClockKeepsMovingContract.Check(directory.FullName);
    ActorRoundsContract.Check(directory.FullName);
    SocialTellableContract.Check(directory.FullName);
}
finally
{
    directory.Delete(recursive: true);
}
