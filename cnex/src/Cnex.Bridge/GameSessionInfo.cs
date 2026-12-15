using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnityExplorer.Cnex.Bridge
{
    /// <summary>Discovery metadata written by the game-side gateway for the current user.</summary>
    public sealed class GameSessionInfo
    {
        public int Pid { get; set; }
        public string ProcessName { get; set; } = "";
        public int Port { get; set; }
        public string Token { get; set; } = "";
        public string PluginVersion { get; set; } = "";
        public string UnityVersion { get; set; } = "";
        public string ProductName { get; set; } = "";
        public string Runtime { get; set; } = "";
        public string StartedUtc { get; set; } = "";
        public string FilePath { get; set; } = "";
        public bool Alive { get; set; }
    }

    public static class SessionDiscovery
    {
        public static string DataDirectory
        {
            get
            {
                string? custom = Environment.GetEnvironmentVariable("CNEX_DATA_DIR");
                if (!string.IsNullOrWhiteSpace(custom)) return custom!;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnityExplorerCNEX");
            }
        }

        public static string SessionsDirectory => Path.Combine(DataDirectory, "sessions");

        public static List<GameSessionInfo> Discover()
        {
            var result = new List<GameSessionInfo>();
            string dir = SessionsDirectory;
            if (!Directory.Exists(dir)) return result;

            foreach (string path in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string text = File.ReadAllText(path);
                    JsonNode? root = JsonNode.Parse(text);
                    if (root is not JsonObject obj) continue;
                    var info = new GameSessionInfo
                    {
                        Pid = ReadInt(obj, "pid"),
                        ProcessName = ReadString(obj, "processName"),
                        Port = ReadInt(obj, "port"),
                        Token = ReadString(obj, "token"),
                        PluginVersion = ReadString(obj, "pluginVersion"),
                        UnityVersion = ReadString(obj, "unityVersion"),
                        ProductName = ReadString(obj, "productName"),
                        Runtime = ReadString(obj, "runtime"),
                        StartedUtc = ReadString(obj, "startedUtc"),
                        FilePath = path,
                    };
                    if (info.Pid <= 0 || info.Port <= 0 || string.IsNullOrEmpty(info.Token)) continue;
                    info.Alive = IsProcessAlive(info.Pid);
                    result.Add(info);
                }
                catch
                {
                    // Stale/partial files are ignored; `sessions` only lists parseable sessions.
                }
            }
            return result.OrderBy(s => s.Pid).ToList();
        }

        public static GameSessionInfo Resolve(int? requestedPid)
        {
            List<GameSessionInfo> all = Discover();
            if (requestedPid.HasValue)
            {
                GameSessionInfo? found = all.FirstOrDefault(s => s.Pid == requestedPid.Value);
                if (found == null)
                    throw new BridgeException("not_found", $"找不到 PID {requestedPid.Value} 的 CNEX 游戏会话。请确认已启动游戏并加载 CNEX Runtime，再用 `cnex sessions` 查看。");
                if (!found.Alive)
                    throw new BridgeException("not_found", $"PID {requestedPid.Value} 的游戏进程已退出，但发现文件仍在。请重新启动游戏。");
                return found!;
            }

            List<GameSessionInfo> alive = all.Where(s => s.Alive).ToList();
            if (alive.Count == 0)
                throw new BridgeException("not_found", "未发现正在运行的 CNEX 游戏会话。请启动已加载 CNEX Runtime 的 BepInEx 5 Mono 游戏，然后运行 `cnex sessions`。");
            if (alive.Count > 1)
                throw new BridgeException("invalid_argument",
                    "发现多个游戏会话：" + string.Join(", ", alive.Select(s => s.Pid + "(" + s.ProductName + ")")) + "。请用 --pid 明确选择，不要猜测。");
            return alive[0];
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static int ReadInt(JsonObject obj, string name)
        {
            try { return obj[name]?.GetValue<int>() ?? 0; }
            catch { return 0; }
        }

        private static string ReadString(JsonObject obj, string name)
        {
            try { return obj[name]?.GetValue<string>() ?? ""; }
            catch { return ""; }
        }
    }

    public sealed class BridgeException : Exception
    {
        public string Code { get; }
        public BridgeException(string code, string message) : base(message) { Code = code; }
    }
}
