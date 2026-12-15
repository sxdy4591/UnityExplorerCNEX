using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace UnityExplorer.Cnex.Bridge
{
    /// <summary>
    /// Stores the current logical CNEX session per game PID so consecutive CLI invocations can reuse
    /// runtime handles. The gateway owns TTL/idle expiry; a stale id simply yields a fresh session.
    /// </summary>
    public static class CliSessionStore
    {
        private static string StorePath => Path.Combine(Path.Combine(SessionDiscovery.DataDirectory, "bridge"), "cli-sessions.json");

        public static string? Get(int pid)
        {
            try
            {
                JsonObject map = Load();
                return map[pid.ToString()]?.GetValue<string>();
            }
            catch { return null; }
        }

        public static void Set(int pid, string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            try
            {
                JsonObject map = Load();
                map[pid.ToString()] = sessionId;
                string path = StorePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string temp = path + ".tmp-" + Environment.ProcessId;
                File.WriteAllText(temp, map.ToJsonString(), new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
            catch
            {
                // Session resume is a convenience, never a reason to fail a working CLI call.
            }
        }

        private static JsonObject Load()
        {
            string path = StorePath;
            if (!File.Exists(path)) return new JsonObject();
            try
            {
                return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
            }
            catch { return new JsonObject(); }
        }
    }
}
