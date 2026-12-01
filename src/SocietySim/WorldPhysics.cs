namespace Brickward.CombinedLoad;

// Version 18 models static equilibrium. The hidden world law has no dependency on residents or publications.
public sealed record WorldPhysics
{
    public int Gravity { get; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DropLab? Drops { get; init; }

    public WorldPhysics(int gravity)
    {
        if (gravity is not (10 or 20))
            throw new InvalidDataException("Unknown physical gravity in this town.");
        Gravity = gravity;
    }

    // Each load step is a 100 g mass. Both supplied gravities give exact whole newtons.
    private int WeightNewtons(int massGrams) => checked(massGrams * Gravity) / 1000;

    public int SupportTravelMm(int rigidLinks, int loadSteps)
    {
        int flexibleLinks = 8 - rigidLinks;
        int force = WeightNewtons(loadSteps * 100);
        // Each elastic link and each of the two flexible end mounts travels 1 mm/N.
        // The eight interchangeable links and both mounts carry the same force in series.
        return checked(force * (flexibleLinks + 2) * (Drops?.SoftSupports == true ? 2 : 1));
    }

    // Cold water is modelled at 1,000 kg/m³. Head is the vertical surface-to-outlet distance.
    public static int InletHeadMm(int ward) => 300 + 50 * (ward % 5);
    public int WaterPressurePa(int headMm) => checked(headMm * Gravity);
    public int MeteredUnitsPerCycle(int ward) => WaterPressurePa(InletHeadMm(ward)) / 1000;
}

public sealed partial class CitySimulation
{
    private WorldPhysics? Physics => Town.District?.Physics;

    private InletReading? ReadInlet(int ward)
    {
        if (Physics is not {} laws) return null;
        int head = WorldPhysics.InletHeadMm(ward);
        return new(head, laws.WaterPressurePa(head));
    }

    public void SetFoundingPhysics(string preset, bool founding, string? drops)
    {
        if (!founding || tick != 0 || Town.District is not {} district || district.Physics != null)
            throw new ArgumentException("Physical laws are fixed at founding. Choose a fresh world.");
        if (drops != null && (drops is not ("on" or "choose" or "choose-no-clock" or "arithmetic") || Academia == null))
            throw new ArgumentException("Found a town with an open academy and --drops on|choose|choose-no-clock|arithmetic.");
        int gravity = preset switch {
            "standard" => 10, "heavy" => 20, "soft" when drops != null => 10,
            _ => throw new ArgumentException("Choose --physics standard|heavy, or soft with a timing rig.") };
        district.Physics = new WorldPhysics(gravity) {
            Drops = drops == null ? null : new DropLab {
                SoftSupports = preset == "soft", Wards = new DropTrial?[DistrictCount],
                Inquiry = drops == "on" ? null : new InquiryRigs {
                    Arithmetic = drops == "arithmetic", ClockAvailable = drops is "choose" or "arithmetic", Studies = new ChoiceStudy?[DistrictCount] }
            } };
    }
}
