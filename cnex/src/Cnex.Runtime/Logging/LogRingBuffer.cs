using System;
using System.Collections.Generic;
using System.Globalization;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Logging
{
    public sealed class LogEntry
    {
        public long Seq;
        public string TimestampUtc;
        public string Level;
        public string Source;
        public string Message;
        public string StackTrace;
        public bool MessageTruncated;
        public bool StackTraceTruncated;

        public JsonObject ToJson()
        {
            var obj = new JsonObject()
                .Set("seq", Seq)
                .Set("timeUtc", TimestampUtc)
                .Set("level", Level)
                .Set("source", Source)
                .Set("message", Message);
            if (!string.IsNullOrEmpty(StackTrace)) obj.Set("stackTrace", StackTrace);
            if (MessageTruncated) obj.Set("messageTruncated", true);
            if (StackTraceTruncated) obj.Set("stackTraceTruncated", true);
            return obj;
        }
    }

    /// <summary>Thread-safe bounded log ring. Log callbacks only enqueue a copied entry; readers run on demand.</summary>
    public sealed class LogRingBuffer
    {
        private const int MaxMessageChars = 8000;
        private const int MaxStackChars = 8000;
        private readonly object gate = new object();
        private readonly Queue<LogEntry> entries;
        private readonly int capacity;
        private long nextSeq = 1;

        public LogRingBuffer(int capacity)
        {
            this.capacity = Math.Max(16, capacity);
            entries = new Queue<LogEntry>(this.capacity);
        }

        public long LatestSeq
        {
            get { lock (gate) return nextSeq - 1; }
        }

        public static string NormalizeLevel(string level)
        {
            if (string.IsNullOrEmpty(level)) return "info";
            switch (level.Trim().ToLowerInvariant())
            {
                case "debug": return "debug";
                case "info":
                case "information":
                case "message": return "info";
                case "warn":
                case "warning": return "warning";
                case "error":
                case "exception":
                case "fatal":
                case "assert": return "error";
                default: return "info";
            }
        }

        public void Add(string level, string source, string message, string stackTrace)
        {
            var entry = new LogEntry();
            entry.Level = NormalizeLevel(level);
            entry.Source = string.IsNullOrEmpty(source) ? "runtime" : source;
            entry.Message = Truncate(message ?? string.Empty, MaxMessageChars, out entry.MessageTruncated);
            entry.StackTrace = Truncate(stackTrace ?? string.Empty, MaxStackChars, out entry.StackTraceTruncated);
            entry.TimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            lock (gate)
            {
                entry.Seq = nextSeq++;
                while (entries.Count >= capacity) entries.Dequeue();
                entries.Enqueue(entry);
            }
        }

        public List<LogEntry> Tail(long afterSeq, int limit, string level, string query, string source, out long latestSeq, out bool truncated)
        {
            level = string.IsNullOrEmpty(level) ? null : NormalizeLevel(level);
            var all = new List<LogEntry>();
            lock (gate)
            {
                latestSeq = nextSeq - 1;
                foreach (var entry in entries)
                {
                    if (entry.Seq <= afterSeq) continue;
                    if (level != null && !string.Equals(entry.Level, level, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(query) && entry.Message.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!string.IsNullOrEmpty(source) && entry.Source.IndexOf(source, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    all.Add(entry);
                }
            }

            truncated = false;
            if (limit < 1) limit = 1;
            if (afterSeq < 0)
            {
                // No cursor: return the newest matching entries, retaining their natural ascending order.
                if (all.Count > limit)
                {
                    truncated = true;
                    return all.GetRange(all.Count - limit, limit);
                }
                return all;
            }

            if (all.Count > limit)
            {
                truncated = true;
                return all.GetRange(0, limit);
            }
            return all;
        }

        private static string Truncate(string text, int max, out bool truncated)
        {
            if (text.Length <= max)
            {
                truncated = false;
                return text;
            }
            truncated = true;
            return text.Substring(0, max);
        }
    }
}
