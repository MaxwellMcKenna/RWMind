#!/usr/bin/env python3
"""
RWMind Chronicler — the SHOW layer of the AI-colony livestream.

The minds + the sim produce TRUTH (real thoughts, real actions, real survival).
The Chronicler turns that raw event stream into flowing, watchable narration — the
running story a 24/7 audience follows. It invents nothing: it narrates only what the
colonists actually thought and did, read straight from RWMind_events.jsonl.

Usage:  python3 chronicle.py [N]      # narrate the last N events (default 25)
"""
import json, os, sys, urllib.request

EVENTS  = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_events.jsonl")
KEYFILE = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_deepseek_key.txt")
MODEL    = "deepseek-v4-pro"
ENDPOINT = "https://api.deepseek.com/chat/completions"

def load_key():
    # Read the key the same way the mod does. Never printed or logged.
    if os.path.exists(KEYFILE):
        k = open(KEYFILE).read().strip()
        if k:
            return k
    return os.environ.get("DEEPSEEK_API", "").strip()

def load_events(path, window):
    rows = []
    with open(path) as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                rows.append(json.loads(line))
            except ValueError:
                pass
    return rows[-window:] if window else rows

def ticks_to_clock(tick):
    # RimWorld time: 60000 ticks/day, 2500 ticks/hour.
    return "Day {}, {:02d}:00".format(tick // 60000, (tick % 60000) // 2500)

def build_digest(events):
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
    "You are the CHRONICLER of a living AI colony that people watch 24/7. You take the real "
    "inner thoughts and actions of the colonists and weave them into a flowing, gripping story "
    "— a nature documentary crossed with a character drama. Find the threads: who is bonding, "
    "who is suffering, who is leading, what the colony is becoming. Vivid but HONEST — narrate "
    "ONLY what the log shows; invent no events that aren't there. Present tense. Name the "
    "colonists. 150-220 words."
)

def narrate(digest, key):
    body = json.dumps({
        "model": MODEL,
        "messages": [
            {"role": "system", "content": SYSTEM},
            {"role": "user", "content": "The colony's recent moments, in order:\n\n" + digest +
             "\n\nNarrate this stretch for the live audience."},
        ],
        "max_tokens": 2200,   # deepseek-v4-pro is a REASONING model: leave room for reasoning_content
        "temperature": 0.8,    # BEFORE the visible narration, or content comes back empty.
    }).encode()
    req = urllib.request.Request(ENDPOINT, data=body, headers={
        "Content-Type": "application/json",
        "Authorization": "Bearer " + key,
    })
    with urllib.request.urlopen(req, timeout=90) as r:
        data = json.loads(r.read())
    return data["choices"][0]["message"]["content"].strip()

def main():
    window = int(sys.argv[1]) if len(sys.argv) > 1 else 25
    key = load_key()
    if not key:
        sys.stderr.write("ERROR: no DeepSeek key (RWMind_deepseek_key.txt / $DEEPSEEK_API).\n")
        sys.exit(1)
    events = load_events(EVENTS, window)
    if not events:
        sys.stderr.write("No events found at {}\n".format(EVENTS))
        sys.exit(1)
    digest = build_digest(events)
    print("=" * 72)
    print("THE COLONY — chronicle of the last {} moments".format(len(events)))
    print("=" * 72)
    print(narrate(digest, key))
    print()

if __name__ == "__main__":
    main()
