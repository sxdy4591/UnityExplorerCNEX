using System;
using UnityExplorer.Cnex.Runtime.Eval;

namespace UnityExplorer.Cnex.Runtime.Session
{
    /// <summary>A logical CNEX client session. It can outlive a single TCP connection for CLI resume.</summary>
    public sealed class SessionContext : IDisposable
    {
        private readonly object seenLock = new object();
        private DateTime lastSeenUtc;
        private CnexEvaluator evaluator;

        public string Id { get; private set; }
        public HandleStore Handles { get; private set; }

        internal SessionContext(string id, int maxHandles)
        {
            Id = id;
            Handles = new HandleStore(maxHandles);
            lastSeenUtc = DateTime.UtcNow;
        }

        internal DateTime LastSeenUtc
        {
            get { lock (seenLock) return lastSeenUtc; }
        }

        internal void Touch()
        {
            lock (seenLock) lastSeenUtc = DateTime.UtcNow;
        }

        /// <summary>Main-thread only. A fresh C# REPL evaluator is created lazily per session.</summary>
        public CnexEvaluator GetEvaluator()
        {
            if (evaluator == null) evaluator = new CnexEvaluator();
            return evaluator;
        }

        public void ResetEvaluator()
        {
            if (evaluator != null)
            {
                evaluator.Dispose();
                evaluator = null;
            }
        }

        public void Dispose()
        {
            Handles.Clear();
            ResetEvaluator();
        }
    }
}
