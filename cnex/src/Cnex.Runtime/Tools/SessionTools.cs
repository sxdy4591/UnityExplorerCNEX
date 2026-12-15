using System.Diagnostics;
using UnityEngine;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public static class SessionTools
    {
        public static void Register(ToolRegistry registry)
        {
            registry.Register(new ToolDescriptor(
                "cnex_session_get",
                "读取 CNEX 会话状态",
                "返回当前游戏进程、Unity/Mono/BepInEx 环境、插件版本、会话能力、暂停状态、日志序号和队列等概况。先调用它确认连接与能力。",
                Schemas.Object(null),
                Handle,
                executesGameCode: false,
                defaultTimeoutMs: 5000,
                maxTimeoutMs: 10000));
        }

        private static ToolResult Handle(ToolCallContext context, JsonObject args)
        {
            var host = context.Host;
            int pid;
            try { pid = Process.GetCurrentProcess().Id; } catch { pid = -1; }
            string processName = null;
            try { processName = Process.GetCurrentProcess().ProcessName; } catch { }
            var data = new JsonObject()
                .Set("plugin", "UnityExplorer CNEX Runtime")
                .Set("pluginVersion", CnexHost.Version)
                .Set("protocolVersion", FrameCodec.ProtocolVersion)
                .Set("sessionId", context.Session.Id)
                .Set("unityVersion", Application.unityVersion)
                .Set("productName", Application.productName)
                .Set("companyName", Application.companyName)
                .Set("platform", Application.platform.ToString())
                .Set("runtime", "Unity Mono / BepInEx 5")
                .Set("processId", pid)
                .Set("processName", processName)
                .Set("paused", host.Policy.Paused)
                .Set("allowExperiments", host.Policy.AllowExperiments)
                .Set("handlesInSession", context.Session.Handles.Count)
                .Set("liveSessions", host.Sessions.Count)
                .Set("latestLogSeq", host.Logs.LatestSeq)
                .Set("queueLength", host.Dispatcher.QueueLength)
                .Set("completedCalls", host.Dispatcher.CompletedCalls)
                .Set("gatewayPort", host.GatewayPort);
            return ToolResult.Success(data);
        }
    }
}
