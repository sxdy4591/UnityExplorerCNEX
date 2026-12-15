using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;

namespace UnityExplorer.Cnex.Runtime.Analysis
{
    /// <summary>
    /// Bounded Harmony-prefix invocation traces. The prefix runs on the target method's thread,
    /// so it only reads CLR metadata and safe primitives; it never touches Unity objects.
    /// </summary>
    public sealed class TraceService : IDisposable
    {
        private const int MaxEventsPerTrace = 200;
        private static readonly MethodInfo PrefixMethod = typeof(TracePrefixes).GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static);
        private static TraceService active;

        private readonly object gate = new object();
        private readonly Dictionary<string, TraceDefinition> traces = new Dictionary<string, TraceDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<MethodBase, string> byMethod = new Dictionary<MethodBase, string>();
        private readonly Harmony harmony = new Harmony("com.unityexplorer.cnex.runtime.traces");
        private long nextSeq;
        private int nextId;
        private bool disposed;

        public TraceService()
        {
            active = this;
        }

        public int Count { get { lock (gate) return traces.Count; } }

        internal static TraceService GetActive()
        {
            return active;
        }

        public TraceSnapshot Add(MethodBase method, string label)
        {
            if (method == null) throw new ArgumentNullException("method");
            if (method.IsAbstract || method.GetMethodBody() == null)
                throw new InvalidOperationException("方法没有 IL 方法体（abstract/interface/native 或泛型开放定义），无法添加追踪。");
            if (method.ContainsGenericParameters)
                throw new InvalidOperationException("暂不支持对开放泛型方法/类型添加追踪；请指定一个封闭的具体方法。");
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("TraceService");
                string existingId;
                if (byMethod.TryGetValue(method, out existingId))
                    return SnapshotLocked(traces[existingId]);
                int id = ++nextId;
                string traceId = "t_" + id.ToString("x", CultureInfo.InvariantCulture);
                var def = new TraceDefinition
                {
                    Id = traceId,
                    Label = string.IsNullOrEmpty(label) ? method.Name : label,
                    Method = method,
                    CreatedUtc = DateTime.UtcNow,
                };
                traces.Add(traceId, def);
                byMethod.Add(method, traceId);
                try
                {
                    harmony.Patch(method, prefix: new HarmonyMethod(PrefixMethod));
                }
                catch (Exception ex)
                {
                    traces.Remove(traceId);
                    byMethod.Remove(method);
                    throw new InvalidOperationException("Harmony 添加前缀追踪失败：" + ex.GetType().Name + "：" + ex.Message, ex);
                }
                return SnapshotLocked(def);
            }
        }

        public bool Remove(string traceId, out string methodLabel)
        {
            methodLabel = null;
            TraceDefinition def;
            lock (gate)
            {
                if (!traces.TryGetValue(traceId, out def)) return false;
                traces.Remove(traceId);
                byMethod.Remove(def.Method);
                methodLabel = def.Label;
            }
            try { harmony.Unpatch(def.Method, HarmonyPatchType.All, harmony.Id); }
            catch { }
            return true;
        }

        public JsonArray ListTraces()
        {
            lock (gate)
            {
                var ids = new List<string>(traces.Keys);
                ids.Sort(StringComparer.Ordinal);
                var arr = new JsonArray();
                foreach (string id in ids) arr.Add(ToJson(traces[id]));
                return arr;
            }
        }

        public JsonArray ReadEvents(string traceId, long afterSeq, int limit, out long latestSeq, out bool hasMore)
        {
            lock (gate)
            {
                latestSeq = nextSeq;
                hasMore = false;
                var arr = new JsonArray();
                List<TraceDefinition> defs = new List<TraceDefinition>();
                if (!string.IsNullOrEmpty(traceId))
                {
                    TraceDefinition def;
                    if (!traces.TryGetValue(traceId, out def)) return null;
                    defs.Add(def);
                }
                else
                {
                    defs.AddRange(traces.Values);
                }
                var all = new List<TraceEvent>();
                foreach (TraceDefinition def in defs)
                {
                    foreach (TraceEvent ev in def.Events)
                        if (ev.Seq > afterSeq) all.Add(ev);
                }
                all.Sort((a, b) => a.Seq.CompareTo(b.Seq));
                int end = Math.Min(all.Count, limit);
                for (int i = 0; i < end; i++)
                {
                    TraceEvent ev = all[i];
                    var item = new JsonObject()
                        .Set("seq", ev.Seq)
                        .Set("traceId", ev.TraceId)
                        .Set("label", ev.Label)
                        .Set("timeUtc", ev.Utc.ToString("o", CultureInfo.InvariantCulture))
                        .Set("threadId", ev.ThreadId)
                        .Set("instanceType", ev.InstanceType)
                        .Set("args", ev.Args);
                    arr.Add(item);
                }
                hasMore = end < all.Count;
                if (end > 0) latestSeq = all[end - 1].Seq;
                return arr;
            }
        }

        private static JsonObject ToJson(TraceDefinition def)
        {
            return new JsonObject()
                .Set("traceId", def.Id)
                .Set("label", def.Label)
                .Set("method", ReflectionHelpers.MemberRef(def.Method.DeclaringType, def.Method))
                .Set("methodName", def.Method.DeclaringType.FullName + "." + def.Method.Name)
                .Set("createdUtc", def.CreatedUtc.ToString("o", CultureInfo.InvariantCulture))
                .Set("eventCount", def.Events.Count)
                .Set("invocationCount", def.InvocationCount)
                .Set("droppedEvents", def.Dropped);
        }

        private TraceSnapshot SnapshotLocked(TraceDefinition def)
        {
            return new TraceSnapshot
            {
                Id = def.Id, Label = def.Label, Method = def.Method,
                EventCount = def.Events.Count, InvocationCount = def.InvocationCount, Dropped = def.Dropped,
            };
        }

        internal void RecordInvocation(MethodBase original, object instance, object[] args)
        {
            try
            {
                lock (gate)
                {
                    string id;
                    if (!byMethod.TryGetValue(original, out id)) return;
                    TraceDefinition def;
                    if (!traces.TryGetValue(id, out def)) return;
                    long seq = ++nextSeq;
                    def.InvocationCount++;
                    var safeArgs = new JsonArray();
                    if (args != null)
                    {
                        for (int i = 0; i < args.Length; i++) safeArgs.Add(SafeArg(args[i]));
                    }
                    var ev = new TraceEvent
                    {
                        Seq = seq,
                        TraceId = id,
                        Label = def.Label,
                        Utc = DateTime.UtcNow,
                        ThreadId = Thread.CurrentThread.ManagedThreadId,
                        InstanceType = instance == null ? null : instance.GetType().FullName,
                        Args = safeArgs,
                    };
                    def.Events.Enqueue(ev);
                    while (def.Events.Count > MaxEventsPerTrace) { def.Events.Dequeue(); def.Dropped++; }
                }
            }
            catch { /* prefix must never break the target method */ }
        }

        private static string SafeArg(object value)
        {
            if (value == null) return "null";
            try
            {
                if (value is string) return "string: \"" + ((string)value).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
                if (value is bool || value is char || value is byte || value is sbyte || value is short || value is ushort ||
                    value is int || value is uint || value is long || value is ulong || value is float || value is double || value is decimal)
                    return value.GetType().FullName + ": " + Convert.ToString(value, CultureInfo.InvariantCulture);
                Type type = value.GetType();
                if (type.IsEnum) return type.FullName + ": " + value.ToString();
                if (value is Type) return "Type: " + ((Type)value).FullName;
                return type.FullName + ": <" + type.Name + " 未记录，避免跨线程触碰 Unity 对象>";
            }
            catch
            {
                return "<参数格式化失败>";
            }
        }

        public void Dispose()
        {
            List<TraceDefinition> defs;
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                defs = new List<TraceDefinition>(traces.Values);
                traces.Clear();
                byMethod.Clear();
            }
            foreach (TraceDefinition def in defs)
            {
                try { harmony.Unpatch(def.Method, HarmonyPatchType.All, harmony.Id); } catch { }
            }
            if (ReferenceEquals(active, this)) active = null;
        }

        public sealed class TraceSnapshot
        {
            public string Id;
            public string Label;
            public MethodBase Method;
            public int EventCount;
            public long InvocationCount;
            public long Dropped;
        }

        private sealed class TraceDefinition
        {
            public string Id;
            public string Label;
            public MethodBase Method;
            public DateTime CreatedUtc;
            public readonly Queue<TraceEvent> Events = new Queue<TraceEvent>();
            public long InvocationCount;
            public long Dropped;
        }

        private sealed class TraceEvent
        {
            public long Seq;
            public string TraceId;
            public string Label;
            public DateTime Utc;
            public int ThreadId;
            public string InstanceType;
            public JsonArray Args;
        }
    }

    public static class TracePrefixes
    {
        public static void Prefix(object __instance, object[] __args, MethodBase __originalMethod)
        {
            TraceService service = TraceServiceActive;
            if (service != null) service.RecordInvocation(__originalMethod, __instance, __args);
        }

        private static TraceService TraceServiceActive
        {
            get { return TraceService.GetActive(); }
        }
    }
}
