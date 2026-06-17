using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RWMind
{
    // NOT a planner and NOT a controller. This is the ONE disclosed world-fix in the experiment: crash-landed
    // and dropped food arrives FORBIDDEN — a player-UI artifact that does not exist in the colonists' world.
    // Unforbidding it simply lets them reach food they would naturally eat; it makes NO decision for them and
    // chooses nothing. Every survival action (hunt, gather wood, build, cook, tend) is now each colonist's own
    // autonomous choice (see JobGiver_LLMIntent). There is no central controller in this colony — by design.
    public class SurvivalGovernor : GameComponent
    {
        private const int CheckIntervalTicks = 2500;

        public SurvivalGovernor(Game game)
        {
        }

        public override void GameComponentTick()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            if (Find.TickManager.TicksGame % CheckIntervalTicks != 0) return;
            UnforbidFood(map);
        }

        private void UnforbidFood(Map map)
        {
            if (map.listerThings == null) return;
            List<Thing> foods = map.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree);
            int n = 0;
            for (int i = 0; i < foods.Count; i++)
            {
                Thing t = foods[i];
                if (t == null || t.def == null || !t.def.IsNutritionGivingIngestible) continue;
                if (t.IsForbidden(Faction.OfPlayer)) { t.SetForbidden(false, false); n++; }
            }
            if (n > 0) Log.Message("[RWMind] world-fix: unforbade " + n + " food item(s) (player-UI artifact, not a decision).");
        }
    }
}
