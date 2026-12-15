using System;
using System.Collections;
using System.Reflection;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>Structured paged array access and per-item batch member reads/writes.</summary>
    public sealed class CollectionTools
    {
        private const int MaxBatchGet = 50;
        private const int MaxBatchSet = 20;
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;

        public CollectionTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            var arrayProps = new JsonObject()
                .Set("ref", Schemas.StringProp("可选：对象句柄；若同时给出 member 则从该对象的字段/属性读取集合。只给 ref 时它本身必须是数组/IList。静态成员可省略。"))
                .Set("member", Schemas.StringProp("可选：字段/属性 memberRef，值为数组或 IList；与 ref 一起使用。"))
                .Set("offset", Schemas.IntProp("起始下标，默认 0。"))
                .Set("limit", Schemas.IntProp("本次返回条数，默认 20，最大 200。"));
            registry.Register(new ToolDescriptor(
                "cnex_array_get",
                "分页读取数组/列表元素",
                "读取一个数组（T[]）或 IList（List<T> 等）的指定下标区间，返回 count、items、nextOffset/nextCursor。可对字段/属性（member + ref）读取，也可对本身是数组/IList 的句柄使用。解决 members_get 只预览前 20 项的问题；需要完整对象时仍请用较小 limit 分页。",
                Schemas.Object(arrayProps), ArrayGet,
                defaultTimeoutMs: 15000, maxTimeoutMs: 60000));

            registry.Register(new ToolDescriptor(
                "cnex_members_get_batch",
                "批量读取成员",
                "一次读取 1–50 个字段/属性，参数 items 是 [{member, ref?}, ...]。每项独立返回 ok/value 或 ok=false/error；单个失败不会中断其他项。属性 getter 会执行代码，仍是试验性读取；批量不等于只读快照。需要读取大数组请改用 cnex_array_get。",
                BatchSchema(false), MembersGetBatch,
                defaultTimeoutMs: 20000, maxTimeoutMs: 60000));

            registry.Register(new ToolDescriptor(
                "cnex_members_set_batch",
                "批量写入成员",
                "按顺序对 1–20 项执行字段/属性写入 [{member, ref?, value}, ...]。每项独立读回 before/after；不是事务、无自动回滚，失败前已成功的写入保留。需要全部成功再继续时请检查每项 ok 和 top-level errorCount；不要对可能产生不可逆副作用的 setter 盲目重试。",
                BatchSchema(true), MembersSetBatch,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 30000, maxTimeoutMs: 120000));
        }

        private static JsonObject BatchSchema(bool withValue)
        {
            var itemProps = new JsonObject()
                .Set("member", Schemas.StringProp("字段/属性 memberRef，例如 Assembly-CSharp::Type|field:name。"))
                .Set("ref", Schemas.StringProp("实例成员的所属对象句柄；静态成员可省略。"));
            if (withValue)
                itemProps.Set("value", new JsonObject().Set("description", "要写入的值；类型转换规则与 cnex_members_set 相同。"));
            var item = new JsonObject().Set("type", "object").Set("properties", itemProps).Set("required", Json.Arr(withValue ? new object[] { "member", "value" } : new object[] { "member" }));
            item.Set("additionalProperties", false);
            var props = new JsonObject().Set("items", Schemas.ArrayProp("批量条目，每一项独立处理。", item));
            return Schemas.Object(props, "items");
        }

        private ToolResult ArrayGet(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", false, null);
            string memberRef = ToolArgs.String(args, "member", false, null);
            if (string.IsNullOrEmpty(handle) && string.IsNullOrEmpty(memberRef))
                throw CnexToolException.InvalidArgument("cnex_array_get 至少需要 ref 或 member 之一。");
            int offset = ToolArgs.Int(args, "offset", 0, 0, int.MaxValue - 1);
            int limit = ToolArgs.Int(args, "limit", 20, 1, 200);

            object value;
            if (!string.IsNullOrEmpty(memberRef))
            {
                MemberInfo member = ReflectionHelpers.ResolveMemberRef(index, memberRef);
                object target = null;
                if (!ReflectionHelpers.IsStatic(member))
                {
                    if (string.IsNullOrEmpty(handle))
                        throw CnexToolException.InvalidArgument("实例成员需要参数 'ref'（对象句柄）。");
                    target = context.Session.Handles.Resolve(handle);
                    if (member.DeclaringType != null && !member.DeclaringType.IsInstanceOfType(target))
                        throw CnexToolException.InvalidArgument("对象句柄 " + handle + " 的类型 " + target.GetType().FullName + " 不兼容成员声明类型 " + member.DeclaringType.FullName + "。");
                }
                try
                {
                    var field = member as FieldInfo;
                    if (field != null) value = field.GetValue(field.IsStatic ? null : target);
                    else
                    {
                        var property = member as PropertyInfo;
                        if (property == null) throw CnexToolException.InvalidArgument("member 必须指向字段或属性。");
                        value = property.GetValue(property.GetGetMethod(true).IsStatic ? null : target, null);
                    }
                }
                catch (CnexToolException) { throw; }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    throw new CnexToolException(CnexErrorCodes.RuntimeException, "读取集合成员失败：" + inner.GetType().Name + "：" + inner.Message, MainThreadDispatcher.ExceptionDetail(inner));
                }
            }
            else
            {
                value = context.Session.Handles.Resolve(handle);
            }

            if (value == null)
                throw CnexToolException.InvalidArgument("目标集合为 null。");
            var list = value as IList;
            if (list == null)
                throw CnexToolException.Unsupported("目标值不是数组或 IList（实际类型 " + value.GetType().FullName + "）；该工具暂不支持字典/ IEnumerable 非索引集合。");
            int count = list.Count;
            if (offset > count) offset = count;
            int end = Math.Min(count, offset + limit);
            var ctx = new ValueContext(context.Session);
            var items = new JsonArray();
            for (int i = offset; i < end; i++)
            {
                object item;
                try { item = list[i]; }
                catch (Exception ex)
                {
                    items.Add(new JsonObject().Set("index", i).Set("ok", false).Set("error", new JsonObject().Set("code", CnexErrorCodes.RuntimeException).Set("message", ex.Message)));
                    continue;
                }
                items.Add(new JsonObject()
                    .Set("index", i)
                    .Set("value", ValueFormatter.Describe(item, ctx)));
            }
            var result = new JsonObject()
                .Set("typeName", value.GetType().FullName)
                .Set("count", count)
                .Set("offset", offset)
                .Set("limit", limit)
                .Set("items", items)
                .Set("nextOffset", end < count ? (object)end : null)
                .Set("nextCursor", end < count ? end.ToString() : null);
            var toolResult = ToolResult.Success(result);
            if (ctx.Truncated) toolResult.With("truncated", true).With("truncationReason", ctx.TruncationReason);
            return toolResult;
        }

        private ToolResult MembersGetBatch(ToolCallContext context, JsonObject args)
        {
            return RunBatch(context, args, "cnex_members_get", MaxBatchGet, false);
        }

        private ToolResult MembersSetBatch(ToolCallContext context, JsonObject args)
        {
            return RunBatch(context, args, "cnex_members_set", MaxBatchSet, true);
        }

        private ToolResult RunBatch(ToolCallContext context, JsonObject args, string singleToolName, int maxItems, bool withValue)
        {
            JsonArray items = ToolArgs.Array(args, "items", true);
            if (items.Count == 0)
                throw CnexToolException.InvalidArgument("items 不能为空。");
            if (items.Count > maxItems)
                throw CnexToolException.InvalidArgument("items 最多 " + maxItems + " 项，收到 " + items.Count + " 项。");

            ToolDescriptor single = registry.Find(singleToolName);
            if (single == null) throw new InvalidOperationException("缺少内部工具 " + singleToolName);
            var results = new JsonArray();
            int success = 0;
            int failed = 0;
            bool truncated = false;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i] as JsonObject;
                var row = new JsonObject().Set("index", i);
                if (item == null)
                {
                    row.Set("ok", false).Set("error", ErrorJson(CnexErrorCodes.InvalidArgument, "items[" + i + "] 必须是对象 {member, ...}。"));
                    results.Add(row);
                    failed++;
                    continue;
                }
                var call = new JsonObject();
                foreach (var pair in item) call[pair.Key] = pair.Value;
                if (!call.ContainsKey("member") || string.IsNullOrEmpty(call["member"] as string))
                {
                    row.Set("ok", false).Set("error", ErrorJson(CnexErrorCodes.InvalidArgument, "items[" + i + "] 缺少字符串字段 member。"));
                    results.Add(row);
                    failed++;
                    continue;
                }
                if (withValue && !call.ContainsKey("value"))
                {
                    row.Set("ok", false).Set("error", ErrorJson(CnexErrorCodes.InvalidArgument, "items[" + i + "] 缺少 value。"));
                    results.Add(row);
                    failed++;
                    continue;
                }
                row.Set("member", call["member"]);
                if (call.ContainsKey("ref")) row.Set("ref", call["ref"]);
                try
                {
                    ToolResult r = single.Handler(context, call);
                    if (r.Ok)
                    {
                        var data = r.Data as JsonObject;
                        row.Set("ok", true);
                        if (data != null)
                        {
                            foreach (var pair in data)
                            {
                                if (withValue && pair.Key == "member") continue;
                                row[pair.Key] = pair.Value;
                            }
                        }
                        success++;
                        if (r.Meta != null && r.Meta.ContainsKey("truncated")) truncated = true;
                    }
                    else
                    {
                        row.Set("ok", false).Set("error", r.Error);
                        failed++;
                    }
                }
                catch (CnexToolException ex)
                {
                    row.Set("ok", false).Set("error", ErrorJson(ex.Code, ex.Message, ex.Detail));
                    failed++;
                }
                catch (Exception ex)
                {
                    row.Set("ok", false).Set("error", ErrorJson(CnexErrorCodes.RuntimeException, ex.GetType().Name + "：" + ex.Message));
                    failed++;
                }
                results.Add(row);
            }
            var dataResult = new JsonObject()
                .Set("results", results)
                .Set("count", items.Count)
                .Set("successCount", success)
                .Set("errorCount", failed)
                .Set("truncated", truncated);
            if (withValue) dataResult.Set("atomic", false).Set("note", "按顺序执行；不是事务，失败的项不会撤销此前已成功的写入。");
            return ToolResult.Success(dataResult);
        }

        private static JsonObject ErrorJson(string code, string message, object detail = null)
        {
            var e = new JsonObject().Set("code", code).Set("message", message);
            if (detail != null) e.Set("detail", detail);
            return e;
        }
    }
}
