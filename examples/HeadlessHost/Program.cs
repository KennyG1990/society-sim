using System.Text.Json;
using SocietySim;

if (args.Length != 3 || !int.TryParse(args[1], out int targetMinute) || targetMinute < 0)
{
    Console.Error.WriteLine("Usage: HeadlessHost <new|input.town> <absolute-minute> <output.town>");
    return 2;
}

var world = args[0] == "new" ? GameWorld.FoundTown(96, 71, [1, 7]) : GameWorld.Open(args[0], [1, 7]);
while (!world.AdvanceSlice(targetMinute).Complete)
{
    // A rendered host would return to its frame loop here and resume the same target next frame.
}
world.Save(args[2]);
Console.WriteLine(JsonSerializer.Serialize(new { world.LatestFrame, resident = world.Ask(1) }));
return 0;
