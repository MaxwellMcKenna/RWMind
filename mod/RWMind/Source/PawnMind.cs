using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RWMind
{
    // A single grounded memory: a real thing that happened (or a real life-fact), at a tick.
    public class MemoryEvent : IExposable
    {
        public int tick;
        public string text;
        public int importance = 1;

        public MemoryEvent() { }
        public MemoryEvent(int tick, string text, int importance)
        {
            this.tick = tick;
            this.text = text;
            this.importance = importance;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref tick, "t", 0);
            Scribe_Values.Look(ref text, "x");
            Scribe_Values.Look(ref importance, "i", 1);
        }
    }

    // One colonist's persistent memory stream. Keyed by thingIDNumber in LLMMindStore; survives death.
    public class PawnMind : IExposable
    {
        public int pawnId;
        public string name = "";
        public List<MemoryEvent> stream = new List<MemoryEvent>();
        private const int MaxStream = 50;

        public void Add(int tick, string text, int importance)
        {
            if (text.NullOrEmpty()) return;
            text = text.Trim();
            if (text.Length == 0) return;
            if (stream.Count > 0 && stream[stream.Count - 1].text == text) return; // dedup consecutive
            stream.Add(new MemoryEvent(tick, text, importance));
            if (stream.Count > MaxStream) stream.RemoveAt(0); // simple cap (importance-weighting later)
        }

        // The most-recent n memories, oldest-first, for the prompt.
        public List<string> Recent(int n)
        {
            var outList = new List<string>();
            int start = Mathf.Max(0, stream.Count - n);
            for (int i = start; i < stream.Count; i++) outList.Add(stream[i].text);
            return outList;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref pawnId, "pawnId", 0);
            Scribe_Values.Look(ref name, "name");
            Scribe_Collections.Look(ref stream, "stream", LookMode.Deep);
            if (stream == null) stream = new List<MemoryEvent>();
        }
    }
}
