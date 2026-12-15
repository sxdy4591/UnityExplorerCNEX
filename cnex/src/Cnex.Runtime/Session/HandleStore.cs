using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityExplorer.Cnex.Runtime.Tools;

namespace UnityExplorer.Cnex.Runtime.Session
{
    internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

        public new bool Equals(object x, object y)
        {
            return object.ReferenceEquals(x, y);
        }

        public int GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }

    /// <summary>
    /// Session-scoped strong reference table with opaque handles, LRU cap and Unity destroyed-object checks.
    /// All methods are expected to be called on the Unity main thread except Clear (dispose).
    /// </summary>
    public sealed class HandleStore
    {
        private sealed class Entry
        {
            public string Id;
            public object Target;
            public DateTime CreatedUtc;
            public DateTime LastAccessUtc;
        }

        private readonly object sync = new object();
        private readonly Dictionary<string, Entry> byId = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<object, string> byTarget = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        private readonly int maxHandles;

        public HandleStore(int maxHandles)
        {
            this.maxHandles = Math.Max(1, maxHandles);
        }

        public int Count
        {
            get { lock (sync) return byId.Count; }
        }

        public string GetOrCreate(object target)
        {
            if (target == null) return null;
            lock (sync)
            {
                string existing;
                if (byTarget.TryGetValue(target, out existing))
                {
                    Entry known = byId[existing];
                    known.LastAccessUtc = DateTime.UtcNow;
                    return existing;
                }

                if (byId.Count >= maxHandles)
                    EvictOldest();

                string id = "o_" + Guid.NewGuid().ToString("N").Substring(0, 16);
                var entry = new Entry
                {
                    Id = id,
                    Target = target,
                    CreatedUtc = DateTime.UtcNow,
                    LastAccessUtc = DateTime.UtcNow,
                };
                byId.Add(id, entry);
                byTarget.Add(target, id);
                return id;
            }
        }

        public object Resolve(string handle)
        {
            if (string.IsNullOrEmpty(handle))
                throw CnexToolException.InvalidArgument("对象句柄不能为空。");
            Entry entry;
            lock (sync)
            {
                if (!byId.TryGetValue(handle, out entry))
                    throw CnexToolException.StaleHandle("对象句柄已失效或不存在：" + handle + "。可重新搜索对象获取新句柄。");
            }

            // Unity's overloaded null check detects destroyed native objects.
            var unityObject = entry.Target as UnityEngine.Object;
            // The first check must be reference equality: after Unity destroys a native object the
            // managed wrapper still exists, and its overloaded == reports null. Writing
            // `unityObject != null && unityObject == null` would always be false.
            if (!ReferenceEquals(unityObject, null) && unityObject == null)
            {
                lock (sync)
                {
                    RemoveLocked(entry.Id);
                }
                throw CnexToolException.StaleHandle("对象已被销毁：" + handle + "。可重新搜索对象获取新句柄。");
            }

            lock (sync)
            {
                if (byId.ContainsKey(handle)) entry.LastAccessUtc = DateTime.UtcNow;
            }
            return entry.Target;
        }

        public void Release(string handle)
        {
            lock (sync) RemoveLocked(handle);
        }

        public void Clear()
        {
            lock (sync)
            {
                byId.Clear();
                byTarget.Clear();
            }
        }

        private void EvictOldest()
        {
            string oldestId = null;
            DateTime oldest = DateTime.MaxValue;
            foreach (var pair in byId)
            {
                if (pair.Value.LastAccessUtc < oldest)
                {
                    oldest = pair.Value.LastAccessUtc;
                    oldestId = pair.Key;
                }
            }
            if (oldestId != null) RemoveLocked(oldestId);
        }

        private void RemoveLocked(string id)
        {
            Entry entry;
            if (!byId.TryGetValue(id, out entry)) return;
            byId.Remove(id);
            byTarget.Remove(entry.Target);
        }
    }
}
