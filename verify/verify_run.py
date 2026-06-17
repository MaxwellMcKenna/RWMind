#!/usr/bin/env python3
"""
RWMind verification monitor — the "autonomous note-taker".

Reads the live logs (this session's Player.log + the accumulating RWMind_events.jsonl) and ticks off a
checklist of EVERYTHING the project is trying to do, so a single long autonomous run proves the whole
system works. Run it any time during/after a soak; it reports current coverage. Re-run to watch it fill in.

Usage:  python3 verify_run.py
"""
import json, os, re

LOG = os.path.expanduser("~/Library/Logs/Ludeon Studios/RimWorld by Ludeon Studios/Player.log")
EV  = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_events.jsonl")

DEC = re.compile(r"\[RWMind\] #(\d+) \| (.*?) \| act=(.*)")
CRISIS = re.compile(r"\b(starv|bleed|bleeding out|dying|freez|hypotherm|exhaust|collaps|dangerously cold|fading)\w*", re.I)
MEMORY = re.compile(r"(remember|reminded|talked about|we discussed|we .* about|recall|used to|earlier|back when)", re.I)
SURVIVAL_ACTS = {"hunt", "gather wood", "build fire", "cook", "tend"}

def read_log_lines():
    if not os.path.exists(LOG): return []
    try: return open(LOG, encoding="utf-8", errors="ignore").read().splitlines()
    except OSError: return []

def read_events():
    rows = []
    if not os.path.exists(EV): return rows
    for l in open(EV, encoding="utf-8", errors="ignore"):
        l = l.strip()
        if l:
            try: rows.append(json.loads(l))
            except ValueError: pass
    return rows

def mark(ok): return "\033[92m✓\033[0m" if ok else "\033[93m⏳\033[0m"
def bad(ok):  return "\033[91m✗\033[0m" if ok else "\033[92m✓ none\033[0m"

def main():
    lines = read_log_lines()
    rows = read_events()

    # --- decisions (this session) ---
    decisions = []
    for ln in lines:
        m = DEC.search(ln)
        if m: decisions.append((int(m.group(1)), m.group(2).strip(), m.group(3).strip()))

    acts = {}
    per_agent_act = {}
    crisis_then_survival = 0
    crisis_total = 0
    memory_grounded = 0
    def normalize(act):
        al = act.lower().strip()
        if al.startswith("approach"): return "approach"
        if al.startswith("tend"): return "tend"
        if al.startswith("hunt"): return "hunt"
        if al.startswith("gather") or al.startswith("wood") or al.startswith("chop"): return "gather wood"
        if al.startswith("build") or al.startswith("campfire"): return "build fire"
        if al.startswith("cook"): return "cook"
        if al.startswith("none"): return "none"
        return al.split(" (")[0].strip()
    for aid, thought, act in decisions:
        base = normalize(act)
        acts[base] = acts.get(base, 0) + 1
        per_agent_act.setdefault(aid, {}).setdefault(base, 0)
        per_agent_act[aid][base] += 1
        if CRISIS.search(thought):
            crisis_total += 1
            if base in SURVIVAL_ACTS or "none" == base:  # in crisis, acting OR (downed→none) both valid
                crisis_then_survival += 1
        if MEMORY.search(thought):
            memory_grounded += 1

    # --- system health (this session) ---
    autonomy_on = any("[RWMind] autonomy:" in ln for ln in lines)
    exceptions = [ln for ln in lines if re.search(r"exception|nullref", ln, re.I)
                  and re.search(r"RWMind|JobGiver|Camera|Autonomy|Observer|Ollama", ln, re.I)]
    ollama_warn = [ln for ln in lines if "Ollama embeddings" in ln]

    # --- experiment log (events.jsonl) ---
    ev_types = {}
    for r in rows:
        ev_types[r.get("event")] = ev_types.get(r.get("event"), 0) + 1
    milestones = set(r.get("agent") for r in rows if r.get("event") == "milestone")
    census = [r for r in rows if r.get("event") == "census"]
    last_census = census[-1]["payload"] if census else None
    deaths = [r for r in rows if r.get("event") == "death"]
    downs  = [r for r in rows if r.get("event") == "downed"]
    threats = [r for r in rows if r.get("event") == "threat"]

    W = 64
    print("=" * W)
    print("RWMind FULL-RUN VERIFICATION   ({} decisions this session)".format(len(decisions)))
    print("=" * W)

    print("\nAUTONOMOUS ACTIONS — each colonist CHOSE it themselves:")
    for a in ["approach", "hunt", "gather wood", "build fire", "cook", "tend"]:
        n = acts.get(a, 0)
        print("  {} {:<13} {}".format(mark(n > 0), a, "({}x)".format(n) if n else "not yet"))

    print("\nSURVIVAL CHAIN — actually COMPLETED (milestones in the world):")
    for key, label in [("wood", "wood gathered"), ("campfire", "campfire built"), ("meal", "meal cooked")]:
        print("  {} {}".format(mark(key in milestones), label))

    print("\nGROUNDED COGNITION:")
    print("  {} drive-gating fired   (crisis thoughts: {}, resolved to survival/incapacitated: {})".format(
        mark(crisis_total > 0), crisis_total, crisis_then_survival))
    print("  {} empathic rescue      (tend chosen: {}x)".format(mark(acts.get("tend", 0) > 0), acts.get("tend", 0)))
    print("  {} memory-grounded thoughts ({})".format(mark(memory_grounded > 0), memory_grounded))

    print("\nEMERGENCE:")
    spec = [(aid, max(d.items(), key=lambda kv: kv[1])) for aid, d in per_agent_act.items() if d]
    specialists = [(aid, k, v) for aid, (k, v) in spec if v >= 3 and k != "none" and k != "approach"]
    print("  {} specialization  ({})".format(
        mark(bool(specialists)),
        ", ".join("#{}→{}×{}".format(a, k, v) for a, k, v in specialists) or "not yet"))

    print("\nSYSTEM HEALTH:")
    print("  {} autonomy engaged (game self-runs)".format(mark(autonomy_on)))
    print("  {} experiment log recording  (events: {})".format(
        mark(sum(ev_types.values()) > 0), ", ".join("{}={}".format(k, v) for k, v in sorted(ev_types.items()))))
    print("  {} memory embeddings (Ollama)  {}".format(
        mark(not ollama_warn), "({} fallback warnings)".format(len(ollama_warn)) if ollama_warn else "(no fallbacks)"))
    print("  exceptions in RWMind code: {}".format(bad(bool(exceptions))))
    if exceptions:
        for e in exceptions[:3]: print("      " + e[:120])
    if last_census:
        alive = last_census.get("pop", 0) > 0
        print("  {} colony alive  (pop {}, minFood {}, mood {}, day {}, threats {})".format(
            mark(alive), last_census.get("pop"), last_census.get("minFood"),
            last_census.get("avgMood"), last_census.get("day"), last_census.get("threats")))
    print("  events: {} downs, {} deaths, {} raids".format(len(downs), len(deaths), len(threats)))
    print()

if __name__ == "__main__":
    main()
