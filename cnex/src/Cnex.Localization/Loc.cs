using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Localization
{
    /// <summary>
    /// Chinese-first display catalog. Source text is the lookup key; unknown/dynamic text falls through
    /// unchanged so game data, code identifiers and protocol names are never rewritten accidentally.
    /// </summary>
    public static class Loc
    {
        public const string Chinese = "zh-CN";
        public const string English = "en";
        private const string ResourceSuffix = "Locales.zh-CN.json";
        private static readonly object Sync = new object();
        private static Dictionary<string, string> catalog;
        private static readonly HashSet<string> Missing = new HashSet<string>(StringComparer.Ordinal);
        private static string language = Chinese;
        private static bool loaded;

        public static string Language
        {
            get { lock (Sync) return language; }
        }

        public static int TranslationCount
        {
            get { EnsureLoaded(); lock (Sync) return catalog.Count; }
        }

        public static int MissingCount
        {
            get { lock (Sync) return Missing.Count; }
        }

        public static void Initialize(string requestedLanguage)
        {
            lock (Sync)
            {
                language = string.Equals(requestedLanguage, English, StringComparison.OrdinalIgnoreCase) ? English : Chinese;
            }
            EnsureLoaded();
        }

        public static void SetLanguage(string requestedLanguage)
        {
            lock (Sync)
            {
                language = string.Equals(requestedLanguage, English, StringComparison.OrdinalIgnoreCase) ? English : Chinese;
            }
        }

        public static string T(string source)
        {
            if (string.IsNullOrEmpty(source)) return source;
            string lang;
            lock (Sync) lang = language;
            if (lang == English) return source;

            EnsureLoaded();
            lock (Sync)
            {
                string translated;
                if (catalog.TryGetValue(source, out translated)) return translated;
                if (Missing.Count < 4096) Missing.Add(source);
                return source;
            }
        }

        public static string F(string template, params object[] args)
        {
            string translated = T(template);
            return args == null || args.Length == 0 ? translated : string.Format(CultureInfo.InvariantCulture, translated, args);
        }

        public static string[] GetMissingSnapshot()
        {
            lock (Sync)
            {
                var arr = new string[Missing.Count];
                Missing.CopyTo(arr);
                return arr;
            }
        }

        public static void ClearMissing()
        {
            lock (Sync) Missing.Clear();
        }

        private static void EnsureLoaded()
        {
            lock (Sync)
            {
                if (loaded) return;
                catalog = new Dictionary<string, string>(StringComparer.Ordinal);
                Assembly assembly = typeof(Loc).Assembly;
                string resourceName = null;
                foreach (string name in assembly.GetManifestResourceNames())
                {
                    if (name == null) continue;
                    if (name.EndsWith(ResourceSuffix, StringComparison.Ordinal)) { resourceName = name; break; }
                }
                if (resourceName == null)
                {
                    loaded = true;
                    return;
                }
                using (Stream stream = assembly.GetManifestResourceStream(resourceName))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    var map = Json.Parse(reader.ReadToEnd()) as JsonObject;
                    if (map != null)
                    {
                        foreach (var pair in map)
                        {
                            var value = pair.Value as string;
                            if (value != null) catalog[pair.Key] = value;
                        }
                    }
                }
                loaded = true;
            }
        }
    }
}
