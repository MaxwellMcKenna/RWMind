using System;
using System.IO;
using Verse;

namespace RWMind
{
    // Append-only typed event log (JSONL) — the measurement substrate for the experiment.
    // Every agent decision/event becomes a reproducible row: {tick, event, agent, id, payload}.
    public static class EventLog
    {
        public static string Path => System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, "RWMind_events.jsonl");
        private static readonly object gate = new object();

        public static void Write(int tick, string ev, string agent, int id, string payloadJson)
        {
            try
            {
                string line = "{\"tick\":" + tick
                    + ",\"event\":\"" + Esc(ev) + "\""
                    + ",\"agent\":\"" + Esc(agent) + "\""
                    + ",\"id\":" + id
                    + ",\"payload\":" + (payloadJson.NullOrEmpty() ? "null" : payloadJson) + "}\n";
                lock (gate) { File.AppendAllText(Path, line); }
            }
            catch (Exception e)
            {
                Log.Warning("[RWMind] event log write failed: " + e.Message);
            }
        }

        // Quote+escape a string as a JSON string literal.
        public static string JsonStr(string s) => "\"" + Esc(s) + "\"";

        private static string Esc(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", "").Replace("\t", " ");
        }
    }
}
