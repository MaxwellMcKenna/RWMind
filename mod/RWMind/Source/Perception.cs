using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace RWMind
{
    // A salience-filtered, first-person "what I perceive right now" frame for a pawn:
    // body/drives, current activity, environment, the people I can see + how I feel about them, threats.
    // DRIVE-GATING: when a bodily need becomes critical, it DOMINATES the frame (visceral, leading) and the
    // social "who I see" detail is trimmed — a starving or bleeding organism's mind narrows to survival. This
    // makes survival behavior EMERGE from a realistic internal state, without any controller forcing actions:
    // the agent still freely chooses HOW to deal with the crisis. (Without this, the LLM's social prior wins
    // and agents chitchat while starving.)
    public static class Perception
    {
        // The single most pressing crisis, or "" if the body is not in danger. Used both here and by the
        // snapshot builder (to trim social/relationship noise under crisis).
        public static string Crisis(Pawn p)
        {
            if (p == null) return "";
            if (p.health != null && p.health.hediffSet != null && p.health.hediffSet.BleedRateTotal > 0.1f)
                return "you are BLEEDING badly — you need treatment before anything else";
            if (p.needs != null)
            {
                if (p.needs.food != null && p.needs.food.CurLevelPercentage < 0.18f)
                    return "you are STARVING — your body screams for food; you can think of little else until you eat";
                if (p.needs.rest != null && p.needs.rest.CurLevelPercentage < 0.13f)
                    return "you are COLLAPSING from exhaustion — you must rest now";
            }
            if (p.health != null && p.health.hediffSet != null)
            {
                Hediff hypo = p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Hypothermia);
                if (hypo != null && hypo.Severity > 0.35f)
                    return "you are DANGEROUSLY COLD — hypothermia is setting in; you need warmth or shelter NOW";
            }
            return "";
        }

        public static string Describe(Pawn p)
        {
            if (p == null) return "";
            var sb = new StringBuilder();
            Map map = p.Map;
            string crisis = Crisis(p);
            bool inCrisis = crisis.Length > 0;

            // --- crisis leads everything when the body is in danger ---
            if (inCrisis) sb.Append("RIGHT NOW, ").Append(crisis).Append(". ");

            // --- body / drives ---
            string mood = (p.needs != null && p.needs.mood != null) ? p.needs.mood.MoodString : "unknown";
            sb.Append("Mood: ").Append(mood).Append('.');

            var drives = new List<string>();
            if (p.needs != null)
            {
                Need food = p.needs.food, rest = p.needs.rest, joy = p.needs.joy;
                if (food != null)
                {
                    float f = food.CurLevelPercentage;
                    if (f < 0.10f) drives.Add("you are STARVING");
                    else if (f < 0.28f) drives.Add("you are very hungry");
                    else if (f < 0.45f) drives.Add("you are getting hungry");
                }
                if (rest != null)
                {
                    float r = rest.CurLevelPercentage;
                    if (r < 0.25f) drives.Add("you are exhausted");
                    else if (r < 0.45f) drives.Add("you are tired");
                }
                if (joy != null && joy.CurLevelPercentage < 0.25f) drives.Add("you are restless, starved for fun");
            }
            if (p.health != null && p.health.hediffSet != null)
            {
                if (p.health.hediffSet.BleedRateTotal > 0.05f) drives.Add("you are bleeding");
                else if (p.health.hediffSet.PainTotal > 0.15f) drives.Add("you are in pain");
            }
            if (drives.Count > 0) sb.Append(" Your body: ").Append(string.Join(", ", drives.ToArray())).Append('.');

            // --- current activity ---
            string activity = "standing idle";
            if (p.jobs != null && p.jobs.curDriver != null)
            {
                string r = p.jobs.curDriver.GetReport();
                if (!r.NullOrEmpty()) activity = r.TrimEnd('.');
            }
            sb.Append(" You are ").Append(activity).Append('.');

            // --- environment ---
            if (map != null)
            {
                bool night = map.skyManager != null && map.skyManager.CurSkyGlow < 0.35f;
                int temp = Mathf.RoundToInt(p.AmbientTemperature);
                bool indoors = p.Position.Roofed(map);
                sb.Append(" It is ").Append(night ? "night" : "day").Append(", ").Append(temp).Append("C, ")
                  .Append(indoors ? "you are sheltered indoors" : "you are outdoors").Append('.');
            }

            // --- people I can see (within ~13 tiles) — SKIPPED under crisis (tunnel vision) ---
            if (map != null && !inCrisis)
            {
                List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
                var near = new List<string>();
                for (int i = 0; i < colonists.Count; i++)
                {
                    Pawn o = colonists[i];
                    if (o == p || !o.Spawned) continue;
                    int dx = p.Position.x - o.Position.x, dz = p.Position.z - o.Position.z;
                    if (dx * dx + dz * dz > 169) continue;
                    string act = (o.jobs != null && o.jobs.curDriver != null) ? o.jobs.curDriver.GetReport().TrimEnd('.') : "near you";
                    int op = (p.relations != null) ? p.relations.OpinionOf(o) : 0;
                    string feel = op >= 20 ? "you like them" : (op <= -20 ? "you dislike them" : "neutral");
                    near.Add(o.LabelShort + " [" + feel + "] is " + act);
                }
                if (near.Count > 0) sb.Append(" Right now you see: ").Append(string.Join("; ", near.ToArray())).Append('.');
            }

            // --- others' emergencies (colony-wide) — so HELP can emerge, not just self-preservation.
            // Skipped under your OWN crisis (you can barely help yourself). A healthy person notices a
            // friend bleeding out; this makes that perceptible without forcing you to act on it.
            if (map != null && !inCrisis)
            {
                List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
                var sos = new List<string>();
                for (int i = 0; i < colonists.Count; i++)
                {
                    Pawn o = colonists[i];
                    if (o == p) continue;
                    if (o.health != null && o.health.hediffSet != null && o.health.hediffSet.BleedRateTotal > 0.1f)
                        sos.Add(o.LabelShort + " is BLEEDING badly");
                    else if (o.Downed)
                        sos.Add(o.LabelShort + " is DOWNED and helpless");
                    else if (o.health != null && o.health.HasHediffsNeedingTend())
                        sos.Add(o.LabelShort + " is hurt and untended");
                }
                if (sos.Count > 0)
                    sb.Append(" SOMEONE NEEDS HELP: ").Append(string.Join("; ", sos.ToArray()))
                      .Append(" — you could go tend them before it is too late.");
            }

            // --- threats (always relevant) ---
            if (map != null)
            {
                System.Collections.Generic.IReadOnlyList<Pawn> all = map.mapPawns.AllPawnsSpawned;
                int threats = 0;
                for (int i = 0; i < all.Count; i++)
                {
                    Pawn o = all[i];
                    if (o == p || o.Dead || o.Downed) continue;
                    if (!o.HostileTo(Faction.OfPlayer)) continue;
                    int dx = p.Position.x - o.Position.x, dz = p.Position.z - o.Position.z;
                    if (dx * dx + dz * dz <= 900) threats++;
                }
                if (threats > 0) sb.Append(" DANGER: ").Append(threats).Append(" hostile(s) close by!");
            }

            return sb.ToString();
        }
    }
}
