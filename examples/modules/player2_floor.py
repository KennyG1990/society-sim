"""Opt-in, serial Player2 desktop benchmark transport. The meter belongs to the test operator."""
import json
import os
from contextlib import contextmanager
from pathlib import Path
from time import time
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler, Request

BASE = "http://127.0.0.1:4315/v1"
MODEL = "openai/gpt-oss-120b"
DAY = 86400
BUDGET = 1000


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def exchange(path, body=None):
    headers = {"Content-Type": "application/json"}
    if key := os.environ.get("SOCIETYSIM_PLAYER2_GAME_KEY"):
        headers["player2-game-key"] = key
    req = Request(BASE + path, data=None if body is None else json.dumps(body).encode(), headers=headers)
    with build_opener(ProxyHandler({}), NoRedirect()).open(req, timeout=48) as response:
        data = response.read(1024 * 1024 + 1)
        if len(data) > 1024 * 1024:
            raise ValueError("Response exceeded one MiB.")
        return json.loads(data)


def balance():
    value = exchange("/joules")["joules"]
    if type(value) not in (int, float) or not 0 <= value < 10**12:
        raise ValueError("Invalid Joules balance.")
    return value


@contextmanager
def locked(ledger):
    path = Path(str(ledger) + ".lock")
    with path.open("a+b") as lock:
        lock.seek(0, 2)
        if lock.tell() == 0:
            lock.write(b"0")
            lock.flush()
        lock.seek(0)
        if os.name == "nt":
            import msvcrt
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


def persist(path, state):
    pending = path.with_suffix(path.suffix + ".tmp")
    with pending.open("w", encoding="utf-8") as writer:
        json.dump(state, writer)
        writer.flush()
        os.fsync(writer.fileno())
    os.replace(pending, path)


def debit(state, before, after, now):
    cost = max(0, before - after)
    state["entries"].append({"at": now, "joules": cost})
    state["lastRead"] = {"at": now, "balance": after}
    if sum(row["joules"] for row in state["entries"] if row["at"] > now - DAY) >= BUDGET:
        state["pausedUntil"] = now + DAY
    return cost


def settle(state, after, now):
    return debit(state, state.pop("pending")["before"], after, now)


def metered(ledger, operation):
    with locked(ledger):
        now = time()
        state = json.loads(ledger.read_text()) if ledger.exists() else {"entries": [], "pausedUntil": 0}
        if state["pausedUntil"] > now:
            raise RuntimeError("Player2 24-hour budget hold is active.")
        state["entries"] = [x for x in state["entries"] if x["at"] > now - DAY]
        before = balance()
        if "pending" in state:
            settle(state, before, now)
            persist(ledger, state)
        elif (previous := state.get("lastRead")) and previous["at"] > now - DAY and previous["balance"] > before:
            # Delayed charges and concurrent account use are indistinguishable. Count the drop conservatively.
            debit(state, previous["balance"], before, now)
            persist(ledger, state)
        if before <= 0 or state["pausedUntil"] > now:
            raise RuntimeError("Player2 wallet or rolling budget hold prevents a call.")
        state["pending"] = {"before": before, "at": now}
        persist(ledger, state)
        try:
            result = operation()
        finally:
            after = balance()
            cost = settle(state, after, time())
            persist(ledger, state)
        return result, cost


def hosted(messages, ledger, json_mode=True):
    def send():
        body = {"model": MODEL, "messages": messages, "temperature": 0, "max_tokens": 350, "stream": False}
        if json_mode:
            body["response_format"] = {"type": "json_object"}
        return exchange("/chat/completions", body)
    reply, cost = metered(ledger, send)
    # Retain only the public final answer.
    content = reply["choices"][0]["message"].get("content")
    usage = reply.get("usage") or {}
    return dict(model=reply.get("model"), content=content if isinstance(content, str) else "",
                finish=reply["choices"][0].get("finish_reason"), walletDrop=cost,
                inputTokens=usage.get("prompt_tokens"), outputTokens=usage.get("completion_tokens"))
