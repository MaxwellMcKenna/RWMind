#!/usr/bin/env python3
"""
Memory-retrieval prototype — validates the Generative-Agents retrieval (relevance x recency
x importance) against the mod's current recency-only Recent(n), using local Ollama embeddings
(nomic-embed-text). Goal: prove relevance retrieval surfaces the RIGHT memory for the moment.
If it does, the SAME scoring gets ported into PawnMind (C#).
"""
import json, math, urllib.request

OLLAMA = "http://localhost:11434/api/embeddings"
EMODEL = "nomic-embed-text"
TICKS_PER_HOUR = 2500

def embed(text):
    body = json.dumps({"model": EMODEL, "prompt": text}).encode()
    req = urllib.request.Request(OLLAMA, data=body, headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.loads(r.read())["embedding"]

def cosine(a, b):
    dot = sum(x * y for x, y in zip(a, b))
    na = math.sqrt(sum(x * x for x in a)); nb = math.sqrt(sum(y * y for y in b))
    return dot / (na * nb) if na and nb else 0.0

# A colonist's realistic memory stream: (tick, importance 1-3, text)
MEMORIES = [
    (0,    2, "In childhood you were a street urchin."),
    (0,    2, "You are Kind."),
    (0,    2, "You are Too Smart for your own good."),
    (500,  3, "Skater told a joke about hickory trees and you laughed."),
    (1200, 3, "You and Skater talked about finding corn to eat."),
    (2000, 1, "You watched clouds drift by with Swat."),
    (3000, 3, "Swat comforted you when your body ached."),
    (3500, 2, "You ate a survival meal while very hungry."),
    (4000, 1, "You wandered near the colony in the dark."),
    (5000, 3, "Skater went hunting for food when everyone was starving."),
    (6000, 2, "You dreamed of warm campfires and savory food."),
    (6500, 1, "You felt the cold night air on your skin."),
]

def recency(now, tick, half_life_hours=12.0):
    hours = (now - tick) / TICKS_PER_HOUR
    return 0.5 ** (hours / half_life_hours)

def norm(vals):
    lo, hi = min(vals), max(vals)
    return [(v - lo) / (hi - lo) if hi > lo else 1.0 for v in vals]

def retrieve(now, query, mem_embs, k=4, w_rel=1.0, w_rec=0.5, w_imp=0.5):
    qe = embed(query)
    rels = [cosine(qe, me) for me in mem_embs]
    recs = [recency(now, t) for (t, _, _) in MEMORIES]
    imps = [imp / 3.0 for (_, imp, _) in MEMORIES]
    nrel, nrec = norm(rels), norm(recs)
    scored = []
    for i, (t, imp, txt) in enumerate(MEMORIES):
        s = w_rel * nrel[i] + w_rec * nrec[i] + w_imp * imps[i]
        scored.append((s, nrel[i], nrec[i], imps[i], txt))
    scored.sort(key=lambda x: -x[0])
    return scored[:k]

def recent_only(k=4):
    return [txt for (_, _, txt) in MEMORIES[-k:]]

def main():
    print("Embedding", len(MEMORIES), "memories via Ollama (nomic-embed-text)...")
    mem_embs = [embed(txt) for (_, _, txt) in MEMORIES]
    now = 6800
    for query in [
        "You are very hungry and thinking about where to find food.",
        "Your body aches with pain and Swat is standing right next to you.",
    ]:
        print("\n" + "=" * 70)
        print("SITUATION:", query)
        print("=" * 70)
        print("\n  RECENCY-ONLY (current mod, Recent(4)):")
        for t in recent_only(4):
            print("    -", t)
        print("\n  RELEVANCE x RECENCY x IMPORTANCE (proposed):")
        for s, rel, rec, imp, txt in retrieve(now, query, mem_embs, 4):
            print("    - [{:.2f}  rel{:.2f} rec{:.2f} imp{:.2f}]  {}".format(s, rel, rec, imp, txt))
    print()

if __name__ == "__main__":
    main()
