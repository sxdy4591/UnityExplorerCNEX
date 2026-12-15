using System;
using System.Collections.Generic;

namespace UnityExplorer.Cnex.Runtime.Session
{
    public sealed class SessionManager
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, SessionContext> sessions =
            new Dictionary<string, SessionContext>(StringComparer.Ordinal);
        private readonly TimeSpan ttl;
        private readonly int maxHandles;

        public SessionManager(TimeSpan ttl, int maxHandles)
        {
            this.ttl = ttl;
            this.maxHandles = maxHandles;
        }

        public int Count
        {
            get { lock (gate) return sessions.Count; }
        }

        /// <summary>
        /// Resume an existing session id when possible, otherwise allocate a new one.
        /// Connection handshakes call this from gateway threads; handle operations stay on the main thread.
        /// </summary>
        public SessionContext OpenOrResume(string requestedId)
        {
            lock (gate)
            {
                SessionContext existing;
                if (!string.IsNullOrEmpty(requestedId) && sessions.TryGetValue(requestedId, out existing))
                {
                    existing.Touch();
                    return existing;
                }

                string id = "s_" + Guid.NewGuid().ToString("N").Substring(0, 20);
                var created = new SessionContext(id, maxHandles);
                sessions.Add(id, created);
                return created;
            }
        }

        public void Touch(SessionContext session)
        {
            if (session != null) session.Touch();
        }

        /// <summary>Main-thread periodic cleanup. Returns nothing; expired sessions are disposed here.</summary>
        public void RemoveExpired()
        {
            var expired = new List<SessionContext>();
            DateTime now = DateTime.UtcNow;
            lock (gate)
            {
                var ids = new List<string>();
                foreach (var pair in sessions)
                {
                    if (now - pair.Value.LastSeenUtc > ttl)
                    {
                        ids.Add(pair.Key);
                        expired.Add(pair.Value);
                    }
                }
                for (int i = 0; i < ids.Count; i++) sessions.Remove(ids[i]);
            }
            for (int i = 0; i < expired.Count; i++) expired[i].Dispose();
        }

        public void DisposeAll()
        {
            List<SessionContext> copy;
            lock (gate)
            {
                copy = new List<SessionContext>(sessions.Values);
                sessions.Clear();
            }
            for (int i = 0; i < copy.Count; i++) copy[i].Dispose();
        }
    }
}
