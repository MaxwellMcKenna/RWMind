using System.Collections.Generic;
using System.Text.RegularExpressions;
using RimWorld;
using Verse;

namespace RWMind
{
    // Per-pawn memory store, fed from REAL game events (the play log) + real life-facts (backstory/traits).
    // GameComponent => auto-registered, persists across save/load, entries survive pawn death.
    public class LLMMindStore : GameComponent
    {
        private const int IngestIntervalTicks = 120; // poll the play log ~every 2s at 1x
        private Dictionary<int, PawnMind> minds = new Dictionary<int, PawnMind>();
        private int lastLogTick = -1;

        public LLMMindStore(Game game)
        {
        }

        public PawnMind Get(int id)
        {
            return minds.TryGetValue(id, out PawnMind m) ? m : null;
        }

        public PawnMind GetOrCreate(Pawn p)
        {
            if (!minds.TryGetValue(p.thingIDNumber, out PawnMind m))
            {
                m = new PawnMind { pawnId = p.thingIDNumber, name = p.LabelShort };
                Seed(m, p);
                minds[p.thingIDNumber] = m;
            }
            m.name = p.LabelShort;
            return m;
        }

        public override void GameComponentTick()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            if (Find.TickManager.TicksGame % IngestIntervalTicks != 0) return;

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++) GetOrCreate(colonists[i]); // ensure seeded
            IngestPlayLog(colonists);
        }

        // Turn real social/interaction log entries into grounded memories from each colonist's POV.
        private void IngestPlayLog(List<Pawn> colonists)
        {
            List<LogEntry> entries = Find.PlayLog.AllEntries; // newest-first
            if (entries == null || entries.Count == 0) return;

            var fresh = new List<LogEntry>();
            int newWatermark = lastLogTick;
            for (int i = 0; i < entries.Count; i++)
            {
                LogEntry e = entries[i];
                if (e.Tick <= lastLogTick) break; // older entries follow (list is newest-first)
                fresh.Add(e);
                if (e.Tick > newWatermark) newWatermark = e.Tick;
            }
            lastLogTick = newWatermark;

            for (int i = fresh.Count - 1; i >= 0; i--) // add oldest-first
            {
                LogEntry e = fresh[i];
                for (int c = 0; c < colonists.Count; c++)
                {
                    Pawn p = colonists[c];
                    if (e.Concerns(p))
                    {
                        string txt = Clean(e.ToGameStringFromPOV(p));
                        GetOrCreate(p).Add(e.Tick, txt, 3);
                    }
                }
            }
        }

        // Seed real life-facts from the pawn's actual backstory + traits (true grounding from turn one).
        private void Seed(PawnMind m, Pawn p)
        {
            if (p.story == null) return;
            if (p.story.Childhood != null)
                m.Add(0, "In childhood you were " + p.story.Childhood.TitleFor(p.gender) + ".", 2);
            if (p.story.Adulthood != null)
                m.Add(0, "As an adult you became " + p.story.Adulthood.TitleFor(p.gender) + ".", 2);
            if (p.story.traits != null)
            {
                List<Trait> traits = p.story.traits.allTraits;
                for (int i = 0; i < traits.Count; i++)
                    m.Add(0, "You are " + traits[i].LabelCap + ".", 2);
            }
        }

        private static string Clean(string s)
        {
            if (s.NullOrEmpty()) return s;
            s = Regex.Replace(s, "<[^>]*>", ""); // strip color/markup tags
            return s.Replace("\n", " ").Trim();
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref minds, "minds", LookMode.Value, LookMode.Deep);
            if (minds == null) minds = new Dictionary<int, PawnMind>();
            Scribe_Values.Look(ref lastLogTick, "lastLogTick", -1);
        }
    }
}
