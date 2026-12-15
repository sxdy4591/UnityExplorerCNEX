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
            try
            {
                if (eventArgs.Source != null && !string.IsNullOrEmpty(eventArgs.Source.SourceName))
                    source = "bepinex:" + eventArgs.Source.SourceName;
            }
            catch { }
            ring.Add(eventArgs.Level.ToString(), source, eventArgs.Data == null ? string.Empty : eventArgs.Data.ToString(), null);
        }

        public void Dispose()
        {
        }
    }
}
