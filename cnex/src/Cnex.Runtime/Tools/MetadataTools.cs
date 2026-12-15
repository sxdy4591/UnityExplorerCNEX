using System;
using System.Collections.Generic;
using System.Reflection;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public sealed class MetadataTools
    {
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;

        public MetadataTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            var assembliesProps = new JsonObject()
                .Set("query", Schemas.StringProp("按程序集简单名做不区分大小写的子串过滤，可省略。"))
                .Set("limit", Schemas.IntProp("每页条数，默认 100，最大 300。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_assemblies_list",
                "列出已加载程序集",
                "列出当前 AppDomain 已加载的托管程序集（名称、版本、位置）并分页。用于确认 Mod/游戏程序集是否已加载。",
                Schemas.Object(assembliesProps), AssembliesList,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var searchProps = new JsonObject()
                .Set("query", Schemas.StringProp("类型名/完整名子串，不区分大小写；可省略以浏览全部（受过滤器约束）。"))
                .Set("namespace", Schemas.StringProp("命名空间包含该文本，不区分大小写，可省略。"))
                .Set("assembly", Schemas.StringProp("程序集简单名包含该文本，不区分大小写，可省略。"))
                .Set("baseType", Schemas.StringProp("只返回可赋值给该 typeId 的类型（含泛型/继承/接口）；可省略。"))
                .Set("kind", Schemas.WithEnum(Schemas.StringProp("类型种类，可省略。"), "class", "struct", "interface", "enum", "delegate"))
                .Set("includeCompilerGenerated", Schemas.BoolProp("是否包含名字以 '<' 开头的编译器生成类型，默认 false。"))
                .Set("limit", Schemas.IntProp("每页条数，默认 30，最大 100。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_types_search",
                "搜索已加载类型",
                "在已加载程序集中按名称、命名空间、程序集、基类/接口与种类筛选类型，返回稳定 typeId 与摘要。结合反编译代码/类型名快速定位 MonoBehaviour、Manager、Controller 等候选。",
                Schemas.Object(searchProps), TypesSearch,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var getProps = new JsonObject()
                .Set("type", Schemas.StringProp("types_search / types_get 返回的 typeId，例如 'Assembly-CSharp::Cnex.TestHost.TestHealth'。"))
                .Set("memberFilter", Schemas.StringProp("成员名子串，不区分大小写；可省略。"))
                .Set("memberKind", Schemas.WithEnum(Schemas.StringProp("成员种类，默认 all。"), "all", "field", "property", "method", "constructor"))
                .Set("includeCompilerGenerated", Schemas.BoolProp("是否包含编译器生成成员，默认 false。"))
                .Set("limit", Schemas.IntProp("每页成员数，默认 50，最大 200。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_types_get",
                "读取类型及成员签名",
                "读取指定类型的摘要与声明的字段、属性、方法与构造函数签名。每个成员返回 memberRef，可用于 cnex_members_get/set 与 cnex_methods_invoke；重载由 memberRef 唯一定位。不调用属性 getter/方法。",
                Schemas.Object(getProps, "type"), TypeGet,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));
        }

        private ToolResult AssembliesList(ToolCallContext context, JsonObject args)
        {
            string query = ToolArgs.String(args, "query", false, null);
            int limit = ToolArgs.Int(args, "limit", 100, 1, 300);
            int offset = ToolArgs.Offset(args);
            var rows = new List<JsonObject>();
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                string name;
                try { name = assemblies[i].GetName().Name; } catch { continue; }
                if (string.IsNullOrEmpty(name)) continue;
                if (!string.IsNullOrEmpty(query) && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string version = string.Empty;
                string location = string.Empty;
                try { version = assemblies[i].GetName().Version.ToString(); } catch { }
                try { location = assemblies[i].Location ?? string.Empty; } catch { }
                rows.Add(new JsonObject()
                    .Set("name", name)
                    .Set("version", version)
                    .Set("location", location));
            }
            rows.Sort((a, b) => string.CompareOrdinal((string)a["name"], (string)b["name"]));
            int total = rows.Count;
            var items = new JsonArray();
            int end = Math.Min(total, offset + limit);
            for (int i = offset; i < end; i++) items.Add(rows[i]);
            var data = new JsonObject()
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null);
            return ToolResult.Success(data);
        }

        private ToolResult TypesSearch(ToolCallContext context, JsonObject args)
        {
            string query = ToolArgs.String(args, "query", false, null);
            string ns = ToolArgs.String(args, "namespace", false, null);
            string assembly = ToolArgs.String(args, "assembly", false, null);
            string baseTypeId = ToolArgs.String(args, "baseType", false, null);
            string kind = ToolArgs.String(args, "kind", false, null);
            bool includeCompilerGenerated = ToolArgs.Bool(args, "includeCompilerGenerated", false);
            int limit = ToolArgs.Int(args, "limit", 30, 1, 100);
            int offset = ToolArgs.Offset(args);

            Type baseType = null;
            if (!string.IsNullOrEmpty(baseTypeId)) baseType = index.Resolve(baseTypeId);

            var matches = new List<Type>();
            List<Type> all = index.All;
            for (int i = 0; i < all.Count; i++)
            {
                Type type = all[i];
                string fullName = type.FullName ?? type.Name;
                if (!includeCompilerGenerated && (ReflectionHelpers.IsCompilerGeneratedName(type.Name) || ReflectionHelpers.IsCompilerGeneratedName(fullName))) continue;
                if (!string.IsNullOrEmpty(query) &&
                    fullName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    type.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(ns) && (type.Namespace ?? string.Empty).IndexOf(ns, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string asmName;
                try { asmName = type.Assembly.GetName().Name; } catch { continue; }
                if (!string.IsNullOrEmpty(assembly) && asmName.IndexOf(assembly, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(kind) && !string.Equals(ReflectionHelpers.KindOf(type), kind, StringComparison.OrdinalIgnoreCase)) continue;
                if (baseType != null && !baseType.IsAssignableFrom(type)) continue;
                matches.Add(type);
            }
            matches.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.FullName ?? a.Name, b.FullName ?? b.Name);
                if (c != 0) return c;
                return string.CompareOrdinal(TypeIndex.MakeId(a), TypeIndex.MakeId(b));
            });

            int total = matches.Count;
            var items = new JsonArray();
            int end = Math.Min(total, offset + limit);
            for (int i = offset; i < end; i++) items.Add(ReflectionHelpers.TypeSummary(matches[i]));
            var data = new JsonObject()
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null);
            return ToolResult.Success(data);
        }

        private ToolResult TypeGet(ToolCallContext context, JsonObject args)
        {
            Type type = index.Resolve(ToolArgs.String(args, "type", true));
            string memberFilter = ToolArgs.String(args, "memberFilter", false, null);
            string kind = ToolArgs.String(args, "memberKind", false, "all");
            bool includeCompilerGenerated = ToolArgs.Bool(args, "includeCompilerGenerated", false);
            int limit = ToolArgs.Int(args, "limit", 50, 1, 200);
            int offset = ToolArgs.Offset(args);
            string kindFilter = string.Equals(kind, "all", StringComparison.OrdinalIgnoreCase) ? null : kind;

            List<MemberInfo> members = ReflectionHelpers.GetDeclaredMembers(type, includeCompilerGenerated, kindFilter, memberFilter);
            int total = members.Count;
            var items = new JsonArray();
            int end = Math.Min(total, offset + limit);
            for (int i = offset; i < end; i++) items.Add(ReflectionHelpers.MemberJson(type, members[i]));
            var data = new JsonObject()
                .Set("type", ReflectionHelpers.TypeSummary(type))
                .Set("members", items)
                .Set("offset", offset)
                .Set("totalMembers", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null);
            return ToolResult.Success(data);
        }
    }
}
