#!/usr/bin/env python3
"""
RWMind Live Chronicler — the 24/7 stream narrator.

Watches the colony's event stream (RWMind_events.jsonl). Whenever enough new moments
accumulate, it narrates them as the NEXT chapter of an ongoing story — feeding the
previous chapter back so the narrative flows and never repeats. It writes:
  * chronicle_latest.txt  — the newest chapter only (point an OBS text source here)
  * chronicle_full.txt    — the whole running chronicle, appended forever

It invents nothing: it narrates only what the colonists actually thought and did.

Usage:
  python3 chronicle_live.py --once            # narrate one chapter from the latest moments and exit
  python3 chronicle_live.py --catchup         # start by narrating the existing backlog, then live
  python3 chronicle_live.py                    # live: narrate each new batch as it arrives
Options:
  --batch N    moments per chapter   (default 18)
  --poll S     seconds between checks (default 20)
"""
import json, os, sys, time, urllib.request

HERE     = os.path.dirname(os.path.abspath(__file__))
EVENTS   = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_events.jsonl")
KEYFILE  = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_deepseek_key.txt")
LATEST   = os.path.join(HERE, "chronicle_latest.txt")
FULL     = os.path.join(HERE, "chronicle_full.txt")
MODEL    = "deepseek-v4-pro"
ENDPOINT = "https://api.deepseek.com/chat/completions"

def load_key():
    if os.path.exists(KEYFILE):
        k = open(KEYFILE).read().strip()
        if k:
            return k
    return os.environ.get("DEEPSEEK_API", "").strip()

def read_all_events():
    rows = []
    if not os.path.exists(EVENTS):
        return rows
    with open(EVENTS) as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                rows.append(json.loads(line))
            except ValueError:
                pass
    return rows

def ticks_to_clock(tick):
    return "Day {}, {:02d}:00".format(tick // 60000, (tick % 60000) // 2500)

def digest(events):
    out = []
    for e in events:
        agent = e.get("agent", "?")
        p = e.get("payload", {}) or {}
        ev = e.get("event")
        clock = ticks_to_clock(e.get("tick", 0))
        if ev == "decide":
            th = (p.get("thought") or "").strip()
            ac = (p.get("action") or "none").strip()
            seg = '[{}] {}: "{}"'.format(clock, agent, th)
            if ac and ac.lower() != "none":
                seg += "  (acts: {})".format(ac)
            out.append(seg)
        elif ev == "steward":
            plan = (p.get("plan") or "").strip()
            did = (p.get("did") or "").strip()
            out.append('[{}] LEADER {} resolves: "{}"  [orders: {}]'.format(clock, agent, plan, did or "—"))
    return "\n".join(out)

SYSTEM = (
    "You are the CHRONICLER of a living AI colony watched 24/7. You weave the colonists' real "
    "thoughts and actions into a flowing, gripping story — a nature documentary crossed with a "
    "character drama. Continue seamlessly from the story-so-far without repeating it. Find the "
    "threads: bonds, suffering, leadership, what the colony is becoming. Vivid but HONEST — narrate "
    "ONLY what THIS chapter's log shows; invent no events. Present tense. Name the colonists. "
    "120-200 words. Do not add a title or headers — just the prose."
)

def narrate(chapter_digest, story_so_far, key):
    user = ""
    if story_so_far:
        user += "STORY SO FAR (do not repeat — continue from here):\n" + story_so_far + "\n\n"
    user += "THIS CHAPTER's new moments, in order:\n\n" + chapter_digest + "\n\nNarrate this chapter."
    body = json.dumps({
        "model": MODEL,
        "messages": [{"role": "system", "content": SYSTEM}, {"role": "user", "content": user}],
        "max_tokens": 2200,   # reasoning model: leave room for reasoning_content before content
        "temperature": 0.8,
    }).encode()
    # Reasoning model: occasionally the hidden reasoning consumes the whole budget and `content`
    # comes back empty. A 24/7 narrator must survive that — retry once with a bigger ceiling.
    for max_toks in (2200, 3600):
        b = json.loads(body.decode()); b["max_tokens"] = max_toks
        req = urllib.request.Request(ENDPOINT, data=json.dumps(b).encode(), headers={
            "Content-Type": "application/json", "Authorization": "Bearer " + key,
        })
        with urllib.request.urlopen(req, timeout=120) as r:
            d = json.loads(r.read())
        out = (d["choices"][0]["message"].get("content") or "").strip()
        if out:
            return out
    return ""

def tail_summary(text, words=90):
    w = text.split()
    return " ".join(w[-words:]) if len(w) > words else text

def emit(chapter, events):
    span = ""
    if events:
        span = "{}  →  {}".format(ticks_to_clock(events[0].get("tick", 0)),
                                  ticks_to_clock(events[-1].get("tick", 0)))
    open(LATEST, "w").write(chapter + "\n")
    with open(FULL, "a") as f:
        f.write(("\n\n— " + span + " —\n") if span else "\n\n")
        f.write(chapter + "\n")
    print("[" + span + "]")
    print(chapter)
    print()

def main():
    args = sys.argv[1:]
    once = "--once" in args
    catchup = "--catchup" in args
    def opt(name, default):
        return int(args[args.index(name) + 1]) if name in args else default
    batch = opt("--batch", 18)
    poll = opt("--poll", 20)

    key = load_key()
    if not key:
        sys.stderr.write("ERROR: no DeepSeek key.\n"); sys.exit(1)

    events = read_all_events()
    story = ""
    # cursor = index of first not-yet-narrated event
    cursor = 0 if (once or catchup) else max(0, len(events) - batch)
    if once:
        cursor = max(0, len(events) - batch)

    while True:
        events = read_all_events()
        new = events[cursor:]
        if len(new) >= batch or (once and new):
            chapter_events = new[:batch] if not once else new[-batch:]
            chap = narrate(digest(chapter_events), tail_summary(story) if story else "", key)
            if chap:
                emit(chap, chapter_events)
                story = (story + "\n\n" + chap).strip()
                cursor += len(chapter_events)
            if once:
                return
        elif once:
            sys.stderr.write("Not enough events to narrate.\n"); return
        time.sleep(poll)

if __name__ == "__main__":
    main()
