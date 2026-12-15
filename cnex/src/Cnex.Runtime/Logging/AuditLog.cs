using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Logging
{
    /// <summary>
    /// Bounded asynchronous local audit writer. Callers on the main thread only enqueue a small serialized line.
    /// A dedicated background worker appends and rotates the file so tool execution never blocks on disk IO.
    /// </summary>
    public sealed class AuditLog : IDisposable
    {
        private const int MaxPending = 512;
        private const long MaxBytes = 2L * 1024L * 1024L;
        private readonly object gate = new object();
        private readonly Queue<string> pending = new Queue<string>();
        private readonly AutoResetEvent signal = new AutoResetEvent(false);
        private readonly string path;
        private readonly bool enabled;
        private Thread worker;
        private volatile bool running;

        public string Path { get { return path; } }
        public bool Enabled { get { return enabled; } }

        public AuditLog(string path, bool enabled)
        {
            this.path = path;
            this.enabled = enabled && !string.IsNullOrEmpty(path);
            if (this.enabled)
            {
                running = true;
                worker = new Thread(WorkerLoop);
                worker.IsBackground = true;
                worker.Name = "CNEX-Audit";
                worker.Start();
            }
        }

        public void Record(JsonObject entry)
        {
            if (!enabled || entry == null) return;
            string line;
            try { line = Json.Serialize(entry); }
            catch { return; }
            if (line.Length > 4000) line = line.Substring(0, 4000);
            lock (gate)
            {
                if (pending.Count >= MaxPending) pending.Dequeue();
                pending.Enqueue(line);
            }
            signal.Set();
        }

        private void WorkerLoop()
        {
            while (running || HasPending())
            {
                signal.WaitOne(500);
                try { Drain(); } catch { /* Auditing must never take down the runtime. */ }
                if (!running && !HasPending()) break;
            }
        }

        private bool HasPending()
        {
            lock (gate) return pending.Count > 0;
        }

        private void Drain()
        {
            while (true)
            {
                string line = null;
                lock (gate)
                {
                    if (pending.Count > 0) line = pending.Dequeue();
                }
                if (line == null) return;
                try { WriteLine(line); } catch { }
            }
        }

        private void WriteLine(string line)
        {
            string dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    string old = path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { }
            File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
        }

        public void Dispose()
        {
            if (!enabled) return;
            running = false;
            signal.Set();
            if (worker != null && worker.IsAlive) worker.Join(1500);
            signal.Close();
        }
    }
}
