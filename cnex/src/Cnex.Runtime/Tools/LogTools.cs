using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public static class LogTools
    {
        public static void Register(ToolRegistry registry)
        {
            var props = new JsonObject()
                .Set("afterSeq", Schemas.IntProp("只看序号大于该值的日志。省略时返回最新的 limit 条；传 0 从最早可用日志开始。"))
                .Set("limit", Schemas.IntProp("最多返回条数，默认 50，最大 200。"))
                .Set("level", Schemas.WithEnum(Schemas.StringProp("按级别过滤，可省略。"), "debug", "info", "warning", "error"))
                .Set("query", Schemas.StringProp("按消息文本做不区分大小写的子串过滤，可省略。"))
                .Set("source", Schemas.StringProp("按来源做不区分大小写的子串过滤（如 unity、bepinex、bepinex:UnityExplorer），可省略。"));

            registry.Register(new ToolDescriptor(
                "cnex_logs_tail",
                "增量读取运行时日志",
                "读取 CNEX 启动后捕获的 BepInEx 与 Unity 日志（带递增序号）。先调用 cnex_session_get 获取最新 latestLogSeq，试验后再用 afterSeq=旧序号 读取新增日志。日志有上限，超限会返回 truncated。",
                Schemas.Object(props),
                Handle,
                executesGameCode: false,
                defaultTimeoutMs: 10000,
                maxTimeoutMs: 30000));
        }

        private static ToolResult Handle(ToolCallContext context, JsonObject args)
        {
            int limit = ToolArgs.Int(args, "limit", 50, 1, 200);
            bool hasAfter = args.ContainsKey("afterSeq") && args["afterSeq"] != null;
            long afterSeq = hasAfter ? ToolArgs.Long(args, "afterSeq", -1, 0, long.MaxValue) : -1;
            string level = ToolArgs.String(args, "level", false, null);
            string query = ToolArgs.String(args, "query", false, null);
            string source = ToolArgs.String(args, "source", false, null);
            long latest;
            bool truncated;
            var entries = context.Host.Logs.Tail(afterSeq, limit, level, query, source, out latest, out truncated);
            var arr = new JsonArray();
            for (int i = 0; i < entries.Count; i++) arr.Add(entries[i].ToJson());
            long nextSeq = entries.Count > 0 ? entries[entries.Count - 1].Seq : (hasAfter ? afterSeq : latest);
            var data = new JsonObject()
                .Set("entries", arr)
                .Set("count", entries.Count)
                .Set("latestSeq", latest)
                .Set("nextSeq", nextSeq)
                .Set("truncated", truncated);
            return ToolResult.Success(data).With("truncated", truncated);
        }
    }
}
