using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Analysis;
using UnityExplorer.Cnex.Runtime.Inspection;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>Code understanding (IL, references) and bounded Harmony invocation tracing.</summary>
    public sealed class CodeTools
    {
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;
        private readonly object scanGate = new object();

        public CodeTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            var ilProps = new JsonObject()
                .Set("method", Schemas.StringProp("方法/构造函数的 memberRef，例如 Assembly-CSharp::Foo|method:Bar(System.Int32)。"))
                .Set("maxInstructions", Schemas.IntProp("最多返回多少条 IL 指令，默认 400，最大 2000；超出会标记 truncated=true。"));
            registry.Register(new ToolDescriptor(
                "cnex_method_il",
                "查看方法 IL",
                "用依赖内置的元数据解码器返回方法/构造函数的 IL 指令、局部变量和异常处理子句。这是低层 IL 视图（不是高级 C# 反编译）；可用于确认 getter/setter、刷新方法、条件分支和调用点。token 会尽量解析为类型/字段/方法名；泛型/异常时保留 token。只读。",
                Schemas.Object(ilProps, "method"), MethodIl,
                defaultTimeoutMs: 20000, maxTimeoutMs: 60000));

            var refProps = new JsonObject()
                .Set("member", Schemas.StringProp("可选：要查引用的方法/构造函数/字段 memberRef。属性请查其 get_/set_ 访问器方法。"))
                .Set("type", Schemas.StringProp("可选：要查引用的类型 typeId。"))
                .Set("assembly", Schemas.StringProp("可选：只扫描程序集名包含该子串的程序集；默认扫描非系统/引擎/框架程序集（含 Assembly-CSharp 与第三方 Mod）。传 * 扫描全部已加载程序集。"))
                .Set("limit", Schemas.IntProp("最多返回多少条引用，默认 100，最大 300。"))
                .Set("timeBudgetMs", Schemas.IntProp("扫描时间预算，默认 1500ms，最大 5000ms；超时会 truncated=true。"));
            registry.Register(new ToolDescriptor(
                "cnex_find_references",
                "查找 IL 中对成员/类型的引用（调用方）",
                "扫描方法体 IL 的 token 操作数，找出调用/引用指定方法、构造函数、字段或类型的调用方（反向调用图/引用搜索）。默认范围是游戏与 Mod 程序集；可指定 assembly 或 *。不索引签名、属性/特性、字符串字面量；属性访问会体现为 get_/set_ 方法。主线程有时间预算，超时截断并标记 truncated。只读。",
                Schemas.Object(refProps), FindReferences,
                defaultTimeoutMs: 20000, maxTimeoutMs: 30000));

            var tmProps = new JsonObject()
                .Set("method", Schemas.StringProp("要追踪的方法/构造函数 memberRef（不支持开放泛型、抽象/接口方法）。"))
                .Set("label", Schemas.StringProp("可选：人类可读的追踪标签，默认方法名。"));
            registry.Register(new ToolDescriptor(
                "cnex_trace_method",
                "添加方法调用追踪（Harmony 前缀）",
                "在目标方法上添加 Harmony Prefix，记录每次调用的递增序号、时间、线程、实例类型和安全参数摘要（只记录基元/字符串/枚举/类型，不跨线程读取 Unity 对象）。每个追踪保留最近 200 条，不记录返回值、不阻止原方法。会产生开销并与其他 Harmony 补丁共存；用 cnex_trace_events 读取，cnex_trace_remove 移除。",
                Schemas.Object(tmProps, "method"), TraceMethod,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var teProps = new JsonObject()
                .Set("traceId", Schemas.StringProp("可选：只读该追踪；省略则读取全部活动追踪的合并事件。"))
                .Set("afterSeq", Schemas.IntProp("可选：只返回 seq 大于该值的增量事件，默认 0。"))
                .Set("limit", Schemas.IntProp("本次最多返回事件数，默认 50，最大 200。"));
            registry.Register(new ToolDescriptor(
                "cnex_trace_events",
                "读取方法追踪事件",
                "读取 cnex_trace_method 捕获的调用事件，可按 traceId 与 afterSeq 增量过滤。事件只包含安全的参数摘要（不会对 UnityEngine.Object 取 name 等跨线程操作）。若有更多事件 hasMore=true，用最后一条 seq 作为下一次 afterSeq。只读。",
                Schemas.Object(teProps), TraceEvents,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            registry.Register(new ToolDescriptor(
                "cnex_trace_list",
                "列出活动方法追踪",
                "列出当前会话进程中所有活动的 Harmony 调用追踪：traceId、标签、方法、创建时间、事件数量、累计调用数与被环形缓冲丢弃的数量。只读。",
                Schemas.Object(null), TraceList,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            registry.Register(new ToolDescriptor(
                "cnex_trace_remove",
                "移除方法调用追踪",
                "移除一个 cnex_trace_method 添加的 Harmony Prefix 追踪，并释放其事件缓冲。需要 traceId（来自 cnex_trace_method 或 cnex_trace_list）。",
                Schemas.Object(new JsonObject().Set("traceId", Schemas.StringProp("cnex_trace_method 返回的 traceId。")), "traceId"), TraceRemove,
                mutatesState: true,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));
        }

        private MethodBase ResolveMethod(string memberRef)
        {
            MemberInfo member = ReflectionHelpers.ResolveMemberRef(index, memberRef);
            var method = member as MethodBase;
            if (method == null)
                throw CnexToolException.InvalidArgument("member 必须指向方法/构造函数，实际为 " + member.MemberType + "。");
            return method;
        }

        private ToolResult MethodIl(ToolCallContext context, JsonObject args)
        {
            MethodBase method = ResolveMethod(ToolArgs.String(args, "method", true));
            int maxInstructions = ToolArgs.Int(args, "maxInstructions", 400, 1, 2000);
            MethodBody body;
            try { body = method.GetMethodBody(); }
            catch (Exception ex) { throw CnexToolException.Unsupported("无法读取方法体：" + ex.Message); }
            if (body == null)
                throw CnexToolException.Unsupported("方法没有 IL 方法体（abstract/interface/native/extern 或泛型开放定义）。");

            int count;
            bool truncated;
            string il;
            try { il = IlDisassembler.Disassemble(method, maxInstructions, out count, out truncated); }
            catch (Exception ex) { throw new CnexToolException(CnexErrorCodes.Unsupported, "IL 解码失败：" + ex.Message); }

            var locals = new JsonArray();
            if (body.LocalVariables != null)
            {
                for (int i = 0; i < body.LocalVariables.Count; i++)
                {
                    LocalVariableInfo local = body.LocalVariables[i];
                    locals.Add(new JsonObject()
                        .Set("index", local.LocalIndex)
                        .Set("type", local.LocalType.FullName ?? local.LocalType.Name)
                        .Set("isPinned", local.IsPinned));
                }
            }
            var clauses = new JsonArray();
            foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
            {
                var c = new JsonObject()
                    .Set("flags", clause.Flags.ToString())
                    .Set("tryOffset", clause.TryOffset)
                    .Set("tryLength", clause.TryLength)
                    .Set("handlerOffset", clause.HandlerOffset)
                    .Set("handlerLength", clause.HandlerLength);
                if (clause.CatchType != null) c.Set("catchType", clause.CatchType.FullName ?? clause.CatchType.Name);
                clauses.Add(c);
            }
            var data = new JsonObject()
                .Set("method", ReflectionHelpers.MemberJson(method.DeclaringType, method))
                .Set("module", method.Module.ScopeName)
                .Set("il", il)
                .Set("instructionCount", count)
                .Set("truncated", truncated)
                .Set("locals", locals)
                .Set("exceptionClauses", clauses)
                .Set("note", "这是 IL 指令视图；不还原高级 C# 语法/局部变量名（局部变量显示为 V_*）。");
            return ToolResult.Success(data);
        }

        private ToolResult FindReferences(ToolCallContext context, JsonObject args)
        {
            string memberRef = ToolArgs.String(args, "member", false, null);
            string typeId = ToolArgs.String(args, "type", false, null);
            if (string.IsNullOrEmpty(memberRef) && string.IsNullOrEmpty(typeId))
                throw CnexToolException.InvalidArgument("cnex_find_references 至少需要 member 或 type 之一。");
            MemberInfo targetMember = null;
            Type targetType = null;
            if (!string.IsNullOrEmpty(memberRef))
            {
                targetMember = ReflectionHelpers.ResolveMemberRef(index, memberRef);
                if (!(targetMember is MethodBase) && !(targetMember is FieldInfo))
                    throw CnexToolException.InvalidArgument("member 仅支持方法/构造函数/字段；属性请改用 get_/set_ 访问器方法。");
            }
            if (!string.IsNullOrEmpty(typeId)) targetType = index.Resolve(typeId);
            string assemblyFilter = ToolArgs.String(args, "assembly", false, null);
            bool scanAll = assemblyFilter == "*";
            int maxResults = ToolArgs.Int(args, "limit", 100, 1, 300);
            int timeBudgetMs = ToolArgs.Int(args, "timeBudgetMs", 1500, 100, 5000);
            if (!scanAll && string.IsNullOrEmpty(assemblyFilter)) assemblyFilter = null;

            var sw = Stopwatch.StartNew();
            var references = new List<JsonObject>();
            var scannedAssemblies = new JsonArray();
            int scannedMethods = 0;
            bool truncated = false;
            bool stop = false;

            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (stop) break;
                string asmName;
                try { asmName = asm.GetName().Name; } catch { continue; }
                if (!scanAll)
                {
                    if (assemblyFilter != null)
                    {
                        if (asmName == null || asmName.IndexOf(assemblyFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    }
                    else if (IsFrameworkAssembly(asmName)) continue;
                }
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex)
                {
                    var usable = new List<Type>();
                    if (ex.Types != null) foreach (Type t in ex.Types) if (t != null) usable.Add(t);
                    types = usable.ToArray();
                }
                catch { continue; }
                scannedAssemblies.Add(asmName);
                foreach (Type type in types)
                {
                    if (stop || type == null) break;
                    List<MethodBase> methods = new List<MethodBase>();
                    try
                    {
                        foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                            methods.Add(m);
                        foreach (ConstructorInfo c in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
                            methods.Add(c);
                    }
                    catch { continue; }
                    foreach (MethodBase method in methods)
                    {
                        if (stop) break;
                        if (sw.ElapsedMilliseconds > timeBudgetMs) { truncated = true; break; }
                        MethodBody body;
                        try { body = method.GetMethodBody(); } catch { continue; }
                        if (body == null) continue;
                        scannedMethods++;
                        List<IlReferenceHit> hits;
                        try { hits = IlDisassembler.FindReferences(method); } catch { continue; }
                        foreach (IlReferenceHit hit in hits)
                        {
                            if (!MatchesReference(hit, targetMember, targetType)) continue;
                            string callerRef;
                            try { callerRef = ReflectionHelpers.MemberRef(method.DeclaringType, method); } catch { callerRef = method.Name; }
                            var item = new JsonObject()
                                .Set("method", callerRef)
                                .Set("methodName", (method.DeclaringType == null ? "" : method.DeclaringType.FullName + ".") + method.Name)
                                .Set("assembly", asmName)
                                .Set("typeName", method.DeclaringType == null ? null : method.DeclaringType.FullName)
                                .Set("offset", hit.Offset)
                                .Set("opcode", hit.OpCode)
                                .Set("reference", hit.Display);
                            references.Add(item);
                            if (references.Count >= maxResults) { truncated = true; stop = true; break; }
                        }
                    }
                }
            }
            sw.Stop();
            var result = new JsonObject()
                .Set("scannedAssemblies", scannedAssemblies)
                .Set("scannedMethods", scannedMethods)
                .Set("references", references)
                .Set("count", references.Count)
                .Set("truncated", truncated)
                .Set("elapsedMs", sw.ElapsedMilliseconds)
                .Set("timeBudgetMs", timeBudgetMs)
                .Set("note", "仅索引 IL token 操作数；不包含签名/特性/字符串字面量；属性引用以 get_/set_ 方法出现。");
            if (targetMember != null) result.Set("targetMember", ReflectionHelpers.MemberRef(targetMember.DeclaringType, targetMember));
            if (targetType != null) result.Set("targetType", TypeIndex.MakeId(targetType));
            return ToolResult.Success(result);
        }

        private static bool MatchesReference(IlReferenceHit hit, MemberInfo targetMember, Type targetType)
        {
            if (targetMember != null && hit.Member != null && SameMember(hit.Member, targetMember)) return true;
            if (targetType != null)
            {
                if (hit.Type != null && SameType(hit.Type, targetType)) return true;
                if (hit.Member != null && hit.Member.DeclaringType != null && SameType(hit.Member.DeclaringType, targetType)) return true;
            }
            return false;
        }

        private static bool SameType(Type a, Type b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            try
            {
                if (a.IsGenericType && b.IsGenericType)
                    return a.GetGenericTypeDefinition() == b.GetGenericTypeDefinition();
                if (a.IsGenericType) return a.GetGenericTypeDefinition() == b;
                if (b.IsGenericType) return b.GetGenericTypeDefinition() == a;
            }
            catch { }
            return false;
        }

        private static bool SameMember(MemberInfo a, MemberInfo b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            try
            {
                if (a.Module == b.Module && a.MetadataToken == b.MetadataToken) return true;
                var am = a as MethodInfo;
                var bm = b as MethodInfo;
                if (am != null && bm != null)
                {
                    MethodInfo ad = am.IsGenericMethod && !am.IsGenericMethodDefinition ? am.GetGenericMethodDefinition() : am;
                    MethodInfo bd = bm.IsGenericMethod && !bm.IsGenericMethodDefinition ? bm.GetGenericMethodDefinition() : bm;
                    if (ad.Module == bd.Module && ad.MetadataToken == bd.MetadataToken) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsFrameworkAssembly(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string[] exact = { "mscorlib", "netstandard", "WindowsBase", "System", "System.Core", "System.Xml", "Microsoft.CSharp", "mcs", "0Harmony", "HarmonyLib" };
            foreach (string e in exact) if (name == e) return true;
            string[] prefixes = { "System.", "UnityEngine", "Unity.", "UnityEditor", "Mono.", "Microsoft.", "BepInEx", "Cnex.", "UniverseLib", "UnityExplorer", "Il2Cpp", "Newtonsoft." };
            foreach (string p in prefixes) if (name.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }

        private ToolResult TraceMethod(ToolCallContext context, JsonObject args)
        {
            MethodBase method = ResolveMethod(ToolArgs.String(args, "method", true));
            string label = ToolArgs.String(args, "label", false, null);
            TraceService.TraceSnapshot snapshot;
            try { snapshot = context.Host.Traces.Add(method, label); }
            catch (InvalidOperationException ex) { throw CnexToolException.Unsupported(ex.Message); }
            return ToolResult.Success(new JsonObject()
                .Set("traceId", snapshot.Id)
                .Set("label", snapshot.Label)
                .Set("method", ReflectionHelpers.MemberRef(method.DeclaringType, method))
                .Set("methodName", (method.DeclaringType == null ? "" : method.DeclaringType.FullName + ".") + method.Name)
                .Set("eventCount", snapshot.EventCount)
                .Set("invocationCount", snapshot.InvocationCount)
                .Set("droppedEvents", snapshot.Dropped)
                .Set("note", "已添加 Harmony Prefix（若同方法已追踪则复用现有 traceId）。每次最多保留最近 200 条事件；用 cnex_trace_events 读取，cnex_trace_remove 移除。"));
        }

        private ToolResult TraceEvents(ToolCallContext context, JsonObject args)
        {
            string traceId = ToolArgs.String(args, "traceId", false, null);
            long afterSeq = ToolArgs.Long(args, "afterSeq", 0, 0, long.MaxValue);
            int limit = ToolArgs.Int(args, "limit", 50, 1, 200);
            long latestSeq;
            bool hasMore;
            JsonArray items = context.Host.Traces.ReadEvents(traceId, afterSeq, limit, out latestSeq, out hasMore);
            if (items == null) throw CnexToolException.NotFound("未知的 traceId：" + traceId + "。请先用 cnex_trace_list 查看活动追踪。");
            long next = afterSeq;
            if (items.Count > 0)
            {
                var last = items[items.Count - 1] as JsonObject;
                if (last != null) next = (long)last["seq"];
            }
            return ToolResult.Success(new JsonObject()
                .Set("items", items)
                .Set("count", items.Count)
                .Set("afterSeq", afterSeq)
                .Set("nextAfterSeq", next)
                .Set("latestSeq", latestSeq)
                .Set("hasMore", hasMore)
                .Set("traceId", traceId));
        }

        private ToolResult TraceList(ToolCallContext context, JsonObject args)
        {
            JsonArray items = context.Host.Traces.ListTraces();
            return ToolResult.Success(new JsonObject().Set("items", items).Set("count", items.Count));
        }

        private ToolResult TraceRemove(ToolCallContext context, JsonObject args)
        {
            string traceId = ToolArgs.String(args, "traceId", true);
            string label;
            bool removed = context.Host.Traces.Remove(traceId, out label);
            if (!removed) throw CnexToolException.NotFound("未知的 traceId：" + traceId + "。");
            return ToolResult.Success(new JsonObject().Set("removed", true).Set("traceId", traceId).Set("label", label));
        }
    }
}
