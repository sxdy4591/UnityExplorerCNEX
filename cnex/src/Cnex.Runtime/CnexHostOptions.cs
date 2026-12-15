using System;
using System.IO;

namespace UnityExplorer.Cnex.Runtime
{
    public sealed class CnexHostOptions
    {
        public Action<string> LogInfo;
        public Action<string> LogWarning;
        public Action<string> LogError;

        public string DataDirectory;
        public bool AllowExperiments = true;
        public bool AuditEnabled = true;
        public int SessionTtlSeconds = 1800;
        public int MaxHandlesPerSession = 4096;
        public int LogCapacity = 2000;
        public int MaxQueue = 64;
        public int MaxToolsPerTick = 4;
        public int TimeBudgetMs = 8;

        public CnexHostOptions()
        {
            string overrideDir = Environment.GetEnvironmentVariable("CNEX_DATA_DIR");
            DataDirectory = !string.IsNullOrEmpty(overrideDir)
                ? overrideDir
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "UnityExplorerCNEX");
        }
    }
}
