# UnityExplorerCNEX 第三方声明

UnityExplorerCNEX 本体按 **GPL-3.0** 发布，完整许可为根目录 `LICENSE`。本文件汇总上游代码和随发布包分发的第三方组件；它不替代各组件的完整许可证文本。

## 上游源码

| 项目 | 固定版本 / 来源 | 许可证 |
|---|---|---|
| UnityExplorer（yukieiji fork，基于 sinai-dev） | 4.13.6，commit `a96f3519b60f3ab1907566a1a87f288617f4d5e9`；<https://github.com/yukieiji/UnityExplorer> | GPL-3.0；根目录 `LICENSE` |
| UniverseLib | commit `0a84d9eedcd6e497e4b20b1e14716de9314f0712`；<https://github.com/yukieiji/UniverseLib> | LGPL-2.1；`UniverseLib/LICENSE` |

本仓库对上述上游的修改日期与范围见 `README.md` 的许可/修改声明一节；修改过的文件头也带有依据 GPL-3.0 第 5(a) 条的变更声明。

## 随游戏内插件包分发的组件

| 组件 | 用途 | 许可证 / 版权 | 来源 |
|---|---|---|---|
| UnityExplorer 4.13.6（含本仓库修改） | 对象浏览、Inspector、Console 等 UI | GPL-3.0；原版权归 sinai-dev、yukieiji 及贡献者 | 上表 |
| UniverseLib 1.6.2（含本仓库修改） | UI 工厂、运行时辅助 | LGPL-2.1；原版权归 sinai-dev、yukieiji 及贡献者 | 上表 |
| Mono.CSharp / `mcs.dll` | C# 控制台 | MIT 风格许可；Mono 项目 | <https://github.com/mono/mono> |
| HarmonyX / `0Harmony` | 运行时补丁与调用追踪（通常由 BepInEx 核心提供，不随本插件包重复分发） | MIT；Copyright (c) 2020 BepInEx | <https://github.com/BepInEx/HarmonyX> |
| Tomlet | UnityExplorer 配置解析（被 ILRepack 内嵌进主 DLL） | MIT；Copyright (c) SamboyCoding | <https://github.com/SamboyCoding/Tomlet> |
| Mono.Cecil、MonoMod.RuntimeDetour、MonoMod.Utils | 上游 UnityEditor 包的预编译依赖（不随 BepInEx 插件 zip 分发） | MIT；Copyright Mono.Cecil / MonoMod 贡献者 | <https://github.com/jbevain/cecil>、<https://github.com/MonoMod> |

MIT 许可允许在保留版权与许可声明的前提下使用、修改和再分发。上述 MIT 组件的标准许可文本见 <https://opensource.org/license/mit>；使用这些组件构建发布包时，请保留本通知文件。

## 仅作为外部前置条件，不由本仓库分发

| 组件 | 说明 |
|---|---|
| BepInEx 5 | 由使用者从官方发行渠道安装；通常为 LGPL-2.1，版权归 BepInEx 贡献者。见 <https://github.com/BepInEx/BepInEx> |
| Unity 引擎及编辑器托管程序集 | 版权归 Unity Technologies；本仓库不提交、不发布这些引用 DLL。构建前由使用者从自己的 Unity/BepInEx 安装取得，见 `README.md` 的“从源码构建” |
| ILRepack、ILSpy 等构建/开发工具 | 仅在开发者本机使用，不随用户发布包分发；请遵循各自许可证 |

## 不再随仓库提交的引用程序集

`lib/`、`UniverseLib/lib/`、`UnityEditorPackage/Runtime/*.dll` 是本地引用缓存，已加入 `.gitignore`，并从 Git 历史中清理。它们用于让持有相应 Unity/BepInEx 授权的开发者在本机构建，不代表本项目有权公开再分发它们。详见 `README.md` 的“从源码构建”一节。

本文件是工程侧合规整理，不构成法律意见；正式公开分发前请对实际打包内容做独立复核。
