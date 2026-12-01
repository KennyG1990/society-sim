namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private bool HasGatheredLoad(int i, int ward) => Assemblies != null &&
        (uint)ward < Assemblies.Grounds.Length &&
        Assemblies.Grounds[ward].Loads.Any(l => l.Resident == i + 1 && l.Unloaded < 0);

    private void VerifyGround(int d, GatheringGround ground)
    {
        if (ground.InitialWood is < 0 or > 96 || ground.InitialFibre is < 0 or > 96 ||
            ground.Notes.Count > NoteLimit || ground.Loads.Count > 48)
            throw new InvalidDataException("Invalid gathering ground or workshop notebook.");
        int wood = ground.InitialWood, fibre = ground.InitialFibre, previous = -1;
        var visitors = new HashSet<int>();
        foreach (var load in ground.Loads)
        {
            int i = load.Resident - 1;
            if ((uint)i >= residents.Length || !visitors.Add(i) || (Needs!.People[i].SurveyedWards & (1 << d)) == 0 ||
                load.Source != Town.Culture!.Venue[d] || load.Workshop != WorkshopSite(d) ||
                load.Picked < previous || load.Picked < Industry!.Opened || load.Picked > tick ||
                load.Wood != Math.Min(wood, 5) || load.Fibre != Math.Min(fibre, 4) || load.Wood + load.Fibre == 0 ||
                load.Unloaded < -1 || load.Unloaded > tick || load.Unloaded >= 0 && load.Unloaded <= load.Picked + 30)
                throw new InvalidDataException("Invalid gathering receipt or invented source material.");
            if (load.Unloaded == -1 &&
                (Needs.VisitFor(i) is not { Purpose: GatherReturn } v || v.Ward != d || v.Site != load.Workshop ||
                 residents[i].Place != (v.Arrived ? v.Site : load.Source) ||
                 v.Arrived && (v.OnSiteAt <= load.Picked || v.Finish != v.OnSiteAt + 30)))
                throw new InvalidDataException("Gathered stock is missing its carrier.");
            wood -= load.Wood;
            fibre -= load.Fibre;
            previous = load.Picked;
        }
        if (ground.Wood != wood || ground.Fibre != fibre)
            throw new InvalidDataException("Gathering depleted the wrong source stock.");
        var experiments = new HashSet<(int,int)>();
        bool BenchTime(int id, int when, Piece[] parts)
        {
            if (when < 0 || !experiments.Add((id, when)) ||
                !ground.Loads.Any(l => l.Resident == id && l.Unloaded == when)) return false;
            var unloaded = ground.Loads.Where(l => l.Unloaded >= 0 && l.Unloaded <= when);
            int timber = parts.Count(p => p.Wood);
            return unloaded.Sum(l => l.Wood) >= timber && unloaded.Sum(l => l.Fibre) >= parts.Length - timber;
        }
        foreach (var note in ground.Notes)
        {
            var cells = note.Pieces;
            if (cells.Length is < 1 or > PieceLimit || cells[0].X != 0 || cells[0].Y != 0 ||
                !BenchTime(note.Maker, note.Tested, cells))
                throw new InvalidDataException("Assembly lacks its maker, stock delivery or grip.");
            for (int k = 0; k < cells.Length; k++)
            {
                var c = cells[k];
                if (c.X is < -3 or > 3 || c.Y is < -3 or > 3 ||
                    cells.Take(k).Any(p => p.X == c.X && p.Y == c.Y) ||
                    k != 0 && !cells.Take(k).Any(p => Math.Abs(c.X - p.X) + Math.Abs(c.Y - p.Y) == 1))
                    throw new InvalidDataException("Disconnected or overlapping workshop assembly.");
            }
            if (note.Output != Press(cells) || (note.Reviewer == 0 ? note.Repeated != -1 || note.MeasuredAgain != -1 :
                note.Reviewer == note.Maker || note.Repeated <= note.Tested || !BenchTime(note.Reviewer, note.Repeated, cells) ||
                note.MeasuredAgain != note.Output))
                throw new InvalidDataException("Invalid assembly measurement or independent reconstruction.");
        }
    }
}
