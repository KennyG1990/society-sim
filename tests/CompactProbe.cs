// Standalone consumer, exact expansion boundary and write failures without external compression libraries.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SocietySim.Hosting;

static void Check(bool ok,string message)
{
    if(!ok) throw new InvalidDataException(message);
}

const string slot="edge.sim";
var config=new HostManifest(1,"probe",["actorIds","witnesses"],["memory"]) { CheckpointEncoding="br1" };
static void Fixture(int size)
{
    using var buffer=new MemoryStream();
    using(var stream=new BrotliStream(buffer,CompressionLevel.Fastest,leaveOpen:true))
    {
        byte[] opening=Encoding.UTF8.GetBytes("{\"world\":\"probe\"}");
        stream.Write(opening);
        var spaces=Enumerable.Repeat((byte)' ',65536).ToArray();
        for(int count=size-opening.Length;count>0;count-=spaces.Length)
            stream.Write(spaces.AsSpan(0,Math.Min(count,spaces.Length)));
    }
    var bytes=buffer.ToArray();
    using var output=File.Create(slot);
    output.Write("SocietySim.Host/B\n"u8);
    output.Write(SHA256.HashData(bytes));
    output.Write(bytes);
}

const int max=256*1024*1024;
foreach(int size in new[]{65536,65537,max,max+1})
{
    Fixture(size);
    try
    {
        using var read=EngineSession.Connect(config,slot);
        Check(size<=max,"Oversized generation was accepted");
    }
    catch(InvalidDataException ex) when(size>max && ex.Message.Contains("256 MiB")) {}
    Console.WriteLine($"PASS expansion bound {size}");
}
File.Delete(slot);
using(var s=EngineSession.Connect(config,slot))
{
    s.RegisterActor("a");
    s.Observe(new("first",0,"durable",["a"]));
    s.Save();
    var original=File.ReadAllBytes(slot);
    string message=new string('Q',4096);
    for(int i=1;i<=65536;i++) s.Observe(new($"item-{i}",i,message,["a"]));
    var ticket=s.BeginSave();
    CheckpointReceipt status;
    while((status=s.SaveStatus(ticket)).State=="writing") Thread.Sleep(10);
    Check(status.State=="failed" && status.Error!.Contains("256 MiB"),"Expansion not bounded on write.");
    Check(original.SequenceEqual(File.ReadAllBytes(slot)) && !Directory.EnumerateFiles(".","*.tmp").Any(),"Lost baseline.");
}
using var recovered=EngineSession.Connect(config,slot);
Check(recovered.ReadStats().Observations==1,"Rollback not readable");
Console.WriteLine("PASS rejected over-limit write, removed scratch, restored prior generation");
