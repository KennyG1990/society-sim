using SocietySim;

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

var directory = Directory.CreateTempSubdirectory();
try
{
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
    expected[^1] ^= 1;
    File.WriteAllBytes(checkpoint, expected);
    Reject<InvalidDataException>(() => GameWorld.Open(checkpoint));
    Console.WriteLine("PASS: partial tick isolation, save protection, resident identity, deterministic slices, reload and corruption rejection.");
}
finally
{
    directory.Delete(recursive: true);
}
