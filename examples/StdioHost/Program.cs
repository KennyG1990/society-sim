using System.Text.Json;
using System.Text.Json.Serialization;
using SocietySim;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: StdioHost <new|input.town> <output.town>");
    return 2;
}

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};
GameWorld world;
try
{
    world = args[0] == "new" ? GameWorld.FoundTown(96, 71, [1]) : GameWorld.Open(args[0], [1]);
}
catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

int Required(int? value, string name) => value ?? throw new ArgumentException($"Missing {name}.");
object Save()
{
    world.Save(args[1]);
    return new { minute = world.LatestFrame.Tick };
}
object CoverCare(int caregiver)
{
    world.CoverCare(caregiver);
    return new { accepted = true };
}

while (Console.ReadLine() is string line)
{
    int? id = null;
    try
    {
        var request = JsonSerializer.Deserialize<Request>(line, json) ?? throw new ArgumentException("Missing request.");
        id = request.Id;
        if (id is null or < 1) throw new ArgumentException("Choose a positive id.");
        object result = request.Op switch
        {
            "frame" => world.LatestFrame,
            "advance" => world.AdvanceSlice(Required(request.Minute, "minute")),
            "ask" => world.Ask(Required(request.Resident, "resident")),
            "careOffers" => world.CareOffers(),
            "coverCare" => CoverCare(Required(request.Resident, "resident")),
            "save" => Save(),
            _ => throw new ArgumentException("Unknown operation.")
        };
        Console.WriteLine(JsonSerializer.Serialize(new { id, ok = true, result }, json));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException or IOException or UnauthorizedAccessException)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { id, ok = false, error = ex.Message }, json));
    }
}
return 0;

internal sealed record Request(int? Id, string? Op, int? Minute, int? Resident);
