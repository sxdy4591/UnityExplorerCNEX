using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Logging;
using UnityExplorer.Cnex.Runtime.Session;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    internal enum CallState
    {
        Queued,
        Running,
        Done,
        Cancelled,
    }

    public sealed class PendingCall
    {
        internal readonly object Sync = new object();
        internal CallState State = CallState.Queued;
        internal ToolResult Result;
        internal readonly ManualResetEvent Done = new ManualResetEvent(false);
        public readonly SessionContext Session;
        public readonly ToolDescriptor Tool;
        public readonly JsonObject Arguments;
        public readonly long RequestId;

        internal PendingCall(SessionContext session, ToolDescriptor tool, JsonObject arguments, long requestId)
        {
            Session = session;
            Tool = tool;
            Arguments = arguments;
            RequestId = requestId;
        }
    }

    /// <summary>
    /// Executes registry tools only on the Unity main thread. Network threads enqueue and wait with a timeout;
    /// once a call is Running it cannot be preempted (game code / Mono.CSharp cannot safely be aborted).
    /// </summary>
    public sealed class MainThreadDispatcher
    {
        private readonly ToolRegistry registry;
        private readonly CnexHost host;
        private readonly RuntimePolicy policy;
        private readonly AuditLog audit;
        private readonly object queueGate = new object();
        private readonly Queue<PendingCall> queue = new Queue<PendingCall>();
        private readonly int maxQueue;
        private readonly int maxPerTick;
        private readonly int timeBudgetMs;
        private int queuePeak;
        private long completedCalls;

        public MainThreadDispatcher(CnexHost host, ToolRegistry registry, RuntimePolicy policy, AuditLog audit,
            int maxQueue = 64, int maxPerTick = 4, int timeBudgetMs = 8)
        {
            this.host = host;
            this.registry = registry;
            this.policy = policy;
            this.audit = audit;
            this.maxQueue = maxQueue;
            this.maxPerTick = Math.Max(1, maxPerTick);
            this.timeBudgetMs = Math.Max(1, timeBudgetMs);
        }

        public int QueueLength { get { lock (queueGate) return queue.Count; } }
        public int QueuePeak { get { lock (queueGate) return queuePeak; } }
        public long CompletedCalls { get { return Interlocked.Read(ref completedCalls); } }

        public ToolResult InvokeBlocking(SessionContext session, ToolDescriptor descriptor, JsonObject arguments,
            long requestId, int timeoutMs)
        {
            if (policy.Paused)
                return ToolResult.Failure(CnexErrorCodes.PermissionDenied, "CNEX AI 运行时服务已暂停。请按暂停快捷键或恢复后再试。");
            if ((descriptor.ExecutesGameCode || descriptor.MutatesState) && !policy.AllowExperiments)
                return ToolResult.Failure(CnexErrorCodes.PermissionDenied, "当前配置禁止 AI 试验类工具（AllowExperiments=false）。");

            if (timeoutMs < 100) timeoutMs = 100;
            if (timeoutMs > descriptor.MaxTimeoutMs) timeoutMs = descriptor.MaxTimeoutMs;
            var pending = new PendingCall(session, descriptor, arguments ?? new JsonObject(), requestId);
            lock (queueGate)
            {
                if (queue.Count >= maxQueue)
                    return ToolResult.Failure(CnexErrorCodes.Busy, "工具队列已满，请稍后重试。", new JsonObject().Set("queueLength", queue.Count), true);
                queue.Enqueue(pending);
                if (queue.Count > queuePeak) queuePeak = queue.Count;
            }

            bool signaled;
            try { signaled = pending.Done.WaitOne(timeoutMs); }
            catch (ObjectDisposedException) { signaled = false; }

            lock (pending.Sync)
            {
                if (pending.State == CallState.Done)
                    return pending.Result;
                if (pending.State == CallState.Queued)
                {
                    pending.State = CallState.Cancelled;
                    return ToolResult.Failure(CnexErrorCodes.Timeout,
                        "请求在排队阶段超时，工具没有执行。可增大 timeoutMs 或稍后重试。",
                        new JsonObject().Set("execution", "not_started"), true)
                        .With("execution", "not_started");
                }
                if (pending.State == CallState.Running)
                {
                    return ToolResult.Failure(CnexErrorCodes.Timeout,
                        "请求已开始执行但未在等待时间内完成。代码/方法调用无法安全中止，副作用可能已经发生。",
                        new JsonObject().Set("execution", "running"), false)
                        .With("execution", "running")
                        .With("sideEffectsPossible", true);
                }
                if (pending.Result != null)
                    return pending.Result;
                return ToolResult.Failure(CnexErrorCodes.Timeout, "请求未完成。", new JsonObject().Set("execution", "unknown"));
            }
        }

        /// <summary>Main-thread pump, called from the plugin Update after it is running.</summary>
        public void Update()
        {
            int handled = 0;
            var stopwatch = Stopwatch.StartNew();
            while (handled < maxPerTick)
            {
                PendingCall work = null;
                lock (queueGate)
                {
                    if (queue.Count > 0) work = queue.Dequeue();
                }
                if (work == null) break;

                lock (work.Sync)
                {
                    if (work.State != CallState.Queued) continue;
                    work.State = CallState.Running;
                }

                var callWatch = Stopwatch.StartNew();
                ToolResult result = ExecuteSafely(work);
                callWatch.Stop();
                if (result.Meta == null) result = result.WithMeta(new JsonObject());
                result.Meta["durationMs"] = callWatch.ElapsedMilliseconds;

                lock (work.Sync)
                {
                    work.Result = result;
                    work.State = CallState.Done;
                }
                try { work.Done.Set(); } catch (ObjectDisposedException) { }
                Interlocked.Increment(ref completedCalls);
                RecordAudit(work, result, callWatch.ElapsedMilliseconds);
                handled++;

                if (stopwatch.ElapsedMilliseconds >= timeBudgetMs) break;
            }
        }

        private ToolResult ExecuteSafely(PendingCall work)
        {
            if (policy.Paused)
                return ToolResult.Failure(CnexErrorCodes.PermissionDenied, "CNEX AI 运行时服务已暂停。");
            if ((work.Tool.ExecutesGameCode || work.Tool.MutatesState) && !policy.AllowExperiments)
                return ToolResult.Failure(CnexErrorCodes.PermissionDenied, "当前配置禁止 AI 试验类工具（AllowExperiments=false）。");

            try
            {
                var context = new ToolCallContext(host, work.Session, work.Tool, work.RequestId);
                ToolResult result = work.Tool.Handler(context, work.Arguments);
                return result ?? ToolResult.Success(null);
            }
            catch (CnexToolException ex)
            {
                return ToolResult.Failure(ex.Code, ex.Message, ex.Detail, ex.Retryable);
            }
            catch (Exception ex)
            {
                return ToolResult.Failure(CnexErrorCodes.RuntimeException,
                    "工具执行失败：" + ex.GetType().Name + "：" + ex.Message,
                    ExceptionDetail(ex));
            }
        }

        public static JsonObject ExceptionDetail(Exception ex)
        {
            var detail = new JsonObject()
                .Set("exceptionType", ex.GetType().FullName)
                .Set("exceptionMessage", ex.Message);
            if (!string.IsNullOrEmpty(ex.StackTrace))
            {
                string stack = ex.StackTrace;
                if (stack.Length > 4000) stack = stack.Substring(0, 4000) + "…";
                detail.Set("stackTrace", stack);
            }
            return detail;
        }

        private void RecordAudit(PendingCall work, ToolResult result, long durationMs)
        {
            if (audit == null || !audit.Enabled) return;
            try
            {
                string arguments = Json.Serialize(work.Arguments ?? new JsonObject());
                if (arguments.Length > 1000) arguments = arguments.Substring(0, 1000) + "…";
                var entry = new JsonObject()
                    .Set("timeUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture))
                    .Set("requestId", work.RequestId)
                    .Set("sessionId", work.Session.Id)
                    .Set("tool", work.Tool.Name)
                    .Set("executesGameCode", work.Tool.ExecutesGameCode)
                    .Set("argumentsSummary", arguments)
                    .Set("ok", result.Ok)
                    .Set("durationMs", durationMs);
                if (!result.Ok && result.Error != null) entry.Set("errorCode", result.Error["code"]);
                audit.Record(entry);
            }
            catch { }
        }
    }
}
