namespace Brickward.CombinedLoad;

public sealed record CareOffer(int CaregiverId, int DependentId, int Day, int StartTick,
    int EndTick, int Shop, long ShelfStock, int TargetStock);
public sealed record TownDetail(int ResidentId, string Activity, string Intention, long EvidenceId, int Tick);

/// <summary>Town-only authority and bounded local observations. Resident arrays use Id minus one.</summary>
public sealed class TownState
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DistrictState? District { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MayorState? Mayor { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EmployerServiceState? EmployerServices { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FoodPickupState? FoodPickup { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SocialLifeState? Social { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CivicState? Civic { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SupplyState? Supply { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TownCultureState? Culture { get; set; }
    public int DetailBudget { get; set; }
    public int RotationMinutes { get; set; }
    public int RotationCursor { get; set; }
    public int Rotations { get; set; }
    public int? FocusId { get; set; }
    public int[] ActiveIds { get; set; } = [];
    public int[] VisitsByResident { get; set; } = [];
    public int[] LastViewedRotation { get; set; } = [];
    public long DetailVisits { get; set; }
    public TownDetail[] Details { get; set; } = [];
    public string[] Activity { get; set; } = [];
    public int[] Destination { get; set; } = [];
    public int[] NextDue { get; set; } = [];
    public List<CityEvent>[] Memories { get; set; } = [];
    public CityEvent?[] LastPlayerHelp { get; set; } = [];
    public Dictionary<string, long> OffscreenEvents { get; set; } = [];
    public Dictionary<string, CityEvent> OffscreenExamples { get; set; } = [];

    public int[] Targets { get; set; } = [];
    public long[] Backroom { get; set; } = [];
    public long[] Reserved { get; set; } = [];
    public long[] AssignedUnits { get; set; } = [];
    public long[] HeldWage { get; set; } = [];
    public long[] ReservedPayroll { get; set; } = [];
    public int[] GroceryShop { get; set; } = [];
    public long[] LastStockoutReceipt { get; set; } = [];
    public long[] ChoiceEvidence { get; set; } = [];
    public long ChangedGrocers { get; set; }
    public long UnfundedShifts { get; set; }
    public long HouseholdCare { get; set; }
    public long PlayerCare { get; set; }
    public long RestockShifts { get; set; }
    public long RestockUnits { get; set; }
    public long ProducedUnits { get; set; }
    public bool AdaptiveHiring { get; set; } = true;
    public long ShopOpeningCapital { get; set; }
    public long ShopWages { get; set; }
    public long TemporaryShifts { get; set; }
    public long TemporaryUnits { get; set; }
    public long PostedPortions { get; set; }
    public int[] ShortageDay { get; set; } = [];
    public long[] ShortagePortions { get; set; } = [];
    public long[] OpenOrders { get; set; } = [];
    public long[] ShopReservedPayroll { get; set; } = [];
    public int[] TemporaryShop { get; set; } = [];
    public int PlayerPlace { get; set; }
    public int PlayerFor { get; set; }
    public int PlayerDay { get; set; } = -1;
    public int PlayerArrivalTick { get; set; } = -1;
    public int PlayerHandoverDay { get; set; } = -1;
    public bool PlayerArrived { get; set; }
    public long PlayerCovers { get; set; }
}
