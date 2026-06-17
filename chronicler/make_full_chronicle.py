#!/usr/bin/env python3
"""One-off: narrate the latest colony's complete arc (Skater/Kitti/Swat = last 100 events)
into a multi-chapter chronicle, as a flagship demonstration of the show layer."""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import chronicle_live as C

OUT = os.path.join(C.HERE, "chronicle_skater_colony.txt")
BATCH = 17

def main():
    key = C.load_key()
    if not key:
        sys.stderr.write("no key\n"); sys.exit(1)
    events = C.read_all_events()[-100:]   # the latest, coherent colony
    open(OUT, "w").write("THE STORY OF SKATER'S COLONY — a complete narrated history\n"
                         "(every word traced to a real colonist thought or action)\n" + "=" * 64 + "\n")
    story, n = "", 0
    for i in range(0, len(events), BATCH):
        chunk = events[i:i + BATCH]
        chap = C.narrate(C.digest(chunk), C.tail_summary(story) if story else "", key)
        if not chap:
            print("chapter", n + 1, "EMPTY, skipped", flush=True); continue
        n += 1
        span = "{}  ->  {}".format(C.ticks_to_clock(chunk[0].get("tick", 0)),
                                   C.ticks_to_clock(chunk[-1].get("tick", 0)))
        with open(OUT, "a") as f:
            f.write("\n\nCHAPTER {}   [{}]\n".format(n, span))
            f.write(chap + "\n")
        story = (story + "\n\n" + chap).strip()
        print("chapter", n, "written (", span, ")", flush=True)
    print("DONE —", n, "chapters ->", OUT, flush=True)

if __name__ == "__main__":
    main()
