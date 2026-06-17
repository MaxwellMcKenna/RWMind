using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RWMind
{
    // The experiment's full observational record. Writes to RWMind_events.jsonl (alongside the per-colonist
    // "decide" records) so the whole run is analyzable end-to-end: an hourly CENSUS (population, health, food,
    // wealth, threats, day) plus event records the moment a colonist is DOWNED, RECOVERS, DIES, or a THREAT
    // arrives. Nothing about the colony's life goes unrecorded.
    public class ExperimentObserver : GameComponent
    {
        private const int CensusInterval = 2500; // ~1 in-game hour

        private readonly HashSet<int> downed = new HashSet<int>();
        private readonly Dictionary<int, Pawn> known = new Dictionary<int, Pawn>();
        private int lastThreatCount = -1;
        private bool primed; // first tick (incl. after load) establishes baselines WITHOUT emitting events
        private bool mWood, mCampfire, mMeal; // one-time survival-chain milestones (the chain COMPLETING)
        private static ThingDef mealDef;

        public ExperimentObserver(Game game) { }

        public override void GameComponentTick()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            int tick = Find.TickManager.TicksGame;

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            var current = new HashSet<int>();

            // --- downs / recoveries (first tick after load: just establish baselines, emit nothing) ---
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                int id = p.thingIDNumber;
                current.Add(id);
                known[id] = p;
                if (!primed)
                {
                    if (p.Downed) downed.Add(id);
                }
                else if (p.Downed && downed.Add(id))
                    EventLog.Write(tick, "downed", p.LabelShort, id, "{}");
                else if (!p.Downed && downed.Remove(id))
                    EventLog.Write(tick, "recovered", p.LabelShort, id, "{}");
            }

            if (!primed) { primed = true; lastThreatCount = CountThreats(map); return; } // baselines set; no events yet

            // --- deaths: a known colonist gone from the living set AND actually Dead (not off-map/captured/caravan) ---
            if (known.Count > current.Count)
            {
                var gone = new List<int>();
                foreach (KeyValuePair<int, Pawn> kv in known)
                    if (!current.Contains(kv.Key)) gone.Add(kv.Key);
                for (int i = 0; i < gone.Count; i++)
                {
                    Pawn p = known[gone[i]];
                    if (p != null && p.Dead)
                        EventLog.Write(tick, "death", p.LabelShort, gone[i], "{}");
                    known.Remove(gone[i]);
                    downed.Remove(gone[i]);
                }
            }

            // --- threats arriving ---
            int threats = CountThreats(map);
            if (threats > lastThreatCount)
                EventLog.Write(tick, "threat", "raid", 0, "{\"hostiles\":" + threats + "}");
            lastThreatCount = threats;

            // --- one-time survival-chain milestones (proof the chain COMPLETED, not merely was chosen) ---
            if (map.listerThings != null)
            {
                if (!mWood && StewardActions.WoodCount(map) > 0)
                { mWood = true; EventLog.Write(tick, "milestone", "wood", 0, "{\"first\":\"wood gathered\"}"); }
                if (!mCampfire && map.listerThings.ThingsOfDef(ThingDefOf.Campfire).Count > 0)
                { mCampfire = true; EventLog.Write(tick, "milestone", "campfire", 0, "{\"first\":\"campfire built\"}"); }
                if (!mMeal && HasCookedMeal(map))
                { mMeal = true; EventLog.Write(tick, "milestone", "meal", 0, "{\"first\":\"meal cooked\"}"); }
            }

            // --- hourly census ---
            if (tick % CensusInterval != 0) return;
            int n = colonists.Count, down = 0, bleed = 0;
            float minFood = 1f, avgMood = 0f;
            for (int i = 0; i < n; i++)
            {
                Pawn p = colonists[i];
                if (p.Downed) down++;
                if (p.health != null && p.health.hediffSet != null && p.health.hediffSet.BleedRateTotal > 0.05f) bleed++;
                if (p.needs != null && p.needs.food != null)
                { float f = p.needs.food.CurLevelPercentage; if (f < minFood) minFood = f; }
                if (p.needs != null && p.needs.mood != null) avgMood += p.needs.mood.CurLevelPercentage;
            }
            if (n > 0) avgMood /= n;
            float wealth = map.wealthWatcher != null ? map.wealthWatcher.WealthTotal : 0f;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string payload = "{\"pop\":" + n + ",\"downed\":" + down + ",\"bleeding\":" + bleed
                + ",\"minFood\":" + minFood.ToString("0.00", ic) + ",\"avgMood\":" + avgMood.ToString("0.00", ic)
                + ",\"wealth\":" + wealth.ToString("0", ic) + ",\"threats\":" + threats + ",\"day\":" + (tick / 60000) + "}";
            EventLog.Write(tick, "census", "colony", 0, payload);
        }

        // A cooked simple meal existing proves the cook chain completed (distinct from the starting survival packs).
        private static bool HasCookedMeal(Map map)
        {
            if (mealDef == null) mealDef = DefDatabase<ThingDef>.GetNamedSilentFail("MealSimple");
            return mealDef != null && map.listerThings != null && map.listerThings.ThingsOfDef(mealDef).Count > 0;
        }

        private static int CountThreats(Map map)
        {
            int t = 0;
            System.Collections.Generic.IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn o = all[i];
                if (o == null || o.Dead || o.Downed) continue;
                if (o.HostileTo(Faction.OfPlayer)) t++;
            }
            return t;
        }
    }
}
