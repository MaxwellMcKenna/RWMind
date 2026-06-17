using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace RWMind
{
    // The stream's cinematographer. Auto-follows the most story-relevant colonist at a close, watchable zoom,
    // so the camera is never on an empty desert and no human ever drives it. Re-picks a focus on a timer and
    // gravitates to drama (combat, bleeding, mental breaks, hunting), gliding smoothly to whoever it picks.
    public class CameraDirector : GameComponent
    {
        private const int RepickInterval = 700;  // ~12s at 1x
        private const float TargetZoom = 14f;    // orthographic size: smaller = closer
        private const float FollowLerp = 0.06f;
        private const float ZoomLerp = 0.05f;

        private int focusId = -1;
        private int nextRepickTick;
        private Vector3 camPos;     // OUR continuous camera position (never read back from the quantized
        private bool camInit;       // CameraDriver.MapPosition — that read-back was the source of jitter)
        private static FieldInfo rootSizeField, desiredSizeField;
        private static bool zoomResolved, zoomDisabled;

        public CameraDirector(Game game) { }

        public override void GameComponentUpdate()
        {
            if (Current.ProgramState != ProgramState.Playing) return;
            Map map = Find.CurrentMap;
            if (map == null || Find.CameraDriver == null) return;
            List<Pawn> cs = map.mapPawns.FreeColonistsSpawned;
            if (cs.Count == 0) return;

            int tick = Find.TickManager.TicksGame;
            Pawn focus = FindById(cs, focusId);
            if (focus == null || tick >= nextRepickTick)
            {
                Pawn pick = PickFocus(cs, tick);
                if (pick != null) { focusId = pick.thingIDNumber; focus = pick; }
                nextRepickTick = tick + RepickInterval;
            }
            if (focus == null || !focus.Spawned) return;

            // Glide OUR own continuous position toward the focus, then jump the camera to it. Reading the
            // camera's own MapPosition back each frame (quantized to whole cells) is what caused the jitter.
            Vector3 target = focus.DrawPos;
            if (!camInit) { camPos = target; camInit = true; }
            else camPos = Vector3.Lerp(camPos, target, FollowLerp);
            Find.CameraDriver.JumpToCurrentMapLoc(camPos);
            EaseZoom(TargetZoom);
        }

        private Pawn PickFocus(List<Pawn> cs, int tick)
        {
            Pawn best = null; int bestScore = int.MinValue;
            for (int i = 0; i < cs.Count; i++)
            {
                Pawn p = cs[i];
                if (p == null || !p.Spawned) continue;
                int score = (p.thingIDNumber + tick / RepickInterval) % 5; // gentle rotation so it doesn't fixate
                if (p.Drafted) score += 70;
                if (p.mindState != null && p.mindState.enemyTarget != null) score += 70;
                if (p.health != null && p.health.hediffSet != null && p.health.hediffSet.BleedRateTotal > 0.1f) score += 60;
                if (p.Downed) score += 50;
                if (p.InMentalState) score += 45;
                if (p.CurJobDef == JobDefOf.Hunt) score += 25;
                if (p.needs != null && p.needs.food != null && p.needs.food.CurLevelPercentage < 0.2f) score += 15;
                if (score > bestScore) { bestScore = score; best = p; }
            }
            return best;
        }

        private void EaseZoom(float target)
        {
            if (zoomDisabled) return; // resolved-missing or errored once: stop retrying every frame
            try
            {
                if (!zoomResolved)
                {
                    rootSizeField = typeof(CameraDriver).GetField("rootSize", BindingFlags.Instance | BindingFlags.NonPublic);
                    desiredSizeField = typeof(CameraDriver).GetField("desiredSize", BindingFlags.Instance | BindingFlags.NonPublic);
                    zoomResolved = true;
                    if (rootSizeField == null)
                    {
                        zoomDisabled = true;
                        Log.Warning("[RWMind] camera zoom field not found — following without zoom control.");
                        return;
                    }
                }
                CameraDriver cd = Find.CameraDriver;
                float cur = (float)rootSizeField.GetValue(cd);
                rootSizeField.SetValue(cd, Mathf.Lerp(cur, target, ZoomLerp));
                if (desiredSizeField != null) desiredSizeField.SetValue(cd, target);
            }
            catch { zoomDisabled = true; } // following still works without zoom
        }

        private static Pawn FindById(List<Pawn> cs, int id)
        {
            for (int i = 0; i < cs.Count; i++) if (cs[i].thingIDNumber == id) return cs[i];
            return null;
        }
    }
}
