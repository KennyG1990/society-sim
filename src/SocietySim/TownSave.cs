using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brickward.CombinedLoad;

// Version one stores the actual queue, account balances, identities and perceptions.
// The header is small and fixed; the payload is portable UTF-8 JSON.
public static class TownSave
{
    private static readonly byte[] Magic = "BrickwardTown/1\n"u8.ToArray();
    private static readonly byte[] CityMagic = "BrickwardTown/2\n"u8.ToArray();
    private static readonly byte[] MayorMagic = "BrickwardTown/3\n"u8.ToArray();
    private static readonly byte[] DistrictMagic = "BrickwardTown/4\n"u8.ToArray();
    private static readonly byte[] ParcelMagic = "BrickwardTown/5\n"u8.ToArray();
    private static readonly byte[] InfillMagic = "BrickwardTown/6\n"u8.ToArray();
    private static readonly byte[] MixedMagic = "BrickwardTown/7\n"u8.ToArray();
    private static readonly byte[] WaitMagic = "BrickwardTown/8\n"u8.ToArray();
    private static readonly byte[] RepairMagic = "BrickwardTown/9\n"u8.ToArray();
    private static readonly byte[] NeedsMagic = "BrickwardTown/10\n"u8.ToArray();
    private static readonly byte[] CreativeMagic = "BrickwardTown/11\n"u8.ToArray();
    private static readonly byte[] InstitutionMagic = "BrickwardTown/12\n"u8.ToArray();
    private static readonly byte[] IndustryMagic = "BrickwardTown/13\n"u8.ToArray();
    private static readonly byte[] GatheringMagic = "BrickwardTown/14\n"u8.ToArray();
    private static readonly byte[] NatureMagic = "BrickwardTown/15\n"u8.ToArray();
    private static readonly byte[] LibraryMagic = "BrickwardTown/16\n"u8.ToArray();
    private static readonly byte[] AcademyMagic = "BrickwardTown/17\n"u8.ToArray();
    private static readonly byte[] PhysicsMagic = "BrickwardTown/18\n"u8.ToArray();
    private static readonly byte[] DropMagic = "BrickwardTown/19\n"u8.ToArray();
    private static readonly byte[] InquiryMagic = "BrickwardTown/20\n"u8.ToArray();
    private static readonly byte[] ArithmeticMagic = "BrickwardTown/21\n"u8.ToArray();
    private static readonly byte[] CustomsMagic = "BrickwardTown/22\n"u8.ToArray();
    private static readonly byte[] MarketMagic = "BrickwardTown/23\n"u8.ToArray();
    private static readonly byte[] LeaseMagic = "BrickwardTown/24\n"u8.ToArray();
    private static readonly byte[] WorkMagic = "BrickwardTown/25\n"u8.ToArray();
    private static readonly byte[] CareMagic = "BrickwardTown/26\n"u8.ToArray();
    private static readonly byte[] EnterpriseMagic = "BrickwardTown/27\n"u8.ToArray();
    private static readonly byte[] CapitalMagic = "BrickwardTown/28\n"u8.ToArray();
    private static readonly byte[] OrderMagic = "BrickwardTown/29\n"u8.ToArray();
    private static readonly byte[] CompanyMagic = "BrickwardTown/30\n"u8.ToArray();
    private static readonly byte[] GovernmentMagic = "BrickwardTown/31\n"u8.ToArray();
    private static readonly byte[] CompanyScopeMagic = "BrickwardTown/32\n"u8.ToArray();
    private static readonly byte[] CounterWorkMagic = "BrickwardTown/33\n"u8.ToArray();
    private static readonly byte[] OffDutyMagic = "BrickwardTown/34\n"u8.ToArray();
    private static readonly byte[] EveningMagic = "BrickwardTown/35\n"u8.ToArray();
    private static readonly byte[] CoverageMagic = "BrickwardTown/36\n"u8.ToArray();
    private static readonly byte[] ContactMagic = "BrickwardTown/37\n"u8.ToArray();
    private static readonly byte[] LaterMagic = "BrickwardTown/38\n"u8.ToArray();
    private static readonly byte[] CareHomeMagic = "BrickwardTown/39\n"u8.ToArray();
    private static readonly byte[] FamilyStoreMagic = "BrickwardTown/58\n"u8.ToArray();
    private static readonly byte[] BenchPracticeMagic = "BrickwardTown/57\n"u8.ToArray();
    private static readonly byte[] GuardianFoodMagic = "BrickwardTown/56\n"u8.ToArray();
    private static readonly byte[] RestockWaitMagic = "BrickwardTown/55\n"u8.ToArray();
    private static readonly byte[] PeerSchoolMagic = "BrickwardTown/54\n"u8.ToArray();
    private static readonly byte[] ShopExchangeMagic = "BrickwardTown/53\n"u8.ToArray();
    private static readonly byte[] FamilyFieldMagic = "BrickwardTown/52\n"u8.ToArray();
    private static readonly byte[] FieldLearningMagic = "BrickwardTown/51\n"u8.ToArray();
    private static readonly byte[] FamilyCoverageMagic = "BrickwardTown/50\n"u8.ToArray();
    private static readonly byte[] NutritionMagic = "BrickwardTown/49\n"u8.ToArray();
    private static readonly byte[] GrocerApplicationMagic = "BrickwardTown/48\n"u8.ToArray();
    private static readonly byte[] DependentPickupMagic = "BrickwardTown/47\n"u8.ToArray();
    private static readonly byte[] ChildLearningMagic = "BrickwardTown/46\n"u8.ToArray();
    private static readonly byte[] ToddlerMagic = "BrickwardTown/45\n"u8.ToArray();
    private static readonly byte[] PickupHiringMagic = "BrickwardTown/44\n"u8.ToArray();
    private static readonly byte[] FamilyPickupMagic = "BrickwardTown/43\n"u8.ToArray();
    private static readonly byte[] BirthMagic = "BrickwardTown/42\n"u8.ToArray();
    private static readonly byte[] DutyMagic = "BrickwardTown/41\n"u8.ToArray();
    private static readonly byte[] ClinicMagic = "BrickwardTown/40\n"u8.ToArray();
    private static byte[] HeaderFor(CitySimulation world) => world.FamilyStores != null ? FamilyStoreMagic
        : world.Town.District?.Nature?.Library?.Academy?.PracticeOpened != null ? BenchPracticeMagic
        : world.GuardianFood!=null ? GuardianFoodMagic
        : world.RestockWait!=null ? RestockWaitMagic
        : world.PeerSchool!=null ? PeerSchoolMagic
        : world.Exchange!=null ? ShopExchangeMagic
        : world.FamilyField!=null ? FamilyFieldMagic
        : world.Town.District?.Nature?.Library?.Academy?.SelfDirected == true ? FieldLearningMagic
        : world.Division != null ? FamilyCoverageMagic
        : world.Nutrition != null ? NutritionMagic
        : world.Applications != null ? GrocerApplicationMagic
        : world.PickupAges != null ? DependentPickupMagic
        : world.ChildLearning != null ? ChildLearningMagic
        : world.ToddlerCare != null ? ToddlerMagic
        : world.Town.FoodPickup?.Family?.Hiring != null ? PickupHiringMagic
        : world.Town.FoodPickup?.Family != null ? FamilyPickupMagic
        : world.Town.Social?.History?.Families != null ? BirthMagic
        : world.Town.Social?.History?.Duties != null ? DutyMagic
        : world.Town.District?.Needs?.Staffing != null ? ClinicMagic
        : world.Town.District?.Housing?.Care != null ? CareHomeMagic
        : world.Town.District?.CounterWork?.OffDuty?.Evening?.CareShifts != null ? LaterMagic
        : world.Town.District?.PaidCare?.Coverage?.Contacts != null ? ContactMagic
        : world.Town.District?.PaidCare?.Coverage != null ? CoverageMagic
        : world.Town.District?.CounterWork?.OffDuty?.Evening != null ? EveningMagic
        : world.Town.District?.CounterWork?.OffDuty != null ? OffDutyMagic
        : world.Town.District?.CounterWork != null ? CounterWorkMagic
        : world.Town.District?.CompanyDecisionScope != null ? CompanyScopeMagic
        : world.Town.District?.Government != null ? GovernmentMagic
        : world.Town.District?.Grocers != null ? CompanyMagic
        : world.Town.District?.Capital?.GroceryOrders != null ? OrderMagic
        : world.Town.District?.Capital != null ? CapitalMagic
        : world.Town.District?.StockServices != null ? EnterpriseMagic
        : world.Town.District?.PaidCare != null ? CareMagic
        : world.Town.District?.LocalTrade != null ? WorkMagic
        : world.Town.District is {} district &&
        (district.Markets?.Wards.Any(w => w.Leases != null) == true || district.Wards.Any(w => w.OriginalEngineerId != 0)) ? LeaseMagic
        : world.Town.District?.Markets != null ? MarketMagic
        : world.Town.Social?.History?.FoodCustoms != null ? CustomsMagic
        : world.Town.District?.Physics?.Drops?.Inquiry?.Arithmetic == true ? ArithmeticMagic
        : world.Town.District?.Physics?.Drops?.Inquiry != null ? InquiryMagic
        : world.Town.District?.Physics?.Drops != null ? DropMagic
        : world.Town.District?.Physics != null ? PhysicsMagic
        : world.Town.District?.Nature?.Library?.Academy != null ? AcademyMagic
        : world.Town.District?.Nature?.Library != null ? LibraryMagic
        : world.Town.District?.Nature != null ? NatureMagic
        : world.Town.District?.Justice?.Research?.Industry?.Assemblies != null ? GatheringMagic
        : world.Town.District?.Justice?.Research?.Industry != null ? IndustryMagic
        : world.Town.District?.Justice != null ? InstitutionMagic
        : world.Town.District?.Creative != null ? CreativeMagic
        : world.Town.District?.Needs != null ? NeedsMagic
        : world.Town.District?.HouseholdRepairs != null ? RepairMagic
        : world.Town.District?.ClosureWait != null ? WaitMagic
        : world.Town.District?.Housing?.Infill?.MixedSites == true ? MixedMagic
        : world.Town.District?.Housing?.Infill != null ? InfillMagic
        : world.Town.District?.Housing != null ? ParcelMagic : world.Town.District != null ? DistrictMagic
        : world.Town.Mayor != null ? MayorMagic : world.HasCitywideSystems ? CityMagic : Magic;
    private const int MaxBytes = 128 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 48
    };

    public static string Digest(CitySimulation world) => Hex(JsonSerializer.SerializeToUtf8Bytes(world.CaptureTown(), Json));
    public static string EconomyDigest(CitySimulation world) => world.EconomicFingerprint();
    private static string Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] ReadHeader(Stream input)
    {
        byte[] prefix = new byte[Magic.Length];
        input.ReadExactly(prefix);
        if (prefix[^1] == (byte)'\n') return prefix;
        if (input.ReadByte() == (byte)'\n')
        {
            if (prefix.AsSpan().SequenceEqual(NeedsMagic.AsSpan(0, prefix.Length))) return NeedsMagic;
            if (prefix.AsSpan().SequenceEqual(CreativeMagic.AsSpan(0, prefix.Length))) return CreativeMagic;
            if (prefix.AsSpan().SequenceEqual(InstitutionMagic.AsSpan(0, prefix.Length))) return InstitutionMagic;
            if (prefix.AsSpan().SequenceEqual(IndustryMagic.AsSpan(0, prefix.Length))) return IndustryMagic;
            if (prefix.AsSpan().SequenceEqual(CustomsMagic.AsSpan(0, prefix.Length))) return CustomsMagic;
            if (prefix.AsSpan().SequenceEqual(MarketMagic.AsSpan(0, prefix.Length))) return MarketMagic;
            if (prefix.AsSpan().SequenceEqual(LeaseMagic.AsSpan(0, prefix.Length))) return LeaseMagic;
            if (prefix.AsSpan().SequenceEqual(FamilyStoreMagic.AsSpan(0, prefix.Length))) return FamilyStoreMagic;
            if (prefix.AsSpan().SequenceEqual(BenchPracticeMagic.AsSpan(0, prefix.Length))) return BenchPracticeMagic;
            if (prefix.AsSpan().SequenceEqual(GuardianFoodMagic.AsSpan(0, prefix.Length))) return GuardianFoodMagic;
            if (prefix.AsSpan().SequenceEqual(RestockWaitMagic.AsSpan(0, prefix.Length))) return RestockWaitMagic;
            if (prefix.AsSpan().SequenceEqual(PeerSchoolMagic.AsSpan(0, prefix.Length))) return PeerSchoolMagic;
            if (prefix.AsSpan().SequenceEqual(ShopExchangeMagic.AsSpan(0, prefix.Length))) return ShopExchangeMagic;
            if (prefix.AsSpan().SequenceEqual(FamilyFieldMagic.AsSpan(0, prefix.Length))) return FamilyFieldMagic;
            if (prefix.AsSpan().SequenceEqual(FieldLearningMagic.AsSpan(0, prefix.Length))) return FieldLearningMagic;
            if (prefix.AsSpan().SequenceEqual(FamilyCoverageMagic.AsSpan(0, prefix.Length))) return FamilyCoverageMagic;
            if (prefix.AsSpan().SequenceEqual(NutritionMagic.AsSpan(0, prefix.Length))) return NutritionMagic;
            if (prefix.AsSpan().SequenceEqual(GrocerApplicationMagic.AsSpan(0, prefix.Length))) return GrocerApplicationMagic;
            if (prefix.AsSpan().SequenceEqual(DependentPickupMagic.AsSpan(0, prefix.Length))) return DependentPickupMagic;
            if (prefix.AsSpan().SequenceEqual(ChildLearningMagic.AsSpan(0, prefix.Length))) return ChildLearningMagic;
            if (prefix.AsSpan().SequenceEqual(ToddlerMagic.AsSpan(0, prefix.Length))) return ToddlerMagic;
            if (prefix.AsSpan().SequenceEqual(PickupHiringMagic.AsSpan(0, prefix.Length))) return PickupHiringMagic;
            if (prefix.AsSpan().SequenceEqual(FamilyPickupMagic.AsSpan(0, prefix.Length))) return FamilyPickupMagic;
            if (prefix.AsSpan().SequenceEqual(BirthMagic.AsSpan(0, prefix.Length))) return BirthMagic;
            if (prefix.AsSpan().SequenceEqual(DutyMagic.AsSpan(0, prefix.Length))) return DutyMagic;
            if (prefix.AsSpan().SequenceEqual(ClinicMagic.AsSpan(0, prefix.Length))) return ClinicMagic;
            if (prefix.AsSpan().SequenceEqual(CareHomeMagic.AsSpan(0, prefix.Length))) return CareHomeMagic;
            if (prefix.AsSpan().SequenceEqual(LaterMagic.AsSpan(0, prefix.Length))) return LaterMagic;
            if (prefix.AsSpan().SequenceEqual(ContactMagic.AsSpan(0, prefix.Length))) return ContactMagic;
            if (prefix.AsSpan().SequenceEqual(CoverageMagic.AsSpan(0, prefix.Length))) return CoverageMagic;
            if (prefix.AsSpan().SequenceEqual(EveningMagic.AsSpan(0, prefix.Length))) return EveningMagic;
            if (prefix.AsSpan().SequenceEqual(OffDutyMagic.AsSpan(0, prefix.Length))) return OffDutyMagic;
            if (prefix.AsSpan().SequenceEqual(CounterWorkMagic.AsSpan(0, prefix.Length))) return CounterWorkMagic;
            if (prefix.AsSpan().SequenceEqual(CompanyScopeMagic.AsSpan(0, prefix.Length))) return CompanyScopeMagic;
            if (prefix.AsSpan().SequenceEqual(GovernmentMagic.AsSpan(0, prefix.Length))) return GovernmentMagic;
            if (prefix.AsSpan().SequenceEqual(CompanyMagic.AsSpan(0, prefix.Length))) return CompanyMagic;
            if (prefix.AsSpan().SequenceEqual(OrderMagic.AsSpan(0, prefix.Length))) return OrderMagic;
            if (prefix.AsSpan().SequenceEqual(CapitalMagic.AsSpan(0, prefix.Length))) return CapitalMagic;
            if (prefix.AsSpan().SequenceEqual(EnterpriseMagic.AsSpan(0, prefix.Length))) return EnterpriseMagic;
            if (prefix.AsSpan().SequenceEqual(CareMagic.AsSpan(0, prefix.Length))) return CareMagic;
            if (prefix.AsSpan().SequenceEqual(WorkMagic.AsSpan(0, prefix.Length))) return WorkMagic;
            if (prefix.AsSpan().SequenceEqual(ArithmeticMagic.AsSpan(0, prefix.Length))) return ArithmeticMagic;
            if (prefix.AsSpan().SequenceEqual(InquiryMagic.AsSpan(0, prefix.Length))) return InquiryMagic;
            if (prefix.AsSpan().SequenceEqual(DropMagic.AsSpan(0, prefix.Length))) return DropMagic;
            if (prefix.AsSpan().SequenceEqual(PhysicsMagic.AsSpan(0, prefix.Length))) return PhysicsMagic;
            if (prefix.AsSpan().SequenceEqual(AcademyMagic.AsSpan(0, prefix.Length))) return AcademyMagic;
            if (prefix.AsSpan().SequenceEqual(LibraryMagic.AsSpan(0, prefix.Length))) return LibraryMagic;
            if (prefix.AsSpan().SequenceEqual(NatureMagic.AsSpan(0, prefix.Length))) return NatureMagic;
            if (prefix.AsSpan().SequenceEqual(GatheringMagic.AsSpan(0, prefix.Length))) return GatheringMagic;
        }
        throw new InvalidDataException("Unknown town save version.");
    }

    public static void Write(CitySimulation world, string path)
    {
        string full = Path.GetFullPath(path);
        bool existingSave = File.Exists(full);
        if (existingSave)
        {
            using var previous = File.OpenRead(full);
            byte[] header = ReadHeader(previous);
            if (previous.Length < header.Length + SHA256.HashSizeInBytes ||
                !(header.AsSpan().SequenceEqual(Magic) || header.AsSpan().SequenceEqual(CityMagic) || header.AsSpan().SequenceEqual(MayorMagic) || header.AsSpan().SequenceEqual(DistrictMagic) || header.AsSpan().SequenceEqual(ParcelMagic) || header.AsSpan().SequenceEqual(InfillMagic) || header.AsSpan().SequenceEqual(MixedMagic) || header.AsSpan().SequenceEqual(WaitMagic) || header.AsSpan().SequenceEqual(RepairMagic) || header.AsSpan().SequenceEqual(NeedsMagic) || header.AsSpan().SequenceEqual(CreativeMagic) || (header.AsSpan().SequenceEqual(InstitutionMagic) || header.AsSpan().SequenceEqual(IndustryMagic) || header.AsSpan().SequenceEqual(GatheringMagic) || header.AsSpan().SequenceEqual(NatureMagic) || header.AsSpan().SequenceEqual(LibraryMagic) || header.AsSpan().SequenceEqual(AcademyMagic) || header.AsSpan().SequenceEqual(PhysicsMagic) || header.AsSpan().SequenceEqual(DropMagic) || header.AsSpan().SequenceEqual(InquiryMagic) || header.AsSpan().SequenceEqual(ArithmeticMagic) || header.AsSpan().SequenceEqual(CustomsMagic) || header.AsSpan().SequenceEqual(MarketMagic) || header.AsSpan().SequenceEqual(LeaseMagic) || header.AsSpan().SequenceEqual(WorkMagic) || header.AsSpan().SequenceEqual(CareMagic) || header.AsSpan().SequenceEqual(EnterpriseMagic) || header.AsSpan().SequenceEqual(CapitalMagic) || header.AsSpan().SequenceEqual(OrderMagic) || header.AsSpan().SequenceEqual(CompanyMagic) || header.AsSpan().SequenceEqual(GovernmentMagic) || header.AsSpan().SequenceEqual(CompanyScopeMagic) || header.AsSpan().SequenceEqual(CounterWorkMagic) || header.AsSpan().SequenceEqual(OffDutyMagic) || header.AsSpan().SequenceEqual(EveningMagic) || (header.AsSpan().SequenceEqual(CoverageMagic) || header.AsSpan().SequenceEqual(ContactMagic) || header.AsSpan().SequenceEqual(LaterMagic) || header.AsSpan().SequenceEqual(CareHomeMagic) || header.AsSpan().SequenceEqual(ClinicMagic) || header.AsSpan().SequenceEqual(DutyMagic) || header.AsSpan().SequenceEqual(BirthMagic) || header.AsSpan().SequenceEqual(FamilyPickupMagic) || header.AsSpan().SequenceEqual(PickupHiringMagic) || (header.AsSpan().SequenceEqual(ToddlerMagic) || (header.AsSpan().SequenceEqual(ChildLearningMagic) || (header.AsSpan().SequenceEqual(DependentPickupMagic) || (header.AsSpan().SequenceEqual(GrocerApplicationMagic) || (header.AsSpan().SequenceEqual(NutritionMagic) || header.AsSpan().SequenceEqual(FamilyCoverageMagic) || header.AsSpan().SequenceEqual(FieldLearningMagic) || header.AsSpan().SequenceEqual(FamilyFieldMagic) || (header.AsSpan().SequenceEqual(FamilyStoreMagic) || header.AsSpan().SequenceEqual(BenchPracticeMagic) || header.AsSpan().SequenceEqual(GuardianFoodMagic) || header.AsSpan().SequenceEqual(RestockWaitMagic) || header.AsSpan().SequenceEqual(ShopExchangeMagic) || header.AsSpan().SequenceEqual(PeerSchoolMagic)))))))))))
                throw new InvalidDataException("Select another path. The existing file is not a recognized town save.");
            if (header.AsSpan().SequenceEqual(MayorMagic) != (world.Town.Mayor != null))
                throw new InvalidDataException("Choose a separate path for the mayor district and legacy town saves.");
            if ((world.Town.District != null || header.AsSpan().SequenceEqual(ParcelMagic) || header.AsSpan().SequenceEqual(DistrictMagic) || header.AsSpan().SequenceEqual(InfillMagic) || header.AsSpan().SequenceEqual(MixedMagic) || header.AsSpan().SequenceEqual(WaitMagic) || header.AsSpan().SequenceEqual(RepairMagic) || header.AsSpan().SequenceEqual(NeedsMagic) || header.AsSpan().SequenceEqual(CreativeMagic) || (header.AsSpan().SequenceEqual(InstitutionMagic) || header.AsSpan().SequenceEqual(IndustryMagic) || header.AsSpan().SequenceEqual(GatheringMagic) || header.AsSpan().SequenceEqual(NatureMagic) || header.AsSpan().SequenceEqual(LibraryMagic) || header.AsSpan().SequenceEqual(AcademyMagic) || header.AsSpan().SequenceEqual(PhysicsMagic) || header.AsSpan().SequenceEqual(DropMagic) || header.AsSpan().SequenceEqual(InquiryMagic) || header.AsSpan().SequenceEqual(ArithmeticMagic) || header.AsSpan().SequenceEqual(CustomsMagic) || header.AsSpan().SequenceEqual(MarketMagic) || header.AsSpan().SequenceEqual(LeaseMagic) || header.AsSpan().SequenceEqual(WorkMagic) || header.AsSpan().SequenceEqual(CareMagic) || header.AsSpan().SequenceEqual(EnterpriseMagic) || header.AsSpan().SequenceEqual(CapitalMagic) || header.AsSpan().SequenceEqual(OrderMagic) || header.AsSpan().SequenceEqual(CompanyMagic) || header.AsSpan().SequenceEqual(GovernmentMagic) || header.AsSpan().SequenceEqual(CompanyScopeMagic) || header.AsSpan().SequenceEqual(CounterWorkMagic) || header.AsSpan().SequenceEqual(OffDutyMagic) || header.AsSpan().SequenceEqual(EveningMagic) || (header.AsSpan().SequenceEqual(CoverageMagic) || header.AsSpan().SequenceEqual(ContactMagic) || header.AsSpan().SequenceEqual(LaterMagic) || header.AsSpan().SequenceEqual(CareHomeMagic) || header.AsSpan().SequenceEqual(ClinicMagic) || header.AsSpan().SequenceEqual(DutyMagic) || header.AsSpan().SequenceEqual(BirthMagic) || header.AsSpan().SequenceEqual(FamilyPickupMagic) || header.AsSpan().SequenceEqual(PickupHiringMagic) || (header.AsSpan().SequenceEqual(ToddlerMagic) || (header.AsSpan().SequenceEqual(ChildLearningMagic) || (header.AsSpan().SequenceEqual(DependentPickupMagic) || (header.AsSpan().SequenceEqual(GrocerApplicationMagic) || (header.AsSpan().SequenceEqual(NutritionMagic) || header.AsSpan().SequenceEqual(FamilyCoverageMagic) || header.AsSpan().SequenceEqual(FieldLearningMagic) || header.AsSpan().SequenceEqual(FamilyFieldMagic) || (header.AsSpan().SequenceEqual(FamilyStoreMagic) || header.AsSpan().SequenceEqual(BenchPracticeMagic) || header.AsSpan().SequenceEqual(GuardianFoodMagic) || header.AsSpan().SequenceEqual(RestockWaitMagic) || header.AsSpan().SequenceEqual(ShopExchangeMagic) || header.AsSpan().SequenceEqual(PeerSchoolMagic))))))))))
                && !header.AsSpan().SequenceEqual(HeaderFor(world)))
                throw new InvalidDataException("Choose a separate path for the integrated district checkpoint.");
        }
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(world.CaptureTown(), Json);
        if (data.Length > MaxBytes) throw new InvalidDataException("Town exceeds the snapshot size limit.");
        string tmp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(HeaderFor(world));
                output.Write(SHA256.HashData(data));
                output.Write(data);
                output.Flush(flushToDisk: true);
            }
            File.Move(tmp, full, overwrite: existingSave);
        }
        finally { File.Delete(tmp); }
    }

    public static CitySimulation Read(string path)
    {
        using var input = File.OpenRead(path);
        byte[] header = ReadHeader(input);
        long length = input.Length - header.Length - SHA256.HashSizeInBytes;
        if (length is < 2 or > MaxBytes) throw new InvalidDataException("Invalid town snapshot size.");
        byte[] expected = new byte[SHA256.HashSizeInBytes];
        bool citywide = header.AsSpan().SequenceEqual(CityMagic);
        bool mayor = header.AsSpan().SequenceEqual(MayorMagic);
        bool waiting = header.AsSpan().SequenceEqual(WaitMagic);
        bool mixed = waiting || header.AsSpan().SequenceEqual(NeedsMagic) || header.AsSpan().SequenceEqual(CreativeMagic) || (header.AsSpan().SequenceEqual(InstitutionMagic) || header.AsSpan().SequenceEqual(IndustryMagic) || header.AsSpan().SequenceEqual(GatheringMagic) || header.AsSpan().SequenceEqual(NatureMagic) || header.AsSpan().SequenceEqual(LibraryMagic) || header.AsSpan().SequenceEqual(AcademyMagic) || header.AsSpan().SequenceEqual(PhysicsMagic) || header.AsSpan().SequenceEqual(DropMagic) || header.AsSpan().SequenceEqual(InquiryMagic) || header.AsSpan().SequenceEqual(ArithmeticMagic) || header.AsSpan().SequenceEqual(CustomsMagic) || header.AsSpan().SequenceEqual(MarketMagic) || header.AsSpan().SequenceEqual(LeaseMagic) || header.AsSpan().SequenceEqual(WorkMagic) || header.AsSpan().SequenceEqual(CareMagic) || header.AsSpan().SequenceEqual(EnterpriseMagic) || header.AsSpan().SequenceEqual(CapitalMagic) || header.AsSpan().SequenceEqual(OrderMagic) || header.AsSpan().SequenceEqual(CompanyMagic) || header.AsSpan().SequenceEqual(GovernmentMagic) || header.AsSpan().SequenceEqual(CompanyScopeMagic) || header.AsSpan().SequenceEqual(CounterWorkMagic) || header.AsSpan().SequenceEqual(OffDutyMagic) || header.AsSpan().SequenceEqual(EveningMagic) || (header.AsSpan().SequenceEqual(CoverageMagic) || header.AsSpan().SequenceEqual(ContactMagic) || header.AsSpan().SequenceEqual(LaterMagic) || header.AsSpan().SequenceEqual(CareHomeMagic) || header.AsSpan().SequenceEqual(ClinicMagic) || header.AsSpan().SequenceEqual(DutyMagic) || header.AsSpan().SequenceEqual(BirthMagic) || header.AsSpan().SequenceEqual(FamilyPickupMagic) || header.AsSpan().SequenceEqual(PickupHiringMagic) || (header.AsSpan().SequenceEqual(ToddlerMagic) || (header.AsSpan().SequenceEqual(ChildLearningMagic) || (header.AsSpan().SequenceEqual(DependentPickupMagic) || (header.AsSpan().SequenceEqual(GrocerApplicationMagic) || (header.AsSpan().SequenceEqual(NutritionMagic) || header.AsSpan().SequenceEqual(FamilyCoverageMagic) || header.AsSpan().SequenceEqual(FieldLearningMagic) || header.AsSpan().SequenceEqual(FamilyFieldMagic) || (header.AsSpan().SequenceEqual(FamilyStoreMagic) || header.AsSpan().SequenceEqual(BenchPracticeMagic) || header.AsSpan().SequenceEqual(GuardianFoodMagic) || header.AsSpan().SequenceEqual(RestockWaitMagic) || header.AsSpan().SequenceEqual(ShopExchangeMagic) || header.AsSpan().SequenceEqual(PeerSchoolMagic))))))))) || header.AsSpan().SequenceEqual(RepairMagic) || header.AsSpan().SequenceEqual(MixedMagic);
        bool infill = mixed || header.AsSpan().SequenceEqual(InfillMagic);
        bool parcels = infill || header.AsSpan().SequenceEqual(ParcelMagic);
        bool district = parcels || header.AsSpan().SequenceEqual(DistrictMagic);
        if (!district && !citywide && !mayor && !header.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Unknown town save version.");
        input.ReadExactly(expected);
        byte[] data = new byte[(int)length];
        input.ReadExactly(data);
        if (!CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(data)))
            throw new InvalidDataException("Incomplete or damaged town snapshot.");
        var image = JsonSerializer.Deserialize<CitySimulation.Image>(data, Json)
            ?? throw new InvalidDataException("Missing town state.");
        var world = CitySimulation.FromTownImage(image);
        if (!header.AsSpan().SequenceEqual(HeaderFor(world)) ||
            mixed != (world.Town.District?.Housing?.Infill?.MixedSites == true) || infill != (world.Town.District?.Housing?.Infill != null) ||
            parcels != (world.Town.District?.Housing != null) || (citywide || district) != world.HasCitywideSystems ||
            mayor != (world.Town.Mayor != null) || district != (world.Town.District != null))
            throw new InvalidDataException("Save version does not match its systems.");
        return world;
    }
}

public sealed partial class CitySimulation
{
    internal sealed record JobImage(int Employer, int Shop, int Wage, int Duration, int Departure);
    internal sealed record DueImage(int Tick, long Order, string Kind, int Index);
    internal sealed record RouteImage(int From, int To, int Minutes);
    internal sealed record Image(int Tick, long Order, long EventId, bool BridgeClosed, bool CacheRoutes,
        ResidentState[] People, JobImage[] Jobs, int[] Shops, long[] Stock, long[] Employers, long[] ShopCash,
        long InitialMoney, long InitialStock, CityCounters Counters, DueImage[] Due, RouteImage[] Routes,
        CityEvent[] Pending, TownState Town);

    private DueImage[] OrderedDue() => calendar.UnorderedItems
        .Select(e => new DueImage(e.Priority.Tick, e.Priority.Order, e.Element.Kind.ToString(), e.Element.Index))
        .OrderBy(e => e.Tick).ThenBy(e => e.Order).ToArray();

    internal Image CaptureTown()
    {
        if (Town is null) throw new InvalidOperationException("Town mode is required.");
        if (hasPartialAdvance) throw new InvalidOperationException("Finish the current simulation update before saving.");
        var snap = Snapshot();
        return new Image(tick, scheduleOrder, eventId, roads.CenterBridgeClosed, cacheRoutes,
            snap.Residents, jobs.Select(j => new JobImage(j.Employer, j.Shop, j.WagePerHour, j.DurationMinutes, j.DepartureMinute)).ToArray(),
            shops, shopStock, employerCash, shopCash, initialMoney, initialStock, snap.Counters,
            OrderedDue(), routeCache.OrderBy(r => r.Key.From).ThenBy(r => r.Key.To)
                .Select(r => new RouteImage(r.Key.From, r.Key.To, r.Value)).ToArray(), pending.ToArray(), Town);
    }

    internal string EconomicFingerprint()
    {
        // Excludes attention rotation and diagnostic counters. Identical-time domain
        // events retain their actual relative queue order, independent of rotation count.
        var due = OrderedDue().Where(e => e.Kind != "TownRotate").Select(e => new {e.Tick, e.Kind, e.Index});
        var t = Town;
        var data = new {tick, residents, shops, shopStock, employerCash, shopCash, commutesStarted,
            commutesCompleted, shiftsPaid, wagesCents, purchases, purchaseCents, stockUnitsSold,
            missedPurchases, roadClosures, roads.CenterBridgeClosed, t.Targets, t.Backroom,
            t.Reserved, t.AssignedUnits, t.HeldWage, t.ReservedPayroll, t.GroceryShop,
            t.LastStockoutReceipt, t.ChoiceEvidence, t.Activity, t.NextDue, t.Destination,
            t.Memories, t.LastPlayerHelp, t.HouseholdCare, t.PlayerCare, t.RestockShifts, t.RestockUnits,
            t.ProducedUnits, t.ChangedGrocers, t.UnfundedShifts, t.PlayerPlace,
            t.AdaptiveHiring, t.ShopOpeningCapital, t.ShopWages, t.TemporaryShifts, t.TemporaryUnits,
            t.PostedPortions, t.ShortageDay, t.ShortagePortions, t.OpenOrders, t.ShopReservedPayroll, t.TemporaryShop,
            t.PlayerFor, t.PlayerDay, t.PlayerArrived, t.PlayerCovers, t.PlayerArrivalTick, t.PlayerHandoverDay, due};
        var payload = t.District != null
            ? JsonSerializer.SerializeToUtf8Bytes(new { city = data, jobs, t.Social, t.Supply, t.Civic, t.Culture, t.FoodPickup, t.EmployerServices, t.District }, TownSave.Json)
            : t.Mayor != null
            ? JsonSerializer.SerializeToUtf8Bytes(new { city = data, t.Mayor }, TownSave.Json)
            : t.EmployerServices != null
            ? JsonSerializer.SerializeToUtf8Bytes(new { city = data, t.Social, t.Supply, t.Civic, t.Culture, t.FoodPickup, t.EmployerServices }, TownSave.Json)
            : t.FoodPickup != null
            ? JsonSerializer.SerializeToUtf8Bytes(new { city = data, t.Social, t.Supply, t.Civic, t.Culture, t.FoodPickup }, TownSave.Json)
            : HasCitywideSystems
            ? JsonSerializer.SerializeToUtf8Bytes(new { city = data, t.Social, t.Supply, t.Civic, t.Culture }, TownSave.Json)
            : JsonSerializer.SerializeToUtf8Bytes(data, TownSave.Json);
        return Convert.ToHexStringLower(SHA256.HashData(payload));
    }

    internal static CitySimulation FromTownImage(Image image)
    {
        int n = image.People.Length;
        static bool Place(int place) => (uint)place < Roads.Size * Roads.Size;
        if (n is < 1 or > 100_000 || image.Jobs.Length != n || image.Tick < 0
            || image.Shops.Length != ShopCount || image.Stock.Length != ShopCount
            || image.ShopCash.Length != ShopCount || image.Employers.Length != EmployerCount
            || image.EventId < 0 || image.Order < 0 || image.Due.Length > n * 8 + 256
            || image.Routes.Length > 32768 || image.Shops.Any(p => !Place(p))
            || image.People.Where((p,i) => p.Id != i+1 || !Place(p.Home) || !Place(p.Work)
                || !Place(p.Place) || p.Cash < 0 || p.LastEventId > image.EventId || p.LastEventId < 0).Any()
            || image.Jobs.Any(j => (uint)j.Employer >= EmployerCount || (uint)j.Shop >= ShopCount
                || j.Duration < 1 || j.Wage < 0 || (uint)j.Departure >= DayMinutes)
            || image.Due.Any(e => e.Tick < image.Tick || e.Order < 1 || e.Order > image.Order)
            || image.Due.Select(e => e.Order).Distinct().Count() != image.Due.Length
            || image.Routes.Any(r => !Place(r.From) || !Place(r.To) || r.From > r.To || r.Minutes < 1)
            || image.Pending.Any(e => e.Id < 1 || e.Id > image.EventId || e.Tick > image.Tick
                || e.ResidentId < 1 || e.ResidentId > n))
            throw new InvalidDataException("Town snapshot contains invalid identities, schedules or resources.");
        var world = new CitySimulation(image);
        world.OrderInstitutionAppointments();
        world.VerifyTown();
        world.CheckNature();
        world.CheckLibrary();
        world.CheckAcademy();
        world.CheckDrops();
        if (world.Town.Mayor == null) world.CheckLoadedCalendar(image.Due);
        else world.CheckMayorCalendar(image.Due);
        world.PrepareLargeTownRoutes();
        return world;
    }

    private void CheckLoadedCalendar(DueImage[] due)
    {
        var seen = new bool[residents.Length];
        var practicing = new HashSet<int>();
        int pulses = 0, rotations = 0, arrivals = 0, completions = 0, closures = 0, reopenings = 0, careStarts = 0;
        long start = (long)Town.PlayerDay * DayMinutes + CareStart;
        long end = (long)Town.PlayerDay * DayMinutes + CareEnd;
        bool booked = Town.PlayerFor != 0 && tick < end;
        foreach (var e in due)
        {
            switch (e.Kind)
            {
                case nameof(ActionKind.ChildPracticeFinish):
                    CheckChildPracticeDue(e, practicing);
                    continue;
                case "NaturePulse" when Town.District?.Nature != null && e.Tick == NextNaturePulse(tick):
                    pulses++; continue;
                case "TownRotate" when e.Tick == (long)Town.Rotations * Town.RotationMinutes:
                    rotations++; continue;
                case "TownCareStart" when e.Tick == ((long)tick / DayMinutes + (tick % DayMinutes < CareStart ? 0 : 1)) * DayMinutes + CareStart:
                    careStarts++; continue;
                case "CloseBridge" when e.Tick == FirstRoadClosure:
                    closures++; continue;
                case "ReopenBridge" when e.Tick == RoadReopening:
                    reopenings++; continue;
                case "TownPlayerArrival" when booked && e.Index + 1 == Town.PlayerFor && e.Tick <= start:
                    arrivals++; continue;
                case "TownPlayerCareDone" when booked && e.Index + 1 == Town.PlayerFor && e.Tick == end:
                    completions++; continue;
            }
            int i = e.Index;
            if (i < 0 || seen[i] || Town.NextDue[i] != e.Tick)
                throw new InvalidDataException("Duplicate or inconsistent appointment.");
            if (Town.District?.CounterWork?.OffDuty is {} hours &&
                hours.People[i].StartedAt.HasValue != (TimeUseFor(Enum.Parse<ActionKind>(e.Kind)) != Occupation.None))
                throw new InvalidDataException("Resident duty clock and scheduled appointment disagree.");
            if (HousingPlan != null) CheckParcelAppointment(e.Kind, i);
            if (Town.District != null) CheckFreightAppointment(e.Kind, i);
            if (Town.District?.Waste != null) CheckWasteAppointment(e.Kind,i);
            CheckNeedsAppointment(e.Kind, i, e.Tick);
            CheckJusticeAppointment(e.Kind, i, e.Tick);
            CheckCareJourneyAppointment(e.Kind, i, e.Tick);
            CheckLaterCalendar(e.Kind, i, e.Tick);
            CheckSupperCalendar(e.Kind, i, e.Tick);
            CheckFamilyCareAppointment(e.Kind, i, e.Tick);
            CheckTeacherDue(e.Kind, i, e.Tick);
            if ((e.Kind=="RestockWaitFinish")!=(RestockWait?.Waiting.GetValueOrDefault(i+1) is {Studying:false}))
                throw new InvalidDataException("Stock wait disagrees with the resident calendar.");
            if ((e.Kind=="PeerCounterFinish")!=(PeerSchool?.Waiting.ContainsKey(i+1)==true))
                throw new InvalidDataException("Study contact disagrees with the resident calendar.");
            bool repairTrip = e.Kind is "HouseholdRepairSite" or "HouseholdRepairFinish";
            if (repairTrip != (ActiveHouseholdRepair(i) != null))
                throw new InvalidDataException("Household repair and resident appointment disagree.");
            if ((e.Kind == "TownGroceryRetry") != (Town.District?.ClosureWait?.Bookings.ContainsKey(i + 1) == true))
                throw new InvalidDataException("Grocery retry and resident booking disagree.");
            if (e.Kind == "PaidCareFinish" && (!Sitting(i) || e.Tick != tick / DayMinutes * DayMinutes + CareEnd) ||
                Sitting(i) && e.Kind is not ("LeaveHome" or "PaidCareFinish"))
                throw new InvalidDataException("Paid childcare and resident calendar disagree.");
            var (activity, destination) = e.Kind switch
            {
                "JusticeDutyArrive" or "JusticeDutyFinish" or "JusticeAppear" or "JusticeRelease" => JusticeSchedule(e.Kind),
                "CommunityArrive" or "CommunityFinish" => NeedsSchedule(e.Kind, i),
                "HouseholdRepairSite" or "HouseholdRepairFinish" => HouseholdRepairSchedule(e.Kind, i),
                "ParcelSite" or "ParcelFinish" when HousingPlan != null => ParcelSchedule(e.Kind, i),
                "DistrictPickup" or "DistrictDropoff" when Town.District != null => FreightSchedule(e.Kind, i),
                "WastePickup" or "WasteDepot" when Town.District?.Waste != null => WasteSchedule(e.Kind,i),
                "TownPlazaDecide" or "TownPlazaArrive" or "TownPlazaFinish" or "TownPlazaHome" => CultureSchedule(e.Kind, i),
                "CareVisitArrive" or "CareVisitReturn" => CareJourneySchedule(Enum.Parse<ActionKind>(e.Kind), i),
                nameof(ActionKind.FamilyLessonFinish) => (TeachingChild, -1),
                "FinishInfantCare" => (CareActivity(i), -1),
                "FamilySupperFinish" => (MakingSupper, -1),
                "PaidCareFinish" => (NeighborCare, -1),
                "LeaveHome" when Sitting(i) => (NeighborCare, -1),
                "LeaveHome" when tick % DayMinutes >= CareStart && tick % DayMinutes < CareEnd
                    && tick / DayMinutes == e.Tick / DayMinutes && HouseholdRole(i) == 1
                    && DueForCare(i - 1, tick / DayMinutes) => ("receiving care", -1),
                "LeaveHome" when tick % DayMinutes >= CareStart && tick % DayMinutes < CareEnd
                    && tick / DayMinutes == e.Tick / DayMinutes && IsCarer(i) && DueForCare(i, tick / DayMinutes)
                    && !(Town.PlayerHandoverDay == tick / DayMinutes && Town.PlayerFor == i + 1) && !PaidHandoff(i+1) => ("providing care", -1),
                "LeaveHome" => ("at home", -1),
                "ArriveWork" => ("going to work", Town.TemporaryShop[i] < 0 ? residents[i].Work : shops[Town.TemporaryShop[i]]),
                "FinishShift" => ("working", -1),
                "ArriveShop" => ("going shopping", shops[Town.GroceryShop[i]]),
                "PeerCounterFinish" => (PeerCounterActivity,-1),
                "RestockWaitFinish" => (WaitingForStock,-1),
                "TownGroceryRetry" => (WaitingForShop, -1),
                "ArriveHome" => ("going home", residents[i].Home),
                "TownCareDone" => ("providing care", -1),
                "TownDependentReady" => ("receiving care", -1),
                _ => throw new InvalidDataException("Unexpected appointment for a resident.")
            };
            if (Town.Activity[i] != activity || Town.Destination[i] != destination)
                throw new InvalidDataException("Resident activity and appointment disagree.");
            seen[i] = true;
        }
        if (practicing.Count != (ChildLearning?.Pupils.Values.Count(p => p.Current?.Teacher == 0) ?? 0))
            throw new InvalidDataException("Missing child practice appointment.");
        if (pulses != (Town.District?.Nature != null ? 1 : 0) || seen.Any(v => !v) || rotations != 1 || careStarts != 1 || completions != (booked ? 1 : 0)
            || arrivals != (booked && !Town.PlayerArrived ? 1 : 0) || (Town.PlayerArrived && !booked)
            || closures != (tick < FirstRoadClosure ? 1 : 0) || reopenings != (tick < RoadReopening ? 1 : 0)
            || roads.CenterBridgeClosed != (tick >= FirstRoadClosure && tick < RoadReopening))
            throw new InvalidDataException("The town calendar has missing or inconsistent obligations.");
    }

    private CitySimulation(Image img)
    {
        tick = img.Tick; scheduleOrder = img.Order; eventId = img.EventId;
        roads.CenterBridgeClosed = img.BridgeClosed; cacheRoutes = img.CacheRoutes;
        residents = img.People;
        jobs = img.Jobs.Select(j => new Job(j.Employer, j.Shop, j.Wage, j.Duration, j.Departure)).ToArray();
        shops = img.Shops; shopStock = img.Stock; shopCash = img.ShopCash; employerCash = img.Employers;
        initialMoney = img.InitialMoney; initialStock = img.InitialStock;
        var c = img.Counters;
        commutesStarted = c.CommutesStarted; commutesCompleted = c.CommutesCompleted;
        shiftsPaid = c.ShiftsPaid; wagesCents = c.WagesCents; purchases = c.Purchases;
        purchaseCents = c.PurchaseCents; stockUnitsSold = c.StockUnitsSold; missedPurchases = c.MissedPurchases;
        routeSearches = c.RouteSearches; routeCacheHits = c.RouteCacheHits; roadClosures = c.RoadClosures;
        metrics = new BenchMetrics { Enabled = false };
        foreach (var e in img.Due)
        {
            if (!Enum.TryParse<ActionKind>(e.Kind, out var kind) || kind.ToString() != e.Kind
                || !Enum.IsDefined(kind) || e.Index < -1 || e.Index >= residents.Length
                || (e.Index < 0) != (e.Kind is "CloseBridge" or "ReopenBridge" or "TownRotate" or "TownCareStart" or "MayorOpen" or "NaturePulse"))
                throw new InvalidDataException("Unknown or invalid scheduled town action.");
            calendar.Enqueue(new ScheduledAction(kind, e.Index), (e.Tick, e.Order));
        }
        foreach (var r in img.Routes) routeCache.Add((r.From,r.To),r.Minutes);
        pending.AddRange(img.Pending);
        Town = img.Town;
    }
}
