using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>Structured object/scene actions that would otherwise require ad-hoc C# eval.</summary>
    public sealed class ActionTools
    {
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;

        public ActionTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            var createProps = new JsonObject()
                .Set("name", Schemas.StringProp("新 GameObject 的名称，默认 GameObject。"))
                .Set("primitive", Schemas.WithEnum(Schemas.Prop("string", "基础形状：empty（默认，仅 GameObject）/ cube / sphere / capsule / cylinder / plane / quad。"), "empty", "cube", "sphere", "capsule", "cylinder", "plane", "quad"))
                .Set("parent", Schemas.StringProp("可选：父 GameObject/组件的句柄。"))
                .Set("active", Schemas.BoolProp("初始 activeSelf，默认 true。"));
            registry.Register(new ToolDescriptor(
                "cnex_objects_create",
                "创建 GameObject",
                "创建新的空 GameObject 或 Unity 基础图元（带 Renderer/Collider），可选设置父对象与 activeSelf。返回新对象句柄。创建对象属于运行时变更，不会保存到场景资产；需要排错/试验时使用。",
                Schemas.Object(createProps), ObjectsCreate,
                mutatesState: true, executesGameCode: false,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var instProps = new JsonObject()
                .Set("ref", Schemas.StringProp("源 GameObject 或组件的句柄。"))
                .Set("parent", Schemas.StringProp("可选：新实例的父 GameObject/组件句柄。"))
                .Set("name", Schemas.StringProp("可选：重命名新实例。"));
            registry.Register(new ToolDescriptor(
                "cnex_objects_instantiate",
                "实例化 GameObject",
                "对源 GameObject（或组件所属 GameObject）执行 Object.Instantiate，可选挂到新父对象并重命名，返回新实例句柄。实例化会触发 Awake/OnEnable 等游戏代码，可能产生副作用。",
                Schemas.Object(instProps, "ref"), ObjectsInstantiate,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var destroyProps = new JsonObject()
                .Set("ref", Schemas.StringProp("要销毁的 UnityEngine.Object（GameObject、Component 等）句柄。"))
                .Set("immediate", Schemas.BoolProp("是否使用 DestroyImmediate 立即销毁，默认 false（Object.Destroy 在帧末生效）。"));
            registry.Register(new ToolDescriptor(
                "cnex_objects_destroy",
                "销毁对象或组件",
                "对一个 UnityEngine.Object 句柄执行 Object.Destroy；immediate=true 时用 DestroyImmediate 立即生效。销毁 GameObject 会连带其组件；销毁组件等同于移除组件。会触发 OnDisable/OnDestroy 等代码。不可撤销。",
                Schemas.Object(destroyProps, "ref"), ObjectsDestroy,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var activeProps = new JsonObject()
                .Set("ref", Schemas.StringProp("GameObject 或组件句柄。"))
                .Set("active", Schemas.BoolProp("目标 activeSelf 状态。"));
            registry.Register(new ToolDescriptor(
                "cnex_objects_set_active",
                "设置 GameObject 激活状态",
                "设置 GameObject（或组件所属 GameObject）的 SetActive(bool)，返回 activeSelf / activeInHierarchy。启用/禁用会触发 OnEnable/OnDisable 等游戏代码并可能改变 UI 与碰撞；不等于删除对象。",
                Schemas.Object(activeProps, "ref", "active"), ObjectsSetActive,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var addProps = new JsonObject()
                .Set("ref", Schemas.StringProp("GameObject 或现有组件（取其所属 GameObject）的句柄。"))
                .Set("type", Schemas.StringProp("要添加的 Component 派生类型 typeId，例如 Assembly-CSharp::TestInventory。"))
                .Set("enabled", Schemas.BoolProp("可选：添加后设置 Behaviour.enabled；非 Behaviour 忽略。"));
            registry.Register(new ToolDescriptor(
                "cnex_components_add",
                "添加组件",
                "对 GameObject 执行 AddComponent(type)，返回新组件句柄；可选设置 enabled。AddComponent 会调用构造/Awake/OnEnable，并可能触发游戏代码。只接受已加载的 Component 派生具体类型（非抽象、非泛型定义）。",
                Schemas.Object(addProps, "ref", "type"), ComponentsAdd,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var removeProps = new JsonObject()
                .Set("ref", Schemas.StringProp("要移除的 Component 句柄（GameObject 请用 cnex_objects_destroy 或传 GameObject 的组件）。"))
                .Set("immediate", Schemas.BoolProp("是否 DestroyImmediate，默认 false。"));
            registry.Register(new ToolDescriptor(
                "cnex_components_remove",
                "移除组件",
                "移除一个 Component（Object.Destroy；immediate=true 时 DestroyImmediate）。Transform 不可移除。会触发 OnDisable/OnDestroy；不可撤销。",
                Schemas.Object(removeProps, "ref"), ComponentsRemove,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var transformProps = new JsonObject()
                .Set("ref", Schemas.StringProp("GameObject 或组件句柄。"))
                .Set("position", new JsonObject().Set("description", "可选：世界位置 Vector3 {x,y,z}。"))
                .Set("localPosition", new JsonObject().Set("description", "可选：本地位置 Vector3 {x,y,z}。"))
                .Set("eulerAngles", new JsonObject().Set("description", "可选：世界欧拉角 Vector3 {x,y,z}。"))
                .Set("localEulerAngles", new JsonObject().Set("description", "可选：本地欧拉角 Vector3 {x,y,z}。"))
                .Set("rotation", new JsonObject().Set("description", "可选：世界旋转 Quaternion {x,y,z,w}。"))
                .Set("localRotation", new JsonObject().Set("description", "可选：本地旋转 Quaternion {x,y,z,w}。"))
                .Set("localScale", new JsonObject().Set("description", "可选：本地缩放 Vector3 {x,y,z}。"));
            registry.Register(new ToolDescriptor(
                "cnex_transform_set",
                "设置 Transform 属性",
                "批量设置 Transform 的 position/localPosition/eulerAngles/localEulerAngles/rotation/localRotation/localScale 中任意若干项（Vector3 用 {x,y,z}，Quaternion 用 {x,y,z,w}），并读回当前变换快照。至少给一个字段。只调用引擎 Transform 属性，但位置变更可能触发游戏逻辑/物理回调。",
                Schemas.Object(transformProps, "ref"), TransformSet,
                mutatesState: true, executesGameCode: false,
                defaultTimeoutMs: 10000, maxTimeoutMs: 30000));

            var sceneProps = new JsonObject()
                .Set("name", Schemas.StringProp("场景名（可选，与 buildIndex 二选一）。"))
                .Set("buildIndex", Schemas.IntProp("Build Settings 索引（可选，与 name 二选一）。"))
                .Set("mode", Schemas.WithEnum(Schemas.Prop("string", "加载模式：single（默认）或 additive。"), "single", "additive"));
            registry.Register(new ToolDescriptor(
                "cnex_scene_load",
                "加载场景",
                "调用 UnityEngine.SceneManagement.SceneManager.LoadScene 加载指定场景（name 或 buildIndex 二选一，mode=single/additive）。可能异步完成并替换/增加当前场景，触发大量 Awake/OnEnable；请先用 cnex_scenes_list 确认目标。高风险、不可撤销。",
                Schemas.Object(sceneProps), SceneLoad,
                executesGameCode: true, mutatesState: true,
                defaultTimeoutMs: 15000, maxTimeoutMs: 30000));
        }

        private static GameObject ResolveGameObject(ToolCallContext context, string handle)
        {
            object target = context.Session.Handles.Resolve(handle);
            var go = target as GameObject;
            if (go != null) return go;
            var component = target as Component;
            if (component != null) return component.gameObject;
            throw CnexToolException.InvalidArgument("ref 必须指向 GameObject 或组件，实际类型为 " + (target == null ? "null" : target.GetType().FullName) + "。");
        }

        private static Transform ResolveParent(ToolCallContext context, JsonObject args)
        {
            string parent = ToolArgs.String(args, "parent", false, null);
            if (string.IsNullOrEmpty(parent)) return null;
            return ResolveGameObject(context, parent).transform;
        }

        private static ToolResult ObjectsCreate(ToolCallContext context, JsonObject args)
        {
            string name = ToolArgs.String(args, "name", false, null);
            string primitive = ToolArgs.String(args, "primitive", false, "empty");
            bool active = ToolArgs.Bool(args, "active", true);
            GameObject go;
            try
            {
                if (string.IsNullOrEmpty(primitive) || primitive == "empty")
                {
                    go = new GameObject(string.IsNullOrEmpty(name) ? "GameObject" : name);
                }
                else
                {
                    PrimitiveType type;
                    switch (primitive)
                    {
                        case "cube": type = PrimitiveType.Cube; break;
                        case "sphere": type = PrimitiveType.Sphere; break;
                        case "capsule": type = PrimitiveType.Capsule; break;
                        case "cylinder": type = PrimitiveType.Cylinder; break;
                        case "plane": type = PrimitiveType.Plane; break;
                        case "quad": type = PrimitiveType.Quad; break;
                        default: throw CnexToolException.InvalidArgument("未知 primitive：" + primitive + "。");
                    }
                    go = GameObject.CreatePrimitive(type);
                    if (!string.IsNullOrEmpty(name)) go.name = name;
                }
                Transform parent = ResolveParent(context, args);
                if (parent != null) go.transform.SetParent(parent, false);
                if (!active) go.SetActive(false);
            }
            catch (CnexToolException) { throw; }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "创建 GameObject 失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            return ToolResult.Success(Summary(context, go, "created", null));
        }

        private static ToolResult ObjectsInstantiate(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            GameObject source = ResolveGameObject(context, handle);
            GameObject clone;
            try
            {
                clone = UnityEngine.Object.Instantiate<GameObject>(source);
                string name = ToolArgs.String(args, "name", false, null);
                if (!string.IsNullOrEmpty(name)) clone.name = name;
                Transform parent = ResolveParent(context, args);
                if (parent != null) clone.transform.SetParent(parent, false);
            }
            catch (CnexToolException) { throw; }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "实例化 GameObject 失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            return ToolResult.Success(Summary(context, clone, "instantiated", source.name));
        }

        private static ToolResult ObjectsDestroy(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            object target = context.Session.Handles.Resolve(handle);
            var unityObject = target as UnityEngine.Object;
            if (unityObject == null)
                throw CnexToolException.InvalidArgument("ref 必须指向 UnityEngine.Object，实际类型为 " + (target == null ? "null" : target.GetType().FullName) + "。");
            bool immediate = ToolArgs.Bool(args, "immediate", false);
            string name = null;
            string path = null;
            string typeName = unityObject.GetType().FullName;
            try
            {
                var go = unityObject as GameObject;
                var component = unityObject as Component;
                if (go != null) { name = go.name; path = ValueFormatter.GetGameObjectPath(go); }
                else if (component != null) { name = component.gameObject.name; path = ValueFormatter.GetGameObjectPath(component.gameObject); }
                else name = unityObject.name;
                if (immediate) UnityEngine.Object.DestroyImmediate(unityObject);
                else UnityEngine.Object.Destroy(unityObject);
            }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "销毁对象失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            return ToolResult.Success(new JsonObject()
                .Set("destroyed", true)
                .Set("scheduled", !immediate)
                .Set("ref", handle)
                .Set("name", name)
                .Set("path", path)
                .Set("typeName", typeName)
                .Set("note", immediate ? "DestroyImmediate 已同步执行。" : "Object.Destroy 在帧末生效；句柄之后会变为 stale。"));
        }

        private static ToolResult ObjectsSetActive(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            if (!args.ContainsKey("active")) throw CnexToolException.InvalidArgument("缺少必需参数 'active'。");
            bool active = ToolArgs.Bool(args, "active", true);
            GameObject go = ResolveGameObject(context, handle);
            try { go.SetActive(active); }
            catch (Exception ex) { throw new CnexToolException(CnexErrorCodes.RuntimeException, "SetActive 失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex)); }
            return ToolResult.Success(new JsonObject()
                .Set("ref", context.Session.Handles.GetOrCreate(go))
                .Set("path", ValueFormatter.GetGameObjectPath(go))
                .Set("activeSelf", go.activeSelf)
                .Set("activeInHierarchy", go.activeInHierarchy));
        }

        private ToolResult ComponentsAdd(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            string typeId = ToolArgs.String(args, "type", true);
            GameObject go = ResolveGameObject(context, handle);
            Type type = index.Resolve(typeId);
            if (!typeof(Component).IsAssignableFrom(type))
                throw CnexToolException.InvalidArgument("type 必须是 Component 派生类型：" + type.FullName + "。");
            if (type.IsAbstract || type.IsGenericTypeDefinition || type.ContainsGenericParameters)
                throw CnexToolException.InvalidArgument("不能添加抽象、泛型定义或含开放泛型参数的 Component 类型：" + type.FullName + "。");
            Component component;
            try
            {
                component = go.AddComponent(type);
                if (args.ContainsKey("enabled") && component is Behaviour)
                {
                    ((Behaviour)component).enabled = ToolArgs.Bool(args, "enabled", true);
                }
            }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "AddComponent 失败：" + ex.GetType().Name + "：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            if (component == null)
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "AddComponent 返回 null：" + type.FullName + "。");
            return ToolResult.Success(new JsonObject()
                .Set("ref", context.Session.Handles.GetOrCreate(component))
                .Set("ownerRef", context.Session.Handles.GetOrCreate(go))
                .Set("typeId", TypeIndex.MakeId(type))
                .Set("typeName", type.FullName)
                .Set("path", ValueFormatter.GetGameObjectPath(go)));
        }

        private static ToolResult ComponentsRemove(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            object target = context.Session.Handles.Resolve(handle);
            var component = target as Component;
            if (component == null)
                throw CnexToolException.InvalidArgument("ref 必须指向 Component 句柄（要销毁整个 GameObject 请用 cnex_objects_destroy）。");
            if (component is Transform)
                throw CnexToolException.InvalidArgument("Transform 不能移除。");
            bool immediate = ToolArgs.Bool(args, "immediate", false);
            string path = ValueFormatter.GetGameObjectPath(component.gameObject);
            string typeName = component.GetType().FullName;
            try
            {
                if (immediate) UnityEngine.Object.DestroyImmediate(component);
                else UnityEngine.Object.Destroy(component);
            }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "移除组件失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            return ToolResult.Success(new JsonObject()
                .Set("removed", true)
                .Set("scheduled", !immediate)
                .Set("ref", handle)
                .Set("typeName", typeName)
                .Set("path", path));
        }

        private static ToolResult TransformSet(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            GameObject go = ResolveGameObject(context, handle);
            Transform transform = go.transform;
            string[] vectorFields = { "position", "localPosition", "eulerAngles", "localEulerAngles", "localScale" };
            string[] quatFields = { "rotation", "localRotation" };
            int applied = 0;
            try
            {
                foreach (string field in vectorFields)
                {
                    if (!args.ContainsKey(field)) continue;
                    var value = (Vector3)ValueConverter.Convert(args[field], typeof(Vector3), context.Session, field);
                    switch (field)
                    {
                        case "position": transform.position = value; break;
                        case "localPosition": transform.localPosition = value; break;
                        case "eulerAngles": transform.eulerAngles = value; break;
                        case "localEulerAngles": transform.localEulerAngles = value; break;
                        case "localScale": transform.localScale = value; break;
                    }
                    applied++;
                }
                foreach (string field in quatFields)
                {
                    if (!args.ContainsKey(field)) continue;
                    var value = (Quaternion)ValueConverter.Convert(args[field], typeof(Quaternion), context.Session, field);
                    if (field == "rotation") transform.rotation = value; else transform.localRotation = value;
                    applied++;
                }
                if (applied == 0)
                    throw CnexToolException.InvalidArgument("至少提供一个允许的 Transform 字段：position、localPosition、eulerAngles、localEulerAngles、rotation、localRotation、localScale。");
            }
            catch (CnexToolException) { throw; }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "设置 Transform 失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            var ctx = new ValueContext(context.Session);
            return ToolResult.Success(new JsonObject()
                .Set("ref", context.Session.Handles.GetOrCreate(go))
                .Set("path", ValueFormatter.GetGameObjectPath(go))
                .Set("applied", applied)
                .Set("position", ValueFormatter.Describe(transform.position, ctx))
                .Set("localPosition", ValueFormatter.Describe(transform.localPosition, ctx))
                .Set("eulerAngles", ValueFormatter.Describe(transform.eulerAngles, ctx))
                .Set("localEulerAngles", ValueFormatter.Describe(transform.localEulerAngles, ctx))
                .Set("localScale", ValueFormatter.Describe(transform.localScale, ctx)));
        }

        private static ToolResult SceneLoad(ToolCallContext context, JsonObject args)
        {
            string name = ToolArgs.String(args, "name", false, null);
            bool hasName = !string.IsNullOrEmpty(name);
            bool hasIndex = args.ContainsKey("buildIndex");
            if (!hasName && !hasIndex) throw CnexToolException.InvalidArgument("cnex_scene_load 需要 name 或 buildIndex 之一。");
            if (hasName && hasIndex) throw CnexToolException.InvalidArgument("name 与 buildIndex 只能提供一个。");
            string modeText = ToolArgs.String(args, "mode", false, "single");
            LoadSceneMode mode = modeText == "additive" ? LoadSceneMode.Additive : modeText == "single" ? LoadSceneMode.Single : (LoadSceneMode)(-1);
            if ((int)mode == -1) throw CnexToolException.InvalidArgument("mode 只能是 single 或 additive。");
            try
            {
                if (hasName) SceneManager.LoadScene(name, mode);
                else SceneManager.LoadScene(ToolArgs.Int(args, "buildIndex", -1, 0, int.MaxValue), mode);
            }
            catch (Exception ex)
            {
                throw new CnexToolException(CnexErrorCodes.RuntimeException, "加载场景失败：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex));
            }
            return ToolResult.Success(new JsonObject()
                .Set("loadRequested", true)
                .Set("name", name)
                .Set("mode", modeText)
                .Set("note", "LoadScene 已调用；场景切换可能在本帧末/下一帧完成。继续观察前先确认当前场景。"));
        }

        private static JsonObject Summary(ToolCallContext context, GameObject go, string action, string sourceName)
        {
            return new JsonObject()
                .Set(action, true)
                .Set("ref", context.Session.Handles.GetOrCreate(go))
                .Set("name", go.name)
                .Set("path", ValueFormatter.GetGameObjectPath(go))
                .Set("activeSelf", go.activeSelf)
                .Set("activeInHierarchy", go.activeInHierarchy)
                .Set("source", sourceName);
        }
    }
}
