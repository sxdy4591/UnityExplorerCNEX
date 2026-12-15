using BepInEx.Logging;

namespace UnityExplorer.Cnex.Runtime.Logging
{
    /// <summary>Bridges BepInEx 5 log events into the bounded, thread-safe CNEX ring.</summary>
    public sealed class CnexBepInExLogListener : ILogListener
    {
        private readonly LogRingBuffer ring;

        public CnexBepInExLogListener(LogRingBuffer ring)
        {
            this.ring = ring;
        }

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (ring == null || eventArgs == null) return;
            string source = "bepinex";
            string sourceName = null;
            try
            {
                if (eventArgs.Source != null) sourceName = eventArgs.Source.SourceName;
                if (!string.IsNullOrEmpty(sourceName))
                    source = "bepinex:" + sourceName;
            }
            catch { }
            // BepInEx's "Unity Log" listener is a bridge for UnityEngine.Debug output. CNEX already
            // receives that source directly (with stack trace), so skip it here to avoid duplicate entries.
            if (string.Equals(sourceName, "Unity Log", System.StringComparison.OrdinalIgnoreCase)) return;
            ring.Add(eventArgs.Level.ToString(), source, eventArgs.Data == null ? string.Empty : eventArgs.Data.ToString(), null);
        }

        public void Dispose()
        {
        }
    }
}
