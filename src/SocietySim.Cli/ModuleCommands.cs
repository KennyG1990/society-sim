using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text;
using SocietySim.Hosting;

namespace SocietySim.Cli;

internal static class ModuleCommands
{
    private static readonly JsonSerializerOptions Json = EngineSession.Json;
    // The plan says itself which list of the manifest has an empty row.
    private static readonly JsonSerializerOptions ManifestJson = new(Json) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    public static int Run(string[] args)
    {
        if (args is ["modules"])
        {
            string[] checkpointOperations = ["save", "beginSave", "saveStatus", "exportCheckpoint"];
            string[] sessionOperations = [
                "configure", "sessionStats", "limitStatus",
                "beginDeltaFeed", "pollDeltas", "endDeltaFeed", "deltaFeedStatus",
                "forkSession", "forkCall", "forkStatus", "closeFork",
                "inspectActor", "applyHostFrame",
                .. checkpointOperations
            ];
            Write(new { version = 1, modules = ModuleCatalog.Describe(), checkpointOperations,
                sessionOperations, verifiedRestore = true, checkpointEncodings = new[] { "br1", "br2" },
                deltaFeedVersion = 1, forkSessionVersion = 1, inspectorVersion = 1,
                capabilities = ModuleCatalog.Capabilities() });
            return 0;
        }
        if (args is not (["check-config", _] or ["connect", _] or ["connect", _, _] or ["connect", _, _, _]))
            throw new ArgumentException("Usage: modules | check-config MANIFEST | connect MANIFEST [CHECKPOINT [EXPECTED_PAYLOAD_SHA256]]");
        var manifest = Read(() => JsonSerializer.Deserialize<HostManifest>(File.ReadAllText(args[1]), ManifestJson), "The manifest")
            ?? throw new ArgumentException("Missing host manifest.");
        var plan = ModuleCatalog.Check(manifest);
        if (args[0] == "check-config" || !plan.Ready)
        {
            Write(plan);
            return plan.Ready ? 0 : 2;
        }
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        EngineSession opened;
        try
        {
            opened = args.Length == 4 ? EngineSession.OpenVerified(manifest, args[2], args[3])
                                      : EngineSession.Connect(manifest, args.Length == 3 ? args[2] : null);
        }
        catch (Exception error) when (args.Length == 4 && error is (IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException))
        {
            Write(new { ready = false, error = error.Message });
            return 2;
        }
        using var session = opened;
        Write(new { ready = true, version = 1, manifest.World, plan.Enabled, plan.Providers });
        while (Console.ReadLine() is string line)
            Console.WriteLine(Reply(session, line).Text);
        return 0;
    }

    internal static (string Text, bool Accepted) Reply(EngineSession session, string line)
    {
        long? id = null;
        try
        {
            using var parsed = JsonDocument.Parse(line);
            var root = parsed.RootElement;
            id = root.GetProperty("id").GetInt64();
            if (id < 1) throw new ArgumentException("Use a positive request id.");
            string op = root.GetProperty("op").GetString() ?? throw new ArgumentException("Missing op.");
            JsonElement value = root.TryGetProperty("data", out var payload) ? payload : default;
            object result = Dispatch(session, op, value, allowForkOps: true);
            return (JsonSerializer.Serialize(new { id, ok = true, result }, Json), true);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException
                                  or IOException or InvalidDataException or UnauthorizedAccessException or OverflowException or FormatException)
        {
            return (JsonSerializer.Serialize(new { id, ok = false, error = e.Message }, Json), false);
        }
    }

    private sealed record ForkCallRequest(string ForkId, string Op, JsonElement Data = default);

    private static object DispatchForkCall(EngineSession session, JsonElement value)
    {
        var req = Data<ForkCallRequest>(value);
        if (string.IsNullOrWhiteSpace(req.Op))
            throw new ArgumentException("Missing forkCall op.");
        var fork = session.RequireFork(req.ForkId);
        JsonElement payload = req.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? default : req.Data;
        return Dispatch(fork, req.Op, payload, allowForkOps: false);
    }

    private static object Dispatch(EngineSession session, string op, JsonElement value, bool allowForkOps)
    {
        if (!allowForkOps && op is "forkSession" or "forkCall" or "forkStatus" or "closeFork")
            throw new InvalidOperationException("Nested counterfactual forks are not supported.");
        return op switch
        {
                "registerActor" => new { applied = session.RegisterActor(Data<Actor>(value).ActorId) },
                "recordChronicle" => new { applied = session.RecordChronicle(Data<ChronicleEntry>(value)) },
                "explainChronicle" => session.ExplainChronicle(Data<ChronicleExplainQuery>(value)),
                "chronicleStatus" => session.ChronicleStatus(OptData<ChronicleQuery>(value)),
                "recordCommunityFact" => new { applied = session.RecordCommunityFact(Data<CommunityFact>(value)) },
                "communityHistory" => session.CommunityHistory(Data<CommunityHistoryQuery>(value)),
                "communityFamilies" => session.CommunityFamilies(Data<CommunityFamiliesQuery>(value)),
                "communityCensus" => session.CommunityCensus(Data<CommunityCensusQuery>(value)),
                "communityMemorials" => session.CommunityMemorials(Data<CommunityMemorialsQuery>(value)),
                "communityVisitSummary" => session.CommunityVisitSummary(Data<CommunityVisitSummaryQuery>(value)),
                "observe" => new { applied = session.Observe(Data<Observation>(value)) },
                "setMemoryPolicy" => new { applied = session.SetMemoryPolicy(Data<MemoryPolicy>(value)) },
                "recordSocial" => new { applied = session.RecordSocial(Data<SocialEvent>(value)) },
                "socialStatus" => session.ReadSocial(Data<SocialQuery>(value)),
                "setRelationRules" => new { applied = session.SetRelationRules(Data<RelationRules>(value)) },
                "recordTogether" => new { counted = session.RecordTogether(Data<TogetherReport>(value)) },
                "setStandoffRules" => new { applied = session.SetStandoffRules(Data<StandoffRules>(value)) },
                "recordStandoff" => new { applied = session.RecordStandoff(Data<StandoffReport>(value)) },
                "weighStandoff" => session.WeighStandoff(Data<StandoffQuery>(value)),
                "standoffStatus" => session.StandoffStatus(Data<StandoffStatusQuery>(value)),
                "socialVeracity" => session.ReadVeracity(Data<VeracityQuery>(value)),
                "socialTellable" => session.ReadTellable(Data<SocialTellableQuery>(value)),
                "announceSocial" => session.AnnounceSocial(Data<SocialAnnouncementRequest>(value)),
                "learnAnnouncements" => session.LearnAnnouncements(Data<LearnAnnouncementsRequest>(value)),
                "formCoalition" => new { applied = session.FormCoalition(Data<CoalitionFormRequest>(value)) },
                "pledgeCoalition" => new { applied = session.PledgeCoalition(Data<CoalitionPledgeRequest>(value)) },
                "declareAction" => new { applied = session.DeclareCoalitionAction(Data<CoalitionActionRequest>(value)) },
                "defineNorm" => new { applied = session.DefineNorm(Data<NormRuleRequest>(value)) },
                "reportNormBreach" => new { applied = session.ReportNormBreach(Data<NormBreachRequest>(value)) },
                "coalitionStatus" => session.CoalitionStatus(OptData<CoalitionQuery>(value)),
                "recordAffect" => new { applied = session.RecordAffect(Data<AffectEventRequest>(value)) },
                "supportAffect" => new { applied = session.SupportAffect(Data<AffectSupportRequest>(value)) },
                "affectStatus" => session.AffectStatus(OptData<AffectQuery>(value)),
                "setMoodPolicy" => new { applied = session.SetMoodPolicy(Data<MoodPolicyRequest>(value)) },
                "defineMoodCause" => new { applied = session.DefineMoodCause(Data<MoodCauseDefinitionRequest>(value)) },
                "recordMoodCause" => new { applied = session.RecordMoodCause(Data<MoodCauseRecordRequest>(value)) },
                "advanceMood" => session.AdvanceMood(Data<AdvanceMoodRequest>(value)),
                "recordSkillGain" => new { applied = session.RecordSkillGain(Data<SkillGainRequest>(value)) },
                "skillStatus" => session.SkillStatus(OptData<SkillQuery>(value)),
                "setSkillRustPolicy" => new { applied = session.SetSkillRustPolicy(Data<SkillRustPolicyRequest>(value)) },
                "setSkillTalent" => new { applied = session.SetSkillTalent(Data<SkillTalentRequest>(value)) },
                "setStartingSkill" => new { applied = session.SetStartingSkill(Data<StartingSkillRequest>(value)) },
                "startApprenticeship" => new { applied = session.StartApprenticeship(Data<ApprenticeshipStartRequest>(value)) },
                "completeApprenticeshipShift" => new { applied = session.CompleteApprenticeshipShift(Data<ApprenticeshipShiftRequest>(value)) },
                "manageApprenticeship" => new { applied = session.ManageApprenticeship(Data<ApprenticeshipManageRequest>(value)) },
                "apprenticeshipStatus" => session.ApprenticeshipStatus(OptData<ApprenticeshipQuery>(value)),
                "createCrewProject" => new { applied = session.CreateCrewProject(Data<CrewProjectRequest>(value)) },
                "assignCrewMember" => new { applied = session.AssignCrewMember(Data<CrewAssignRequest>(value)) },
                "commitCrewPool" => new { applied = session.CommitCrewPool(Data<CrewPoolCommitRequest>(value)) },
                "completeCrewStage" => new { applied = session.CompleteCrewStage(Data<CrewStageCompleteRequest>(value)) },
                "manageCrewProject" => new { applied = session.ManageCrewProject(Data<CrewProjectManageRequest>(value)) },
                "crewProjectStatus" => session.CrewProjectStatus(OptData<CrewProjectQuery>(value)),
                "defineSettlement" => new { applied = session.DefineSettlement(Data<SettlementDefRequest>(value)) },
                "defineRoute" => new { applied = session.DefineRoute(Data<NetworkRouteRequest>(value)) },
                "setSettlementRelation" => new { applied = session.SetSettlementRelation(Data<SettlementRelationRequest>(value)) },
                "dispatchCaravan" => new { applied = session.DispatchCaravan(Data<CaravanDispatchRequest>(value)) },
                "reportCaravanEvent" => new { applied = session.ReportCaravanEvent(Data<CaravanEventRequest>(value)) },
                "arriveCaravan" => new { applied = session.ArriveCaravan(Data<CaravanArriveRequest>(value)) },
                "sendDelayedMessage" => new { applied = session.SendDelayedMessage(Data<DelayedMessageRequest>(value)) },
                "deliverDelayedMessages" => session.DeliverDelayedMessages(Data<DeliverMessagesRequest>(value)),
                "networkStatus" => session.NetworkStatus(OptData<NetworkQuery>(value)),
                "settlementSignals" => session.SettlementSignals(OptData<SettlementSignalQuery>(value)),
                "defineCommandGroup" => new { applied = session.DefineCommandGroup(Data<CommandGroupRequest>(value)) },
                "manageCommandGroup" => new { applied = session.ManageCommandGroup(Data<CommandGroupManageRequest>(value)) },
                "setCommandDelegation" => new { applied = session.SetCommandDelegation(Data<CommandDelegationRequest>(value)) },
                "setStandingDirective" => new { applied = session.SetStandingDirective(Data<StandingDirectiveRequest>(value)) },
                "issueCommandOrder" => session.IssueCommandOrder(Data<CommandOrderRequest>(value)),
                "deliverCommandOrders" => session.DeliverCommandOrders(Data<CommandDeliveryRequest>(value)),
                "respondCommandOrder" => new { applied = session.RespondCommandOrder(Data<CommandOrderResponse>(value)) },
                "reportCommandLink" => new { applied = session.ReportCommandLink(Data<CommandLinkRequest>(value)) },
                "evaluateCommand" => session.EvaluateCommand(Data<CommandEvalQuery>(value)),
                "commandStatus" => session.CommandStatus(OptData<CommandStatusQuery>(value)),
                "defineRegion" => new { applied = session.DefineRegion(Data<RegionDefRequest>(value)) },
                "defineRegionEdge" => new { applied = session.DefineRegionEdge(Data<RegionEdgeRequest>(value)) },
                "updateRegionEdge" => new { applied = session.UpdateRegionEdge(Data<RegionEdgeUpdateRequest>(value)) },
                "setRegionPolicy" => new { applied = session.SetRegionPolicy(Data<RegionPolicyRequest>(value)) },
                "bindRegionSite" => new { applied = session.BindRegionSite(Data<RegionSiteBindRequest>(value)) },
                "reportRegionPresence" => new { applied = session.ReportRegionPresence(Data<RegionPresenceRequest>(value)) },
                "advanceRegions" => session.AdvanceRegions(Data<RegionAdvanceRequest>(value)),
                "evaluateRegionAccess" => session.EvaluateRegionAccess(Data<RegionAccessQuery>(value)),
                "regionRoute" => session.RegionRoute(Data<RegionRouteQuery>(value)),
                "regionStatus" => session.RegionStatus(OptData<RegionStatusQuery>(value)),
                "defineSupplyNode" => new { applied = session.DefineSupplyNode(Data<SupplyNodeRequest>(value)) },
                "defineSupplyEdge" => new { applied = session.DefineSupplyEdge(Data<SupplyEdgeRequest>(value)) },
                "updateSupplyEdge" => new { applied = session.UpdateSupplyEdge(Data<SupplyEdgeUpdateRequest>(value)) },
                "registerSupplyConsumer" => new { applied = session.RegisterSupplyConsumer(Data<SupplyConsumerRequest>(value)) },
                "setSupplyRegime" => new { applied = session.SetSupplyRegime(Data<SupplyRegimeRequest>(value)) },
                "replenishSupplyBuffer" => new { applied = session.ReplenishSupplyBuffer(Data<SupplyReplenishRequest>(value)) },
                "advanceSupply" => session.AdvanceSupply(Data<SupplyAdvanceRequest>(value)),
                "querySupplyFlow" => session.QuerySupplyFlow(OptData<SupplyFlowQuery>(value)),
                "supplyStatus" => session.SupplyStatus(OptData<SupplyStatusQuery>(value)),
                "setSensorPolicy" => new { applied = session.SetSensorPolicy(Data<SensorPolicyRequest>(value)) },
                "reportSensorDetection" => new { applied = session.ReportSensorDetection(Data<SensorDetectionRequest>(value)) },
                "reportAreaSweep" => session.ReportAreaSweep(Data<SensorSweepRequest>(value)),
                "shareSensorTrack" => new { applied = session.ShareSensorTrack(Data<SensorShareRequest>(value)) },
                "advanceSensors" => session.AdvanceSensors(Data<SensorAdvanceRequest>(value)),
                "querySensorContacts" => session.QuerySensorContacts(Data<SensorContactQuery>(value)),
                "evaluateSensorVisibility" => session.EvaluateSensorVisibility(Data<SensorVisibilityQuery>(value)),
                "sensorStatus" => session.SensorStatus(OptData<SensorStatusQuery>(value)),
                "defineCapability" => new { applied = session.DefineCapability(Data<CapabilityDefRequest>(value)) },
                "setCapabilityGrant" => new { applied = session.SetCapabilityGrant(Data<CapabilityGrantRequest>(value)) },
                "defineFacility" => new { applied = session.DefineFacility(Data<FacilityDefRequest>(value)) },
                "setFacilityRate" => new { applied = session.SetFacilityRate(Data<FacilityRateRequest>(value)) },
                "defineQueueRecipe" => new { applied = session.DefineQueueRecipe(Data<QueueRecipeRequest>(value)) },
                "enqueueFacilityItem" => new { applied = session.EnqueueFacilityItem(Data<QueueEnqueueRequest>(value)) },
                "manageQueueItem" => new { applied = session.ManageQueueItem(Data<QueueManageRequest>(value)) },
                "advanceQueues" => session.AdvanceQueues(Data<QueueAdvanceRequest>(value)),
                "evaluateCapabilities" => session.EvaluateCapabilities(OptData<CapabilityEvalQuery>(value)),
                "queueStatus" => session.QueueStatus(OptData<QueueStatusQuery>(value)),
                "defineDiplomaticTreaty" => new { applied = session.DefineDiplomaticTreaty(Data<DiplomaticTreatyRequest>(value)) },
                "reportTreatyBreach" => new { applied = session.ReportTreatyBreach(Data<TreatyBreachRequest>(value)) },
                "definePostureRule" => new { applied = session.DefinePostureRule(Data<PostureRuleRequest>(value)) },
                "recordEncounter" => new { applied = session.RecordEncounter(Data<EncounterRecordRequest>(value)) },
                "setCohesionState" => new { applied = session.SetCohesionState(Data<CohesionAdjustRequest>(value)) },
                "advanceDiplomacy" => session.AdvanceDiplomacy(Data<DiplomacyAdvanceRequest>(value)),
                "evaluatePosture" => session.EvaluatePosture(OptData<PostureEvalQuery>(value)),
                "evaluateDiplomacyAccess" => session.EvaluateDiplomacyAccess(Data<DiplomacyAccessQuery>(value)),
                "diplomacyStatus" => session.DiplomacyStatus(OptData<DiplomacyStatusQuery>(value)),
                "recordContest" => new { applied = session.RecordContest(Data<ContestOutcome>(value)) },
                "contestStatus" => session.ContestStatus(OptData<ContestQuery>(value)),
                "govern" => new { applied = session.Govern(Data<CivicAct>(value)) },
                "setCooperation" => new { applied = session.SetCooperation(Data<CooperationPolicy>(value)) },
                "cooperationStatus" => session.ReadCooperation(Data<MindQuery>(value)),
                "institutionStatus" => session.ReadInstitution(Data<CivicQuery>(value)),
                "setAmbition" => new { applied = session.SetAmbition(Data<Ambition>(value)) },
                "suggestAction" => new { applied = session.SuggestAction(Data<ActionAdvice>(value)) },
                "measure" => new { applied = session.Measure(Data<Reading>(value)) },
                "studyStatus" => session.ReadStudy(Data<Inquiry>(value)),
                "prepareDecision" => session.PrepareDecision(Data<DecisionRequest>(value)),
                "resolveDecision" => session.ResolveDecision(Data<DecisionProposal>(value)),
                "trade" => new { applied = session.Trade(Data<Trade>(value)) },
                "previewSettlement" => session.PreviewSettlement(Data<SettlementRequest>(value)),
                "planWorkshop" => session.PlanWorkshop(Data<WorkshopQuery>(value)),
                "planBusiness" => session.PlanBusiness(Data<BusinessQuery>(value)),
                "planProcess" => session.PlanProcess(Data<ProcessQuery>(value)),
                "tradeStatus" => session.ReadTrade(),
                "configureMarket" => new { applied = session.ConfigureMarket(Data<MarketConfigRequest>(value)) },
                "recordMarketSignal" => new { applied = session.RecordMarketSignal(Data<MarketSignalRequest>(value)) },
                "setTaxPolicy" => new { applied = session.SetTaxPolicy(Data<TaxPolicyRequest>(value)) },
                "marketTrade" => new { applied = session.MarketTrade(Data<MarketTradeRequest>(value)) },
                "seizeCovert" => new { applied = session.SeizeCovert(Data<CovertSeizureRequest>(value)) },
                "marketStatus" => session.MarketStatus(OptData<MarketQuery>(value)),
                "recall" => Recall(session, Data<Query>(value)),
                "recallSummaries" => RecallSummaries(session, Data<SummaryQuery>(value)),
                "learn" => new { applied = session.Learn(Data<KnowledgeCard>(value)) },
                "teach" => new { applied = session.Teach(Data<Teaching>(value)) },
                "readAccount" => session.ReadAccount(Data<ReadAccountRequest>(value)),
                "searchContext" => session.SearchContext(Data<ContextQuery>(value)),
                "turnContextStatus" => session.TurnContextStatus(Data<Audience>(value)),
                "replaceTurnContext" => new { applied=session.ReplaceTurnContext(Data<TurnSnapshot>(value)) },
                "compileContext" => session.CompileContext(Data<ContextQuery>(value)),
                "beginContext" => new { ticket = session.BeginContext(Data<HostedQuery>(value)) },
                "contextStatus" => session.ContextStatus(Data<CheckpointQuery>(value).Ticket),
                "prepareReply" => session.PrepareReply(Data<PrepareReplyRequest>(value)),
                "resolveReply" => session.ResolveReply(Data<ResolveReplyRequest>(value)),
                "confirmReply" => session.ConfirmReply(Data<ResolveReplyRequest>(value)),
                "defineNeed" => new { applied = session.DefineNeed(Data<NeedRule>(value)) },
                "defineResource" => new { applied = session.DefineResource(Data<ResourceRule>(value)) },
                "defineAction" => session.DefineAction(Data<ActionRule>(value)),
                "behaviorDefinitions" => session.DescribeBehavior(),
                "addNeed" => new { applied = session.AddNeed(Data<InitialNeed>(value)) },
                "supplyTarget" => new { applied = session.SupplyTarget(Data<Supply>(value)) },
                "reconcileTarget" => new { applied = session.ReconcileTarget(Data<TargetReconciliation>(value)) },
                "setTargetReplenishment" => new { applied = session.SetTargetReplenishment(Data<TargetReplenishmentChange>(value)) },
                "reportNeedDelta" => new { applied = session.ReportNeedDelta(Data<NeedDelta>(value)) },
                "reconcileNeedLevel" => new { applied = session.ReconcileNeedLevel(Data<NeedReconciliation>(value)) },
                "chooseAction" => session.ChooseAction(Data<ChoiceRequest>(value)),
                "resolveAction" => session.ResolveAction(Data<ActionOutcome>(value)),
                "setActionMemory" => new { applied = session.SetActionMemory(Data<ActionMemoryRule>(value)) },
                "behaviorStatus" => session.ReadBehavior(Data<BehaviorQuery>(value)),
                "setupAutonomy" => new { applied = session.SetupAutonomy(Data<Habitat>(value)) },
                "enrollActor" => new { applied = session.EnrollActor(Data<Enrollment>(value)) },
                "setCommitment" => new { applied = session.SetCommitment(Data<Commitment>(value)) },
                "checkCommitmentConflict" => session.CheckCommitmentConflict(Data<CommitmentConflictQuery>(value)),
                "reportDirection" => new { applied = session.ReportDirection(Data<DirectionReport>(value)) },
                "setHelpPolicy" => new { applied = session.SetHelpPolicy(Data<HelpPolicy>(value)) },
                "setHelpConcern" => new { applied = session.SetHelpConcern(Data<HelpConcern>(value)) },
                "helpIntent" => new { intent = session.ReadHelpIntent(Data<HelpQuery>(value)) },
                "reportReach" => new { applied = session.ReportReach(Data<ContactReach>(value)) },
                "respondHelp" => new { applied = session.RespondHelp(Data<HelpReceipt>(value)) },
                "submitOffer" => new { applied = session.SubmitOffer(Data<Proposal>(value)) },
                "permitOffer" => new { applied = session.PermitOffer(Data<OfferPermit>(value)) },
                "considerOffer" => session.ConsiderOffer(Data<ProposalRef>(value)),
                "withdrawOffer" => new { applied = session.WithdrawOffer(Data<ProposalRef>(value)) },
                "authorizeOffer" => new { applied = session.AuthorizeOffer(Data<Endorsement>(value)) },
                "offerStatus" => session.OfferStatus(Data<ProposalRef>(value)),
                "reportEntitlement" => new { applied = session.ReportEntitlement(Data<EntitlementReport>(value)) },
                "withdrawAgreement" => new { applied = session.WithdrawAgreement(Data<AgreementWithdrawal>(value)) },
                "entitlementStatus" => session.EntitlementStatus(OptData<EntitlementQuery>(value)),
                "setRouteLearning" => new { applied = session.SetRouteLearning(Data<RoutePolicy>(value)) },
                "routeStatus" => session.RouteStatus(Data<SiteQuery>(value)),
                "defineProcedure" => new { applied = session.DefineProcedure(Data<Procedure>(value)) },
                "reportFacility" => new { applied = session.ReportFacility(Data<FacilityReport>(value)) },
                "reportCapacity" => new { applied = session.ReportCapacity(Data<CapacityReport>(value)) },
                "releaseCapacity" => new { applied = session.ReleaseCapacity(Data<CapacityRelease>(value)) },
                "capacityStatus" => session.CapacityStatus(OptData<CapacityQuery>(value)),
                "openOrder" => new { applied = session.OpenOrder(Data<WorkOrder>(value)) },
                "transferOrder" => new { applied = session.TransferOrder(Data<WorkTransfer>(value)) },
                "updateOrderEndpoints" => new { applied = session.UpdateOrderEndpoints(Data<OrderEndpointsUpdate>(value)) },
                "depositOrder" => new { applied = session.DepositOrder(Data<DepositReceipt>(value)) },
                "reportPickup" => new { applied = session.ReportPickup(Data<PickupReport>(value)) },
                "reportPassiveChange" => new { applied = session.ReportPassiveChange(Data<PassiveChangeReport>(value)) },
                "cancelOperation" => session.CancelOperation(Data<OperationCancellation>(value)),
                "cancelStep" => session.CancelStep(Data<StepCancellation>(value)),
                "checkpointOperation" => session.CheckpointOperation(Data<OperationCheckpoint>(value)),
                "continueOperation" => new { applied = session.ContinueOperation(Data<OperationContinuation>(value)) },
                "returnOrder" => new { applied = session.ReturnOrder(Data<WorkReturn>(value)) },
                "orderStatus" => session.OrderStatus(Data<OrderQuery>(value)),
                "orderFact" => new { fact = session.OrderFact(Data<FactQuery>(value)) },
                "borrowAsset" => new { applied = session.BorrowAsset(Data<AssetBorrow>(value)) },
                "handoffAsset" => new { applied = session.HandoffAsset(Data<AssetHandoff>(value)) },
                "updateAssetReturn" => new { applied = session.UpdateAssetReturn(Data<AssetReturnUpdate>(value)) },
                "reportAssetState" => new { applied = session.ReportAssetState(Data<AssetStateReport>(value)) },
                "assetStatus" => session.AssetStatus(OptData<AssetQuery>(value)),
                "defineSustainedActivity" => new { applied = session.DefineSustainedActivity(Data<SustainedActivityRule>(value)) },
                "reportSustainedActivity" => session.ReportSustainedActivity(Data<SustainedActivityReport>(value)),
                "sustainedActivityStatus" => session.SustainedActivityStatus(OptData<SustainedActivityQuery>(value)),
                "postShortageOrder" => new { applied = session.PostShortageOrder(Data<ShortageOrder>(value)) },
                "claimShortageOrder" => new { applied = session.ClaimShortageOrder(Data<ShortageClaim>(value)) },
                "releaseShortageOrder" => new { applied = session.ReleaseShortageOrder(Data<ShortageRelease>(value)) },
                "cancelShortageOrder" => new { applied = session.CancelShortageOrder(Data<ShortageCancel>(value)) },
                "shortageStatus" => session.ShortageStatus(OptData<ShortageQuery>(value)),
                "interruptActivity" => new { applied = session.InterruptActivity(Data<Interruption>(value)) },
                "continueActivity" => new { applied = session.ContinueActivity(Data<Continuation>(value)) },
                "reportHazard" => new { applied = session.ReportHazard(Data<HazardReport>(value)) },
                "hazardStatus" => session.HazardStatus(OptData<HazardQuery>(value)),
                "setDiscretionaryPolicy" => new { applied = session.SetDiscretionaryPolicy(Data<DiscretionaryPolicyUpdate>(value)) },
                "discretionaryStatus" => session.DiscretionaryStatus(OptData<DiscretionaryQuery>(value)),
                "setInclination" => new { applied = session.SetInclination(Data<InclinationUpdate>(value)) },
                "recordFamilyExperience" => new { applied = session.RecordFamilyExperience(Data<FamilyExperienceReport>(value)) },
                "inclinationStatus" => session.InclinationStatus(OptData<InclinationQuery>(value)),
                "setPassage" => new { applied = session.SetPassage(Data<Passage>(value)) },
                "reviseHabitat" => new { applied = session.ReviseHabitat(Data<HabitatChange>(value)) },
                "knownSite" => session.KnownSite(Data<SiteQuery>(value)),
                "defineLadder" => new { applied = session.DefineLadder(Data<Ladder>(value)) },
                "planCapabilities" => session.PlanCapabilities(Data<CapabilityPlanQuery>(value)),
                "setGroupPlan" => new { applied = session.SetGroupPlan(Data<GroupPlan>(value)) },
                "offerProject" => new { applied = session.OfferProject(Data<ProjectOffer>(value)) },
                "reportProject" => new { applied = session.ReportProject(Data<ProjectReport>(value)) },
                "groupPlanStatus" => session.GroupPlanStatus(Data<GroupPlanQuery>(value)),
                "defineRubric" => new { applied = session.DefineRubric(Data<Rubric>(value)) },
                "setCharacter" => new { applied = session.SetCharacter(Data<Character>(value)) },
                "reportHome" => new { applied = session.ReportHome(Data<HomeReport>(value)) },
                "characterStatus" => session.CharacterStatus(Data<CharacterQuery>(value)),
                "knownRelations" => session.KnownRelations(Data<RelationQuery>(value)),
                "choosePlace" => session.ChoosePlace(Data<PlaceQuery>(value)),
                "planPlaces" => session.PlanPlaces(Data<PlacePlanQuery>(value)),
                "advanceAutonomy" => session.AdvanceAutonomy(Data<AdvanceRequest>(value)),
                "respondAutonomy" => session.RespondAutonomy(Data<HostResult>(value)),
                "reportActionOutcome" => new { applied = session.ReportActionOutcome(Data<DelayedOutcomeReport>(value)) },
                "tryRespondAutonomy" => session.TryRespondAutonomy(Data<HostResult>(value)),
                "stopJourney" => new { applied = session.StopJourney(Data<JourneyStop>(value)) },
                "retireActor" => new { applied = session.RetireActor(Data<ActorLoss>(value)) },
                "autonomyStatus" => session.ReadAutonomy(Data<MindQuery>(value)),
                "autonomyStatuses" => session.ReadAutonomyStatuses(OptData<AutonomyBatchQuery>(value)),
                "behaviorStatuses" => session.ReadBehaviorStatuses(OptData<BehaviorBatchQuery>(value)),
                "executionStatus" => session.ReadExecution(Data<MindQuery>(value)),
                "setExecutor" => new { applied = session.SetExecutor(Data<ExecutorChange>(value)) },
                "preemptExecution" => session.PreemptExecution(Data<ExecutionPreemption>(value)),
                "respondExecution" => session.RespondExecution(Data<ExecutionReply>(value)),
                "tryRespondExecution" => session.TryRespondExecution(Data<ExecutionReply>(value)),
                "bindActor" => new { applied = session.BindActor(Data<ActorBinding>(value)) },
                "resolveActor" => Resolve(session, Data<ActorLookup>(value)),
                "recordLifecycle" => new { applied = session.RecordLifecycle(Data<LifecycleEvent>(value)) },
                "lifecycleStatus" => session.LifecycleStatus(OptData<LifecycleQuery>(value)),
                "recordHousehold" => new { applied = session.RecordHousehold(Data<HouseholdEvent>(value)) },
                "householdStatus" => session.HouseholdStatus(OptData<HouseholdQuery>(value)),
                "configureUpbringing" => new { applied = session.ConfigureUpbringing(Data<UpbringingPolicyRequest>(value)) },
                "setKinship" => new { applied = session.SetKinship(Data<KinshipLinkRequest>(value)) },
                "reportChildWishContext" => new { applied = session.ReportChildWishContext(Data<ChildWishContextRequest>(value)) },
                "childWishStatus" => session.ChildWishStatus(Data<ChildWishQuery>(value)),
                "proposeParenthood" => session.ProposeParenthood(Data<ParenthoodProposalRequest>(value)),
                "confirmUpbringingBirth" => session.ConfirmUpbringingBirth(Data<ConfirmBirthRequest>(value)),
                "offerChildhoodIntents" => session.OfferChildhoodIntents(Data<ChildhoodIntentQuery>(value)),
                "recordChildhoodPractice" => new { applied = session.RecordChildhoodPractice(Data<ChildhoodPracticeRequest>(value)) },
                "confirmUpbringingAdulthood" => session.ConfirmUpbringingAdulthood(Data<ConfirmAdulthoodRequest>(value)),
                "chooseAdultWork" => session.ChooseAdultWork(Data<AdultWorkChoiceRequest>(value)),
                "advanceUpbringing" => session.AdvanceUpbringing(Data<UpbringingAdvanceRequest>(value)),
                "upbringingStatus" => session.UpbringingStatus(OptData<UpbringingQuery>(value)),
                "openAccount" => new { applied = session.OpenAccount(Data<OpeningBalance>(value)) },
                "transfer" => new { applied = session.Transfer(Data<MoneyTransfer>(value)) },
                "balance" => session.Balance(Data<Account>(value).AccountId),
                "setupWorkday" => new { applied = session.SetUpWorkday(Data<WorkdaySetup>(value)) },
                "advanceWorkday" => session.AdvanceWorkday(Data<WorkdayAdvance>(value)),
                "workdayStatus" => session.ReadWorkday(),
                "setWorkRoad" => new { applied = session.SetWorkRoad(Data<WorkRoad>(value)) },
                "controlHaul" => new { applied = session.ControlHaul(Data<HaulControl>(value)) },
                "consumeStock" => new { applied = session.ConsumeStock(Data<StockUse>(value)) },
                "transferWorkdayStock" => new { applied = session.TransferWorkdayStock(Data<WorkdayStockBridge>(value)) },
                "report" => new { applied = session.Report(Data<IncidentReport>(value)) },
                "reportFromMemory" => new { applied = session.ReportFromMemory(Data<ReportIntent>(value)) },
                "defineRule" => new { applied = session.DefineRule(Data<LocalRule>(value)) },
                "reviewReport" => session.ReviewReport(Data<ReportQuery>(value).ReportId),
                "adjudicate" => new { applied = session.Adjudicate(Data<AdjudicationRequest>(value)) },
                "appeal" => new { applied = session.Appeal(Data<AppealRequest>(value)) },
                "caseStatus" => session.CaseStatus(OptData<CaseQuery>(value)),
                "registerUnit" => new { applied = session.RegisterUnit(Data<ServiceUnit>(value)) },
                "requestResponse" => session.RequestResponse(Data<ResponseRequest>(value)),
                "dispatchStatus" => session.DispatchStatus(Data<ResponseRequest>(value)),
                "arrive" => new { applied = session.Arrive(Data<Arrival>(value)) },
                "resolve" => new { applied = session.Resolve(Data<Resolution>(value)) },
                "configure" => session.Configure(Data<HostManifest>(value)),
                "sessionStats" => session.ReadStats(),
                "limitStatus" => session.ReadLimits(),
                "beginDeltaFeed" => session.BeginDeltaFeed(OptData<DeltaFeedOptions>(value)),
                "pollDeltas" => session.PollDeltas(OptData<DeltaQuery>(value)),
                "endDeltaFeed" => new { ended = session.EndDeltaFeed() },
                "deltaFeedStatus" => session.DeltaFeedStatus(),
                "forkSession" => session.OpenFork(OptData<ForkOptions>(value)),
                "forkCall" => DispatchForkCall(session, value),
                "forkStatus" => session.ForkStatus(OptData<ForkQuery>(value)?.ForkId),
                "closeFork" => new { closed = session.CloseFork(Data<ForkQuery>(value).ForkId ?? throw new ArgumentException("Missing forkId.")) },
                "inspectActor" => session.InspectActor(Data<InspectActorRequest>(value)),
                "applyHostFrame" => session.ApplyHostFrame(Data<HostFrameRequest>(value)),
                "save" => Save(session),
                "beginSave" => new { ticket = session.BeginSave() },
                "saveStatus" => session.SaveStatus(Data<CheckpointQuery>(value).Ticket),
                "exportCheckpoint" => new { exported = true, payloadSha256 = session.ExportCheckpoint(Data<ExportPathRequest>(value).Path) },
                _ => throw new ArgumentException($"Unknown operation '{op}'.")
        };
    }

    private static object Resolve(EngineSession session, ActorLookup lookup)
    {
        var identity = session.ResolveActor(lookup);
        return new { found = identity != null, identity };
    }

    private static T Data<T>(JsonElement value) where T : class
    {
        if (value.ValueKind != JsonValueKind.Object) throw new JsonException("Expected an object in data.");
        return Read(() => value.Deserialize<T>(Json), "'data'") ?? throw new JsonException("Missing data.");
    }

    // If a value is of the wrong kind, or null where that isn't allowed, the message says which field it is and what it needs.
    private static T Read<T>(Func<T> read, string whole)
    {
        try { return read(); }
        catch (JsonException e) when (e.Path != null && (e.Message.StartsWith("The JSON value could not be converted", StringComparison.Ordinal) ||
            // The message about an unknown field begins like this. It has the name of the field in it, and that can be anything.
            e.Message.Contains("doesn't allow", StringComparison.Ordinal) && !e.Message.StartsWith("The JSON property", StringComparison.Ordinal)))
        {
            throw new JsonException(WrongValue(typeof(T), e.Path, whole), e);
        }
    }

    // Always in the same words. A name that the game has chosen, like the one of a leaning, isn't a field, so it isn't in there (#652). It isn't even read, because it can be anything and as long as it likes.
    private static string WrongValue(Type type, string path, string whole)
    {
        string field = "";
        for (int at = 1; at < path.Length;)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>)) return $"Each value in '{field}' has to be {Needs(type.GetGenericArguments()[1])}.";
            // Either .name or [3]
            int end = path.IndexOfAny(['.', '['], at + 1);
            string part = path[at..(end < 0 ? path.Length : end)];
            type = part[0] == '[' ? type.GetElementType() ?? typeof(object)
                : type.GetProperties().FirstOrDefault(p => string.Equals(p.Name, part[1..], StringComparison.OrdinalIgnoreCase))?.PropertyType ?? typeof(object);
            field += field == "" ? part[1..] : part;
            at += part.Length;
        }
        return $"{(field == "" ? whole : $"'{field}'")} has to be {Needs(type)}.";
    }

    private static string Needs(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(int) ? $"a whole number from {int.MinValue} to {int.MaxValue}" : type == typeof(long) ? $"a whole number from {long.MinValue} to {long.MaxValue}" : type == typeof(bool) ? "true or false"
            : type == typeof(string) ? "text" : type.IsArray ? "a list" : "an object";
    }

    private static T? OptData<T>(JsonElement value) where T : class =>
        value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : Data<T>(value);
    private sealed record Actor(string ActorId);
    private sealed record Query(string ActorId, int Limit = 16, string? Subject = null, string? Kind = null, string? OrderBy = null, long? AsOfTick = null);
    private sealed record SummaryQuery(string ActorId, int Limit = 32, string? Subject = null, string? Kind = null, long? AsOfTick = null);
    private sealed record Account(string AccountId);
    private sealed record ReportQuery(string ReportId);
    private sealed record CheckpointQuery(string Ticket);
    private sealed record ExportPathRequest(string Path);
    private static Recollection[] Recall(EngineSession session, Query query) => session.Recall(query.ActorId, query.Limit, query.Subject, query.Kind, query.OrderBy, query.AsOfTick);
    private static RoutineMemorySummary[] RecallSummaries(EngineSession session, SummaryQuery query) => session.RecallSummaries(query.ActorId, query.Limit, query.Subject, query.Kind, query.AsOfTick);
    private static object Save(EngineSession session) { session.Save(); return new { saved = true }; }
    private static void Write(object value) => Console.WriteLine(JsonSerializer.Serialize(value, Json));
}
