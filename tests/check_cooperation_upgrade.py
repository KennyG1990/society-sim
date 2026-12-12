"""Upgrade an earlier scheduler save, compare controls and rewind to the original runtime."""
import importlib.util
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import check_cooperation as aid
from check_social import denied


def load(root, archive, name):
    with ZipFile(archive) as z:
        z.extractall(root)
    spec=importlib.util.spec_from_file_location(name,root/"client.py")
    mod=importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod.GameConnection


def run(root, old, current):
    aid.mixed=False
    base=root/"old.json"
    base.write_text(json.dumps(aid.MANIFEST | dict(enable=aid.MANIFEST["enable"][1:])))
    full=root/"new.json"
    full.write_text(json.dumps(aid.MANIFEST))
    slot=root/"world.sim"
    with old(base,slot) as g:
        aid.setup(g,"absent","charge")
        g.call("recordSocial",eventId="favor",kind="help",actorId="a",other="r",tick=0)
        g.call("save")
    original=slot.read_bytes()
    def view(g):
        return (aid.levels(g),aid.balances(g),g.call("socialStatus",actorId="r"),g.call("autonomyStatus"))
    with old(base,slot) as g:
        aid.step(g,1,16)
        previous=view(g)
    slot.write_bytes(original)
    with current(base,slot) as g:
        denied(g,"setCooperation",**aid.policy("r"))
        aid.step(g,1,16)
        assert view(g)==previous
    for size in (4,32,33):
        slot.write_bytes(original)
        with current(full,slot) as g:
            names=list("abrw")
            for i in range(size-4):
                who=f"member{i:02}"
                names.append(who)
                g.call("bindActor",actorId=who,hostKey=who,kind="member")
                g.call("openAccount",account=who,amount=20,currency="coin")
                g.call("addNeed",actorId=who,needId="charge",level=90)
                g.call("enrollActor",actorId=who,home="hall")
            for a in names:
                g.call("setCooperation",**aid.policy(a))
            aid.step(g,1,7)
            outcome=g.call("cooperationStatus",actorId="r")["last"]
            assert outcome["reason"]==("served" if size<=32 else "crowded")
            assert sum(aid.balances(g,names))==20*size
            assert sum(aid.levels(g,names))==89*(size-1)+66
            if size<=32:
                assert len(outcome["votes"])==size and outcome["units"]==9
            else:
                assert not g.call("socialStatus",actorId="r")["groups"]
            g.call("save")
        with current(full,slot) as g:
            assert g.call("cooperationStatus",actorId="r")["last"]==outcome
        print("PASS upgraded world",size,outcome["reason"])
    slot.write_bytes(original)
    with old(base,slot) as g:
        aid.step(g,1,16)
        assert view(g)==previous
    print("PASS original runtime, disabled control, restored social data and paired rollback")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        old=load(root/"old",sys.argv[2],"older_client")
        current=load(root/"current",sys.argv[1],"current_client")
        sys.path.insert(0,str(root/"current"))
        from autonomy import site
        aid.site=site
        run(root,old,current)
