namespace Brickward.CombinedLoad;

// A forming jig has two adjustable properties. Operators learn its throughput on a test blank.
public sealed record JigTrial(int Jaw, int Wrap, int Author, int Tested, int Yield,
    int Reviewer = 0, int Repeated = -1, int RepeatedYield = -1);
public sealed record PartsBatch(int Worker, int Firm, int Design, int TargetMix, int Stiff, int Flexible,
    int Awarded, long Gross, int Arrived = -1, int Made = -1, int Delivered = -1);
public sealed class WardIndustry
{
    public int StartingParts { get; set; }
    public int OpeningTimber { get; set; } = 24;
    public int OpeningFibre { get; set; } = 24;
    public int Timber { get; set; } = 24;
    public int Fibre { get; set; } = 24;
    public int FittedDesign { get; set; } = -1;
    public JigTrial?[] Notes { get; set; } = new JigTrial?[9];
    public List<PartsBatch> Batches { get; set; } = [];
}
public sealed class LocalIndustry
{
    public int Opened { get; set; }
    public bool InheritedStocks { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AssemblyIndustry? Assemblies { get; set; }
    public WardIndustry[] Wards { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string FormParts = "workshop production", CarryParts = "workshop delivery";
    private LocalIndustry? Industry => Research?.Industry;

    public void EnableIndustry(bool inherit)
    {
        if (Industry != null) return;
        if (Research == null || hasPartialAdvance)
            throw new ArgumentException("Workshop production requires a settled institutional world.");
        var wards = Research.Wards.Select(_ => new WardIndustry { StartingParts = inherit ? 8 : 0 }).ToArray();
        if (!inherit)
            foreach (var site in Research.Wards) { site.StiffStock = 0; site.FlexibleStock = 0; }
        Research.Industry = new() { Opened = tick, InheritedStocks = inherit, Wards = wards };
    }

    // Fictional slip and crushing losses in a six-blank bench test. Only a measured
    // result enters a resident's notes. A producer cannot query this function to pick a tool.
    private static int JigYield(int jaw, int wrap) =>
        Math.Max(0, 6 - 2 * Math.Abs(jaw - wrap) - Math.Abs(3 - jaw - wrap) - (jaw == 0 ? 2 : 0));

    private void TryJigAtBench(int i, int d)
    {
        if (Industry is not {} industry || Assemblies != null) return;
        var notes = industry.Wards[d].Notes;
        int start = DailyDraw(i, tick / DayMinutes, 797) * notes.Length / 100;
        for (int k = 0; k < notes.Length; k++)
        {
            int j = (start + k) % notes.Length;
            if (notes[j] is not { Reviewer: 0 } trial || trial.Author == i + 1 || trial.Tested >= tick) continue;
            int measured = JigYield(trial.Jaw, trial.Wrap);
            notes[j] = trial with { Reviewer = i + 1, Repeated = tick, RepeatedYield = measured };
            NeedReceipt(i, d, "jig_repeated", $"I rebuilt resident {trial.Author}'s test setup. It formed {measured} usable pieces from six test blanks.");
            return;
        }
        // Try an unmeasured variation of the best observation first, then explore a fresh layout.
        var best = notes.OfType<JigTrial>().MaxBy(n => n.Yield);
        var candidates = Enumerable.Range(0, notes.Length).Select(k => (start + k) % notes.Length)
            .Where(j => notes[j] == null).OrderBy(j => best == null ? 0 :
                Math.Abs(j / 3 - best.Jaw) + Math.Abs(j % 3 - best.Wrap));
        int layout = candidates.FirstOrDefault(-1);
        if (layout < 0) return;
        int jaw = layout / 3, wrap = layout % 3, yield = JigYield(jaw, wrap);
        notes[layout] = new(jaw, wrap, i + 1, tick, yield);
        NeedReceipt(i, d, "jig_trial", $"I adjusted the jaw and binding on the test jig. Of six test blanks, {yield} held their shape.");
    }

    private int WorkshopSite(int ward)
    {
        int plaza = Town.Culture!.Venue[ward];
        return plaza % DistrictSide == 0 ? plaza + 1 : plaza - 1;
    }

    private bool TryPartsOrder(int i)
    {
        if (Industry is not {} industry || !IsWorkshopRole(i) || Town.HeldWage[i] != 0 ||
            Town.TemporaryShop[i] >= 0 || Town.Civic!.Orders[i] != null || residents[i].Place != residents[i].Home)
            return false;
        int d = DistrictOfTile(residents[i].Home), site = WorkshopSite(d);
        var shop = industry.Wards[d];
        var works = Research!.Wards[d];
        if (works.FirstRefusal == null || shop.Batches.LastOrDefault() is { Delivered: -1 } ||
            Needs!.People[i].ShiftLimit < jobs[i].DurationMinutes ||
            !Needs.Supported && (!CanReach(i, site) || !CanReach(i, Town.Culture!.Venue[d]))) return false;
        // After a built support has actually served someone, replace the consumed set once as maintenance stock.
        MixTrial? spec = works.FirstExtraSeat != null ? works.Order!.Paper : null;
        if (works.Order != null && spec == null) return false;
        spec ??= Needs.Wards[d].MaterialTrials.Where(p => p?.Review is { Agreed: true } r &&
            r.Tick < tick && SeatsForResult(r.Measured) > 0).MinBy(p => p!.Review!.Measured);
        if (spec == null) return false;
        int stiff = Math.Max(0, spec.StiffPieces - works.StiffStock);
        int flexible = Math.Max(0, 8 - spec.StiffPieces - works.FlexibleStock);
        if (stiff + flexible == 0) return false;
        // Keep the installed tool on ties. An improvement must earn its material cost
        // by filling more of this actual order, including the inputs left after fitting.
        int design = shop.FittedDesign, units = 0, rigidOrder = 0, flexibleOrder = 0;
        for (int step = -1; step <= DesignCount(d); step++)
        {
            int j = step == -1 ? shop.FittedDesign : step - 1;
            if (Assemblies?.HandsOnly == true && j != Hand || ReadTool(d, j) is not {} tool || tool.Verified >= tick) continue;
            int wood = j == shop.FittedDesign ? 0 : tool.Wood, fibre = j == shop.FittedDesign ? 0 : tool.Fibre;
            if (shop.Timber < wood || shop.Fibre < fibre) continue;
            int rigid = Math.Min(stiff, Math.Min(tool.Capacity, shop.Timber - wood));
            int flex = Math.Min(flexible, Math.Min(tool.Capacity - rigid, shop.Fibre - fibre));
            if (rigid + flex <= units) continue;
            design = j;
            units = rigid + flex;
            rigidOrder = rigid;
            flexibleOrder = flex;
        }
        long fee = Wage(i);
        if (units == 0 || fee <= 0 || FreeMunicipalCash() < fee) return false;
        var civic = Town.Civic!;
        civic.Treasury -= fee;
        civic.ContractsPaid += fee;
        employerCash[jobs[i].Employer] += fee;
        ReserveShift(i, 0);
        civic.Orders[i] = new(d, FormParts, units, tick, fee);
        shop.Batches.Add(new(i + 1, jobs[i].Employer, design, spec.StiffPieces, rigidOrder, flexibleOrder, tick, fee));
        StartCommunityVisit(i, FormParts, d, site);
        return true;
    }

    private void LoadParts(int i, CommunityVisit v)
    {
        var shop = Industry!.Wards[v.Ward];
        var batch = shop.Batches[^1];
        var tool = ReadTool(v.Ward, batch.Design) ?? throw new InvalidOperationException("The work order lacks its process.");
        int wood = shop.FittedDesign == batch.Design ? 0 : tool.Wood;
        int fibre = shop.FittedDesign == batch.Design ? 0 : tool.Fibre;
        if (Assemblies != null)
        {
            int formed = batch.Design == Hand ? HandOutput : Press(Assemblies.Grounds[v.Ward].Notes[batch.Design].Pieces);
            if (formed < batch.Stiff + batch.Flexible) throw new InvalidOperationException("The material failed the production stroke.");
        }
        if (batch.Worker != i + 1 || batch.Made >= 0 || residents[i].Place != WorkshopSite(v.Ward) ||
            !v.Arrived || tick != v.OnSiteAt + jobs[i].DurationMinutes ||
            shop.Timber < batch.Stiff + wood || shop.Fibre < batch.Flexible + fibre)
            throw new InvalidOperationException("The funded batch needs its worker, raw stock and completed bench shift.");
        shop.Timber -= batch.Stiff + wood;
        shop.Fibre -= batch.Flexible + fibre;
        if (batch.Design != Hand) shop.FittedDesign = batch.Design;
        shop.Batches[^1] = batch with { Arrived = v.OnSiteAt, Made = tick };
        string method = batch.Design == Hand ? "I worked the blanks by hand." :
            $"I used the setup tested by resident {tool.Author} and repeated by {tool.Reviewer}.";
        Emit(i, "parts_made", $"{method} I am carrying {batch.Stiff} rigid and {batch.Flexible} flexible parts.");
        Needs!.Visits.Remove(i);
        StartCommunityVisit(i, CarryParts, v.Ward, Town.Culture!.Venue[v.Ward]);
    }

    private void DeliverParts(int i, CommunityVisit v)
    {
        var shop = Industry!.Wards[v.Ward];
        var batch = shop.Batches[^1];
        if (batch.Worker != i + 1 || batch.Made < 0 || batch.Delivered >= 0 || batch.Made >= tick ||
            residents[i].Place != Town.Culture!.Venue[v.Ward] || Town.HeldWage[i] != batch.Gross)
            throw new InvalidOperationException("Only the actual carrier can deliver and settle this paid batch.");
        var works = Research!.Wards[v.Ward];
        works.StiffStock += batch.Stiff;
        works.FlexibleStock += batch.Flexible;
        shop.Batches[^1] = batch with { Delivered = tick };
        PayShift(i, jobs[i], worksite: v.Site);
        Town.ReservedPayroll[batch.Firm] -= batch.Gross;
        CivicAfterWage(i, batch.Gross);
        Town.HeldWage[i] = 0;
        Emit(i, "parts_delivered", $"I delivered {batch.Stiff + batch.Flexible} workshop parts to plaza {v.Site} and earned {batch.Gross} cents gross.");
        Needs!.Visits.Remove(i);
        StartShopping(i);
    }

    public object? IndustryReport() => Industry;
}
