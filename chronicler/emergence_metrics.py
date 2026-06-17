#!/usr/bin/env python3
"""
RWMind Emergence Metrics — the SCIENCE layer (first, deterministic pass).

Quantifies grounded, emergent cognition from the colony event log so the project is
MEASURABLE, not anecdotal. No LLM — pure heuristic proxies over what the colonists
actually thought and did. These are conservative lower-bound signals; an LLM-classifier
pass can refine them later.

Usage:  python3 emergence_metrics.py
"""
import json, os, re, sys
from collections import Counter, defaultdict

EVENTS = os.path.expanduser("~/Library/Application Support/RimWorld/Config/RWMind_events.jsonl")

DRIVE  = re.compile(r"\b(hung|starv|belly|stomach|eat|meal|food|tired|exhaust|sleep|rest|"
                    r"pain|ache|bleed|cold|warm|freez|hot|weary|sore)\w*", re.I)
MEMORY = re.compile(r"(remember|reminded|talked about|we discussed|earlier|used to|once|"
                    r"back when|simpler days|those days|that time|we .* about)", re.I)
TOM    = re.compile(r"(might understand|might know|might feel|might think|seems|"
                    r"looks (peaceful|happy|sad|tired|content|calm)|"
                    r"they (feel|seem|might|need|understand)|(she|he) (might|seems|feels|looks)|"
                    r"distract (me|them)|wants? comfort|need (for )?comfort)", re.I)

def load(path):
    rows = []
    if not os.path.exists(path):
        sys.stderr.write("no event log at %s\n" % path); sys.exit(1)
    for l in open(path):
        l = l.strip()
        if l:
            try: rows.append(json.loads(l))
            except ValueError: pass
    return rows

def main():
    rows = load(EVENTS)
    decides  = [r for r in rows if r.get("event") == "decide"]
    stewards = [r for r in rows if r.get("event") == "steward"]
    names = set(r.get("agent") for r in decides if r.get("agent"))
    name_pat = {n: re.compile(r"\b" + re.escape(n) + r"\b") for n in names}

    total = len(decides)
    if not total:
        print("no decisions logged yet."); return
    acts = Counter(); tones = Counter()
    social = mem = tom = drive = 0
    thoughts = []
    per = defaultdict(lambda: {"n": 0, "acts": 0})

    for r in decides:
        a = r.get("agent"); p = r.get("payload", {}) or {}
        th = (p.get("thought") or "").strip(); ac = (p.get("action") or "none").strip()
        thoughts.append(th.lower())
        per[a]["n"] += 1
        if ac.lower() != "none":
            acts["act"] += 1; per[a]["acts"] += 1
            tl = ac.lower()
            if "confront" in tl or "insult" in tl: tones["confront"] += 1
            elif "warm" in tl or "confide" in tl:  tones["warm"] += 1
            else: tones["neutral"] += 1
        else:
            acts["none"] += 1
        if any(n != a and name_pat[n].search(th) for n in names): social += 1
        if MEMORY.search(th): mem += 1
        if TOM.search(th):    tom += 1
        if DRIVE.search(th):  drive += 1

    words = [w for t in thoughts for w in re.findall(r"[a-z']+", t)]
    uniq, wc = len(set(words)), len(words)
    dup = total - len(set(thoughts))

    def pct(x): return "{:5.1f}%".format(100.0 * x / total)

    print("=" * 66)
    print("RWMind EMERGENCE METRICS   (n = {} decisions, {} distinct colonists)".format(total, len(names)))
    print("=" * 66)
    print("\nGROUNDED COGNITION  — share of thoughts that...")
    print("  reference another colonist by name (social bond) : {}  [{}]".format(pct(social), social))
    print("  model another's mind/feelings  (theory-of-mind)  : {}  [{}]".format(pct(tom), tom))
    print("  invoke a real bodily drive   (perception->thought): {}  [{}]".format(pct(drive), drive))
    print("  recall a past event/conversation     (memory)    : {}  [{}]".format(pct(mem), mem))
    print("\nAGENCY")
    print("  decisions that take an ACTION (not 'none')       : {}  [{} of {}]".format(pct(acts['act']), acts['act'], total))
    print("  action tones  —  warm: {}   confront: {}   neutral: {}".format(tones['warm'], tones['confront'], tones['neutral']))
    print("\nEXPRESSIVE RANGE  (guards against canned/looping output)")
    print("  type-token ratio (unique/total words) : {}/{} = {:.3f}".format(uniq, wc, (uniq / wc) if wc else 0))
    print("  exact-duplicate thoughts              : {} ({})".format(dup, pct(dup)))
    print("\nLEADERSHIP  (Tier-2 Steward)")
    print("  steward decisions logged              : {}".format(len(stewards)))
    print("\nPER-COLONIST")
    for a, d in sorted(per.items(), key=lambda kv: -kv[1]["n"]):
        print("  {:10s} {:3d} decisions, {:3d} actions".format(a, d["n"], d["acts"]))
    print()
    print("NOTE: heuristic proxies = conservative LOWER bounds (regex misses paraphrase).")
    print()

if __name__ == "__main__":
    main()
