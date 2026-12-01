namespace Brickward.CombinedLoad;

public readonly record struct Piece(int X, int Y, bool Wood);
public sealed record AssemblyNote(int Maker, int Tested, Piece[] Pieces, int Output,
    int Reviewer = 0, int Repeated = -1, int MeasuredAgain = -1);
public sealed record GatheredLoad(int Resident, int Source, int Workshop, int Picked, int Wood, int Fibre,
    int Unloaded = -1);
public sealed class GatheringGround
{
    public int InitialWood { get; set; } = 96;
    public int InitialFibre { get; set; } = 96;
    public int Wood { get; set; } = 96;
    public int Fibre { get; set; } = 96;
    public List<GatheredLoad> Loads { get; set; } = [];
    public List<AssemblyNote> Notes { get; set; } = [];
}
public sealed class AssemblyIndustry
{
    public bool HandsOnly { get; set; }
    public GatheringGround[] Grounds { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private const string GatherReturn = "carrying gathered material";
    private const int Hand = -1, PieceLimit = 10, NoteLimit = 48;
    private AssemblyIndustry? Assemblies => Industry?.Assemblies;

    public void EnableGathering(bool founding)
    {
        if (Assemblies != null) return;
        if (!founding || Industry != null || tick != 0)
            throw new ArgumentException("Found a new gathering town. Existing workshop stocks and designs belong to their save.");
        EnableIndustry(false);
        foreach (var shop in Industry!.Wards)
        {
            shop.OpeningTimber = shop.OpeningFibre = shop.Timber = shop.Fibre = 0;
            shop.Notes = [];
        }
        Industry.Assemblies = new() { Grounds = Industry.Wards.Select(_ => new GatheringGround()).ToArray() };
    }

    public void SetForming(string mode)
    {
        if (Assemblies == null || mode is not ("hand" or "learned"))
            throw new ArgumentException("Gathering towns support --forming hand or learned for future orders.");
        Assemblies.HandsOnly = mode == "hand";
    }

    // Each row is a separate blank. A horizontal stroke touches the leading surface
    // in each row. Connected cells transmit pressure from the hand at the origin.
    // Flexible cells lose more pressure at a joint. A blank holds a crease after
    // sufficient pressure over travel. No arrangement or design identifier is scored.
    private static int Press(ReadOnlySpan<Piece> shape)
    {
        Span<int> force = stackalloc int[PieceLimit];
        force.Clear();
        force[0] = shape[0].Wood ? 10 : 6;
        for (int pass = 1; pass < shape.Length; pass++)
        {
            bool changed = false;
            for (int j = 1; j < shape.Length; j++)
                for (int k = 0; k < shape.Length; k++)
                {
                    if (Math.Abs(shape[j].X - shape[k].X) + Math.Abs(shape[j].Y - shape[k].Y) != 1) continue;
                    int transmitted = force[k] - (shape[j].Wood ? 1 : 3);
                    if (transmitted <= force[j]) continue;
                    force[j] = transmitted;
                    changed = true;
                }
            if (!changed) break;
        }
        int usable = 0;
        for (int y = -3; y <= 3; y++)
        {
            int front = -1;
            for (int j = 0; j < shape.Length; j++)
                if (shape[j].Y == y && (front == -1 || shape[j].X > shape[front].X)) front = j;
            if (front >= 0 && Math.Max(0, 2 + shape[front].X) * force[front] >= 8) usable++;
        }
        return usable;
    }

    // Bare fingers supply a single soft contact on the very same work surface.
    private static int HandOutput => Press([new(0, 0, false)]);

    private Piece[] Invent(int i, int d, List<AssemblyNote> notes, int attempt)
    {
        uint salt = (uint)(3100 + d * 1200 + attempt * 200);
        int Draw(int limit) => (int)(SocialDraw(i + 1, PersonalSeedHome(i), tick, salt++) % (uint)limit);
        var best = notes.MaxBy(n => n.Output);
        List<Piece> pieces = best != null && Draw(3) != 0 ? [.. best.Pieces] : [new(0, 0, Draw(2) == 0)];
        int operations = 1 + Draw(6);
        for (int step = 0; step < operations; step++)
        {
            int op = Draw(5);
            if (op == 0 && pieces.Count > 1) { pieces.RemoveAt(pieces.Count - 1); continue; }
            int index = Draw(pieces.Count);
            Piece at = pieces[index];
            if (op == 1) { pieces[index] = at with { Wood = !at.Wood }; continue; }
            if (pieces.Count == PieceLimit) continue;
            var (dx, dy) = Draw(4) switch { 0 => (0, 1), 1 => (0, -1), 2 => (1, 0), _ => (-1, 0) };
            int x = at.X + dx, y = at.Y + dy;
            if (Math.Abs(x) > 3 || Math.Abs(y) > 3 || pieces.Any(p => p.X == x && p.Y == y)) continue;
            pieces.Add(new(x, y, Draw(2) == 0));
        }
        return pieces.ToArray();
    }

    private bool PickFromGround(int i, CommunityVisit visit)
    {
        if (Assemblies == null) return false;
        var ground = Assemblies.Grounds[visit.Ward];
        int wood = Math.Min(ground.Wood, 5), fibre = Math.Min(ground.Fibre, 4);
        if (wood + fibre == 0) return false;
        if (!visit.Arrived || residents[i].Place != visit.Site || tick != visit.Finish)
            throw new InvalidOperationException("Gathering needs the resident on the surveyed parcel.");
        int dest = WorkshopSite(visit.Ward);
        ground.Wood -= wood;
        ground.Fibre -= fibre;
        ground.Loads.Add(new(i + 1, visit.Site, dest, tick, wood, fibre));
        Emit(i, "materials_gathered", $"I gathered {wood} timber and {fibre} fibre at tile {visit.Site} for the workshop at {dest}.");
        Needs!.Visits.Remove(i);
        StartCommunityVisit(i, GatherReturn, visit.Ward, dest);
        return true;
    }

    private void UnloadAndExperiment(int i, CommunityVisit visit)
    {
        var shop = Industry!.Wards[visit.Ward];
        var ground = Assemblies!.Grounds[visit.Ward];
        int index = ground.Loads.FindLastIndex(g => g.Resident == i + 1 && g.Unloaded == -1);
        if (index < 0 || !visit.Arrived || tick != visit.OnSiteAt + 30 || residents[i].Place != visit.Site)
            throw new InvalidOperationException("A workshop visit needs the actual gathered load.");
        var load = ground.Loads[index];
        shop.Timber += load.Wood;
        shop.Fibre += load.Fibre;
        ground.Loads[index] = load with { Unloaded = tick };
        // The bench borrows pieces from stores, then separates and returns them.
        bool CanAssemble(Piece[] parts)
        {
            int wood = parts.Count(c => c.Wood);
            return wood <= shop.Timber && parts.Length - wood <= shop.Fibre;
        }
        var notes = ground.Notes;
        int pending = notes.FindIndex(n => n.Reviewer == 0 && n.Maker != i + 1 && n.Tested < tick && CanAssemble(n.Pieces));
        if (pending >= 0)
        {
            var trial = notes[pending];
            int result = Press(trial.Pieces);
            notes[pending] = trial with { Reviewer = i + 1, Repeated = tick, MeasuredAgain = result };
            NeedReceipt(i, visit.Ward, "assembly_rebuilt", $"I reconstructed resident {trial.Maker}'s arrangement and formed {result} usable blanks.");
            return;
        }
        if (notes.Count >= NoteLimit) return;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var pieces = Invent(i, visit.Ward, notes, attempt);
            if (!CanAssemble(pieces) || notes.Any(n => n.Pieces.Length == pieces.Length && n.Pieces.All(pieces.Contains))) continue;
            int result = Press(pieces);
            notes.Add(new(i + 1, tick, pieces, result));
            NeedReceipt(i, visit.Ward, "assembly_tried", $"I assembled {pieces.Length} gathered pieces and formed {result} usable blanks in a test stroke.");
            return;
        }
    }

    private readonly record struct ToolReading(int Capacity, int Author, int Reviewer, int Verified, int Wood, int Fibre);
    private int DesignCount(int d) => Assemblies?.Grounds[d].Notes.Count ?? Industry!.Wards[d].Notes.Length;

    private ToolReading? ReadTool(int d, int design)
    {
        if (design == Hand && Assemblies != null) return new(HandOutput, 0, 0, -1, 0, 0);
        if ((uint)design >= DesignCount(d)) return null;
        if (Assemblies != null)
        {
            var n = Assemblies.Grounds[d].Notes[design];
            if (n.Reviewer == 0) return null;
            int wood = n.Pieces.Count(p => p.Wood);
            return new(n.MeasuredAgain, n.Maker, n.Reviewer, n.Repeated, wood, n.Pieces.Length - wood);
        }
        return Industry!.Wards[d].Notes[design] is { Reviewer: > 0 } jig ?
            new(jig.RepeatedYield, jig.Author, jig.Reviewer, jig.Repeated, 1, 1) : null;
    }
}
