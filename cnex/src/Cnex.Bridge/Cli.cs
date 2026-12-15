using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace UnityExplorer.Cnex.Bridge
{
    public static class Cli
    {
        public const int ExitOk = 0;
        public const int ExitUsageOrConnection = 2;
        public const int ExitToolError = 3;

        public static int Run(string[] args, TextReader input, TextWriter stdout, TextWriter stderr)
        {
            bool pretty = args.Contains("--pretty");
            try
            {
                ParsedCommand cmd = CommandLine.Parse(args);
                pretty = cmd.HasFlag("pretty");
                if (cmd.HasFlag("version"))
                {
                    stdout.WriteLine("cnex " + McpServer.ServerVersion + "（UnityExplorerCNEX）");
                    return ExitOk;
                }

                if (cmd.Positionals.Count == 0)
                {
                    PrintGeneralHelp(stdout);
                    return cmd.HasFlag("help") ? ExitOk : ExitUsageOrConnection;
                }

                string command = cmd.Positionals[0];
                if (cmd.HasFlag("help"))
                {
                    PrintCommandHelp(command, stdout);
                    return ExitOk;
                }

                switch (command)
                {
                    case "sessions": return Sessions(cmd, stdout);
                    case "doctor": return Doctor(cmd, stdout, stderr);
                    case "tools": return Tools(cmd, stdout, stderr);
                    case "pause": return SetPausedCommand(cmd, true, stdout, stderr);
                    case "resume": return SetPausedCommand(cmd, false, stdout, stderr);
                    case "call": return Call(cmd, stdout, stderr);
                    case "logs": return Logs(cmd, stdout, stderr);
                    case "mcp": return Mcp(cmd, input, stdout, stderr);
                    default:
                        throw new BridgeException("invalid_argument", $"未知命令 '{command}'。运行 `cnex --help` 查看用法。");
                }
            }
            catch (BridgeException ex)
            {
                if (args.Length > 0 && args[0] == "mcp")
                {
                    stderr.WriteLine("CNEX MCP 启动失败[" + ex.Code + "]：" + ex.Message);
                    return ExitUsageOrConnection;
                }
                return WriteCliError(ex.Code, ex.Message, pretty, stdout, stderr);
            }
            catch (Exception ex)
            {
                if (args.Length > 0 && args[0] == "mcp")
                {
                    stderr.WriteLine("CNEX MCP 内部错误：" + ex.Message);
                    return ExitUsageOrConnection;
                }
                return WriteCliError("internal_error", ex.GetType().Name + "：" + ex.Message, pretty, stdout, stderr);
            }
        }

        private static int Sessions(ParsedCommand cmd, TextWriter stdout)
        {
            List<GameSessionInfo> sessions = SessionDiscovery.Discover();
            if (cmd.HasFlag("human"))
            {
                if (sessions.Count == 0)
                {
                    stdout.WriteLine("未发现 CNEX 游戏会话。发现目录：" + SessionDiscovery.SessionsDirectory);
                    return ExitUsageOrConnection;
                }
                stdout.WriteLine("PID\t存活\t游戏\tUnity\t插件\t端口");
                foreach (var s in sessions)
                    stdout.WriteLine($"{s.Pid}\t{(s.Alive ? "是" : "否")}\t{s.ProductName}\t{s.UnityVersion}\t{s.PluginVersion}\t{s.Port}");
                return sessions.Any(s => s.Alive) ? ExitOk : ExitUsageOrConnection;
            }
            var arr = new JsonArray();
            foreach (var s in sessions)
            {
                arr.Add(new JsonObject
                {
                    ["pid"] = s.Pid,
                    ["alive"] = s.Alive,
                    ["processName"] = s.ProcessName,
                    ["productName"] = s.ProductName,
                    ["unityVersion"] = s.UnityVersion,
                    ["pluginVersion"] = s.PluginVersion,
                    ["runtime"] = s.Runtime,
                    ["port"] = s.Port,
                    ["startedUtc"] = s.StartedUtc,
                    ["filePath"] = s.FilePath,
                });
            }
            var result = new JsonObject
            {
                ["sessions"] = arr,
                ["count"] = arr.Count,
                ["dataDirectory"] = SessionDiscovery.DataDirectory,
            };
            WriteNode(stdout, result, cmd.HasFlag("pretty"));
            return arr.Count > 0 ? ExitOk : ExitUsageOrConnection;
        }

        private static int Doctor(ParsedCommand cmd, TextWriter stdout, TextWriter stderr)
        {
            GameSessionInfo info = SessionDiscovery.Resolve(CommandLine.OptionalInt(cmd, "pid"));
            using GatewayClient client = OpenClient(info, cmd);
            ToolListing listing = client.ListTools();
            var names = new JsonArray();
            foreach (JsonNode? n in listing.Tools)
                names.Add(n?["name"]?.GetValue<string>() ?? "");
            var result = new JsonObject
            {
                ["ok"] = true,
                ["pid"] = info.Pid,
                ["productName"] = info.ProductName,
                ["unityVersion"] = info.UnityVersion,
                ["server"] = new JsonObject
                {
                    ["name"] = client.ServerName,
                    ["version"] = client.ServerVersion,
                    ["protocol"] = client.Protocol,
                },
                ["sessionId"] = client.SessionId,
                ["paused"] = listing.Paused,
                ["allowExperiments"] = listing.AllowExperiments,
                ["toolCount"] = listing.Tools.Count,
                ["tools"] = names,
                ["dataDirectory"] = SessionDiscovery.DataDirectory,
            };
            if (cmd.HasFlag("human"))
            {
                stdout.WriteLine($"已连接: PID {info.Pid} {info.ProductName} | Unity {info.UnityVersion}");
                stdout.WriteLine($"服务端: {client.ServerName} {client.ServerVersion} | 协议 v{client.Protocol} | 会话 {client.SessionId}");
                stdout.WriteLine($"状态: {(listing.Paused ? "已暂停" : "运行中")} | 试验工具: {(listing.AllowExperiments ? "允许" : "禁止")} | 工具数 {listing.Tools.Count}");
            }
            else WriteNode(stdout, result, cmd.HasFlag("pretty"));
            return ExitOk;
        }

        private static int Tools(ParsedCommand cmd, TextWriter stdout, TextWriter stderr)
        {
            GameSessionInfo info = SessionDiscovery.Resolve(CommandLine.OptionalInt(cmd, "pid"));
            using GatewayClient client = OpenClient(info, cmd);
            ToolListing listing = client.ListTools();
            if (cmd.HasFlag("human"))
            {
                stdout.WriteLine($"工具（会话 {client.SessionId}，暂停={listing.Paused}，允许试验={listing.AllowExperiments}）：");
                foreach (JsonNode? n in listing.Tools)
                {
                    var t = n as JsonObject;
                    string name = t?["name"]?.GetValue<string>() ?? "";
                    string title = t?["title"]?.GetValue<string>() ?? "";
                    bool executes = t?["executesGameCode"]?.GetValue<bool>() ?? false;
                    stdout.WriteLine($"{(executes ? "[代码]" : "[只读]")} {name}  {title}");
                }
            }
            else
            {
                var result = new JsonObject
                {
                    ["ok"] = true,
                    ["tools"] = listing.Tools.DeepClone(),
                    ["paused"] = listing.Paused,
                    ["allowExperiments"] = listing.AllowExperiments,
                };
                WriteNode(stdout, result, cmd.HasFlag("pretty"));
            }
            return ExitOk;
        }

        private static int Call(ParsedCommand cmd, TextWriter stdout, TextWriter stderr)
        {
            if (cmd.Positionals.Count < 2)
                throw new BridgeException("invalid_argument", "用法：cnex call <tool> [--args '<JSON>'] [--pid N] [--pretty]");
            string toolName = cmd.Positionals[1];
            JsonObject arguments = ReadToolArguments(cmd);
            int? timeout = CommandLine.OptionalInt(cmd, "timeout");
            if (timeout.HasValue && (timeout.Value < 100 || timeout.Value > 600000))
                throw new BridgeException("invalid_argument", "--timeout 必须在 100 到 600000 之间。");

            GameSessionInfo info = SessionDiscovery.Resolve(CommandLine.OptionalInt(cmd, "pid"));
            using GatewayClient client = OpenClient(info, cmd);
            GatewayReply reply = client.CallTool(toolName, arguments, timeout);
            return PrintReply(reply, cmd.HasFlag("pretty"), stdout, stderr);
        }

        private static int SetPausedCommand(ParsedCommand cmd, bool paused, TextWriter stdout, TextWriter stderr)
        {
            GameSessionInfo info = SessionDiscovery.Resolve(CommandLine.OptionalInt(cmd, "pid"));
            using GatewayClient client = OpenClient(info, cmd);
            bool state = client.SetPaused(paused);
            var result = new JsonObject
            {
                ["ok"] = true,
                ["data"] = new JsonObject { ["paused"] = state },
            };
            if (cmd.HasFlag("human"))
                stdout.WriteLine(state ? "CNEX AI 运行时服务已暂停：新的工具调用会被拒绝。" : "CNEX AI 运行时服务已恢复。");
            else WriteNode(stdout, result, cmd.HasFlag("pretty"));
            return ExitOk;
        }

        private static int Logs(ParsedCommand cmd, TextWriter stdout, TextWriter stderr)
        {
            var args = new JsonObject();
            long? after = CommandLine.OptionalLong(cmd, "after-seq");
            if (after.HasValue) args["afterSeq"] = after.Value;
            int? limit = CommandLine.OptionalInt(cmd, "limit");
            if (limit.HasValue) args["limit"] = limit.Value;
            string? level = cmd.Value("level");
            if (!string.IsNullOrEmpty(level)) args["level"] = level;
            string? query = cmd.Value("query");
            if (!string.IsNullOrEmpty(query)) args["query"] = query;
            string? source = cmd.Value("source");
            if (!string.IsNullOrEmpty(source)) args["source"] = source;

            GameSessionInfo info = SessionDiscovery.Resolve(CommandLine.OptionalInt(cmd, "pid"));
            using GatewayClient client = OpenClient(info, cmd);
            GatewayReply reply = client.CallTool("cnex_logs_tail", args, 20000);
            return PrintReply(reply, cmd.HasFlag("pretty"), stdout, stderr);
        }

        private static int Mcp(ParsedCommand cmd, TextReader input, TextWriter stdout, TextWriter stderr)
        {
            // Do not require a running game at MCP startup. DSH mounts this server once at profile start;
            // it reports an empty tool list while disconnected and pushes tools/list_changed when a game appears.
            var server = new McpServer(
                CommandLine.OptionalInt(cmd, "pid"),
                cmd.Value("session"),
                cmd.HasFlag("new-session"),
                cmd.HasFlag("verbose"),
                stderr);
            return server.Run(input, stdout);
        }

        private static GatewayClient OpenClient(GameSessionInfo info, ParsedCommand cmd)
        {
            string? resume = cmd.Value("session");
            if (string.IsNullOrEmpty(resume) && !cmd.HasFlag("new-session"))
                resume = CliSessionStore.Get(info.Pid);
            var client = new GatewayClient(info, resume);
            CliSessionStore.Set(info.Pid, client.SessionId);
            return client;
        }

        private static JsonObject ReadToolArguments(ParsedCommand cmd)
        {
            string? inline = cmd.Value("args");
            string? file = cmd.Value("args-file");
            if (!string.IsNullOrEmpty(inline) && !string.IsNullOrEmpty(file))
                throw new BridgeException("invalid_argument", "--args 和 --args-file 只能用一个。");
            string? text = null;
            if (!string.IsNullOrEmpty(file))
            {
                if (!File.Exists(file)) throw new BridgeException("invalid_argument", "--args-file 不存在：" + file);
                text = File.ReadAllText(file, Encoding.UTF8);
            }
            else if (!string.IsNullOrEmpty(inline)) text = inline;
            if (string.IsNullOrEmpty(text)) return new JsonObject();
            JsonNode? node;
            try { node = JsonNode.Parse(text); }
            catch (Exception ex) { throw new BridgeException("invalid_argument", "工具参数不是有效 JSON：" + ex.Message); }
            if (node is not JsonObject obj)
                throw new BridgeException("invalid_argument", "工具参数必须是 JSON 对象，例如 '{\"limit\":10}'。");
            return obj;
        }

        private static int PrintReply(GatewayReply reply, bool pretty, TextWriter stdout, TextWriter stderr)
        {
            var envelope = new JsonObject { ["ok"] = reply.Ok };
            if (reply.Ok) envelope["data"] = reply.Data?.DeepClone();
            else envelope["error"] = reply.Error?.DeepClone();
            if (reply.Meta != null) envelope["meta"] = reply.Meta.DeepClone();
            if (pretty) stdout.WriteLine(BridgeJson.Serialize(envelope, true));
            else stdout.WriteLine(BridgeJson.Serialize(envelope));
            if (!reply.Ok)
                stderr.WriteLine("工具错误[" + reply.ErrorCode + "]：" + reply.ErrorMessage);
            return reply.Ok ? ExitOk : ExitToolError;
        }

        private static int WriteCliError(string code, string message, bool pretty, TextWriter stdout, TextWriter stderr)
        {
            var envelope = new JsonObject
            {
                ["ok"] = false,
                ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
            };
            if (pretty) stdout.WriteLine(BridgeJson.Serialize(envelope, true));
            else stdout.WriteLine(BridgeJson.Serialize(envelope));
            stderr.WriteLine("错误[" + code + "]：" + message);
            return ExitUsageOrConnection;
        }

        private static void WriteNode(TextWriter stdout, JsonNode node, bool pretty)
        {
            stdout.WriteLine(pretty ? BridgeJson.Serialize(node, true) : BridgeJson.Serialize(node));
        }

        private static void PrintGeneralHelp(TextWriter o)
        {
            o.WriteLine("UnityExplorerCNEX — AI 开发 BepInEx 5 Mono Mod 的运行时探查/试验边车（cnex " + McpServer.ServerVersion + "）");
            o.WriteLine();
            o.WriteLine("用法：cnex <命令> [选项]");
            o.WriteLine("  sessions  列出发现文件中的游戏会话（不输出令牌）");
            o.WriteLine("  doctor    检查连接、握手、暂停/试验权限与工具清单");
            o.WriteLine("  tools     读取游戏内工具注册表（单一事实源）");
            o.WriteLine("  pause     暂停 AI 工具调用（拒绝新请求；不会中断已开始的代码）");
            o.WriteLine("  resume    恢复 AI 工具调用");
            o.WriteLine("  call <工具> [--args '<JSON>' | --args-file <文件>]  调用一个运行时工具");
            o.WriteLine("  logs      便捷读取新增日志（等价于 call cnex_logs_tail 的过滤参数）");
            o.WriteLine("  mcp       在 stdin/stdout 上运行 MCP stdio 服务器（stdout 只输出协议）");
            o.WriteLine();
            o.WriteLine("全局选项：--pid <整数> 显式选择游戏进程；--session <id> 恢复逻辑会话；--new-session 新建会话；--pretty 缩进输出；--human 中文表格；--help；--version。");
            o.WriteLine("连接/调用选项：--timeout <毫秒>（call）；logs 支持 --after-seq --limit --level --query --source。");
            o.WriteLine("环境变量：CNEX_DATA_DIR 可覆盖发现/审计根目录（默认 %LOCALAPPDATA%\\UnityExplorerCNEX）。");
            o.WriteLine();
            o.WriteLine("退出码：0 成功；2 用法/发现/连接错误；3 工具执行返回 ok=false。");
            o.WriteLine("示例：");
            o.WriteLine("  cnex sessions");
            o.WriteLine("  cnex doctor --pid 1234 --human");
            o.WriteLine("  cnex call cnex_session_get --pretty");
        }

        private static void PrintCommandHelp(string command, TextWriter o)
        {
            switch (command)
            {
                case "call":
                    o.WriteLine("用法：cnex call <tool> [--args '<JSON>' | --args-file <path>] [--pid N] [--timeout ms] [--pretty] [--new-session]");
                    o.WriteLine("退出码：0 成功；2 连接/参数错误；3 工具返回 ok=false。");
                    o.WriteLine("示例：cnex call cnex_types_search --args '{\"query\":\"TestHealth\",\"limit\":10}' --pretty");
                    break;
                case "logs":
                    o.WriteLine("用法：cnex logs [--pid N] [--after-seq 0] [--limit 50] [--level info|warning|error|debug] [--query 文本] [--source unity|bepinex] [--pretty]");
                    break;
                case "mcp":
                    o.WriteLine("用法：cnex mcp [--pid N] [--session id | --new-session] [--verbose]");
                    o.WriteLine("服务器可先于游戏启动：无游戏时工具列表为空，唯一 CNEX 游戏出现后自动连接并发送 tools/list_changed；多游戏时用 --pid 固定目标。");
                    o.WriteLine("MCP 配置示例（Windows）：");
                    o.WriteLine("  {\"command\":\"cnex\",\"args\":[\"mcp\",\"--pid\",\"1234\"]}");
                    o.WriteLine("stdout 专用于 JSON-RPC 协议；诊断信息只写 stderr。");
                    break;
                case "sessions":
                    o.WriteLine("用法：cnex sessions [--pretty] [--human]");
                    break;
                case "doctor":
                    o.WriteLine("用法：cnex doctor [--pid N] [--pretty] [--human]");
                    break;
                case "tools":
                    o.WriteLine("用法：cnex tools [--pid N] [--pretty] [--human]");
                    break;
                case "pause":
                case "resume":
                    o.WriteLine("用法：cnex " + command + " [--pid N] [--human]");
                    o.WriteLine("操作者控制：暂停后网关立即拒绝新的工具调用；已开始执行的代码/方法不能被安全中止。");
                    break;
                default:
                    PrintGeneralHelp(o);
                    break;
            }
        }
    }
}
