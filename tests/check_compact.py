"""Check the packed consumer, verified restore, migration and bounded decompression."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import hashlib,json,shutil,subprocess,sys,time
from check_dense_history import check_free
from check_social import denied

plain=dict(version=1,world="probe",enable=["memory"],provides=["actorIds","witnesses"])
compact=plain|dict(checkpointEncoding="br1")
prefix=b"SocietySim.Host/B\n"


def digest(data):
    return hashlib.sha256(data).digest()


def durable(g):
    ticket=g.call("beginSave")
    start=time.monotonic()
    while time.monotonic()-start<15:
        result=g.call("saveStatus",**ticket)
        if result["state"]!="writing":
            assert result["state"]=="durable",result
            return result["payloadSha256"]
        time.sleep(0.01)
    raise TimeoutError("writer")


def rejected(root,cfg,slot,expected=None,error=None):
    before=slot.read_bytes()
    args=["dotnet",str(root/"SocietySim.Cli.dll"),"connect",str(cfg),str(slot)]
    if expected: args.append(expected)
    result=subprocess.run(args,input="",text=True,capture_output=True,timeout=15)
    assert result.returncode and '"ready":true' not in result.stdout,result
    if error: assert error.lower() in (result.stdout+result.stderr).lower(),result
    assert before==slot.read_bytes()


def exercise(root):
    cfg=root/"br.json"
    ordinary=root/"legacy.json"
    bad=root/"invalid.json"
    cfg.write_text(json.dumps(compact))
    ordinary.write_text(json.dumps(plain))
    bad.write_text(json.dumps(plain|dict(checkpointEncoding="unrecognized")))
    slot=root/"slot.sim"
    with GameConnection(ordinary,slot) as g:
        g.call("registerActor",actorId="a")
        g.call("observe",eventId="one",tick=0,text="remember",witnesses=["a"])
        denied(g,"configure",**compact)
        first=durable(g)
    old=slot.read_bytes()
    assert old.startswith(b"SocietySim.Host/1\n")
    rejected(root,bad,slot)
    with GameConnection(cfg,slot,expected_sha256=first) as g:
        assert slot.read_bytes()==old
        denied(g,"configure",**plain)
        assert g.call("configure",**compact)["ready"]
        g.call("observe",eventId="two",tick=1,text="recalled",witnesses=["a"])
        current=durable(g)
    raw=slot.read_bytes()
    assert raw.startswith(prefix)
    data=raw[len(prefix)+32:]
    assert digest(data).hex()==current
    rejected(root,ordinary,slot,error="br1")
    if len(sys.argv)>2:
        previous=root/"legacy"
        with ZipFile(sys.argv[2]) as bundle: bundle.extractall(previous)
        rejected(previous,ordinary,slot)
        saved=root/"old.sim"
        saved.write_bytes(old)
        replay=subprocess.run(["dotnet",str(previous/"SocietySim.Cli.dll"),"connect",str(ordinary),str(saved),first],
                              input="",text=True,capture_output=True,timeout=15,check=True)
        assert json.loads(replay.stdout.splitlines()[0])["ready"] and saved.read_bytes()==old
        print("PASS previous binary rejects converted slot and reopens prior matched pair")
    rejected(root,cfg,slot,first,error="generation")
    with GameConnection(cfg,slot,expected_sha256=current) as g:
        assert [v["eventId"] for v in g.call("recall",actorId="a")]==["one","two"]
        g.call("save")
    assert slot.read_bytes()==raw
    slot.write_bytes(raw.replace(prefix,b"SocietySim.Host/1\n",1))
    rejected(root,cfg,slot,current,error='"ready":false')
    slot.write_bytes(raw[:-1]+bytes([raw[-1]^1]))
    rejected(root,cfg,slot,error="checksum")
    for altered in (data[:-1],data+b"junk",data+data,b"\xff"*10):
        slot.write_bytes(prefix+digest(altered)+altered)
        rejected(root,cfg,slot,first,error="generation")
        rejected(root,cfg,slot,digest(altered).hex())
    slot.write_bytes(old)
    with GameConnection(ordinary,slot,expected_sha256=first) as g:
        assert len(g.call("recall",actorId="a"))==1
    print("PASS default, opt-in, migration, verified restore, configuration, truncation, tail, concatenation and rollback")


def boundaries(root):
    check_free(root)
    job=root/"edges"
    job.mkdir()
    shutil.copyfile(Path(__file__).with_name("CompactProbe.cs"),job/"Program.cs")
    (job/"Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>../SocietySim.dll</HintPath></Reference></ItemGroup></Project>""")
    subprocess.run(["dotnet","build","Test.csproj","-c","Release","--disable-build-servers","-m:1","-v:q",
                    "-p:NuGetAudit=false"],check=True,cwd=job,timeout=180)
    check_free(job)
    subprocess.run(["dotnet","bin/Release/net10.0/Test.dll"],cwd=job,check=True,timeout=240)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        exercise(root)
        boundaries(root)
