using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Verse;

namespace RWMind
{
    // DeepSeek (OpenAI-compatible) client. BACKGROUND-THREAD ONLY — never the game thread.
    // The API key is read from a file the USER populates; Claude never handles the key value.
    public static class LLMClient
    {
        private const string Endpoint = "https://api.deepseek.com/chat/completions";
        public const string Model = "deepseek-v4-pro"; // V4-Pro (now permanent price). Swap for the capability ablation.
        private const int MaxAttempts = 3;
        private static readonly HttpClient http;

        private static string cachedKey;
        private static bool keyLoaded;

        static LLMClient()
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) }; // V4-Pro can be slower
        }

        public static string KeyPath => Path.Combine(GenFilePaths.ConfigFolderPath, "RWMind_deepseek_key.txt");
        public static bool HasKey => !LoadKey().NullOrEmpty();

        private static string LoadKey()
        {
            if (keyLoaded) return cachedKey;
            keyLoaded = true;
            try { if (File.Exists(KeyPath)) cachedKey = File.ReadAllText(KeyPath).Trim(); }
            catch (Exception e) { Log.Warning("[RWMind] could not read key file: " + e.Message); }
            return cachedKey;
        }

        // BACKGROUND-THREAD ONLY. Retries transient transport failures; surfaces API errors.
        public static string Complete(string systemPrompt, string userPrompt, int maxTokens = 350)
        {
            string key = LoadKey();
            if (key.NullOrEmpty()) return null;

            // deepseek-v4-pro is a REASONING model: hidden reasoning is spent BEFORE the visible content,
            // so heavier decisions (the Steward's colony strategy) need a larger ceiling or content is empty.
            string body = "{\"model\":\"" + Model + "\",\"max_tokens\":" + maxTokens + ",\"temperature\":1.0,\"messages\":["
                + "{\"role\":\"system\",\"content\":\"" + Esc(systemPrompt) + "\"},"
                + "{\"role\":\"user\",\"content\":\"" + Esc(userPrompt) + "\"}]}";

            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                try
                {
                    using (var req = new HttpRequestMessage(HttpMethod.Post, Endpoint))
                    {
                        req.Headers.Add("Authorization", "Bearer " + key);
                        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                        var resp = http.SendAsync(req).GetAwaiter().GetResult();
                        string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (!resp.IsSuccessStatusCode)
                        {
                            // API-level error (bad model id, auth, rate) — do NOT retry; surface it loudly.
                            Log.Warning("[RWMind] DeepSeek HTTP " + (int)resp.StatusCode + ": " + Trunc(json, 300));
                            return null;
                        }
                        return ExtractContent(json);
                    }
                }
                catch (Exception e)
                {
                    string detail = e.GetType().Name + ": " + e.Message
                        + (e.InnerException != null ? "  <- " + e.InnerException.GetType().Name + ": " + e.InnerException.Message : "");
                    Log.Warning("[RWMind] DeepSeek transport error (attempt " + attempt + "/" + MaxAttempts + "): " + detail);
                    if (attempt < MaxAttempts) Thread.Sleep(1000 * attempt); // backoff (worker thread, safe)
                }
            }
            return null;
        }

        private static string Esc(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");
        }

        private static string Trunc(string s, int n) => (s != null && s.Length > n) ? s.Substring(0, n) : s;

        private static string ExtractContent(string json)
        {
            if (json.NullOrEmpty()) return null;
            int ci = json.IndexOf("\"content\"", StringComparison.Ordinal);
            if (ci < 0) return null;
            int colon = json.IndexOf(':', ci);
            if (colon < 0) return null;
            int q = json.IndexOf('"', colon + 1);
            if (q < 0) return null;
            var sb = new StringBuilder();
            for (int i = q + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '\\' && i + 1 < json.Length)
                {
                    char n = json[++i];
                    switch (n)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append(' '); break;
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'u':
                            if (i + 4 < json.Length && int.TryParse(json.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(n); break;
                    }
                }
                else if (c == '"') break;
                else sb.Append(c);
            }
            return sb.ToString().Trim();
        }
    }
}
