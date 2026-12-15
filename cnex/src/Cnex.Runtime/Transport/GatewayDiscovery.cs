using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Transport
{
    /// <summary>Writes the per-process, current-user discovery file consumed by the local bridge.</summary>
    public static class GatewayDiscovery
    {
        public static string SessionsDirectory(string dataDirectory)
        {
            return Path.Combine(dataDirectory, "sessions");
        }

        public static string Write(string dataDirectory, int port, string token)
        {
            string dir = SessionsDirectory(dataDirectory);
            Directory.CreateDirectory(dir);

            int pid;
            string processName = string.Empty;
            try
            {
                Process process = Process.GetCurrentProcess();
                pid = process.Id;
                processName = process.ProcessName;
            }
            catch
            {
                pid = -1;
            }

            var info = new JsonObject()
                .Set("protocol", FrameCodec.ProtocolVersion)
                .Set("pid", pid)
                .Set("processName", processName)
                .Set("port", port)
                .Set("token", token)
                .Set("startedUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture))
                .Set("pluginVersion", CnexHost.Version)
                .Set("runtime", "Unity Mono / BepInEx 5")
                .Set("unityVersion", Application.unityVersion)
                .Set("productName", Application.productName)
                .Set("companyName", Application.companyName);

            string path = Path.Combine(dir, pid + ".json");
            string temp = path + ".tmp";
            File.WriteAllText(temp, Json.Serialize(info), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
            return path;
        }

        public static void Delete(string path, string expectedToken)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                string text = File.ReadAllText(path);
                var obj = Json.Parse(text) as JsonObject;
                if (obj != null && Json.GetString(obj, "token", null) == expectedToken)
                    File.Delete(path);
            }
            catch { }
        }
    }
}
