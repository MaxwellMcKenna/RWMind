using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using Verse;

namespace RWMind
{
    // Local embeddings via Ollama (nomic-embed-text) for RELEVANCE-ranked memory retrieval.
    // Embeddings are cached by text (thread-safe) so each memory is embedded only once. Calls are
    // made from the background cognition Task, never the main thread. If Ollama is unreachable,
    // Available flips false and the mind falls back to recency-only memory — so the mod still works
    // with no embeddings server at all.
    public static class OllamaClient
    {
        public const string Url = "http://localhost:11434/api/embeddings";
        public const string Model = "nomic-embed-text";

        // Available unless we're inside a post-failure cooldown. Subtraction comparison is wrap-safe.
        private static int cooldownUntilTick;
        public static bool Available { get { return Environment.TickCount - cooldownUntilTick >= 0; } }

        private static readonly ConcurrentDictionary<string, float[]> Cache =
            new ConcurrentDictionary<string, float[]>();

        public static float[] EmbedCached(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            float[] v;
            if (Cache.TryGetValue(text, out v)) return v;
            v = Embed(text);
            if (v != null) Cache[text] = v;
            return v;
        }

        private static float[] Embed(string text)
        {
            if (!Available) return null;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Url);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                string payload = "{\"model\":\"" + Model + "\",\"prompt\":" + JsonStr(text) + "}";
                byte[] data = Encoding.UTF8.GetBytes(payload);
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                    return ParseEmbedding(sr.ReadToEnd());
            }
            catch (WebException we)
            {
                if (we.Response != null) we.Response.Dispose(); // don't leak the error response
                cooldownUntilTick = Environment.TickCount + 30000; // back off ~30s, then retry
                Log.Warning("[RWMind] Ollama embeddings unreachable (" + we.Status + ") — recency fallback for ~30s.");
                return null;
            }
            catch (Exception e)
            {
                cooldownUntilTick = Environment.TickCount + 30000;
                Log.Warning("[RWMind] Ollama embeddings error (" + e.GetType().Name + ") — recency fallback for ~30s.");
                return null;
            }
        }

        // Minimal extraction of the "embedding":[ ... ] float array (avoids a JSON lib dependency).
        private static float[] ParseEmbedding(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int i = json.IndexOf("\"embedding\"", StringComparison.Ordinal);
            if (i < 0) return null;
            int lb = json.IndexOf('[', i);
            int rb = lb >= 0 ? json.IndexOf(']', lb) : -1;
            if (lb < 0 || rb < 0) return null;
            string inner = json.Substring(lb + 1, rb - lb - 1).Trim();
            if (inner.Length == 0) return null; // empty array is NOT a valid embedding
            string[] parts = inner.Split(',');
            var v = new float[parts.Length];
            for (int k = 0; k < parts.Length; k++)
            {
                float f;
                if (!float.TryParse(parts[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                    return null; // a malformed element fails the whole parse rather than poisoning the vector
                v[k] = f;
            }
            return v;
        }

        public static float Cosine(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return 0f;
            double dot = 0, na = 0, nb = 0;
            for (int i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
            if (na <= 0 || nb <= 0) return 0f;
            return (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
        }

        public static string JsonStr(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
