using System;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Eval;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public static class EvalTools
    {
        public static void Register(ToolRegistry registry)
        {
            var props = new JsonObject()
                .Set("code", Schemas.StringProp("要让 Mono.CSharp 求值器编译并执行的 C# REPL 片段/表达式/语句。可用 Console.WriteLine 输出，表达式返回值会出现在 value。"))
                .Set("reset", Schemas.BoolProp("是否先重建本会话的求值器、清空已定义变量和 using，默认 false。"));
            registry.Register(new ToolDescriptor(
                "cnex_eval_csharp",
                "执行 C# 片段进行运行时试验",
                "在当前游戏进程主线程用独立 Mono.CSharp REPL 执行 C# 片段（每个 MCP/CLI 会话独立持久，reset=true 可清空）。自动导入 System/System.Linq/Collections/Reflection/UnityEngine。返回表达式值、Console 输出、编译器诊断与异常信息。会执行任意代码、立即生效且可能不可撤销；编译/运行出错的详情在 error.detail。",
                Schemas.Object(props, "code"), Handle,
                executesGameCode: true, defaultTimeoutMs: 30000, maxTimeoutMs: 120000));
        }

        private static ToolResult Handle(ToolCallContext context, JsonObject args)
        {
            string code = ToolArgs.String(args, "code", true);
            if (string.IsNullOrEmpty(code)) throw CnexToolException.InvalidArgument("code 不能为空。");
            bool reset = ToolArgs.Bool(args, "reset", false);
            if (reset) context.Session.ResetEvaluator();

            CnexEvaluator evaluator = context.Session.GetEvaluator();
            CnexEvalOutcome outcome = evaluator.Evaluate(code);
            var ctx = new ValueContext(context.Session);
            ctx.MaxStringChars = 8000;

            var detail = new JsonObject()
                .Set("compilerOutput", Clip(outcome.CompilerOutput, 8000, ctx, "compilerOutput"))
                .Set("stdOut", Clip(outcome.StdOut, 8000, ctx, "stdOut"))
                .Set("stdErr", Clip(outcome.StdErr, 8000, ctx, "stdErr"))
                .Set("errorCount", outcome.ErrorCount)
                .Set("warningCount", outcome.WarningCount);

            if (!outcome.Ok)
            {
                if (outcome.Error != null)
                {
                    detail.Set("exceptionType", outcome.Error.GetType().FullName)
                          .Set("exceptionMessage", outcome.Error.Message);
                    if (!string.IsNullOrEmpty(outcome.Error.StackTrace))
                        detail.Set("stackTrace", Clip(outcome.Error.StackTrace, 4000, ctx, "stackTrace"));
                    bool noDynamicCode = outcome.Error is PlatformNotSupportedException;
                    var error = ToolResult.Failure(
                        noDynamicCode ? CnexErrorCodes.Unsupported : CnexErrorCodes.RuntimeException,
                        noDynamicCode
                            ? "当前 Unity/Mono 运行时不支持动态程序集（System.Reflection.Emit 不可用），无法执行 cnex_eval_csharp。可改用 cnex_methods_invoke / cnex_members_set，或使用支持 SRE 的 Mono 宿主。"
                            : "C# 执行异常：" + outcome.Error.GetType().Name + "：" + outcome.Error.Message,
                        detail);
                    AddTruncation(error, ctx);
                    error.With("executesGameCode", true);
                    return error;
                }
                var compileError = ToolResult.Failure(CnexErrorCodes.CompileError,
                    "C# 编译失败，共 " + outcome.ErrorCount + " 个错误。请查看 error.detail.compilerOutput。", detail);
                AddTruncation(compileError, ctx);
                compileError.With("executesGameCode", true);
                return compileError;
            }

            var data = new JsonObject()
                .Set("value", ValueFormatter.Describe(outcome.Value, ctx))
                .Set("compilerOutput", detail["compilerOutput"])
                .Set("stdOut", detail["stdOut"])
                .Set("stdErr", detail["stdErr"])
                .Set("errorCount", outcome.ErrorCount)
                .Set("warningCount", outcome.WarningCount);
            var result = ToolResult.Success(data).With("executesGameCode", true).With("persistentSession", true);
            AddTruncation(result, ctx);
            return result;
        }

        private static string Clip(string text, int max, ValueContext ctx, string label)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (text.Length <= max) return text;
            ctx.MarkTruncated(label + " 超过 " + max + " 字符");
            return text.Substring(0, max) + "…";
        }

        private static void AddTruncation(ToolResult result, ValueContext ctx)
        {
            if (ctx.Truncated)
                result.With("truncated", true).With("truncationReason", ctx.TruncationReason);
        }
    }
}
