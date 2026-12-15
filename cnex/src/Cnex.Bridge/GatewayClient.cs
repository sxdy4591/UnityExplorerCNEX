using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using FrameCodec = UnityExplorer.Cnex.Protocol.FrameCodec;

namespace UnityExplorer.Cnex.Bridge
{
    public sealed class GatewayReply
    {
        public bool Ok { get; init; }
        public JsonNode? Data { get; init; }
        public JsonNode? Error { get; init; }
        public JsonNode? Meta { get; init; }

        public string ErrorCode => Error is JsonObject o ? (o["code"]?.GetValue<string>() ?? "error") : "error";
        public string ErrorMessage => Error is JsonObject o ? (o["message"]?.GetValue<string>() ?? "未知工具错误") : "未知工具错误";
    }

    public sealed class ToolListing
    {
        public JsonArray Tools { get; init; } = new JsonArray();
        public bool Paused { get; init; }
        public bool AllowExperiments { get; init; }
    }

    /// <summary>
    /// Synchronous gateway client for the loopback framed-JSON protocol. One request is in flight at a time;
    /// this is intentional so response ordering is trivial and CLI/MCP calls stay serialized per connection.
    /// </summary>
    public sealed class GatewayClient : IDisposable
    {
        private readonly GameSessionInfo info;
        private readonly TcpClient tcp;
        private readonly NetworkStream stream;
        private long nextId;
        private bool disposed;

        public string SessionId { get; private set; } = "";
        public string ServerName { get; private set; } = "";
        public string ServerVersion { get; private set; } = "";
        public int Protocol { get; private set; }
        public bool Paused { get; private set; }
        public bool AllowExperiments { get; private set; }

        public GatewayClient(GameSessionInfo info, string? resumeSessionId = null)
        {
            this.info = info;
            tcp = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                tcp.NoDelay = true;
                tcp.Connect(IPAddress.Loopback, info.Port);
                stream = tcp.GetStream();
                stream.ReadTimeout = 5000;
                stream.WriteTimeout = 5000;
                SendHello(resumeSessionId);
            }
            catch (BridgeException)
            {
                tcp.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                tcp.Dispose();
                throw new BridgeException("not_found", $"连接 PID {info.Pid} 的 CNEX 网关失败：{ex.Message}。请确认游戏仍在运行并检查发现文件是否过期。");
            }
        }

        private void SendHello(string? resumeSessionId)
        {
            var hello = new JsonObject
            {
                ["type"] = "hello",
                ["protocol"] = FrameCodec.ProtocolVersion,
                ["token"] = info.Token,
                ["client"] = new JsonObject { ["name"] = "cnex-bridge/0.2.0" },
            };
            if (!string.IsNullOrEmpty(resumeSessionId)) hello["sessionId"] = resumeSessionId;
            FrameCodec.WriteFrame(stream, hello.ToJsonString());

            string? text = FrameCodec.ReadFrame(stream, 64 * 1024);
            if (text == null) throw new BridgeException("protocol_error", "游戏网关在握手时关闭了连接。");
            JsonObject? response;
            try { response = JsonNode.Parse(text) as JsonObject; }
            catch (Exception ex) { throw new BridgeException("protocol_error", "游戏网关握手响应不是有效 JSON：" + ex.Message); }
            if (response == null) throw new BridgeException("protocol_error", "游戏网关握手响应不是 JSON 对象。");
            bool ok = response["ok"]?.GetValue<bool>() ?? false;
            if (!ok)
            {
                string code = response["error"]?["code"]?.GetValue<string>() ?? "protocol_error";
                string message = response["error"]?["message"]?.GetValue<string>() ?? "游戏网关握手失败。";
                throw new BridgeException(code, message);
            }
            SessionId = response["sessionId"]?.GetValue<string>() ?? "";
            Protocol = response["protocol"]?.GetValue<int>() ?? 0;
            Paused = response["paused"]?.GetValue<bool>() ?? false;
            AllowExperiments = response["allowExperiments"]?.GetValue<bool>() ?? false;
            ServerName = response["server"]?["name"]?.GetValue<string>() ?? "";
            ServerVersion = response["server"]?["version"]?.GetValue<string>() ?? "";
            if (Protocol != FrameCodec.ProtocolVersion)
                throw new BridgeException("unsupported", $"协议版本不一致：网关 {Protocol}，边车 {FrameCodec.ProtocolVersion}。");
            stream.ReadTimeout = 30000;
        }

        public ToolListing ListTools()
        {
            JsonObject response = SendRequest("tools.list", new JsonObject(), 15000);
            bool ok = response["ok"]?.GetValue<bool>() ?? false;
            if (!ok) throw ReplyException(response);
            var tools = response["data"]?["tools"] as JsonArray ?? new JsonArray();
            JsonNode? meta = response["meta"];
            bool paused = meta?["paused"]?.GetValue<bool>() ?? Paused;
            bool allow = meta?["allowExperiments"]?.GetValue<bool>() ?? AllowExperiments;
            Paused = paused;
            AllowExperiments = allow;
            return new ToolListing { Tools = (JsonArray)tools.DeepClone(), Paused = paused, AllowExperiments = allow };
        }

        public GatewayReply CallTool(string name, JsonObject? arguments, int? timeoutMs = null)
        {
            var p = new JsonObject
            {
                ["name"] = name,
                ["arguments"] = arguments?.DeepClone() ?? new JsonObject(),
            };
            if (timeoutMs.HasValue) p["timeoutMs"] = timeoutMs.Value;
            int waitMs = Math.Max(15000, (timeoutMs ?? 30000) + 5000);
            JsonObject response = SendRequest("tools.call", p, waitMs);
            return new GatewayReply
            {
                Ok = response["ok"]?.GetValue<bool>() ?? false,
                Data = response["data"]?.DeepClone(),
                Error = response["error"]?.DeepClone(),
                Meta = response["meta"]?.DeepClone(),
            };
        }

        public JsonObject Ping()
        {
            JsonObject response = SendRequest("ping", new JsonObject(), 5000);
            if (!(response["ok"]?.GetValue<bool>() ?? false)) throw ReplyException(response);
            return (JsonObject)(response["data"]?.DeepClone() ?? new JsonObject());
        }

        public bool SetPaused(bool paused)
        {
            JsonObject response = SendRequest("session.setPaused", new JsonObject { ["paused"] = paused }, 5000);
            if (!(response["ok"]?.GetValue<bool>() ?? false)) throw ReplyException(response);
            bool value = response["data"]?["paused"]?.GetValue<bool>() ?? paused;
            Paused = value;
            return value;
        }

        private JsonObject SendRequest(string method, JsonObject parameters, int readTimeoutMs)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GatewayClient));
            long id = ++nextId;
            var request = new JsonObject
            {
                ["type"] = "request",
                ["id"] = id,
                ["method"] = method,
                ["params"] = parameters,
            };
            try
            {
                stream.ReadTimeout = readTimeoutMs;
                stream.WriteTimeout = 10000;
                FrameCodec.WriteFrame(stream, request.ToJsonString());
                string? text = FrameCodec.ReadFrame(stream, FrameCodec.MaxFrameBytes);
                if (text == null) throw new BridgeException("protocol_error", "游戏网关意外关闭了连接。");
                JsonObject? response = JsonNode.Parse(text) as JsonObject;
                if (response == null) throw new BridgeException("protocol_error", "游戏网关响应不是 JSON 对象。");
                long responseId = response["id"]?.GetValue<long>() ?? -1;
                if (responseId != id) throw new BridgeException("protocol_error", $"响应 id 不匹配：请求 {id}，收到 {responseId}。");
                return response;
            }
            catch (IOException ex) when (IsTimeout(ex))
            {
                throw new BridgeException("timeout", $"在 {readTimeoutMs} ms 内没有收到游戏网关响应：{ex.Message}。游戏可能仍在执行长操作，副作用可能已发生。");
            }
            catch (IOException ex)
            {
                throw new BridgeException("protocol_error", "与游戏网关通信失败：" + ex.Message);
            }
            catch (InvalidDataException ex)
            {
                throw new BridgeException("protocol_error", "收到无效的协议帧：" + ex.Message);
            }
        }

        private static bool IsTimeout(IOException ex)
        {
            return ex.InnerException is SocketException se && se.SocketErrorCode == SocketError.TimedOut;
        }

        private static BridgeException ReplyException(JsonObject response)
        {
            string code = response["error"]?["code"]?.GetValue<string>() ?? "error";
            string message = response["error"]?["message"]?.GetValue<string>() ?? "游戏网关返回错误。";
            return new BridgeException(code, message);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { stream?.Dispose(); } catch { }
            try { tcp.Dispose(); } catch { }
        }
    }
}
