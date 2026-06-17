using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using RimWorld;
using UnityEngine;
using Verse;

namespace RWMind
{
    // A bounded, reversible intent the LLM chose for a colonist. Enacted by JobGiver_LLMIntent.
    public class PawnIntent
    {
        public string kind;   // "approach"
        public int targetId;
        public int expiryTick;
        public string tone = ""; // "" (chitchat) | "warm" (deeptalk) | "confront" (insult)
    }

    // v2: GROUNDED minds that ACT. The LLM (V4-Pro) outputs THOUGHT (the caption) + ACTION (a bounded,
    // reversible intent — currently "approach <colonist>"). JobGiver_LLMIntent enacts the intent at
    // Humanlike_PreMain, where the think-tree priority order is the structural engine-veto. Every
    // decision is written to the typed event log (the experiment's measurement substrate).
    public class GameComponent_RWMind : GameComponent
    {
        private const int RethinkIntervalTicks = 1200; // ~20s at 1x, staggered per pawn
        private readonly Dictionary<int, string> currentLine = new Dictionary<int, string>();
        private readonly Dictionary<int, PawnIntent> intents = new Dictionary<int, PawnIntent>();
        private readonly HashSet<int> pending = new HashSet<int>();
        private readonly ConcurrentQueue<KeyValuePair<int, string>> results = new ConcurrentQueue<KeyValuePair<int, string>>();
        private static readonly Color LineColor = new Color(1f, 0.92f, 0.55f, 1f);
        private bool announced;

        private const string SystemPrompt =
            "You ARE a colonist — a real person with your own will, perceiving your world and FREE TO ACT IN IT. "
            + "Using WHAT YOU PERCEIVE right now (your body and needs, your surroundings, what the colony lacks, who is "
            + "near you, who is hurt), your REAL memories, and HOW THE OTHERS FEEL ABOUT YOU, decide what YOU choose to do. "
            + "No one commands you; the choice is yours. Output EXACTLY two lines:\n"
            + "THOUGHT: <one first-person inner thought, max 16 words, grounded in what you perceive and remember; do not invent events>\n"
            + "ACTION: <ONE of: 'none' (rest, eat, wander, live as you see fit) | 'hunt' (go kill a wild animal for meat) "
            + "| 'gather wood' (chop a tree) | 'build fire' (start a campfire to cook at) | 'cook' (cook a meal) "
            + "| 'tend NAME' (treat someone's wounds) | 'approach NAME' (go to them — add 'warmly' to bond or 'to confront' if wronged)>\n"
            + "Choose what truly matters to you and to the colony's survival right now: if you are hungry and food is scarce, perhaps hunt; "
            + "if there is no fire to cook on, perhaps build or gather wood for one; if someone is hurt, perhaps tend them. Or simply live your life.\n"
            + "When a bodily need becomes DIRE, it floods your mind and narrows your focus — you act to survive (hunt, eat, rest, get treated) BEFORE you socialize. A starving person finds food; they do not stop to chat.";

        public GameComponent_RWMind(Game game)
        {
        }

        // --- intent accessors used by JobGiver_LLMIntent ---
        public PawnIntent GetIntent(int id) { return intents.TryGetValue(id, out PawnIntent v) ? v : null; }
        public void ClearIntent(int id) { intents.Remove(id); }

        public Pawn FindColonistById(Map map, int id)
        {
            if (map == null) return null;
            List<Pawn> cs = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < cs.Count; i++) if (cs[i].thingIDNumber == id) return cs[i];
            return null;
        }

        private Pawn FindColonistByName(Map map, string name, int excludeId)
        {
            if (map == null || name.NullOrEmpty()) return null;
            List<Pawn> cs = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < cs.Count; i++)
            {
                Pawn p = cs[i];
                if (p.thingIDNumber == excludeId) continue;
                if (string.Equals(p.LabelShort, name, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }

        public override void FinalizeInit()
        {
            announced = false;
            Log.Message("[RWMind] v2 — key=" + LLMClient.HasKey + " model=" + LLMClient.Model + " events=" + EventLog.Path);
        }

        public override void GameComponentTick()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            if (!announced && colonists.Count > 0)
            {
                announced = true;
                Log.Message("[RWMind] cognition+behavior loop running for " + colonists.Count + " colonist(s).");
            }

            int tick = Find.TickManager.TicksGame;
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                int id = p.thingIDNumber;
                if ((tick + id) % RethinkIntervalTicks != 0) continue;
                if (pending.Contains(id)) continue;

                if (!LLMClient.HasKey) { currentLine[id] = BuildStubLine(p); continue; }

                string sys = SystemPrompt;
                string perc = Perception.Describe(p);          // the situation (read-only, MAIN thread)
                string baseSnap = BuildBaseSnapshot(p, perc);  // perception + relationships (MAIN thread)
                List<MemSnap> mems = SnapshotMemories(p);       // thread-safe copy of memory stream
                int now = tick;
                pending.Add(id);
                Task.Run(() =>
                {
                    // Relevance-ranked memory retrieval (embeddings + scoring) happens here, off the
                    // main thread, on the MemSnap copy + a thread-safe embedding cache.
                    string user = baseSnap + RetrieveMemoryBlock(perc, mems, now, 8);
                    string raw = LLMClient.Complete(sys, user, 800); // reasoning headroom now they weigh real actions
                    results.Enqueue(new KeyValuePair<int, string>(id, raw));
                });
            }
        }

        public override void GameComponentUpdate()
        {
            KeyValuePair<int, string> kv;
            while (results.TryDequeue(out kv))
            {
                pending.Remove(kv.Key);
                if (!kv.Value.NullOrEmpty()) ApplyDecision(kv.Key, kv.Value);
            }
        }

        public override void GameComponentOnGUI()
        {
            Map map = Find.CurrentMap;
            if (map == null) return;

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p == null || !p.Spawned || p.Map != map) continue;
                if (!currentLine.TryGetValue(p.thingIDNumber, out string line) || line.NullOrEmpty()) continue;

                Vector2 pos = GenMapUI.LabelDrawPosFor(p, 0.75f);
                GenMapUI.DrawThingLabel(pos, "“" + line + "”", LineColor);
            }
        }

        // Parse THOUGHT (caption) + ACTION (intent) from the model output; set state; log the decision.
        private void ApplyDecision(int id, string raw)
        {
            // Parse THOUGHT/ACTION as line-start markers, so an "ACTION:" mentioned INSIDE a thought is
            // not mistaken for the real action line. Fall back to inline markers if the model packed
            // both onto one line.
            string thought = "", action = "";
            foreach (string lineRaw in raw.Replace("\r", "").Split('\n'))
            {
                string ln = lineRaw.TrimStart();
                if (ln.StartsWith("THOUGHT:", StringComparison.OrdinalIgnoreCase)) thought = ln.Substring(8).Trim();
                else if (ln.StartsWith("ACTION:", StringComparison.OrdinalIgnoreCase)) action = ln.Substring(7).Trim();
            }
            if (thought.NullOrEmpty() && action.NullOrEmpty())
            {
                string t = raw;
                int ax = t.IndexOf("ACTION:", StringComparison.OrdinalIgnoreCase);
                if (ax >= 0) { action = t.Substring(ax + 7).Replace("\n", " ").Trim(); t = t.Substring(0, ax); }
                int tx = t.IndexOf("THOUGHT:", StringComparison.OrdinalIgnoreCase);
                thought = (tx >= 0 ? t.Substring(tx + 8) : t).Trim();
            }

            if (!thought.NullOrEmpty())
            {
                thought = thought.Replace("\"", "").Trim();
                if (thought.Length > 140) thought = thought.Substring(0, 140);
                currentLine[id] = thought;
            }

            Pawn self = FindColonistById(Find.CurrentMap, id);
            string actionLog = "none";
            if (self != null) intents.Remove(id); // a fresh decision supersedes any prior intent (incl. "ACTION: none")
            if (!action.NullOrEmpty() && self != null)
            {
                string al = action.ToLower();
                List<Pawn> cs = self.Map != null ? self.Map.mapPawns.FreeColonistsSpawned : null;
                Pawn named = null;
                if (cs != null)
                    for (int i = 0; i < cs.Count; i++)
                        if (cs[i].thingIDNumber != id && al.Contains(cs[i].LabelShort.ToLower())) { named = cs[i]; break; }

                if (al.Contains("approach") && named != null)
                {
                    string tone = "";
                    if (al.Contains("confront") || al.Contains("insult") || al.Contains("argue") || al.Contains("angr")) tone = "confront";
                    else if (al.Contains("confide") || al.Contains("comfort") || al.Contains("console") || al.Contains("warm") || al.Contains("befriend") || al.Contains("help") || al.Contains("check")) tone = "warm";
                    intents[id] = new PawnIntent { kind = "approach", targetId = named.thingIDNumber, expiryTick = GenTicks.TicksGame + 1500, tone = tone };
                    actionLog = "approach " + named.LabelShort + (tone.NullOrEmpty() ? "" : " (" + tone + ")");
                }
                else if (al.Contains("tend"))
                {
                    intents[id] = new PawnIntent { kind = "tend", targetId = named != null ? named.thingIDNumber : -1, expiryTick = GenTicks.TicksGame + 2500 };
                    actionLog = "tend" + (named != null ? " " + named.LabelShort : "");
                }
                else if (al.Contains("hunt"))
                {
                    intents[id] = new PawnIntent { kind = "hunt", targetId = -1, expiryTick = GenTicks.TicksGame + 2500 };
                    actionLog = "hunt";
                }
                else if (al.Contains("wood") || al.Contains("chop") || al.Contains("gather") || al.Contains("tree") || al.Contains("log"))
                {
                    intents[id] = new PawnIntent { kind = "wood", targetId = -1, expiryTick = GenTicks.TicksGame + 2500 };
                    actionLog = "gather wood";
                }
                else if (al.Contains("build") || al.Contains("campfire"))
                {
                    intents[id] = new PawnIntent { kind = "build", targetId = -1, expiryTick = GenTicks.TicksGame + 2500 };
                    actionLog = "build fire";
                }
                else if (al.Contains("cook") || al.Contains("meal"))
                {
                    intents[id] = new PawnIntent { kind = "cook", targetId = -1, expiryTick = GenTicks.TicksGame + 2500 };
                    actionLog = "cook";
                }
            }

            EventLog.Write(GenTicks.TicksGame, "decide", self != null ? self.LabelShort : ("#" + id), id,
                "{\"thought\":" + EventLog.JsonStr(thought ?? "") + ",\"action\":" + EventLog.JsonStr(actionLog) + "}");
            Log.Message("[RWMind] #" + id + " | " + (thought ?? "") + " | act=" + actionLog);
        }

        private string BuildBaseSnapshot(Pawn p, string perc)
        {
            var sb = new StringBuilder();
            sb.Append("You are ").Append(p.LabelShort).Append(". ").Append(perc);

            Map map = p.Map;
            // Under a survival crisis, drop the social roster — a dying mind doesn't dwell on relationships.
            if (map != null && Perception.Crisis(p).Length == 0)
            {
                List<Pawn> cs = map.mapPawns.FreeColonistsSpawned;
                var rels = new List<string>();
                for (int i = 0; i < cs.Count; i++)
                {
                    Pawn o = cs[i];
                    if (o == p) continue;
                    int op = p.relations != null ? p.relations.OpinionOf(o) : 0;
                    string feel = op >= 40 ? "you really like" : op >= 15 ? "you like" : op <= -40 ? "you hate" : op <= -15 ? "you dislike" : "you feel neutral about";
                    PawnRelationDef rd = PawnRelationUtility.GetMostImportantRelation(p, o);
                    string rel = rd != null ? " (" + rd.GetGenderSpecificLabel(o) + ")" : "";
                    rels.Add(o.LabelShort + rel + " — " + feel + " them");
                }
                if (rels.Count > 0) sb.Append(" The others, and how you feel about them: ").Append(string.Join("; ", rels.ToArray())).Append('.');
            }
            return sb.ToString();
        }

        // A thread-safe copy of the pawn's memory stream, taken on the MAIN thread so the background
        // cognition Task never touches game state.
        private sealed class MemSnap { public string text; public int tick; public int importance; }

        private List<MemSnap> SnapshotMemories(Pawn p)
        {
            var outList = new List<MemSnap>();
            LLMMindStore store = Current.Game.GetComponent<LLMMindStore>();
            if (store == null) return outList;
            PawnMind m = store.GetOrCreate(p);
            if (m == null || m.stream == null) return outList;
            for (int i = 0; i < m.stream.Count; i++)
            {
                MemoryEvent e = m.stream[i];
                if (e != null && !e.text.NullOrEmpty())
                    outList.Add(new MemSnap { text = e.text, tick = e.tick, importance = e.importance });
            }
            return outList;
        }

        // Generative-Agents retrieval: rank memories by relevance(embedding) x recency x importance
        // (local Ollama embeddings), surface the top-k. Falls back to recency-only if Ollama is down.
        // Runs in the background Task — operates only on the MemSnap copy + a thread-safe embed cache.
        private string RetrieveMemoryBlock(string query, List<MemSnap> mems, int now, int k)
        {
            if (mems == null || mems.Count == 0) return "";

            if (OllamaClient.Available)
            {
                float[] qe = OllamaClient.EmbedCached(query);
                if (qe != null)
                {
                    int n = mems.Count;
                    var rels = new float[n];
                    var recs = new float[n];
                    float relLo = float.MaxValue, relHi = float.MinValue, recLo = float.MaxValue, recHi = float.MinValue;
                    for (int i = 0; i < n; i++)
                    {
                        float[] me = OllamaClient.EmbedCached(mems[i].text);
                        float rel = OllamaClient.Cosine(qe, me);
                        float rec = Recency(now, mems[i].tick);
                        rels[i] = rel; recs[i] = rec;
                        if (rel < relLo) relLo = rel;
                        if (rel > relHi) relHi = rel;
                        if (rec < recLo) recLo = rec;
                        if (rec > recHi) recHi = rec;
                    }
                    var scored = new List<KeyValuePair<float, MemSnap>>();
                    for (int i = 0; i < n; i++)
                    {
                        float nrel = relHi > relLo ? (rels[i] - relLo) / (relHi - relLo) : 1f;
                        float nrec = recHi > recLo ? (recs[i] - recLo) / (recHi - recLo) : 1f;
                        float imp = mems[i].importance / 3f;
                        float s = 1.0f * nrel + 0.5f * nrec + 0.5f * imp;
                        scored.Add(new KeyValuePair<float, MemSnap>(s, mems[i]));
                    }
                    scored.Sort((a, b) => b.Key.CompareTo(a.Key));
                    var chosen = new List<MemSnap>();
                    for (int i = 0; i < scored.Count && i < k; i++) chosen.Add(scored[i].Value);
                    chosen.Sort((a, b) => a.tick.CompareTo(b.tick)); // present oldest-first
                    return FormatMems(chosen, true);
                }
            }

            // recency fallback: last k, oldest-first
            var fallback = new List<MemSnap>();
            int start = System.Math.Max(0, mems.Count - k);
            for (int i = start; i < mems.Count; i++) fallback.Add(mems[i]);
            return FormatMems(fallback, false);
        }

        private static float Recency(int now, int tick)
        {
            float hours = (now - tick) / 2500f;
            return (float)System.Math.Pow(0.5, hours / 12.0); // 12-hour half-life
        }

        private static string FormatMems(List<MemSnap> chosen, bool relevance)
        {
            if (chosen == null || chosen.Count == 0) return "";
            var sb = new StringBuilder();
            sb.Append(relevance ? " Memories that feel relevant right now:" : " Real memories (oldest first):");
            for (int i = 0; i < chosen.Count; i++) sb.Append(" | ").Append(chosen[i].text);
            return sb.ToString();
        }

        private string BuildStubLine(Pawn p)
        {
            string mood = (p.needs != null && p.needs.mood != null) ? p.needs.mood.MoodString : "—";
            string activity = "idle";
            if (p.jobs != null && p.jobs.curDriver != null)
            {
                string r = p.jobs.curDriver.GetReport();
                if (!r.NullOrEmpty()) activity = r.TrimEnd('.');
            }
            return "(" + mood + ") " + activity;
        }
    }
}
