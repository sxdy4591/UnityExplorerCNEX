using System;
using System.IO;
using BepInExLogger = BepInEx.Logging.Logger;
using UnityEngine;
using UnityExplorer.Cnex.Runtime.Logging;
using UnityExplorer.Cnex.Runtime.Analysis;
using UnityExplorer.Cnex.Runtime.Session;
using UnityExplorer.Cnex.Runtime.Tools;
using UnityExplorer.Cnex.Runtime.Transport;

namespace UnityExplorer.Cnex.Runtime
{
    /// <summary>
    /// Composition root of the independent BIE5 Mono runtime plugin. It has no compile-time reference
    /// to UnityExplorer's UI or Inspector classes, which keeps the runtime kernel a separate layer.
    /// </summary>
    public sealed class CnexHost : IDisposable
    {
        public const string Version = "0.2.0";

        public CnexHostOptions Options { get; private set; }
        public RuntimePolicy Policy { get; private set; }
        public LogRingBuffer Logs { get; private set; }
        public AuditLog Audit { get; private set; }
        public SessionManager Sessions { get; private set; }
        public ToolRegistry Tools { get; private set; }
        public TraceService Traces { get; private set; }
        public MainThreadDispatcher Dispatcher { get; private set; }
        public GatewayServer Gateway { get; private set; }
        public string AuditPath { get; private set; }

        private CnexBepInExLogListener logListener;
        private DateTime nextCleanupUtc;
        private bool started;
        private bool disposed;

        public CnexHost(CnexHostOptions options)
        {
            Options = options ?? new CnexHostOptions();
        }

        public int GatewayPort
        {
            get { return Gateway == null ? 0 : Gateway.Port; }
        }

        public bool IsStarted { get { return started; } }

        public bool Start()
        {
            if (started) return true;
            if (disposed) throw new ObjectDisposedException("CnexHost");
            try
            {
                Directory.CreateDirectory(Options.DataDirectory);
                Logs = new LogRingBuffer(Options.LogCapacity);
                Policy = new RuntimePolicy(Options.AllowExperiments);

                logListener = new CnexBepInExLogListener(Logs);
                BepInExLogger.Listeners.Add(logListener);
                Application.logMessageReceivedThreaded += OnUnityLog;

                Sessions = new SessionManager(TimeSpan.FromSeconds(Options.SessionTtlSeconds), Options.MaxHandlesPerSession);
                AuditPath = Path.Combine(Path.Combine(Options.DataDirectory, "audit"), "audit.jsonl");
                Audit = new AuditLog(AuditPath, Options.AuditEnabled);
                Tools = P0Tools.CreateRegistry();
                Traces = new TraceService();
                Dispatcher = new MainThreadDispatcher(this, Tools, Policy, Audit,
                    Options.MaxQueue, Options.MaxToolsPerTick, Options.TimeBudgetMs);
                Gateway = new GatewayServer(this);
                Gateway.Start();
                nextCleanupUtc = DateTime.UtcNow.AddSeconds(15);
                started = true;

                LogInfo("CNEX 运行时服务已启用（协议 v" +
                        Cnex.Protocol.FrameCodec.ProtocolVersion + "，端口 " + GatewayPort +
                        "，AllowExperiments=" + Policy.AllowExperiments + "）。AI 可直接试验游戏运行时状态；按 F8 或界面按钮可暂停。");
                LogInfo("CNEX 会话发现文件：" + Gateway.DiscoveryPath);
                LogInfo("CNEX 审计日志：" + AuditPath + (Options.AuditEnabled ? "（已启用）" : "（已禁用）"));
                return true;
            }
            catch (Exception ex)
            {
                LogError("CNEX 运行时服务启动失败，原版 UnityExplorer 仍可使用：" + ex);
                Cleanup();
                return false;
            }
        }

        /// <summary>Main-thread per-frame pump. Call from a Unity Update method.</summary>
        public void Update()
        {
            if (!started || disposed) return;
            Dispatcher.Update();
            if (DateTime.UtcNow >= nextCleanupUtc)
            {
                nextCleanupUtc = DateTime.UtcNow.AddSeconds(15);
                Sessions.RemoveExpired();
            }
        }

        public void Pause()
        {
            if (Policy == null || Policy.Paused) return;
            Policy.Paused = true;
            LogInfo("CNEX AI 运行时服务已暂停：拒绝新的工具调用，已开始的调用无法撤回。");
        }

        public void Resume()
        {
            if (Policy == null || !Policy.Paused) return;
            Policy.Paused = false;
            LogInfo("CNEX AI 运行时服务已恢复。");
        }

        public void TogglePaused()
        {
            if (Policy == null) return;
            if (Policy.Paused) Resume();
            else Pause();
        }

        public void SetPaused(bool paused)
        {
            if (paused) Pause();
            else Resume();
        }

        public void SetAllowExperiments(bool allow)
        {
            if (Policy == null) return;
            bool changed = Policy.AllowExperiments != allow;
            Policy.AllowExperiments = allow;
            if (changed)
                LogInfo("CNEX AllowExperiments 已切换为 " + allow + (allow ? "：代码执行/写入/调用工具可用。" : "：仅只读观察工具可用。"));
        }

        internal void LogInfo(string message)
        {
            try { if (Options.LogInfo != null) Options.LogInfo(message); } catch { }
        }

        internal void LogWarning(string message)
        {
            try { if (Options.LogWarning != null) Options.LogWarning(message); } catch { }
        }

        internal void LogError(string message)
        {
            try { if (Options.LogError != null) Options.LogError(message); } catch { }
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            var ring = Logs;
            if (ring == null) return;
            string level;
            if (type == LogType.Warning) level = "warning";
            else if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) level = "error";
            else level = "info";
            ring.Add(level, "unity", condition, stackTrace);
        }

        private void Cleanup()
        {
            started = false;
            var gateway = Gateway;
            Gateway = null;
            if (gateway != null) { try { gateway.Stop(); } catch { } }

            var traces = Traces;
            Traces = null;
            if (traces != null) { try { traces.Dispose(); } catch { } }

            if (logListener != null)
            {
                try { BepInExLogger.Listeners.Remove(logListener); } catch { }
                logListener = null;
            }
            try { Application.logMessageReceivedThreaded -= OnUnityLog; } catch { }

            var sessions = Sessions;
            Sessions = null;
            if (sessions != null) { try { sessions.DisposeAll(); } catch { } }

            var audit = Audit;
            Audit = null;
            if (audit != null) { try { audit.Dispose(); } catch { } }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Cleanup();
        }
    }
}
