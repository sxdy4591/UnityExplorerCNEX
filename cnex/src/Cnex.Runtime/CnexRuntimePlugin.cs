using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace UnityExplorer.Cnex.Runtime
{
    /// <summary>
    /// Independent BepInEx 5 Mono plugin. It exposes the CNEX runtime kernel; it deliberately does not
    /// reference or modify UnityExplorer's source tree, and can work before/without its UI.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, CnexHost.Version)]
    public sealed class CnexRuntimePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.unityexplorer.cnex.runtime";
        public const string PluginName = "UnityExplorer CNEX Runtime";

        private ConfigEntry<bool> enableConfig;
        private ConfigEntry<bool> allowExperiments;
        private ConfigEntry<KeyCode> pauseHotkey;
        private ConfigEntry<bool> showOverlay;

        private CnexHost host;
        private GUIStyle boxStyle;

        private void Awake()
        {
            enableConfig = Config.Bind("General", "Enabled", true,
                "启动 CNEX AI 运行时服务（仅本机回环监听）。关闭后不创建网关、不暴露工具。");
            allowExperiments = Config.Bind("General", "AllowExperiments", true,
                "允许执行代码的试验工具（写入、调用、C# 求值）。默认 true，符合本地开发工具定位；false 时只暴露只读工具。");
            pauseHotkey = Config.Bind("General", "PauseHotkey", KeyCode.F8,
                "暂停/恢复 CNEX AI 运行时服务的快捷键。None 表示不设置快捷键。");
            showOverlay = Config.Bind("General", "ShowStatusOverlay", true,
                "在屏幕右上角显示 CNEX 运行状态；点击按钮可暂停/恢复。");

            allowExperiments.SettingChanged += OnAllowExperimentsChanged;

            if (!enableConfig.Value)
            {
                Logger.LogInfo("CNEX AI 运行时服务已在配置中关闭。");
                return;
            }

            host = new CnexHost(new CnexHostOptions
            {
                AllowExperiments = allowExperiments.Value,
                LogInfo = Logger.LogInfo,
                LogWarning = Logger.LogWarning,
                LogError = Logger.LogError,
            });
            if (!host.Start()) host = null;
        }

        private void OnAllowExperimentsChanged(object sender, System.EventArgs e)
        {
            if (host != null) host.SetAllowExperiments(allowExperiments.Value);
        }

        private void Update()
        {
            if (host == null) return;
            if (pauseHotkey.Value != KeyCode.None && Input.GetKeyDown(pauseHotkey.Value))
                host.TogglePaused();
            host.Update();
        }

        private void OnGUI()
        {
            if (host == null || !showOverlay.Value) return;
            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.button);
                boxStyle.fontSize = 12;
                boxStyle.alignment = TextAnchor.MiddleCenter;
            }
            string state = host.Policy.Paused ? "CNEX AI: PAUSED" : "CNEX AI: LIVE";
            string hotkey = pauseHotkey.Value == KeyCode.None ? "" : " [" + pauseHotkey.Value + "]";
            Rect rect = new Rect(Screen.width - 190f, 8f, 182f, 24f);
            bool previous = GUI.enabled;
            GUI.enabled = true;
            if (GUI.Button(rect, state + hotkey, boxStyle))
                host.TogglePaused();
            GUI.enabled = previous;
        }

        private void OnDestroy()
        {
            if (allowExperiments != null) allowExperiments.SettingChanged -= OnAllowExperimentsChanged;
            if (host != null)
            {
                host.Dispose();
                host = null;
            }
        }
    }
}
