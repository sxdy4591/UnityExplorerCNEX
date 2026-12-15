using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Session;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>
    /// Structured tools for the two legacy text systems used by BepInEx 5 Mono games:
    /// UnityEngine.UI.Text and UnityEngine.TextMesh. Main menus are often built from sprites +
    /// TextMesh rather than a UGUI Button, so button discovery also reports MonoBehaviours with
    /// common legacy click handler methods.
    /// </summary>
    public sealed class UiTools
    {
        private const int MaxTextChars = 4000;
        private static readonly string[] ClickMethodNames =
        {
            "OnMouseDown", "OnMouseUpAsButton", "OnPointerClick", "OnPointerDown", "OnPointerUp",
        };

        private sealed class UiRow
        {
            public string Kind;
            public Component Component;
            public GameObject Owner;
            public string Path;
            public string Text;
            public string ComponentType;
            public Button Button;
            public readonly List<string> Methods = new List<string>();
            public string SearchText;
            public int InstanceId;
        }

        public static void Register(ToolRegistry registry)
        {
            var listProps = new JsonObject()
                .Set("includeInactive", Schemas.BoolProp("是否包含未激活的文本，默认 false。"))
                .Set("includeExplorerObjects", Schemas.BoolProp("是否包含 UnityExplorer/UniverseLib 自身 UI，默认 false。"))
                .Set("query", Schemas.StringProp("可选：按文本/对象名/路径不区分大小写过滤。"))
                .Set("kind", Schemas.WithEnum(Schemas.Prop("string", "文本系统：all（默认）/ ugui / textmesh。"), "all", "ugui", "textmesh"))
                .Set("limit", Schemas.IntProp("每页条数，默认 100，最大 500。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_ui_list_texts",
                "列出界面文本（UGUI Text 与 TextMesh）",
                "扫描当前已加载场景/常驻对象里的 UnityEngine.UI.Text 和 UnityEngine.TextMesh，返回组件句柄、GameObject 句柄、路径、文本、激活状态和类型。默认只列激活文本并排除 Explorer UI；传 includeInactive=true 可看隐藏按钮。定位后可对返回的 ref 调用 cnex_ui_set_text。",
                Schemas.Object(listProps), UiListTexts,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var buttonProps = new JsonObject()
                .Set("includeInactive", Schemas.BoolProp("是否包含未激活的按钮/处理器，默认 false。"))
                .Set("includeExplorerObjects", Schemas.BoolProp("是否包含 Explorer 自身 UI，默认 false。"))
                .Set("query", Schemas.StringProp("可选：按按钮名/文本/路径/组件类型/方法名过滤。"))
                .Set("limit", Schemas.IntProp("每页条数，默认 60，最大 300。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_ui_find_buttons",
                "查找界面按钮与点击处理器",
                "查找两类可点击入口：① UnityEngine.UI.Button（含子 Text/TextMesh 标签与 onClick 持久回调目标/方法）；② 实现了 OnMouseDown / OnMouseUpAsButton / OnPointerClick 等方法的 MonoBehaviour（很多老游戏的主菜单用 SpriteRenderer+自定义脚本，而不是 UGUI Button）。返回组件句柄，可用 cnex_ui_click 触发 UGUI Button，或用 cnex_methods_invoke 调用自定义处理器。",
                Schemas.Object(buttonProps), UiFindButtons,
                defaultTimeoutMs: 20000, maxTimeoutMs: 60000));

            var setProps = new JsonObject()
                .Set("ref", Schemas.StringProp("cnex_ui_list_texts 返回的 UGUI Text / TextMesh 组件句柄。"))
                .Set("text", Schemas.StringProp("新的显示文本。"));
            registry.Register(new ToolDescriptor(
                "cnex_ui_set_text",
                "修改界面文本",
                "把 UGUI Text 或 TextMesh 的 text 改为新值，并读回 before/after。这是运行时内存修改，不落盘；若文本由 TranslateScript 等脚本每帧重绘，请改用 cnex_members_set 改其源字段并调用刷新方法，否则下一次重绘会被覆盖。",
                Schemas.Object(setProps, "ref", "text"), UiSetText,
                executesGameCode: false, mutatesState: true,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var clickProps = new JsonObject()
                .Set("ref", Schemas.StringProp("UnityEngine.UI.Button 组件或其 GameObject 的句柄。"));
            registry.Register(new ToolDescriptor(
                "cnex_ui_click",
                "触发 UGUI 按钮点击",
                "在主线程调用 UnityEngine.UI.Button.onClick.Invoke()，用于验证按钮回调。只在按钮 interactable=true 时执行。它会运行游戏代码并可能产生副作用；不会模拟鼠标/射线，也不支持非 UGUI 的 OnMouseDown 处理器（那种请用 cnex_methods_invoke 调对应方法）。",
                Schemas.Object(clickProps, "ref"), UiClick,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 15000, maxTimeoutMs: 60000));
        }

        private static ToolResult UiListTexts(ToolCallContext context, JsonObject args)
        {
            bool includeInactive = ToolArgs.Bool(args, "includeInactive", false);
            bool includeExplorer = ToolArgs.Bool(args, "includeExplorerObjects", false);
            string query = ToolArgs.String(args, "query", false, null);
            string kind = ToolArgs.String(args, "kind", false, "all");
            if (kind != "all" && kind != "ugui" && kind != "textmesh")
                throw CnexToolException.InvalidArgument("kind 只能是 all、ugui 或 textmesh。");
            int limit = ToolArgs.Int(args, "limit", 100, 1, 500);
            int offset = ToolArgs.Offset(args);

            var rows = new List<UiRow>();
            if (kind == "all" || kind == "ugui")
            {
                UnityEngine.UI.Text[] texts = Resources.FindObjectsOfTypeAll<UnityEngine.UI.Text>();
                foreach (var t in texts)
                {
                    if (t == null || !t.gameObject.scene.IsValid()) continue;
                    if (!includeInactive && !t.gameObject.activeInHierarchy) continue;
                    if (!includeExplorer && IsExplorerOwned(t.gameObject)) continue;
                    string value = t.text ?? string.Empty;
                    bool clipped;
                    string display = Clip(value, MaxTextChars, out clipped);
                    var row = new UiRow
                    {
                        Kind = "ugui-text",
                        Component = t,
                        Owner = t.gameObject,
                        Path = ValueFormatter.GetGameObjectPath(t.gameObject),
                        Text = display,
                        ComponentType = TypeIndex.MakeId(typeof(UnityEngine.UI.Text)),
                        InstanceId = SafeInstanceId(t),
                    };
                    row.SearchText = (row.Path + "\n" + row.Text + "\n" + t.gameObject.name).ToLowerInvariant();
                    if (string.IsNullOrEmpty(query) || row.SearchText.IndexOf(query.ToLowerInvariant(), StringComparison.Ordinal) >= 0)
                    {
                        row.SearchText = clipped ? "clipped" : null;
                        rows.Add(row);
                    }
                }
            }
            if (kind == "all" || kind == "textmesh")
            {
                TextMesh[] meshes = Resources.FindObjectsOfTypeAll<TextMesh>();
                foreach (var t in meshes)
                {
                    if (t == null || !t.gameObject.scene.IsValid()) continue;
                    if (!includeInactive && !t.gameObject.activeInHierarchy) continue;
                    if (!includeExplorer && IsExplorerOwned(t.gameObject)) continue;
                    string value = t.text ?? string.Empty;
                    bool clipped;
                    string display = Clip(value, MaxTextChars, out clipped);
                    var row = new UiRow
                    {
                        Kind = "textmesh",
                        Component = t,
                        Owner = t.gameObject,
                        Path = ValueFormatter.GetGameObjectPath(t.gameObject),
                        Text = display,
                        ComponentType = TypeIndex.MakeId(typeof(TextMesh)),
                        InstanceId = SafeInstanceId(t),
                    };
                    row.SearchText = (row.Path + "\n" + row.Text + "\n" + t.gameObject.name).ToLowerInvariant();
                    if (string.IsNullOrEmpty(query) || row.SearchText.IndexOf(query.ToLowerInvariant(), StringComparison.Ordinal) >= 0)
                    {
                        row.SearchText = clipped ? "clipped" : null;
                        rows.Add(row);
                    }
                }
            }

            rows.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Path, b.Path);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Kind, b.Kind);
                if (c != 0) return c;
                return a.InstanceId.CompareTo(b.InstanceId);
            });
            int total = rows.Count;
            int end = Math.Min(total, offset + limit);
            var items = new JsonArray();
            bool anyClipped = false;
            for (int i = offset; i < end; i++)
            {
                UiRow row = rows[i];
                if (row.SearchText == "clipped") anyClipped = true;
                var item = new JsonObject()
                    .Set("ref", context.Session.Handles.GetOrCreate(row.Component))
                    .Set("ownerRef", context.Session.Handles.GetOrCreate(row.Owner))
                    .Set("kind", row.Kind)
                    .Set("name", row.Owner.name)
                    .Set("path", row.Path)
                    .Set("text", row.Text)
                    .Set("activeInHierarchy", row.Owner.activeInHierarchy)
                    .Set("typeId", row.ComponentType);
                if (row.Component is UnityEngine.UI.Text)
                    item.Set("enabled", ((UnityEngine.UI.Text)row.Component).enabled);
                items.Add(item);
            }
            return ToolResult.Success(new JsonObject()
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null)
                .Set("truncated", anyClipped || end < total));
        }

        private static ToolResult UiFindButtons(ToolCallContext context, JsonObject args)
        {
            bool includeInactive = ToolArgs.Bool(args, "includeInactive", false);
            bool includeExplorer = ToolArgs.Bool(args, "includeExplorerObjects", false);
            string query = ToolArgs.String(args, "query", false, null);
            int limit = ToolArgs.Int(args, "limit", 60, 1, 300);
            int offset = ToolArgs.Offset(args);
            string needle = string.IsNullOrEmpty(query) ? null : query.ToLowerInvariant();

            var rows = new List<UiRow>();
            foreach (var button in Resources.FindObjectsOfTypeAll<Button>())
            {
                if (button == null || !button.gameObject.scene.IsValid()) continue;
                if (!includeInactive && !button.gameObject.activeInHierarchy) continue;
                if (!includeExplorer && IsExplorerOwned(button.gameObject)) continue;
                string label = ButtonLabel(button.gameObject);
                string search = ((button.gameObject.name ?? "") + "\n" + label + "\n" + ValueFormatter.GetGameObjectPath(button.gameObject)).ToLowerInvariant();
                var row = new UiRow
                {
                    Kind = "ugui-button",
                    Component = button,
                    Button = button,
                    Owner = button.gameObject,
                    Path = ValueFormatter.GetGameObjectPath(button.gameObject),
                    Text = label,
                    ComponentType = TypeIndex.MakeId(typeof(Button)),
                    InstanceId = SafeInstanceId(button),
                    SearchText = search,
                };
                if (needle == null || search.IndexOf(needle, StringComparison.Ordinal) >= 0) rows.Add(row);
            }

            foreach (var behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (behaviour == null || !behaviour.gameObject.scene.IsValid()) continue;
                if (!includeInactive && !behaviour.gameObject.activeInHierarchy) continue;
                if (!includeExplorer && IsExplorerOwned(behaviour.gameObject)) continue;
                if (behaviour is Button) continue;
                Type type = behaviour.GetType();
                if (type.Namespace == "UnityExplorer" || type.Namespace == "UniverseLib") continue;
                List<string> methods = FindClickMethods(type);
                if (methods.Count == 0) continue;
                string path = ValueFormatter.GetGameObjectPath(behaviour.gameObject);
                string search = ((behaviour.gameObject.name ?? "") + "\n" + path + "\n" + type.FullName + "\n" + string.Join("\n", methods.ToArray())).ToLowerInvariant();
                if (needle != null && search.IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                var row = new UiRow
                {
                    Kind = "click-handler",
                    Component = behaviour,
                    Owner = behaviour.gameObject,
                    Path = path,
                    Text = string.Join("、", methods.ToArray()),
                    ComponentType = TypeIndex.MakeId(type),
                    InstanceId = SafeInstanceId(behaviour),
                };
                row.Methods.AddRange(methods);
                rows.Add(row);
            }

            rows.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Path, b.Path);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Kind, b.Kind);
                if (c != 0) return c;
                return a.InstanceId.CompareTo(b.InstanceId);
            });
            int total = rows.Count;
            int end = Math.Min(total, offset + limit);
            var items = new JsonArray();
            for (int i = offset; i < end; i++)
            {
                UiRow row = rows[i];
                var item = new JsonObject()
                    .Set("kind", row.Kind)
                    .Set("ref", context.Session.Handles.GetOrCreate(row.Component))
                    .Set("ownerRef", context.Session.Handles.GetOrCreate(row.Owner))
                    .Set("name", row.Owner.name)
                    .Set("path", row.Path)
                    .Set("activeInHierarchy", row.Owner.activeInHierarchy)
                    .Set("typeId", row.ComponentType);
                if (row.Kind == "ugui-button")
                {
                    item.Set("label", row.Text);
                    item.Set("interactable", row.Button.interactable);
                    var calls = new JsonArray();
                    int count = row.Button.onClick.GetPersistentEventCount();
                    for (int j = 0; j < count; j++)
                    {
                        UnityEngine.Object target = row.Button.onClick.GetPersistentTarget(j);
                        string methodName = row.Button.onClick.GetPersistentMethodName(j) ?? string.Empty;
                        var call = new JsonObject()
                            .Set("targetRef", target == null ? null : context.Session.Handles.GetOrCreate(target))
                            .Set("targetType", target == null ? null : target.GetType().FullName)
                            .Set("method", methodName);
                        calls.Add(call);
                    }
                    item.Set("onClick", calls);
                    item.Set("onClickPersistentCount", count);
                }
                else
                {
                    var methods = new JsonArray();
                    foreach (string name in row.Methods) methods.Add(name);
                    item.Set("handlerMethods", methods);
                    item.Set("hint", "使用 cnex_methods_invoke 调对应处理器；若需要真实指针事件参数，可用 cnex_eval_csharp。");
                }
                items.Add(item);
            }
            return ToolResult.Success(new JsonObject()
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null));
        }

        private static ToolResult UiSetText(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            string newText = ToolArgs.String(args, "text", true);
            object target = context.Session.Handles.Resolve(handle);
            string kind;
            string before;
            if (target is UnityEngine.UI.Text)
            {
                var text = (UnityEngine.UI.Text)target;
                kind = "ugui-text";
                before = text.text ?? string.Empty;
                text.text = newText;
                string after = text.text ?? string.Empty;
                return TextResult(context, handle, target as Component, kind, before, after, newText);
            }
            if (target is TextMesh)
            {
                var mesh = (TextMesh)target;
                kind = "textmesh";
                before = mesh.text ?? string.Empty;
                mesh.text = newText;
                string after = mesh.text ?? string.Empty;
                return TextResult(context, handle, mesh, kind, before, after, newText);
            }
            throw CnexToolException.InvalidArgument("ref 必须指向 UnityEngine.UI.Text 或 UnityEngine.TextMesh，实际类型为 " + (target == null ? "null" : target.GetType().FullName) + "。");
        }

        private static ToolResult TextResult(ToolCallContext context, string handle, Component component, string kind, string before, string after, string requested)
        {
            bool readBack = string.Equals(after, requested, StringComparison.Ordinal);
            return ToolResult.Success(new JsonObject()
                .Set("ref", context.Session.Handles.GetOrCreate(component))
                .Set("kind", kind)
                .Set("path", ValueFormatter.GetGameObjectPath(component.gameObject))
                .Set("before", before)
                .Set("after", after)
                .Set("readBackOk", readBack)
                .Set("note", "运行时文本修改不落盘；若该文本由脚本重绘，请改其源字段或使用持久化 Mod。"));
        }

        private static ToolResult UiClick(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            object target = context.Session.Handles.Resolve(handle);
            Button button = target as Button;
            if (button == null)
            {
                var go = target as GameObject;
                if (go != null) button = go.GetComponent<Button>();
            }
            if (button == null)
                throw CnexToolException.InvalidArgument("ref 必须指向 UnityEngine.UI.Button 或其 GameObject。非 UGUI 按钮请用 cnex_methods_invoke 调对应 OnMouseDown/OnPointerClick 处理器。");
            if (!button.interactable)
                throw CnexToolException.InvalidArgument("按钮当前 interactable=false，未触发点击。");
            string label = ButtonLabel(button.gameObject);
            int persistentCount = button.onClick.GetPersistentEventCount();
            button.onClick.Invoke();
            return ToolResult.Success(new JsonObject()
                .Set("clicked", true)
                .Set("ref", context.Session.Handles.GetOrCreate(button))
                .Set("path", ValueFormatter.GetGameObjectPath(button.gameObject))
                .Set("label", label)
                .Set("onClickPersistentCount", persistentCount));
        }

        private static string ButtonLabel(GameObject go)
        {
            var parts = new List<string>();
            foreach (var t in go.GetComponentsInChildren<UnityEngine.UI.Text>(true))
            {
                if (t != null && !string.IsNullOrEmpty(t.text)) parts.Add(t.text);
            }
            foreach (var t in go.GetComponentsInChildren<TextMesh>(true))
            {
                if (t != null && !string.IsNullOrEmpty(t.text)) parts.Add(t.text);
            }
            return string.Join(" ", parts.ToArray());
        }

        private static List<string> FindClickMethods(Type type)
        {
            var names = new List<string>();
            for (Type t = type; t != null && t != typeof(object) && t != typeof(MonoBehaviour) && t != typeof(Behaviour) && t != typeof(Component) && t != typeof(UnityEngine.Object); t = t.BaseType)
            {
                MethodInfo[] methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                foreach (MethodInfo method in methods)
                {
                    foreach (string candidate in ClickMethodNames)
                    {
                        if (method.Name == candidate && !names.Contains(candidate)) names.Add(candidate);
                    }
                }
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static bool IsExplorerOwned(GameObject go)
        {
            try
            {
                Transform root = go.transform.root;
                if (root == null) return false;
                string name = root.name;
                return name == "UniverseLibCanvas" || name == "ExplorerBehaviour" || name == "CNEX Runtime";
            }
            catch { return false; }
        }

        private static int SafeInstanceId(UnityEngine.Object obj)
        {
            try { return obj.GetInstanceID(); }
            catch { return 0; }
        }

        private static string Clip(string value, int max, out bool clipped)
        {
            clipped = value.Length > max;
            if (!clipped) return value;
            return value.Substring(0, max) + "…[已截断]";
        }
    }
}
