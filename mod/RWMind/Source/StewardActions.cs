using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RWMind
{
    // THE VALIDATED COLONY-ACTION API. Both the deterministic SurvivalGovernor (Tier 3 safety floor) and
    // the LLM StewardMind (Tier 2 emergent leader) issue colony strategy ONLY through these methods. Every
    // method creates WORK (designations / blueprints / bills) that the COLONISTS then execute themselves —
    // nothing is ever spawned finished, so the "nothing scripted; colonists do everything" law holds. Each
    // method is idempotent / state-checked so it is safe to call repeatedly and from either tier.
    public static class StewardActions
    {
        // --- read helpers (for building the colony brief) ---

        public static int WoodCount(Map map)
        {
            if (map == null || map.listerThings == null) return 0;
            int wood = 0;
            List<Thing> logs = map.listerThings.ThingsOfDef(ThingDefOf.WoodLog);
            for (int i = 0; i < logs.Count; i++) wood += logs[i].stackCount;
            return wood;
        }

        public static bool HasCampfire(Map map)
        {
            return map != null && map.listerThings != null
                && map.listerThings.ThingsOfDef(ThingDefOf.Campfire).Count > 0;
        }

        public static int CountBeds(Map map)
        {
            if (map == null || map.listerThings == null) return 0;
            return map.listerThings.ThingsOfDef(ThingDefOf.SleepingSpot).Count
                 + map.listerThings.ThingsOfDef(ThingDefOf.Bed).Count
                 + map.listerThings.ThingsOfDef(ThingDefOf.Bedroll).Count;
        }

        public static int CountPrey(Map map)
        {
            if (map == null) return 0;
            int n = 0;
            System.Collections.Generic.IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn a = all[i];
                if (a == null || a.Dead || a.Downed) continue;
                if (a.RaceProps == null || !a.RaceProps.Animal) continue;
                if (a.Faction != null) continue;
                n++;
            }
            return n;
        }

        public static int CountTrees(Map map)
        {
            if (map == null || map.listerThings == null) return 0;
            int n = 0;
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
            for (int i = 0; i < plants.Count; i++)
            {
                Thing t = plants[i];
                if (t != null && t.def != null && t.def.plant != null && t.def.plant.IsTree) n++;
            }
            return n;
        }

        // --- actions (each returns how much work it created) ---

        // Colonists will NOT eat forbidden food. Crashlanded start items arrive forbidden — a colony can
        // literally starve sitting on 50 meals. Unforbid every edible. (Pure safety; idempotent.)
        public static int UnforbidFood(Map map)
        {
            if (map == null || map.listerThings == null) return 0;
            List<Thing> foods = map.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree);
            int n = 0;
            for (int i = 0; i < foods.Count; i++)
            {
                Thing t = foods[i];
                if (t == null || t.def == null || !t.def.IsNutritionGivingIngestible) continue;
                if (t.IsForbidden(Faction.OfPlayer)) { t.SetForbidden(false, false); n++; }
            }
            return n;
        }

        public static int DesignateHunts(Map map, IntVec3 center, int max)
        {
            DesignationManager dm = map != null ? map.designationManager : null;
            if (dm == null) return 0;
            var candidates = new List<Pawn>();
            System.Collections.Generic.IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn a = all[i];
                if (a == null || a.Dead || a.Downed) continue;
                if (a.RaceProps == null || !a.RaceProps.Animal) continue;
                if (a.Faction != null) continue;
                if (dm.DesignationOn(a, DesignationDefOf.Hunt) != null) continue;
                candidates.Add(a);
            }
            candidates.Sort((x, y) => DistSq(x.Position, center).CompareTo(DistSq(y.Position, center)));
            int added = 0;
            for (int i = 0; i < candidates.Count && added < max; i++)
            {
                dm.AddDesignation(new Designation(candidates[i], DesignationDefOf.Hunt));
                added++;
            }
            return added;
        }

        public static int DesignateChopWood(Map map, IntVec3 center, int max)
        {
            DesignationManager dm = map != null ? map.designationManager : null;
            if (dm == null || map.listerThings == null) return 0;
            var trees = new List<Thing>();
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
            for (int i = 0; i < plants.Count; i++)
            {
                Thing t = plants[i];
                if (t == null || t.def == null || t.def.plant == null || !t.def.plant.IsTree) continue;
                if (dm.DesignationOn(t, DesignationDefOf.CutPlant) != null) continue;
                if (dm.DesignationOn(t, DesignationDefOf.HarvestPlant) != null) continue;
                trees.Add(t);
            }
            trees.Sort((x, y) => DistSq(x.Position, center).CompareTo(DistSq(y.Position, center)));
            int added = 0;
            for (int i = 0; i < trees.Count && added < max; i++)
            {
                dm.AddDesignation(new Designation(trees[i], DesignationDefOf.CutPlant));
                added++;
            }
            return added;
        }

        // Places a campfire blueprint near `near` (colonists build it). Caller must guard against
        // re-placing while a blueprint is still unbuilt (use a "tried" flag) — this only checks for a
        // BUILT campfire, mirroring the proven governor pattern.
        public static bool PlaceCampfire(Map map, IntVec3 near)
        {
            if (HasCampfire(map) || CampfirePending(map)) return false; // don't duplicate a built OR planned one
            IntVec3 spot = FindBuildSpot(near, map);
            if (!spot.IsValid) return false;
            GenConstruct.PlaceBlueprintForBuild(ThingDefOf.Campfire, spot, map, Rot4.North, Faction.OfPlayer, null);
            return true;
        }

        // True if a campfire is already planned (blueprint) or under construction (frame).
        public static bool CampfirePending(Map map)
        {
            if (map == null || map.listerThings == null) return false;
            List<Thing> bps = map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint);
            for (int i = 0; i < bps.Count; i++)
            {
                Blueprint_Build bb = bps[i] as Blueprint_Build;
                if (bb != null && bb.def != null && bb.def.entityDefToBuild == ThingDefOf.Campfire) return true;
            }
            List<Thing> frs = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame);
            for (int i = 0; i < frs.Count; i++)
            {
                Frame fr = frs[i] as Frame;
                if (fr != null && fr.def != null && fr.def.entityDefToBuild == ThingDefOf.Campfire) return true;
            }
            return false;
        }

        public static bool EnsureCookBill(Map map)
        {
            if (map == null || map.listerThings == null) return false;
            List<Thing> campfires = map.listerThings.ThingsOfDef(ThingDefOf.Campfire);
            if (campfires.Count == 0) return false;
            RecipeDef cook = DefDatabase<RecipeDef>.GetNamed("CookMealSimple", errorOnFail: false);
            if (cook == null) return false;
            bool added = false;
            for (int i = 0; i < campfires.Count; i++)
            {
                Building_WorkTable wt = campfires[i] as Building_WorkTable;
                if (wt == null || wt.billStack == null) continue;
                bool has = false;
                foreach (Bill b in wt.billStack) { if (b != null && b.recipe == cook) { has = true; break; } }
                if (!has)
                {
                    Bill_Production bill = new Bill_Production(cook);
                    bill.repeatMode = BillRepeatModeDefOf.TargetCount;
                    bill.targetCount = 20;
                    wt.billStack.AddBill(bill);
                    added = true;
                }
            }
            return added;
        }

        // Places one free sleeping-spot blueprint, spaced in a small grid by `indexOffset`. Caller tracks
        // how many it has placed so it stops once every colonist has a bed.
        public static bool PlaceBed(Map map, IntVec3 near, int indexOffset)
        {
            IntVec3 baseSpot = FindBuildSpot(near, map);
            if (!baseSpot.IsValid) return false;
            IntVec3 cell = baseSpot + new IntVec3((indexOffset % 4) * 2, 0, (indexOffset / 4) * 2);
            if (!cell.InBounds(map) || !cell.Standable(map) || cell.GetEdifice(map) != null) return false;
            GenConstruct.PlaceBlueprintForBuild(ThingDefOf.SleepingSpot, cell, map, Rot4.North, Faction.OfPlayer, null);
            return true;
        }

        // --- geometry ---

        public static IntVec3 FindBuildSpot(IntVec3 near, Map map)
        {
            if (map == null) return IntVec3.Invalid;
            for (int rad = 2; rad <= 6; rad++)
                for (int dx = -rad; dx <= rad; dx++)
                    for (int dz = -rad; dz <= rad; dz++)
                    {
                        IntVec3 c = near + new IntVec3(dx, 0, dz);
                        if (!c.InBounds(map)) continue;
                        if (!c.Standable(map)) continue;
                        if (c.GetEdifice(map) != null) continue;
                        return c;
                    }
            return IntVec3.Invalid;
        }

        public static int DistSq(IntVec3 a, IntVec3 b)
        {
            int dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
