using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityExplorer.Cnex.Localization
{
    /// <summary>
    /// Creates CJK-capable dynamic legacy-UGUI fonts from an OS fallback chain. Both the normal UI and
    /// the code console receive a non-null Font in Initialize() (or the method reports failure by null).
    /// </summary>
    public static class CnexFonts
    {
        private static readonly string[] UiCandidates =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑", "Noto Sans SC", "Noto Sans CJK SC",
            "Source Han Sans SC", "PingFang SC", "WenQuanYi Micro Hei", "SimHei", "SimSun",
        };

        private static readonly string[] ConsoleCandidates =
        {
            "NSimSun", "SimSun", "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans Mono CJK SC",
            "Noto Sans CJK SC", "Noto Sans SC", "WenQuanYi Micro Hei", "SimHei", "Consolas", "Courier New",
        };

        private static bool initialized;
        private static Font defaultFont;
        private static Font consoleFont;
        private static string defaultFontName;
        private static string consoleFontName;
        private static string failure;

        public static Font DefaultFont { get { return defaultFont; } }
        public static Font ConsoleFont { get { return consoleFont; } }
        public static string DefaultFontName { get { return defaultFontName; } }
        public static string ConsoleFontName { get { return consoleFontName; } }
        public static string Failure { get { return failure; } }

        public static bool Initialize()
        {
            if (initialized) return defaultFont != null && consoleFont != null;
            initialized = true;
            try
            {
                string[] installed = Font.GetOSInstalledFontNames();
                var installedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (installed != null)
                {
                    for (int i = 0; i < installed.Length; i++)
                        if (!string.IsNullOrEmpty(installed[i])) installedSet.Add(installed[i]);
                }

                List<string> uiNames = PickInstalled(UiCandidates, installedSet);
                List<string> consoleNames = PickInstalled(ConsoleCandidates, installedSet);
                defaultFont = CreateFont(uiNames, 16, out defaultFontName);
                consoleFont = CreateFont(consoleNames, 16, out consoleFontName);
                if (consoleFont == null) { consoleFont = defaultFont; consoleFontName = defaultFontName; }
                if (defaultFont == null) failure = "没有找到可用的动态字体；保留 UniverseLib 默认字体。";
                return defaultFont != null;
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        private static List<string> PickInstalled(string[] candidates, HashSet<string> installedSet)
        {
            var picked = new List<string>();
            for (int i = 0; i < candidates.Length; i++)
                if (installedSet.Contains(candidates[i])) picked.Add(candidates[i]);
            return picked;
        }

        private static Font CreateFont(List<string> names, int size, out string chosen)
        {
            chosen = null;
            if (names == null || names.Count == 0) return null;
            // Try candidates in priority order so we can report which font was actually selected.
            for (int i = 0; i < names.Count; i++)
            {
                Font font = null;
                try { font = Font.CreateDynamicFontFromOSFont(names[i], size); }
                catch { }
                if (font != null)
                {
                    chosen = names[i];
                    font.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(font);
                    return font;
                }
            }
            return null;
        }
    }
}
