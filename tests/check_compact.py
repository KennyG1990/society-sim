"""Check the packed consumer, verified restore, migration and bounded decompression."""
from pathlib import Path
import base64
import importlib.util
import random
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


def interrupt_migration(root):
    """Stop the disposable converter after it has emitted data but before publication."""
    check_free(root)
    legacy = root/"legacy"/"client.py"
    spec = importlib.util.spec_from_file_location("prior_adapter", legacy)
    adapter = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(adapter)
    source = root/"original.sim"
    old, new = root/"legacy.json", root/"br.json"
    rng = random.Random(1701)
    actors = [f"w{i}" for i in range(16)]
    marker = dict(eventId="not-yet-durable", tick=2048, text="second generation", witnesses=[actors[0]])

    def records(g):
        return {a: [(r["eventId"], r["tick"], r["text"]) for r in g.call("recall", actorId=a, limit=256)]
                for a in actors}

    # More than a writer buffer, with enough entropy to reach disk before the final flush.
    expected = {a: [] for a in actors}
    with adapter.GameConnection(old, source) as g:
        for a in actors:
            g.call("registerActor", actorId=a)
        for i in range(2048):
            a = actors[i % len(actors)]
            text = base64.b64encode(rng.randbytes(2048)).decode("ascii")
            expected[a].append((f"e{i}", i, text))
            g.call("observe", eventId=f"e{i}", tick=i, text=text, witnesses=[a])
        first = durable(g)
    original = source.read_bytes()
    assert original.startswith(b"SocietySim.Host/1\n")
    with_marker = expected | {actors[0]: expected[actors[0]] + [(marker["eventId"], marker["tick"], marker["text"])]}

    for attempt in range(3):
        slot = root/f"converting-{attempt}.sim"
        slot.write_bytes(original)
        check_free(root)
        with GameConnection(new, slot, expected_sha256=first) as g:
            assert records(g) == expected
            g.call("observe", **marker)
            ticket = g.call("beginSave")
            deadline = time.perf_counter()+10
            while True:
                status = g.call("saveStatus", **ticket)
                if status["state"] != "writing":
                    assert status["state"] == "durable", status
                    break
                assert time.perf_counter() < deadline, "No observable in-progress write before timeout"
                temps = list(root.glob(slot.name + ".*.tmp"))
                if temps:
                    assert len(temps) == 1
                    try:
                        if temps[0].stat().st_size > len(prefix)+32:
                            g.process.kill()
                            assert g.process.wait(timeout=5) != 0
                            break
                    except FileNotFoundError:
                        pass  # Publication can win the race. Verify the committed slot below.
                time.sleep(.001)
        after = slot.read_bytes()
        if after != original:
            assert after.startswith(prefix)
            with GameConnection(new, slot) as g:
                assert records(g) == with_marker
            print("Timing miss, already published", attempt)
            continue
        assert status["state"] == "writing" and len(temps) == 1
        orphan = temps[0].read_bytes()
        assert orphan.startswith(prefix) and len(orphan) > len(prefix)+32
        checksum, body = orphan[len(prefix):len(prefix)+32], orphan[len(prefix)+32:]
        assert checksum == bytes(32) or checksum == digest(body)
        with adapter.GameConnection(old, slot, expected_sha256=first) as prior:
            assert records(prior) == expected
        assert slot.read_bytes() == original
        with GameConnection(new, slot, expected_sha256=first) as retry:
            assert records(retry) == expected
            retry.call("observe", **marker)
            current = durable(retry)
        raw = slot.read_bytes()
        assert raw.startswith(prefix) and digest(raw[len(prefix)+32:]).hex() == current != first
        rejected(root,new,slot,first,error="generation")
        with GameConnection(new, slot, expected_sha256=current) as cold:
            assert records(cold) == with_marker
        assert source.read_bytes() == original and slot.read_bytes() == raw
        print("PASS interrupted migration, prior 2048 vs recovered 2049, partial bytes", len(orphan),
              "sealed", checksum != bytes(32), "attempt", attempt+1, first, current)
        return
    raise AssertionError("Missed every interruption window")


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
        if len(sys.argv)>2:
            interrupt_migration(root)
        boundaries(root)
