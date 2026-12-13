extends Node

# One live SceneTree. Every command and reply is an atomic, single-writer file.
const DISTRICT = preload("res://district.tscn")
var bus: String
var idx := 0
var district: Node2D
var generation := 0
var bindings := {}
var pending := {}
var deadline: int
var previous := 0
var frame_us: Array[int] = []
var motion := ""
var steps := 0
var phase := "off"
var timeline := ""
var token := ""
var digest := ""
var journal := {}

func _ready() -> void:
    bus = OS.get_cmdline_user_args()[0]
    deadline = Time.get_ticks_msec() + 50000
    if DisplayServer.get_name() != "headless":
        get_tree().quit(2)

func node_at(path: String) -> Node2D:
    return district.get_node(NodePath(path)) as Node2D

func publish(path: String, item: Dictionary) -> void:
    var f := FileAccess.open(path + ".pending", FileAccess.WRITE)
    assert(f != null)
    f.store_string(JSON.stringify(item))
    f.flush()
    f.close()
    var result := DirAccess.rename_absolute(path + ".pending", path)
    assert(result == OK)

func snapshot() -> Dictionary:
    if not is_instance_valid(district):
        return {"mounted": false}
    return {"mounted": district.is_inside_tree(), "bindings": bindings,
        "scene": str(district.get_instance_id()), "phase": phase,
        "viewer": node_at("Viewer").global_position.x,
        "maker": node_at("Maker").global_position.x,
        "courier": node_at("Courier").global_position.x,
        "gap": node_at("Viewer").global_position.distance_to(node_at("Maker").global_position),
        "tool": node_at("Maker/Trowel").position.y,
        "crate": node_at("Crate").get_child_count(), "locker": node_at("Locker").get_child_count(),
        "wall": node_at("Wall").get_child_count(), "effect": journal}

func reply(extra: Dictionary = {}) -> void:
    var data := snapshot()
    data.merge(extra, true)
    data["frames"] = Engine.get_process_frames()
    publish(bus.path_join("out%d.json" % idx), data)
    idx += 1

func attach_actor(path: String, slot: String, actor: String) -> void:
    var n := node_at(path)
    n.set_meta("stable_actor", actor)
    bindings[slot] = {"actor": actor, "instance": str(n.get_instance_id()),
        "generation": "%s-%d" % [bus.get_file(), generation], "slot": slot}

func effect_path() -> String:
    return bus.get_base_dir().path_join(timeline + "-effect.json")

func project_locker(units: int) -> bool:
    # Units include reservations. Only a committed debit changes this scene.
    var locker := node_at("Locker")
    if units < 1 or units > 2 or node_at("Courier").global_position != locker.global_position:
        return false
    if units == 1 and locker.get_child_count() == 2:
        node_at("Locker/Spare1").free()
    return locker.get_child_count() == units

func project_effect() -> void:
    # The committed file is the authoritative wall state. Project it at most once per instance.
    if journal["placed"] and node_at("Wall").get_child_count() == 0:
        var tile := node_at("Crate/Tile1")
        tile.reparent(node_at("Wall"), false)
        tile.position = Vector2.ZERO
    node_at("Maker/Trowel").position = Vector2.ZERO
    phase = "settled"

func mount_scene(c: Dictionary) -> void:
    assert(not is_instance_valid(district))
    generation += 1
    timeline = c["timeline"]
    token = c["token"]
    digest = c["digest"]
    district = DISTRICT.instantiate() as Node2D
    add_child(district)
    bindings = {}
    pending = {}
    journal = {}
    var previous_scene: Dictionary = c["saved"]
    var returning := not previous_scene.is_empty()
    var maker_slot: String = c["maker_slot"]
    attach_actor("Maker", maker_slot, c["maker"])
    attach_actor("Courier", "7" if maker_slot == "8" else "8", c["courier"])
    phase = "distant"
    if returning:
        node_at("Maker").position.x = previous_scene["maker"]
        node_at("Viewer").position.x = previous_scene["viewer"]
        node_at("Courier").position.x = previous_scene["courier"]
        node_at("Maker/Trowel").position.y = previous_scene["tool"]
        phase = previous_scene["phase"]
        if previous_scene["locker"] != 2 and not project_locker(int(previous_scene["locker"])):
            district.free()
            bindings = {}
            reply({"blocked": "locker"})
            return
    if FileAccess.file_exists(effect_path()):
        var saved: Variant = JSON.parse_string(FileAccess.get_file_as_string(effect_path()))
        if not saved is Dictionary or saved.get("timeline") != timeline or saved.get("digest") != digest or \
                saved.get("token") != token or saved.get("actor") != c["maker"] or \
                saved.get("site") != "yard" or typeof(saved.get("placed")) != TYPE_BOOL:
            district.free()
            bindings = {}
            pending = {}
            reply({"blocked": "journal"})
            return
        journal = saved
        project_effect()
    reply()

func unload_scene() -> void:
    var running := district
    var old_maker := node_at("Maker")
    var old_peer := node_at("Courier")
    remove_child(running)
    running.free()
    bindings = {}
    pending = {}
    var gone := not is_instance_valid(running) and not is_instance_valid(old_maker) and not is_instance_valid(old_peer)
    reply({"old_nodes_freed": gone, "children": get_child_count()})

func deliver(c: Dictionary) -> void:
    var cb: Dictionary = c["callback"]
    var key: String = cb["slot"]
    var occupant: Dictionary = bindings.get(key, {})
    for field in ["actor", "instance", "generation"]:
        if occupant.get(field) != cb[field]:
            reply({"accepted": false, "blocked": field, "actual": occupant})
            return
    var live := instance_from_id(int(occupant["instance"])) as Node2D
    if live == null or live != node_at("Maker") or live.get_meta("stable_actor") != cb["actor"]:
        reply({"accepted": false, "blocked": "node"})
        return
    if pending != cb or token != cb["token"] or timeline != cb["timeline"] or digest != cb["digest"]:
        reply({"accepted": false, "blocked": "task"})
        return
    if not journal.is_empty() or FileAccess.file_exists(effect_path()):
        reply({"accepted": false, "blocked": "settled"})
        return
    if phase != "ready" or not cb["waiting"] or live.global_position != node_at("Wall").global_position:
        reply({"accepted": false, "blocked": "not_ready"})
        return
    if node_at("Crate").get_child_count() != 3 or node_at("Wall").get_child_count() != 0:
        reply({"accepted": false, "blocked": "stock"})
        return
    journal = {"actor": cb["actor"], "token": token, "timeline": timeline, "digest": digest,
        "placed": c["accept"], "source": cb["instance"], "site": "yard"}
    publish(effect_path(), journal)
    project_effect()
    reply({"accepted": true})

func animate() -> void:
    steps += 1
    var maker := node_at("Maker")
    var player := node_at("Viewer")
    if motion == "approach":
        maker.position.x += 2.0
        player.position.x += 10.0
        if player.global_position.distance_to(maker.global_position) > 64.0:
            return
        phase = "near"
    elif motion == "depart":
        maker.position = maker.position.move_toward(node_at("Wall").position, 4.0)
        player.position = player.position.move_toward(maker.position, 4.0)
        if maker.position.x < 80.0:
            return
        phase = "crossing"
    elif motion == "arrive":
        maker.position = maker.position.move_toward(node_at("Wall").position, 6.0)
        player.position = player.position.move_toward(maker.position, 6.0)
        if maker.position != node_at("Wall").position:
            return
        phase = "at_yard"
    elif motion == "start":
        node_at("Maker/Trowel").position.y -= 2.0
        if steps < 8:
            return
        phase = "working"
    elif motion == "resume":
        node_at("Maker/Trowel").position.y += 2.0
        if steps < 8:
            return
        phase = "ready"
    var done := motion
    motion = ""
    reply({"movement": done, "samples": steps})

func _process(_delta: float) -> void:
    var now := Time.get_ticks_usec()
    if previous != 0:
        frame_us.append(now - previous)
    previous = now
    if Time.get_ticks_msec() > deadline:
        get_tree().quit(3)
        return
    if motion != "":
        animate()
        return
    var path := bus.path_join("in%d.json" % idx)
    if not FileAccess.file_exists(path):
        return
    var c: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(path))
    match c["op"]:
        "hello":
            var version := Engine.get_version_info()
            reply({"version": version["string"], "major": version["major"], "minor": version["minor"],
                "display": DisplayServer.get_name(), "tree": get_tree().get_class()})
        "mount":
            mount_scene(c)
        "unload":
            unload_scene()
        "depart", "arrive":
            var request: Dictionary = c["callback"]
            var expected_phase := "near" if c["op"] == "depart" else "travel_paused"
            if phase != expected_phase or pending != request or request["actor"] != "maker" or request["waiting"]:
                reply({"blocked": "travel_owner"})
                return
            steps = 0
            motion = c["op"]
        "approach", "start", "resume":
            steps = 0
            motion = c["op"]
        "bind":
            token = c["token"]
            digest = c["digest"]
            pending = bindings[c["slot"]].duplicate()
            for field in ["timeline","token","digest","session","revision","waiting"]:
                pending[field] = c[field]
            reply({"callback": pending})
        "interrupt":
            if phase != "working" and phase != "crossing":
                reply({"blocked": "no_active_step"})
                return
            phase = "paused" if phase == "working" else "travel_paused"
            pending = {}
            reply()
        "callback":
            deliver(c)
        "locker":
            var stock: Dictionary = c["stock"]
            if phase != "paused" or not journal.is_empty() or stock["targetId"] != "locker" or \
                    stock["resourceId"] != "cell" or not project_locker(int(stock["units"])):
                reply({"blocked": "locker"})
                return
            reply()
        "inspect":
            reply()
        "timings":
            reply({"frame_us": frame_us})
        "quit":
            reply({"frame_us": frame_us})
            get_tree().quit()
        _:
            get_tree().quit(4)
