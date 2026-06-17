using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RWMind
{
    // Inserted at Humanlike_PreMain (BELOW fleeing fire / mental breaks / eating-and-sleeping-when-critical,
    // ABOVE ordinary work and idle). Enacts THIS colonist's OWN current LLM-chosen intent as a bounded,
    // reversible job that this pawn personally performs: hunt, gather wood, build a fire, cook, tend someone,
    // or approach someone socially. The think-tree priority order IS the structural engine-veto — this can
    // never override survival reflexes. There is NO central planner: every survival action here is one
    // colonist's autonomous choice. When a pawn has no intent, the tree falls through to ordinary work, so
    // baseline labor still happens — the LLM layer only adds DIRECTED choices on top.
    public class JobGiver_LLMIntent : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn == null || !pawn.IsColonist || pawn.Drafted) return null;

            GameComponent_RWMind comp = (Current.Game != null) ? Current.Game.GetComponent<GameComponent_RWMind>() : null;
            if (comp == null || pawn.Map == null) return null;

            PawnIntent intent = comp.GetIntent(pawn.thingIDNumber);
            if (intent == null) return null;
            if (GenTicks.TicksGame > intent.expiryTick) { comp.ClearIntent(pawn.thingIDNumber); return null; }

            switch (intent.kind)
            {
                case "approach": return DoApproach(pawn, comp, intent);
                case "hunt":     return DoHunt(pawn, comp);
                case "wood":     return DoChop(pawn, comp);
                case "build":    return DoBuild(pawn, comp);
                case "cook":     return DoCook(pawn, comp);
                case "tend":     return DoTend(pawn, comp, intent);
                default:         comp.ClearIntent(pawn.thingIDNumber); return null;
            }
        }

        private Job DoApproach(Pawn pawn, GameComponent_RWMind comp, PawnIntent intent)
        {
            Pawn target = comp.FindColonistById(pawn.Map, intent.targetId);
            if (target == null || target == pawn || !target.Spawned || target.Dead || target.Downed)
            { comp.ClearIntent(pawn.thingIDNumber); return null; }

            IntVec3 d = pawn.Position - target.Position;
            if (Mathf.Abs(d.x) <= 1 && Mathf.Abs(d.z) <= 1)
            {
                if (pawn.interactions != null)
                {
                    InteractionDef inter = InteractionDefOf.Chitchat;
                    if (intent.tone == "confront") inter = InteractionDefOf.Insult;
                    else if (intent.tone == "warm") inter = InteractionDefOf.DeepTalk;
                    pawn.interactions.TryInteractWith(target, inter);
                }
                comp.ClearIntent(pawn.thingIDNumber);
                return null;
            }
            if (!pawn.CanReach(target, PathEndMode.Touch, Danger.Some)) { comp.ClearIntent(pawn.thingIDNumber); return null; }

            Job job = JobMaker.MakeJob(JobDefOf.Goto, target.Position);
            job.expiryInterval = 500;
            job.checkOverrideOnExpire = true;
            return job;
        }

        private Job DoHunt(Pawn pawn, GameComponent_RWMind comp)
        {
            Pawn animal = null; int best = int.MaxValue;
            System.Collections.Generic.IReadOnlyList<Pawn> all = pawn.Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < all.Count; i++)
            {
                Pawn a = all[i];
                if (a == null || a.Dead || a.Downed) continue;
                if (a.RaceProps == null || !a.RaceProps.Animal) continue;
                if (a.Faction != null) continue;
                if (!pawn.CanReach(a, PathEndMode.Touch, Danger.Deadly) || !pawn.CanReserve(a)) continue;
                int dsq = (a.Position - pawn.Position).LengthHorizontalSquared;
                if (dsq < best) { best = dsq; animal = a; }
            }
            if (animal == null) { comp.ClearIntent(pawn.thingIDNumber); return null; }
            // JobDriver_Hunt bails on a target with no Hunt designation — so the kill would never happen.
            // Designate it first (this also lets ordinary work butcher/haul the corpse afterward).
            if (pawn.Map.designationManager.DesignationOn(animal, DesignationDefOf.Hunt) == null)
                pawn.Map.designationManager.AddDesignation(new Designation(animal, DesignationDefOf.Hunt));
            Job job = JobMaker.MakeJob(JobDefOf.Hunt, animal);
            job.expiryInterval = 2000;
            job.checkOverrideOnExpire = true;
            return job;
        }

        private Job DoChop(Pawn pawn, GameComponent_RWMind comp)
        {
            Map map = pawn.Map;
            if (map.listerThings == null) { comp.ClearIntent(pawn.thingIDNumber); return null; }
            Thing tree = null; int best = int.MaxValue;
            List<Thing> plants = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant);
            for (int i = 0; i < plants.Count; i++)
            {
                Thing t = plants[i];
                if (t == null || t.def == null || t.def.plant == null || !t.def.plant.IsTree) continue;
                if (!pawn.CanReach(t, PathEndMode.Touch, Danger.Some) || !pawn.CanReserve(t)) continue;
                int dsq = (t.Position - pawn.Position).LengthHorizontalSquared;
                if (dsq < best) { best = dsq; tree = t; }
            }
            if (tree == null) { comp.ClearIntent(pawn.thingIDNumber); return null; }
            if (map.designationManager.DesignationOn(tree, DesignationDefOf.CutPlant) == null)
                map.designationManager.AddDesignation(new Designation(tree, DesignationDefOf.CutPlant));
            Job job = JobMaker.MakeJob(JobDefOf.CutPlant, tree);
            job.expiryInterval = 2000;
            job.checkOverrideOnExpire = true;
            return job;
        }

        // Deciding to "build a fire" places a campfire blueprint (the colonist's construction intent) if none is
        // pending; the actual building then happens through ordinary construction work (this pawn included, once
        // its intent clears). It needs wood — which someone has to gather: that dependency IS the coordination
        // problem we want to emerge.
        private Job DoBuild(Pawn pawn, GameComponent_RWMind comp)
        {
            Map map = pawn.Map;
            if (map.listerThings == null || map.listerThings.ThingsOfDef(ThingDefOf.Campfire).Count > 0)
            { comp.ClearIntent(pawn.thingIDNumber); return null; }
            if (!CampfirePlanned(map))
                StewardActions.PlaceCampfire(map, pawn.Position);
            comp.ClearIntent(pawn.thingIDNumber); // construction proceeds via ordinary work
            return null;
        }

        private Job DoCook(Pawn pawn, GameComponent_RWMind comp)
        {
            Map map = pawn.Map;
            if (map.listerThings != null && map.listerThings.ThingsOfDef(ThingDefOf.Campfire).Count > 0)
                StewardActions.EnsureCookBill(map);
            comp.ClearIntent(pawn.thingIDNumber); // cooking proceeds as ordinary bill work
            return null;
        }

        private Job DoTend(Pawn pawn, GameComponent_RWMind comp, PawnIntent intent)
        {
            Pawn patient = comp.FindColonistById(pawn.Map, intent.targetId);
            if (patient == null || !HealthAIUtility.ShouldBeTendedNowByPlayer(patient))
            {
                patient = null; int best = int.MaxValue;
                List<Pawn> cs = pawn.Map.mapPawns.FreeColonistsSpawned;
                for (int i = 0; i < cs.Count; i++)
                {
                    Pawn c = cs[i];
                    if (c == pawn || !HealthAIUtility.ShouldBeTendedNowByPlayer(c)) continue;
                    int dsq = (c.Position - pawn.Position).LengthHorizontalSquared;
                    if (dsq < best) { best = dsq; patient = c; }
                }
            }
            if (patient == null) { comp.ClearIntent(pawn.thingIDNumber); return null; }
            if (!pawn.CanReach(patient, PathEndMode.Touch, Danger.Some) || !pawn.CanReserve(patient))
            { comp.ClearIntent(pawn.thingIDNumber); return null; }
            Job job = JobMaker.MakeJob(JobDefOf.TendPatient, patient);
            job.count = 1;
            return job;
        }

        private static bool CampfirePlanned(Map map)
        {
            List<Thing> bps = map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint);
            for (int i = 0; i < bps.Count; i++)
            {
                Blueprint_Build bb = bps[i] as Blueprint_Build;
                if (bb != null && bb.def != null && bb.def.entityDefToBuild == ThingDefOf.Campfire) return true;
            }
            List<Thing> frames = map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame);
            for (int i = 0; i < frames.Count; i++)
            {
                Frame fr = frames[i] as Frame;
                if (fr != null && fr.def != null && fr.def.entityDefToBuild == ThingDefOf.Campfire) return true;
            }
            return false;
        }
    }
}
