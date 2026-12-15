using System;
using System.Collections.Generic;
using System.Reflection;
using UnityExplorer.Cnex.Runtime.Tools;

namespace UnityExplorer.Cnex.Runtime.Inspection
{
    /// <summary>Thread-affine (main thread) cache of loaded types keyed by stable "assembly::full-name" ids.</summary>
    public sealed class TypeIndex
    {
        private Dictionary<string, Type> byId = new Dictionary<string, Type>(StringComparer.Ordinal);
        private List<Type> types = new List<Type>();
        private int assemblyStamp = -1;

        public static string MakeId(Type type)
        {
            if (type == null) throw new ArgumentNullException("type");
            string assembly = type.Assembly.GetName().Name;
            return assembly + "::" + (type.FullName ?? type.Name);
        }

        public void RefreshIfNeeded()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (assemblies.Length == assemblyStamp) return;
            assemblyStamp = assemblies.Length;

            var newById = new Dictionary<string, Type>(StringComparer.Ordinal);
            var newTypes = new List<Type>();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type[] loaded;
                try { loaded = assemblies[i].GetTypes(); }
                catch (ReflectionTypeLoadException ex) { loaded = ex.Types; }
                catch { continue; }
                if (loaded == null) continue;
                for (int t = 0; t < loaded.Length; t++)
                {
                    Type type = loaded[t];
                    if (type == null) continue;
                    string id;
                    try { id = MakeId(type); }
                    catch { continue; }
                    if (newById.ContainsKey(id)) continue;
                    newById.Add(id, type);
                    newTypes.Add(type);
                }
            }
            byId = newById;
            types = newTypes;
        }

        public List<Type> All
        {
            get
            {
                RefreshIfNeeded();
                return types;
            }
        }

        public Type Resolve(string typeId)
        {
            if (string.IsNullOrEmpty(typeId))
                throw CnexToolException.InvalidArgument("类型标识不能为空，请传入 types_search / types_get 返回的 typeId。");
            RefreshIfNeeded();
            Type resolved;
            if (byId.TryGetValue(typeId, out resolved)) return resolved;

            // Convenience fallback: accept a unique plain full name when it is not ambiguous.
            Type found = null;
            for (int i = 0; i < types.Count; i++)
            {
                Type candidate = types[i];
                if (candidate.FullName == typeId || candidate.Name == typeId)
                {
                    if (found != null)
                        throw CnexToolException.InvalidArgument("类型名 '" + typeId + "' 不唯一，请使用 typeId（assembly::full-name）。");
                    found = candidate;
                }
            }
            if (found != null) return found;

            // One forced rebuild handles a new assembly load with the same count (rare).
            assemblyStamp = -1;
            RefreshIfNeeded();
            if (byId.TryGetValue(typeId, out resolved)) return resolved;
            throw CnexToolException.NotFound("找不到类型：" + typeId + "。请先调用 cnex_types_search。");
        }
    }
}
