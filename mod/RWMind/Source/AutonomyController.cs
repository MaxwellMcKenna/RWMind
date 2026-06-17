using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RWMind
{
    // Makes the colony run UNATTENDED 24/7 — no human ever needs to click. Turns off the tutorial/learning
    // helper and all auto-pause, keeps the game running (auto-resumes anything that pauses it), and quietly
    // dismisses blocking event dialogs so nothing on screen waits for a person. This is the experiment harness,
    // not a colony decision: it touches the GAME's plumbing, never a colonist's mind.
    public class AutonomyController : GameComponent
    {
        public TimeSpeed targetSpeed = TimeSpeed.Normal; // 1x — the watchable stream rate
        private bool configured;

        public AutonomyController(Game game) { }

        public override void FinalizeInit() { Configure(); }

        private void Configure()
        {
            try
            {
                Prefs.AdaptiveTrainingEnabled = false;                 // kill the Learning Helper / tutorial
                Prefs.AutomaticPauseMode = AutomaticPauseMode.Never;   // never auto-pause on events
                Prefs.RunInBackground = true;                          // keep ticking when not focused
                configured = true;
                Log.Message("[RWMind] autonomy: tutorial OFF, auto-pause NEVER, run-in-background ON, target=" + targetSpeed);
            }
            catch (System.Exception e) { Log.Warning("[RWMind] autonomy config failed: " + e.Message); }
        }

        public override void GameComponentUpdate()
        {
            if (!configured) Configure();
            if (Current.ProgramState != ProgramState.Playing) return;

            // Dismiss blocking event dialogs so nothing waits on a human (only when something is open).
            if (Find.WindowStack != null && Find.WindowStack.Count > 0)
            {
                List<Window> wins = new List<Window>(Find.WindowStack.Windows);
                for (int i = 0; i < wins.Count; i++)
                {
                    Window w = wins[i];
                    if (w is Dialog_NodeTree || w is Dialog_MessageBox) w.Close(false);
                }
            }

            // Resume only the NORMAL pause (CurTimeSpeed == Paused). A force-pause from an open window
            // can't be cleared by setting the speed — we clear those by closing the window above.
            if (Find.TickManager != null && Find.TickManager.CurTimeSpeed == TimeSpeed.Paused)
                Find.TickManager.CurTimeSpeed = targetSpeed;
        }
    }
}
