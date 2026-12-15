using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Session;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public sealed class ObjectTools
    {
        private const int DontDestroyHandle = -12;
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;

        private sealed class SceneEntry
        {
            public Scene Scene;
            public string SceneId;
            public bool Special;
        }

        private sealed class ObjectRow
        {
            public UnityEngine.Object Obj;
            public GameObject Owner;
            public string TypeName;
            public string Name;
            public int InstanceId;
        }

        public ObjectTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            registry.Register(new ToolDescriptor(
                "cnex_scenes_list",
                "列出当前场景",
                "列出已加载的普通场景以及 DontDestroyOnLoad 特殊场景（sceneId/名称/路径/根对象数/是否活动场景）。用返回的 sceneId 调 cnex_scenes_tree。",
                Schemas.Object(null), ScenesList,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var treeProps = new JsonObject()
                .Set("scene", Schemas.StringProp("cnex_scenes_list 返回的 sceneId。未给 parentRef 时必需。"))
                .Set("parentRef", Schemas.StringProp("可选：从该 GameObject（或组件所属 GameObject）向下取直接子对象；给出时忽略 scene。"))
                .Set("includeComponents", Schemas.BoolProp("是否在节点中附带组件类型名（轻量），默认 true。"))
                .Set("includeComponentRefs", Schemas.BoolProp("是否为每个组件额外分配句柄并返回引用，默认 false。"))
                .Set("includeExplorerObjects", Schemas.BoolProp("是否包含 UnityExplorer/UniverseLib/BepInEx 自身对象，默认 false。"))
                .Set("limit", Schemas.IntProp("每页直接子节点数，默认 50，最大 100。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_scenes_tree",
                "浏览场景或对象的直接子层级",
                "读取一个场景的根 GameObject 列表，或给定父对象后的直接子对象。每个节点返回句柄、路径、激活状态、子对象数和可选组件类型。一次只展开一层，继续用 nextCursor 或把子节点句柄作为 parentRef 下钻；不要一次把整棵大树灌入上下文。",
                Schemas.Object(treeProps), SceneTree,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var searchProps = new JsonObject()
                .Set("name", Schemas.StringProp("对象名子串（不区分大小写），可省略。"))
                .Set("type", Schemas.StringProp("对象类型 typeId；省略时默认只搜 GameObject。传 UnityEngine.Object 可搜全部 UnityEngine.Object，或传某个组件/脚本类型。"))
                .Set("scene", Schemas.StringProp("只搜该 sceneId；省略为全部场景/资源对象。"))
                .Set("onlyActive", Schemas.BoolProp("只保留 activeInHierarchy=true 的对象，默认 false（包含未激活对象）。"))
                .Set("includeExplorerObjects", Schemas.BoolProp("是否包含 UnityExplorer/UniverseLib 自身 UI 对象，默认 false。"))
                .Set("limit", Schemas.IntProp("每页条数，默认 25，最大 100。"))
                .Set("cursor", Schemas.StringProp("上一页返回的 nextCursor。"));
            registry.Register(new ToolDescriptor(
                "cnex_objects_search",
                "搜索 Unity 对象",
                "按名称、类型、场景和激活状态搜索运行中的 UnityEngine.Object。默认返回 GameObject；也可传 MonoBehaviour/Component 的 typeId 找组件实例。结果是分页摘要（句柄/名称/类型/路径），用 cnex_objects_get 或 cnex_members_get 下钻。",
                Schemas.Object(searchProps), ObjectsSearch,
                defaultTimeoutMs: 20000, maxTimeoutMs: 60000));

            registry.Register(new ToolDescriptor(
                "cnex_objects_get",
                "查看对象摘要、组件与变换",
                "对一个对象句柄返回摘要：GameObject 的名称、路径、场景、激活/静态/层/标签、Transform 值及组件清单；组件则返回所属 GameObject 与启用状态。不会自动展开字段值或任意子对象图。",
                Schemas.Object(new JsonObject().Set("ref", Schemas.StringProp("对象句柄，如 cnex_objects_search 返回的 $ref。")), "ref"),
                ObjectGet,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));
        }

        private ToolResult ScenesList(ToolCallContext context, JsonObject args)
        {
            List<SceneEntry> entries = EnumerateScenes();
            var items = new JsonArray();
            for (int i = 0; i < entries.Count; i++)
                items.Add(SceneJson(entries[i]));
            return ToolResult.Success(new JsonObject()
                .Set("items", items)
                .Set("count", items.Count)
                .Set("note", "只列出普通已加载场景与 DontDestroyOnLoad；HideAndDontSave 资源对象不在此列表。"));
        }

        private ToolResult SceneTree(ToolCallContext context, JsonObject args)
        {
            string parentRef = ToolArgs.String(args, "parentRef", false, null);
            bool includeComponents = ToolArgs.Bool(args, "includeComponents", true);
            bool includeRefs = ToolArgs.Bool(args, "includeComponentRefs", false);
            bool includeExplorer = ToolArgs.Bool(args, "includeExplorerObjects", false);
            int limit = ToolArgs.Int(args, "limit", 50, 1, 100);
            int offset = ToolArgs.Offset(args);

            var children = new List<GameObject>();
            string parentInfo = null;
            if (!string.IsNullOrEmpty(parentRef))
            {
                object target = context.Session.Handles.Resolve(parentRef);
                GameObject parentGo = target as GameObject;
                if (parentGo == null)
                {
                    var component = target as Component;
                    if (component != null) parentGo = component.gameObject;
                }
                if (parentGo == null)
                    throw CnexToolException.InvalidArgument("parentRef 必须指向 GameObject 或组件，实际类型为 " + target.GetType().FullName + "。");
                Transform parent = parentGo.transform;
                for (int i = 0; i < parent.childCount; i++) children.Add(parent.GetChild(i).gameObject);
                parentInfo = ValueFormatter.GetGameObjectPath(parentGo) + " (" + parentRef + ")";
            }
            else
            {
                string sceneId = ToolArgs.String(args, "scene", true);
                SceneEntry entry = ResolveScene(sceneId);
                children.AddRange(GetRootGameObjects(entry.Scene, entry.Special));
            }

            if (!includeExplorer)
                children.RemoveAll(IsExplorerOwned);
            children.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));
            int total = children.Count;
            int end = Math.Min(total, offset + limit);
            var items = new JsonArray();
            for (int i = offset; i < end; i++)
                items.Add(NodeJson(children[i], includeComponents, includeRefs, context.Session));
            var data = new JsonObject()
                .Set("parent", parentInfo)
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null);
            return ToolResult.Success(data);
        }

        private ToolResult ObjectsSearch(ToolCallContext context, JsonObject args)
        {
            string name = ToolArgs.String(args, "name", false, null);
            string typeId = ToolArgs.String(args, "type", false, null);
            string sceneId = ToolArgs.String(args, "scene", false, null);
            bool onlyActive = ToolArgs.Bool(args, "onlyActive", false);
            bool includeExplorer = ToolArgs.Bool(args, "includeExplorerObjects", false);
            int limit = ToolArgs.Int(args, "limit", 25, 1, 100);
            int offset = ToolArgs.Offset(args);

            Type searchType;
            if (string.IsNullOrEmpty(typeId)) searchType = typeof(GameObject);
            else searchType = index.Resolve(typeId);
            if (!typeof(UnityEngine.Object).IsAssignableFrom(searchType))
                throw CnexToolException.InvalidArgument("type 必须是 UnityEngine.Object 的派生类型；" + searchType.FullName + " 不是。");

            SceneEntry sceneFilter = null;
            if (!string.IsNullOrEmpty(sceneId)) sceneFilter = ResolveScene(sceneId);

            UnityEngine.Object[] objects;
            try { objects = Resources.FindObjectsOfTypeAll(searchType); }
            catch (Exception ex) { throw new CnexToolException(CnexErrorCodes.RuntimeException, "枚举场景对象失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex)); }

            var rows = new List<ObjectRow>();
            for (int i = 0; i < objects.Length; i++)
            {
                UnityEngine.Object obj = objects[i];
                if (obj == null) continue;
                var go = obj as GameObject;
                var component = obj as Component;
                if (go == null && component != null) go = component.gameObject;
                if (!includeExplorer && go != null && IsExplorerOwned(go)) continue;
                if (!string.IsNullOrEmpty(name))
                {
                    string objName = go != null ? go.name : obj.name;
                    if (objName == null || objName.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                if (onlyActive && go != null && !go.activeInHierarchy) continue;
                if (sceneFilter != null)
                {
                    if (go == null || go.scene.handle != sceneFilter.Scene.handle) continue;
                }
                Type actual = obj.GetType();
                rows.Add(new ObjectRow
                {
                    Obj = obj,
                    Owner = go,
                    TypeName = actual.FullName ?? actual.Name,
                    Name = go != null ? go.name : obj.name,
                    InstanceId = SafeInstanceId(obj),
                });
            }
            rows.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.TypeName, b.TypeName);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Name, b.Name);
                if (c != 0) return c;
                return a.InstanceId.CompareTo(b.InstanceId);
            });

            int total = rows.Count;
            int end = Math.Min(total, offset + limit);
            var items = new JsonArray();
            for (int i = offset; i < end; i++)
            {
                ObjectRow row = rows[i];
                var item = new JsonObject()
                    .Set("ref", context.Session.Handles.GetOrCreate(row.Obj))
                    .Set("name", row.Name)
                    .Set("typeId", TypeIndex.MakeId(row.Obj.GetType()))
                    .Set("typeName", row.TypeName);
                if (row.Owner != null)
                {
                    item.Set("path", ValueFormatter.GetGameObjectPath(row.Owner));
                    item.Set("activeInHierarchy", row.Owner.activeInHierarchy);
                    Scene scene = row.Owner.scene;
                    item.Set("sceneId", SceneId(scene));
                    item.Set("sceneName", scene.IsValid() ? scene.name : string.Empty);
                }
                items.Add(item);
            }
            var data = new JsonObject()
                .Set("items", items)
                .Set("offset", offset)
                .Set("total", total)
                .Set("count", items.Count)
                .Set("nextCursor", end < total ? end.ToString() : null)
                .Set("searchType", TypeIndex.MakeId(searchType));
            return ToolResult.Success(data);
        }

        private ToolResult ObjectGet(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            object target = context.Session.Handles.Resolve(handle);
            var ctx = new ValueContext(context.Session);
            var go = target as GameObject;
            var component = target as Component;
            var unityObject = target as UnityEngine.Object;

            if (go != null)
            {
                var result = new JsonObject()
                    .Set("ref", context.Session.Handles.GetOrCreate(go))
                    .Set("kind", "gameobject")
                    .Set("name", go.name)
                    .Set("typeId", TypeIndex.MakeId(typeof(GameObject)))
                    .Set("typeName", typeof(GameObject).FullName)
                    .Set("path", ValueFormatter.GetGameObjectPath(go))
                    .Set("activeSelf", go.activeSelf)
                    .Set("activeInHierarchy", go.activeInHierarchy)
                    .Set("isStatic", go.isStatic)
                    .Set("layer", go.layer)
                    .Set("tag", SafeTag(go))
                    .Set("scene", SceneJsonForScene(go.scene))
                    .Set("transform", TransformJson(go.transform, ctx))
                    .Set("components", ComponentsJson(go, context.Session));
                return ToolResult.Success(result);
            }

            if (component != null)
            {
                var result = new JsonObject()
                    .Set("ref", context.Session.Handles.GetOrCreate(component))
                    .Set("kind", "component")
                    .Set("name", component.name)
                    .Set("typeId", TypeIndex.MakeId(component.GetType()))
                    .Set("typeName", component.GetType().FullName)
                    .Set("path", ValueFormatter.GetGameObjectPath(component.gameObject))
                    .Set("gameObjectRef", context.Session.Handles.GetOrCreate(component.gameObject))
                    .Set("gameObjectName", component.gameObject.name)
                    .Set("activeInHierarchy", component.gameObject.activeInHierarchy);
                var behaviour = component as Behaviour;
                if (behaviour != null) result.Set("enabled", behaviour.enabled);
                return ToolResult.Success(result);
            }

            if (unityObject != null)
            {
                return ToolResult.Success(new JsonObject()
                    .Set("ref", context.Session.Handles.GetOrCreate(unityObject))
                    .Set("kind", "unityObject")
                    .Set("name", unityObject.name)
                    .Set("typeId", TypeIndex.MakeId(unityObject.GetType()))
                    .Set("typeName", unityObject.GetType().FullName));
            }

            return ToolResult.Success(new JsonObject()
                .Set("ref", context.Session.Handles.GetOrCreate(target))
                .Set("kind", "object")
                .Set("typeId", TypeIndex.MakeId(target.GetType()))
                .Set("typeName", target.GetType().FullName));
        }

        private JsonObject NodeJson(GameObject go, bool includeComponents, bool includeRefs, SessionContext session)
        {
            var node = new JsonObject()
                .Set("ref", session.Handles.GetOrCreate(go))
                .Set("name", go.name)
                .Set("path", ValueFormatter.GetGameObjectPath(go))
                .Set("activeSelf", go.activeSelf)
                .Set("activeInHierarchy", go.activeInHierarchy)
                .Set("childCount", go.transform.childCount);
            if (includeComponents || includeRefs)
            {
                Component[] comps = go.GetComponents<Component>();
                var types = new JsonArray();
                var refs = new JsonArray();
                for (int i = 0; i < comps.Length; i++)
                {
                    if (comps[i] == null) continue;
                    if (includeComponents) types.Add(TypeIndex.MakeId(comps[i].GetType()));
                    if (includeRefs)
                    {
                        refs.Add(new JsonObject()
                            .Set("ref", session.Handles.GetOrCreate(comps[i]))
                            .Set("typeId", TypeIndex.MakeId(comps[i].GetType())));
                    }
                }
                if (includeComponents) node.Set("componentTypes", types);
                if (includeRefs) node.Set("components", refs);
            }
            return node;
        }

        private JsonArray ComponentsJson(GameObject go, SessionContext session)
        {
            var arr = new JsonArray();
            Component[] comps = go.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                Component comp = comps[i];
                if (comp == null) continue;
                var item = new JsonObject()
                    .Set("ref", session.Handles.GetOrCreate(comp))
                    .Set("typeId", TypeIndex.MakeId(comp.GetType()))
                    .Set("typeName", comp.GetType().FullName);
                var behaviour = comp as Behaviour;
                if (behaviour != null) item.Set("enabled", behaviour.enabled);
                arr.Add(item);
            }
            return arr;
        }

        private JsonObject TransformJson(Transform transform, ValueContext ctx)
        {
            var obj = new JsonObject()
                .Set("position", ValueFormatter.Describe(transform.position, ctx))
                .Set("localPosition", ValueFormatter.Describe(transform.localPosition, ctx))
                .Set("eulerAngles", ValueFormatter.Describe(transform.eulerAngles, ctx))
                .Set("localScale", ValueFormatter.Describe(transform.localScale, ctx));
            if (transform.parent != null)
            {
                obj.Set("parentRef", ctx.Session.Handles.GetOrCreate(transform.parent.gameObject));
                obj.Set("parentPath", ValueFormatter.GetGameObjectPath(transform.parent.gameObject));
            }
            return obj;
        }

        private JsonObject SceneJson(SceneEntry entry)
        {
            JsonObject obj = SceneJsonForScene(entry.Scene);
            obj.Set("sceneId", entry.SceneId);
            obj.Set("kind", entry.Special ? "dontDestroyOnLoad" : "scene");
            return obj;
        }

        private JsonObject SceneJsonForScene(Scene scene)
        {
            return new JsonObject()
                .Set("sceneId", SceneId(scene))
                .Set("name", scene.name ?? string.Empty)
                .Set("path", scene.path ?? string.Empty)
                .Set("handle", scene.handle)
                .Set("buildIndex", scene.buildIndex)
                .Set("isLoaded", scene.isLoaded)
                .Set("isActive", SceneManager.GetActiveScene().handle == scene.handle);
        }

        private List<SceneEntry> EnumerateScenes()
        {
            var entries = new List<SceneEntry>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                entries.Add(new SceneEntry { Scene = scene, SceneId = SceneId(scene), Special = false });
            }
            // Do not synthesize a Scene via its private m_Handle field (Mono enforces field access at
            // runtime). Any live DontDestroyOnLoad object carries the real special Scene value.
            UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll(typeof(GameObject));
            for (int i = 0; i < all.Length; i++)
            {
                var go = all[i] as GameObject;
                if (go == null) continue;
                Scene candidate = go.scene;
                if (candidate.IsValid() && candidate.handle == DontDestroyHandle)
                {
                    entries.Add(new SceneEntry { Scene = candidate, SceneId = "dont-destroy-on-load", Special = true });
                    break;
                }
            }
            return entries;
        }

        private SceneEntry ResolveScene(string sceneId)
        {
            List<SceneEntry> entries = EnumerateScenes();
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].SceneId, sceneId, StringComparison.Ordinal)) return entries[i];
            }
            if (string.Equals(sceneId, "active", StringComparison.OrdinalIgnoreCase))
            {
                Scene active = SceneManager.GetActiveScene();
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Scene.handle == active.handle) return entries[i];
            }
            throw CnexToolException.NotFound("找不到场景 '" + sceneId + "'，请先调用 cnex_scenes_list。");
        }

        private static string SceneId(Scene scene)
        {
            if (scene.handle == DontDestroyHandle) return "dont-destroy-on-load";
            return "scene:" + scene.handle;
        }

        private static GameObject[] GetRootGameObjects(Scene scene, bool special)
        {
            if (!special)
            {
                try { return scene.GetRootGameObjects(); }
                catch { }
            }
            var roots = new List<GameObject>();
            UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll(typeof(GameObject));
            for (int i = 0; i < all.Length; i++)
            {
                var go = all[i] as GameObject;
                if (go == null) continue;
                if (go.scene.handle == scene.handle && go.transform.parent == null) roots.Add(go);
            }
            roots.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));
            return roots.ToArray();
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

        private static string SafeTag(GameObject go)
        {
            try { return go.tag; }
            catch { return string.Empty; }
        }
    }
}
