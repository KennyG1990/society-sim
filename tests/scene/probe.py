"""One isolated real Godot 4.6 SceneTree, two matched branches. No editor or sockets."""
import argparse
import ctypes
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from time import monotonic, sleep
from zipfile import ZipFile

HOME = Path(__file__).resolve().parent
GODOT_SHA256 = "63913D01BE2C2D1F929B4A626F5347117126B34E9C64CBF350EA9F35A9657EBF"
EXPECTED = "A48ACB00EC01A28E48E4E8035C0A6B4CFCEE56F5B68A03459191E93907D8CA3F"
SOURCE = ["probe.py", "project.godot", "runner.tscn", "district.tscn", "runner.gd"]
PEOPLE = ("maker", "courier")
START = monotonic()
sys.dont_write_bytecode = True


def sha(path):
    with path.open("rb") as f:
        h = hashlib.sha256()
        for chunk in iter(lambda: f.read(1024*1024), b""):
            h.update(chunk)
        return h.hexdigest().upper()


def check(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def space():
    check(monotonic()-START < 175, "Adapter time ceiling")
    mem = (ctypes.c_ulonglong * 8)()
    mem[0] = 64
    check(ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(mem)), "Cannot measure memory")
    check(mem[2] >= 4*1024**3, "Available RAM below 4 GiB")
    check(shutil.disk_usage(OUT).free >= 2*1024**3, "Scratch below 2 GiB")


def save_json(path, data):
    pending = path.with_name(path.name + ".writing")
    with pending.open("x", encoding="utf-8") as f:
        json.dump(data, f, indent=2)
        f.flush()
        os.fsync(f.fileno())
    pending.rename(path)


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def trace(name, **fields):
    with (OUT/"trace.jsonl").open("a", encoding="utf-8") as log:
        log.write(json.dumps(dict(t=round(monotonic()-START, 5), event=name, **fields))+"\n")


def frames(values):
    ordered = sorted(values)
    check(len(ordered)>2 and min(ordered)>0, "No useful frame samples")
    return {"count":len(ordered), **{key:round(ordered[math.ceil(len(ordered)*q)-1]/1000,3)
                for key,q in (("p50ms",.5),("p95ms",.95),("p99ms",.99),("maxms",1))}}


class Scene:
    def __init__(self, name):
        self.bus = OUT/name
        self.seq = 0
        self.interrupted = False

    def __enter__(self):
        space()
        self.bus.mkdir()
        self.log = (self.bus/"stdout.txt").open("xb")
        self.proc = subprocess.Popen([str(args.godot), "--headless", "--audio-driver", "Dummy",
                    "--path", str(PROJECT), "--max-fps", "120", "--log-file",
                    str(self.bus/"engine.log"), "--", self.bus.as_posix()],
                    cwd=PROJECT, stdin=subprocess.DEVNULL, stdout=self.log, stderr=subprocess.STDOUT,
                    creationflags=subprocess.CREATE_NO_WINDOW | subprocess.BELOW_NORMAL_PRIORITY_CLASS)
        try:
            hello = self.send("hello")
            check(hello["display"]=="headless" and hello["tree"]=="SceneTree" and
                  (hello["major"], hello["minor"]) == (4, 6), hello)
            return self
        except BaseException:
            self.stop()
            raise

    def send(self, op, **data):
        n = self.seq
        self.seq += 1
        deadline = monotonic() + (15 if op=="hello" else 8)
        save_json(self.bus/f"in{n}.json", dict(op=op, **data))
        result = self.bus/f"out{n}.json"
        # A published Windows reply can be visible before its handle is readable.
        # Wait for this exact reply, never resubmit a command or retry invalid JSON.
        while True:
            try:
                reply = read(result)
                break
            except (FileNotFoundError, PermissionError):
                if self.proc.poll() is not None or monotonic() > deadline:
                    raise RuntimeError(f"Godot unavailable on {op}. Inspect {self.bus}")
                sleep(.003)
        trace("host", process=self.bus.name, seq=n, op=op, reply=reply)
        return reply

    def stop(self):
        if self.proc.poll() is None:
            self.proc.terminate()
            self.proc.wait(timeout=5)
        self.log.close()

    def interrupt_processes(self, game):
        # Only the two disposable children created by this invocation.
        report["frames"][self.bus.name] = frames(self.send("timings")["frame_us"])
        children = (self.proc, game.process)
        check(all(p.poll() is None for p in children), "Unexpected exit before interruption")
        for child in children:
            child.kill()
        codes = [p.wait(timeout=5) for p in children]
        check(all(code != 0 for code in codes), "Expected two forced exits")
        self.interrupted = True
        report["forcedExitCodes"] = codes
        trace("forced_stop_before_receipt", exitCodes=codes)

    def __exit__(self, kind, *_):
        try:
            if kind is None:
                if not self.interrupted:
                    values = self.send("quit")["frame_us"]
                    check(self.proc.wait(timeout=5)==0, self.bus)
                    report["frames"][self.bus.name] = frames(values)
                for path in [self.bus/"stdout.txt", self.bus/"engine.log"]:
                    if path.exists():
                        log = path.read_text(encoding="utf-8", errors="replace")
                        check("SCRIPT ERROR:" not in log and "ERROR:" not in log, path)
        finally:
            self.stop()


def call(g, op, **data):
    try:
        result = g.call(op, **data)
    except ValueError as exc:
        trace("rejected", op=op, data=data, reason=str(exc))
        raise
    trace("sim", op=op, data=data, result=result)
    return result


def rejected(g, response):
    try:
        call(g,"respondExecution", **response)
    except ValueError as exc:
        return str(exc)
    raise RuntimeError("Expired response was accepted")


def current(g, actor="maker"):
    return call(g,"executionStatus",actorId=actor)


def loc(status):
    for name in ("place","siteId","site","location"):
        if name in status:
            return status[name]
    raise RuntimeError(("Missing current location",status))


def transfer(g, mode, unexecuted=False):
    old = current(g)
    new = switch(g,"maker",mode,unexecuted=unexecuted)
    check(new["executor"]==mode and new["revision"]==old["revision"]+1 and
          new.get("step")==old.get("step") and loc(old)==loc(new), (old,new))
    trace("transfer",old=old,new=new,unexecuted=unexecuted)
    return new


def advance(g, tick, branch="first"):
    s = current(g)
    page = call(g,"advanceAutonomy",until=tick,budget=32,batch=s["batch"]+1,
                sessionId=s["sessionId"],contextId=branch)
    return current(g),page


def identify(g):
    ids = {}
    for who in PEOPLE:
        binding = call(g,"resolveActor",hostKey="world/"+who)["identity"]
        check(binding["actorId"]==who, binding)
        ids[who] = who
    return ids


def stock(g, count=3, held=0):
    views = {t:call(g,"behaviorStatus",targetId=t) for t in ("crate","locker")}
    crates = {t:v["stock"] for t,v in views.items()}
    locker = (2,0)
    if args.active_peer:
        tick = views["locker"]["tick"]
        locker = (2,0) if tick < 7 else (2,1) if tick < 9 else (1,0)
        check(crates["locker"]["resourceId"]=="cell" and crates["crate"]["resourceId"]=="tile",crates)
    check([(s["units"],s["reserved"]) for s in crates.values()]==[(count,held),locker],crates)
    return crates


def recall(g):
    result = {who:call(g,"recall",actorId=who) for who in PEOPLE}
    for who,other in [PEOPLE, PEOPLE[::-1]]:
        seen = [r["eventId"] for r in result[who]]
        check(seen.count("private-"+who)==1 and ("private-"+other) not in seen, result)
    return result


def check_progress(g, success):
    levels = {a: next(v["level"] for v in call(g,"behaviorStatus",actorId=a)["levels"]
                      if v["needId"]=="progress") for a in PEOPLE}
    check(levels == {"maker": 100 if success else 0, "courier": 100}, levels)
    return levels


def seed(g):
    call(g,"defineNeed",needId="progress",capacity=100,decay=0)
    call(g,"defineResource",resourceId="tile",capacity=3)
    call(g,"defineAction",actionId="build",version=1,resourceId="tile",units=1,
         duration=5,effects=[dict(needId="progress",delta=100)])
    if args.active_peer:
        call(g,"defineNeed",needId="charge",capacity=100,decay=1)
        call(g,"defineResource",resourceId="cell",capacity=2)
        call(g,"defineAction",actionId="recharge",version=1,resourceId="cell",units=1,
             duration=2,effects=[dict(needId="charge",delta=28)])
    call(g,"supplyTarget",targetId="crate",resourceId="tile",revision=1,units=3)
    call(g,"supplyTarget",targetId="locker",resourceId="cell" if args.active_peer else "tile",revision=1,units=2)
    call(g,"setupAutonomy",execution="mixed",sites=[site("lane",["yard"]),
         site("yard",["lane"],["crate"]),site("depot",[],["locker"])])
    add_actor(g,"maker","mason","progress",0,home="lane")
    if args.active_peer:
        call(g,"bindActor",actorId="courier",hostKey="world/courier",kind="messenger",capabilities=["witness"])
        call(g,"addNeed",actorId="courier",needId="progress",level=100)
        call(g,"addNeed",actorId="courier",needId="charge",level=81)
        call(g,"enrollActor",actorId="courier",home="depot",threshold=75)
    else:
        add_actor(g,"courier","messenger","progress",100,home="depot")
    for who in PEOPLE:
        call(g,"observe",eventId="private-"+who,tick=0,text="Opening note for "+who,witnesses=[who])
    stock(g)
    recall(g)


def maker_slot(state):
    return next(k for k,v in state["bindings"].items() if v["actor"]=="maker")


def mount(scene,g,saved=None,*,timeline="first",token="",digest="",swap=False):
    key = maker_slot(saved) if saved else "7"
    if swap:
        key = "8" if key=="7" else "7"
    state = scene.send("mount",timeline=timeline,saved=saved or {},token=token,digest=digest,
                       maker_slot=key,**identify(g))
    check("blocked" not in state and state["mounted"] and len(state["bindings"])==2 and
          sorted(b["actor"] for b in state["bindings"].values())==sorted(PEOPLE) and maker_slot(state)==key,state)
    return state


def physical(state,placed=False,*,locker=None):
    if locker is None:
        locker = 1 if args.active_peer else 2
    check((state["crate"],state["locker"],state["wall"])==(3-int(placed),locker,int(placed)),state)
    check(state["courier"]==512 and state["maker"]==160,state)


def account(g,actor,target):
    status = current(g,actor)
    view = call(g,"behaviorStatus",actorId=actor,targetId=target)
    check(view["tick"]==status["tick"],view)
    return dict(status=status,levels={v["needId"]:v["level"] for v in view["levels"]},
                decision=view.get("lastDecision"),stock=view["stock"],recall=call(g,"recall",actorId=actor))


def overdue(scene,g,due):
    check(due["tick"]==due["step"]["dueTick"]==6 and due["waiting"] and due["executor"]=="host",due)
    maker = account(g,"maker","crate")
    courier = account(g,"courier","locker")
    check(maker["status"]==due and maker["levels"]=={"progress":0} and
          maker["decision"]["state"]=="pending" and maker["decision"]["intent"]["intentId"]==due["step"]["token"],maker)
    check(not courier["decision"] and not courier["status"].get("step") and
          courier["levels"]=={"progress":100,"charge":75} and
          [r["eventId"] for r in courier["recall"]]==["private-courier"],courier)
    stock(g,3,1)
    frozen = scene.send("inspect")
    physical(frozen,locker=2)
    check(frozen["phase"]=="paused" and frozen["tool"]<0 and not frozen["effect"],frozen)
    samples = [dict(maker=maker,courier=courier,scene=frozen)]
    for tick,charge,kinds in [(7,74,["act"]),(8,73,[]),(9,100,["completed","idle"])]:
        batch = due["batch"]+tick-6
        request = dict(until=tick,budget=32,batch=batch,sessionId=due["sessionId"],contextId="first")
        page = call(g,"advanceAutonomy",**request)
        events = page["events"]
        check(page["caughtUp"] and page["waiting"]==1 and page["tick"]==tick and page["batch"]==batch and
              [e["kind"] for e in events]==kinds and
              all((e["actorId"],e["tick"],e["siteId"])==("courier",tick,"depot") for e in events),page)
        held = account(g,"maker","crate")
        peer = account(g,"courier","locker")
        clock = dict(tick=tick,batch=batch)
        check(held==maker | {"status":due | clock},held)
        check(stock(g,3,1)=={"crate":held["stock"],"locker":peer["stock"]},peer)
        status = peer["status"]
        check(status["executor"]=="sim" and not status["waiting"] and not status.get("lastReceipt") and
              loc(status)=="depot" and status["tick"]==tick and status["batch"]==batch and
              status["turns"]>courier["status"]["turns"] and peer["levels"]=={"progress":100,"charge":charge},peer)
        if tick==7:
            step = events[0]["step"]
            check(step["purpose"]=="act" and step["actionId"]=="recharge" and step["targetId"]=="locker"
                  and step["dueTick"]==9 and step["token"]!=due["step"]["token"],step)
        decision = peer["decision"]
        check(decision["tick"]==7 and decision["intent"]["intentId"]==step["token"] and
              decision["intent"]["units"]==1,decision)
        if tick<9:
            check(status["step"]==step and decision["state"]=="pending" and not decision.get("outcome")
                  and peer["recall"]==courier["recall"],peer)
        else:
            check(events[0]["step"]==step and not status.get("step") and decision["state"]=="completed" and
                  decision["outcome"]==dict(actorId="courier",intentId=step["token"],tick=9,success=True),peer)
            check(peer["recall"][:-1]==courier["recall"],peer)
            memory = peer["recall"][-1]
            check(memory["eventId"]=="behavior/"+step["token"] and memory["tick"]==9 and
                  memory["site"]=="locker" and memory["subject"]=="recharge" and memory["kind"]=="behavior"
                  and "completed" in memory["text"] and memory not in held["recall"],memory)
        # Present exactly the committed stock on both deliveries of the same page.
        projections = []
        for attempt in range(2):
            if attempt:
                check(call(g,"advanceAutonomy",**request)==page,"Page retry changed the receipt")
            check(account(g,"maker","crate")==held and account(g,"courier","locker")==peer,"Retry changed accounts")
            view = scene.send("locker",stock=peer["stock"])
            check(view==frozen | {"frames":view["frames"],"locker":peer["stock"]["units"]},view)
            physical(view,locker=2 if tick<9 else 1)
            projections.append(view)
        samples.append(dict(page=page,maker=held,courier=peer,projections=projections))
    report["activePeer"] = samples
    return held["status"]


def verify_peer(g,host,scene_state):
    expected = host["activePeer"]
    peer = account(g,"courier","locker")
    status = expected["status"] | {"sessionId":peer["status"]["sessionId"]}
    check(peer==expected | {"status":status} and peer["stock"]["units"]==scene_state["locker"]==1,peer)
    private = peer["recall"][-1]["eventId"]
    check(all(r["eventId"]!=private for r in call(g,"recall",actorId="maker")),"Courier memory leaked")
    return peer


def unload(scene):
    state = scene.send("unload")
    check(state["old_nodes_freed"] and state["children"]==0 and not state["mounted"], state)


def recycle(scene,g,saved,old_cb,authority,count_reserved):
    check(old_cb["slot"]==maker_slot(saved) and not saved["effect"],saved)
    before = stock(g,3,count_reserved)
    witnesses = recall(g)
    unload(scene)
    fresh = mount(scene,g,saved,swap=True)
    check(fresh["scene"]!=saved["scene"] and fresh["bindings"][old_cb["slot"]]["actor"]=="courier"
          and not ({b["instance"] for b in fresh["bindings"].values()} &
                   {b["instance"] for b in saved["bindings"].values()}),fresh)
    for field in ("phase","viewer","maker","courier","gap","tool","crate","locker","wall","effect"):
        check(fresh[field]==saved[field],(field,saved,fresh))
    ignored = scene.send("callback",callback=old_cb,accept=True)
    check(not ignored["accepted"] and ignored["blocked"]=="actor" and
          ignored["actual"]==fresh["bindings"][old_cb["slot"]],ignored)
    for field in fresh.keys()-{"frames"}:
        check(ignored[field]==fresh[field],(field,fresh,ignored))
    check(current(g)==authority and stock(g,3,count_reserved)==before and recall(g)==witnesses,
          "A stale callback changed authority, reservations or memory")
    return fresh,ignored


def bind(scene,s,slot,timeline,digest):
    check(s["executor"]=="host" and s["actorId"]=="maker",s)
    cb = scene.send("bind",slot=slot,timeline=timeline,token=s["step"]["token"],digest=digest,
                    session=s["sessionId"],revision=s["revision"],waiting=s["waiting"])["callback"]
    check(cb["actor"]=="maker",cb)
    return cb


def boundary(label,g,slot,host):
    ticket = call(g,"beginSave")["ticket"]
    receipt = durable_receipt(g,ticket)
    folder = OUT/label
    archive_pair(folder,slot,host,receipt)
    pair = read(folder/"pair.json")
    check(pair["host"]==host and pair["payloadSha256"]==receipt["payloadSha256"],pair)
    checks = {name:sha(folder/name) for name in ("world.sim","pair.json")}
    report["pairs"][label] = checks
    trace("boundary",folder=label,marker=pair,checksums=checks)
    return pair


def reopen(label, name):
    folder = OUT/label
    for file,h in report["pairs"][label].items():
        check(sha(folder/file)==h,"Original save pair changed")
    pair = read(folder/"pair.json")
    slot = OUT/(name+".sim")
    check(not slot.exists(),slot)
    shutil.copyfile(folder/"world.sim",slot)
    space()
    return GameConnection(CONFIG,slot,args.dotnet,pair["payloadSha256"]),slot,pair


def validate_due(g,before):
    s = current(g)
    check(s["executor"]=="host" and s["waiting"] and loc(s)=="yard" and
          s["step"]==before["step"] and s["revision"]==before["revision"] and
          s["tick"]==before["tick"] and s["sessionId"]!=before["sessionId"],s)
    if args.active_peer:
        check(s==before | {"sessionId":s["sessionId"]},s)
    check(loc(current(g,"courier"))=="depot", "Peer has moved")
    stock(g,3,1)
    return s

def decide(scene,g,pair,path,success):
    initial = pair["host"]["due"]
    due = current(g)
    check(due["waiting"] and due["executor"]=="host" and due["step"]==initial["step"] and
          due["revision"]==initial["revision"],due)
    cb = bind(scene,due,maker_slot(pair["host"]["scene"]),path,pair["payloadSha256"])
    early = scene.send("callback",callback=cb,accept=True)
    check(not early["accepted"] and early["blocked"]=="not_ready" and not early["effect"],early)
    physical(early)
    ready = scene.send("resume")
    check(ready["phase"]=="ready" and ready["tool"]==0 and ready["samples"]>=8,ready)
    physical(ready)
    check(current(g)==due, "Authority changed while resuming")
    result = scene.send("callback",callback=cb,accept=success)
    check(result["accepted"] and result["effect"]["placed"]==success,result)
    physical(result,success)
    check(read(OUT/(path+"-effect.json"))==result["effect"],result)
    duplicate = scene.send("callback",callback=cb,accept=not success)
    check(not duplicate["accepted"] and duplicate["blocked"]=="settled",duplicate)
    physical(duplicate,success)
    stock(g,3,1)
    trace("physical_only",timeline=path,callback=cb,journal=result["effect"],stock_pending=True)
    return cb


def begin():
    slot = OUT/"initial.sim"
    with Scene("before") as scene:
        space()
        with GameConnection(CONFIG,slot,args.dotnet) as g:
            seed(g)
            peer_start = current(g,"courier")
            travelling, page = advance(g,0)
            check(travelling["executor"]=="sim" and loc(travelling)=="lane" and
                  "step" in travelling and not travelling["waiting"] and not travelling["step"].get("actionId"),travelling)
            distant = mount(scene,g)
            check(distant["gap"]>80 and distant["bindings"]["7"]["actor"]=="maker",distant)
            near = scene.send("approach")
            check(near["gap"]<=64 and near["samples"]>5 and 0<near["maker"]<160 and
                  current(g)["step"]==travelling["step"],near)
            movement = transfer(g,"host")
            check(not movement["waiting"] and movement["step"]["destination"]=="yard",movement)
            travel_cb = bind(scene,movement,maker_slot(near),"first","crossing")
            partial = scene.send("depart",callback=travel_cb)
            check(partial["phase"]=="crossing" and partial["samples"]>5 and
                  near["maker"]<partial["maker"]==80 and partial["gap"]<=64,partial)
            stopped = scene.send("interrupt")
            check(stopped["phase"]=="travel_paused" and stopped["maker"]==80 and
                  stopped["wall"]==0 and current(g)==movement,stopped)
            late = scene.send("arrive",callback=travel_cb)
            check(late.get("blocked")=="travel_owner" and late["maker"]==80 and current(g)==movement,late)
            in_transit,blocked = recycle(scene,g,stopped,travel_cb,movement,0)
            new_cb = bind(scene,movement,maker_slot(in_transit),"first","crossing")
            check(new_cb["slot"]!=travel_cb["slot"] and new_cb["token"]==travel_cb["token"] and
                  new_cb["revision"]==travel_cb["revision"] and current(g)==movement,new_cb)
            end = scene.send("arrive",callback=new_cb)
            check(end["phase"]=="at_yard" and end["samples"]>5 and current(g)==movement,end)
            physical(end,locker=2)
            at_door,_ = advance(g,1)
            check(at_door["waiting"] and at_door["step"]==movement["step"],at_door)
            arrived = call(g,"respondExecution",**respond(at_door,True))
            check(arrived["kind"]=="arrived" and loc(current(g))=="yard",arrived)
            report["travel"] = dict(before=movement,paused=stopped,restored=in_transit,
                originalCallback=travel_cb,stale=blocked,rebound=new_cb,arrival=end,receipt=arrived)
            for tick in (1,2,3):
                job,_ = advance(g,tick)
                if job.get("step"):
                    break
            check(job["step"].get("actionId")=="build" and not job["waiting"],job)
            stock(g,3,1)
            initial_cb = bind(scene,job,maker_slot(end),"first","not-committed")
            animation = scene.send("start")
            check(animation["phase"]=="working" and animation["samples"]>=8,animation)
            paused = scene.send("interrupt")
            physical(paused,locker=2)
            check(paused["phase"]=="paused" and paused["tool"]<0,paused)
            unchanged = transfer(g,"sim",unexecuted=True)
            check(unchanged["step"]==job["step"],unchanged)
            late = scene.send("callback",callback=initial_cb,accept=True)
            check(not late["accepted"] and late["blocked"]=="task" and not late["effect"],late)
            check(current(g)==unchanged and not (OUT/"first-effect.json").exists(),late)
            physical(late,locker=2)
            stock(g,3,1)
            fresh,ignored = recycle(scene,g,paused,initial_cb,unchanged,1)
            check(maker_slot(fresh)==maker_slot(distant) and maker_slot(fresh)!=maker_slot(end),fresh)
            physical(ignored,locker=2)
            live = transfer(g,"host")
            for target in range(live["tick"]+1, live["tick"]+10):
                due,_ = advance(g,target)
                if due["waiting"]:
                    break
            check(due["waiting"] and due["step"]==job["step"],due)
            expired = respond(job,True)
            rejection = rejected(g,expired)
            check(current(g)==due,"Old revision changed authority")
            if args.active_peer:
                due = overdue(scene,g,due)
            capture = scene.send("inspect")
            physical(capture)
            check(capture["phase"]=="paused" and not capture["effect"],capture)
            report["interruption"] = dict(initial=travelling,near=near,arrival=arrived,
                job=job,paused=paused,oldCallback=ignored,oldRevisionError=rejection,resumed=due)
            peer = current(g,"courier")
            check(peer["turns"]>peer_start["turns"] and peer["tick"]==due["tick"] and
                  loc(peer)=="depot" and peer["executor"]=="sim",peer)
            report["peer"] = dict(before=peer_start, after=peer)
            check_progress(g,False)
            host = dict(timeline="first",due=due,scene=capture,
                        recall=recall(g),stock=stock(g,3,1),peer=current(g,"courier"))
            if args.active_peer:
                host["activePeer"] = report["activePeer"][-1]["courier"]
                verify_peer(g,host,capture)
            pair = boundary("pivot",g,slot,host)
            cb = decide(scene,g,pair,"first",True)
            stale = respond(due,True)
            check_progress(g,False)
            scene.interrupt_processes(g)
    return cb,stale


def settle(path,success,old_cb,stale):
    with Scene("recover-"+path) as scene:
        game,slot,pair = reopen("pivot",path+"-live")
        with game as g:
            host = pair["host"]
            initial = host["due"]
            due = validate_due(g,initial)
            check(recall(g)==host["recall"] and stock(g,3,1)==host["stock"],"Wrong boundary")
            if success:
                for token,digest in (("other",pair["payloadSha256"]),(due["step"]["token"],"other")):
                    mismatch = scene.send("mount",timeline=path,saved=host["scene"],token=token,digest=digest,
                                          maker_slot=maker_slot(host["scene"]),**identify(g))
                    check(mismatch.get("blocked")=="journal" and not mismatch["mounted"],mismatch)
                    check(current(g)==due and stock(g,3,1)==host["stock"],"Invalid journal applied")
            state = mount(scene,g,host["scene"],timeline=path,token=due["step"]["token"],digest=pair["payloadSha256"])
            physical(state,success)
            if args.active_peer:
                verify_peer(g,host,state)
            ignored = scene.send("callback",callback=old_cb,accept=True)
            check(not ignored["accepted"] and ignored["blocked"] in ("instance","generation"),ignored)
            physical(ignored,success)
            stale_error = rejected(g,stale)
            check(validate_due(g,initial)==due,"Discarded session mutated work")
            check(recall(g)==host["recall"],"Stale session added recall")
            if success:
                check(state["effect"]==read(OUT/"first-effect.json") and state["effect"]["placed"],state)
            else:
                check(not state["effect"] and state["phase"]=="paused",state)
                decide(scene,g,pair,path,False)
            result = scene.send("inspect")
            entry = result["effect"]
            check(entry["placed"]==success and entry["timeline"]==path and entry["actor"]=="maker" and
                  entry["token"]==due["step"]["token"] and entry["digest"]==pair["payloadSha256"],entry)
            physical(result,success)
            response = respond(due,entry["placed"])
            final = call(g,"respondExecution",**response)
            expected = "completed" if success else "declined"
            check(final["kind"]==expected and final["actorId"]=="maker",final)
            levels = check_progress(g,success)
            completed = stock(g,3-int(success),0)
            personal = recall(g)
            memories = [r for r in personal["maker"] if r["eventId"]=="behavior/"+due["step"]["token"]]
            check(len(memories)==1 and expected in memories[0]["text"],personal)
            check(call(g,"respondExecution",**response)==final,"Receipt retry mismatch")
            rejected(g,response | {"success":not success})
            check(stock(g,3-int(success))==completed and recall(g)==personal,"Replay changed state")
            check(personal["courier"]==host["recall"]["courier"],"Bystander learned private action")
            seen = "wall-built" if success else "wall-refused"
            check(abs(result["maker"]-160)<1 and abs(result["courier"]-160)>80,"Unexpected witnesses")
            call(g,"observe",eventId=seen,text="I set the tile." if success else "I left the tile in the crate.",
                 tick=due["tick"],witnesses=["maker"])
            released = transfer(g,"sim")
            check(loc(released)=="yard" and not released.get("step"),released)
            peer = current(g,"courier")
            check(loc(peer)=="depot" and not peer.get("step"),peer)
            journals = recall(g)
            ids = [r["eventId"] for r in journals["maker"]]
            check(ids.count(seen)==1 and ("wall-refused" if success else "wall-built") not in ids and
                  journals["courier"]==host["recall"]["courier"],journals)
            state = dict(timeline=path,scene=result,stock=completed,recall=journals,levels=levels,
                        travel={a:loc(current(g,a)) for a in PEOPLE},outcome=final,
                        payloadBefore=pair["payloadSha256"],journalSha=sha(OUT/(path+"-effect.json")))
            if args.active_peer:
                state["activePeer"] = verify_peer(g,host,result)
            boundary(path+"-settled",g,slot,state)
            report["branches"][path]=dict(state=state,oldSessionError=stale_error)
            unload(scene)


def verify(path,success):
    with Scene("verify-"+path) as scene:
        game,_,pair = reopen(path+"-settled",path+"-verify")
        with game as g:
            host = pair["host"]
            effect = host["scene"]["effect"]
            check(sha(OUT/(path+"-effect.json"))==host["journalSha"],"Effect changed")
            after = mount(scene,g,host["scene"],timeline=path,token=effect["token"],digest=host["payloadBefore"])
            physical(after,success)
            check(check_progress(g,success)==host["levels"], "Progress drift")
            check(after["effect"]==effect and recall(g)==host["recall"] and
                  stock(g,3-int(success))==host["stock"],"Restoration mismatch")
            if args.active_peer:
                verify_peer(g,host,after)
            for a in PEOPLE:
                s = current(g,a)
                check(loc(s)==host["travel"][a] and s["executor"]=="sim" and not s.get("step"),s)
            # New work gets a distinct context on each fork. Archive remains immutable.
            s,page = advance(g,current(g)["tick"]+1,path)
            report["branches"][path]["next"]=dict(status=s,events=page["events"])
            unload(scene)


def run():
    global OUT, PROJECT, CONFIG, report, GameConnection, switch, respond, archive_pair, durable_receipt, site, add_actor
    OUT = Path(tempfile.mkdtemp(prefix="godot26-",dir=args.scratch)).resolve()
    print("Adapter evidence",OUT,flush=True)
    args.godot = args.godot.resolve(strict=True)
    args.starter = args.starter.resolve(strict=True)
    check(sha(args.godot)==GODOT_SHA256,"Unexpected Godot executable")
    space()
    PROJECT = OUT/"project"
    PROJECT.mkdir()
    for name in SOURCE[1:]:
        shutil.copyfile(HOME/name,PROJECT/name)
    for k in ["APPDATA","LOCALAPPDATA","TEMP","TMP","DOTNET_CLI_HOME","XDG_CONFIG_HOME","XDG_DATA_HOME","XDG_CACHE_HOME"]:
        d = OUT/k
        d.mkdir()
        os.environ[k]=str(d)
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1",PYTHONDONTWRITEBYTECODE="1")
    pkg = OUT/"package"
    with args.starter.open("rb") as stream:
        starter_sha = hashlib.file_digest(stream,"sha256").hexdigest().upper()
        check(starter_sha==args.sha256.upper(),"Unexpected starter bytes")
        stream.seek(0)
        with ZipFile(stream) as z:
            z.extractall(pkg)
    sys.path.insert(0,str(pkg))
    from client import GameConnection
    from handoff import switch,respond
    from paired_save import archive_pair,durable_receipt
    from autonomy import MANIFEST,site,add_actor
    CONFIG = OUT/"host.json"
    save_json(CONFIG,MANIFEST | {"world":"godot-site-26"})
    report = dict(adapter="District 3" if args.active_peer else "District 2",
                  starter=starter_sha,godot=GODOT_SHA256,source={f:sha(HOME/f) for f in SOURCE},
                  frames={},pairs={},branches={},scope="Godot SceneTree in headless mode, elapsed process-frame intervals only")
    cb,stale = begin()
    settle("first",True,cb,stale)
    verify("first",True)
    settle("alternate",False,cb,stale)
    verify("alternate",False)
    check(sha(OUT/"first-effect.json")==report["branches"]["first"]["state"]["journalSha"],"Original journal changed")
    for generation,files in report["pairs"].items():
        for name,digest in files.items():
            check(sha(OUT/generation/name)==digest,"Paired checkpoint changed")
    check(report["branches"]["first"]["state"]["outcome"]["kind"]!=
          report["branches"]["alternate"]["state"]["outcome"]["kind"],"Branches converged unexpectedly")
    report["elapsed"]=round(monotonic()-START,3)
    save_json(OUT/"report.json",report)
    print("PASS headless Godot approach, interruption, recycled handle, stale callbacks, recovery and rewind")
    print("Godot headless frame intervals",report["frames"])
    print("Saved report",OUT/"report.json")


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot",type=Path,required=True)
    parser.add_argument("--active-peer",action="store_true",help="Let the simulated courier recharge during the overdue build")
    parser.add_argument("--starter",type=Path,required=True)
    parser.add_argument("--sha256",default=EXPECTED,help="Expected SHA-256 of the frozen starter")
    parser.add_argument("--dotnet",default="dotnet")
    parser.add_argument("--scratch",type=Path,default=Path(tempfile.gettempdir()))
    args = parser.parse_args()
    run()
