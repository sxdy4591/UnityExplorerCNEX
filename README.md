# UnityExplorerCNEX

面向 AI 编程代理的 **Unity BepInEx 5 Mono** 运行时探查与试验基础设施，基于 yukieiji UnityExplorer 4.13.6 的中文特化版本。

当前版本：`0.3.0`。仅支持 **Windows x64 / Unity Mono / BepInEx 5**；不支持 BepInEx 6、IL2CPP、MelonLoader 或 Standalone。

> 本仓库是**纯源码仓库**：不包含测试工程、文档目录或任何 PowerShell 脚本；发布压缩包与源码分开管理。仓库中保留 `LICENSE`、`THIRD_PARTY_NOTICES.md`、`THIRDPARTY_LICENSES.md` 等法律/第三方声明文件，它们是合规要求，不是项目文档。

## 能做什么

- 游戏内独立插件 `Cnex.Runtime`：**35 个运行时工具**
  - 基础探查：会话、程序集、类型、成员、场景、对象搜索/摘要、字段/属性读写、方法调用、C# 求值、日志、句柄释放
  - UI：文本列举（UGUI Text / TextMesh）、按钮和自定义点击处理器查找、改文本、触发 UGUI Button
  - 批量：数组/列表分页读取、成员批量读取、成员批量写入（非事务，逐项读回）
  - 代码理解：方法 IL 查看、IL 引用/调用方查找、Harmony 调用追踪
  - 对象动作：创建/实例化/销毁/激活、组件增删、Transform 设置、加载场景
- **中文特化 UI**：275 条 `zh-CN` 显示目录；固定文案、配置说明、操作提示和动态状态均为中文；使用系统动态 CJK 字体（实测 Microsoft YaHei UI / NSimSun）；初始化后缺失键为 0。类型/成员/路径/枚举值、游戏数据和 Unity/BepInEx 原始日志保持原文。
- `.NET 8` 边车 `Cnex.Bridge`：中文 CLI + MCP stdio（35 个工具的动态 catalog，自动发现游戏会话，DSH 等 MCP 客户端可直接接入）。
- 默认 `AllowExperiments=true`：写/调用/C# 求值无需逐次确认；提供 F8/按钮/`cnex pause` 暂停、回环网关认证、有界日志与本地审计。无自动撤销，请在可重启、有备份的本地测试环境使用；不适用于未授权线上环境或反作弊绕过。

## 目录

```text
cnex/
  src/Cnex.Protocol/       纯 BCL：JSON / 长度帧 / 稳定错误码
  src/Cnex.Localization/   中文目录 Locales/zh-CN.json + 动态 CJK 字体
  src/Cnex.Runtime/        独立 BepInEx 5 Mono 插件（网关、会话、35 个工具、审计）
  src/Cnex.Bridge/         .NET 8 中文 CLI + MCP stdio
src/                       vendored 上游 UnityExplorer 源码（含中文显示接入）
UniverseLib/               vendored 上游 UniverseLib 源码（LGPL-2.1）
UnityEditorPackage/        上游 Unity Editor 包的 prefab/元数据（二进制 DLL 不入库）
img/                       README 配图
```

测试工程、验证文档、构建/测试脚本和 CI 不在公开源码仓库中；发布用压缩包独立提供。

## 使用与分发

游戏内插件压缩包与源码仓库**分开分发**，不放在 Git 仓库里。当前压缩包需要使用者自行准备：

1. 目标游戏为 **Unity Mono x64**，并已安装 **BepInEx 5 x64**（实测 5.4.23.6）。压缩包不包含 BepInEx。
2. 将分发包中的 `plugins/sinai-dev-UnityExplorer/`（6 个 DLL）复制到 `<游戏根>/BepInEx/plugins/`。目标路径形如：
   `<游戏根>\BepInEx\plugins\sinai-dev-UnityExplorer\UnityExplorer.BIE5.Mono.dll`
3. 启动游戏，按 **F7** 打开 UnityExplorer；右上角有 `CNEX AI` 状态按钮（F8 暂停试验）。
4. 仅使用游戏内中文 UI 不需要 `.NET 8`，也不需要边车。需要 CLI/MCP 时，从独立分发的 `UnityExplorerCNEX.Bridge.zip` 取边车；它**需要 .NET 8 运行时**，并需在 MCP 客户端配置 `cnex.exe mcp [--pid <PID>]`。DSH 用户可把边车复制到不会被构建覆盖的稳定目录并在 profile 添加 `@deepseek-ai/dsh-mcp-manager/server` 服务行。

当前 zip 不是“无前置条件的一键安装器”：未安装 BepInEx 的游戏需要先安装 BepInEx 5 x64。`cnex` 自动选择唯一的 CNEX 游戏；多个游戏同时运行请显式传 `--pid`。

## 从源码构建（可选）

构建链没有被随源码上传（仓库按要求不含任何 `.ps1` 或测试工程），需要自行用 .NET SDK 调用项目文件。固定 SDK 工具链版本见 `global.json`（.NET SDK `10.0.403`）。

构建所需的部分第三方引用 DLL 因许可/再分发权原因**不在本仓库**：`lib/`、`UniverseLib/lib/`、`UnityEditorPackage/Runtime/*.dll` 均为本机 `.gitignore` 路径。从自己的合法 Unity/BepInEx 环境取得（本仓库固定上游为 `yukieiji/UnityExplorer` commit `a96f3519b60f3ab1907566a1a87f288617f4d5e9` 与 `yukieiji/UniverseLib` commit `0a84d9eedcd6e497e4b20b1e14716de9314f0712`），将上游的 `lib/`、`UniverseLib/lib/`、`UnityEditorPackage/Runtime/*.dll` 放到本地对应忽略路径即可。**不要把这些 DLL 提交到 Git。**

之后可用例如：

```text
dotnet build .\UniverseLib\src\UniverseLib.sln -c Release_Mono
dotnet build .\src\UnityExplorer.sln -c Release_BIE5_Mono
dotnet build .\cnex\src\Cnex.Runtime\Cnex.Runtime.csproj -c Release
dotnet build .\cnex\src\Cnex.Bridge\Cnex.Bridge.csproj -c Release
```

发布打包还需要上游的 ILRepack 等工具（亦不在本仓库）。

## 边界与已知限制

- 只验证 BepInEx 5 Mono x64；其它加载器/运行时/架构不支持。
- UI 为 legacy UGUI Text/Button 与 TextMesh；不含 TextMeshPro，也没有截图或真实鼠标/键盘输入模拟。
- CJK 字体使用 Windows 已安装字体，不随包分发；无中文字体环境需自行配置字体。
- C# 求值需要宿主 Mono 支持 Reflection.Emit；返回 `unsupported` 时改用结构化写/调用工具。
- 人工窗口视觉走查与 Windows 中文 IME 测试未自动化。
- 无持久化 Mod 生成/编译/部署、无自动撤销；改字段/调方法/求值可能修改存档或崩溃游戏，请在可重启的本地测试环境使用并备份。

## 许可、来源与修改声明

- 本项目：**GPL-3.0**，全文见 `LICENSE`。
- 上游 UnityExplorer（yukieiji fork，基于 sinai-dev）：4.13.6，commit `a96f3519b60f3ab1907566a1a87f288617f4d5e9`，GPL-3.0，<https://github.com/yukieiji/UnityExplorer>。
- UniverseLib：commit `0a84d9eedcd6e497e4b20b1e14716de9314f0712`，LGPL-2.1，见 `UniverseLib/LICENSE` 与 <https://github.com/yukieiji/UniverseLib>。
- 第三方组件、商标与来源列表见 `THIRD_PARTY_NOTICES.md`、`THIRDPARTY_LICENSES.md`、`UniverseLib/LICENSE`。
- 相对上游修改过的上游源码文件顶部已带 `Modified by UnityExplorerCNEX ... 2026-12-16` 修改声明；修改历史可由本仓库 Git 基线起的分步提交审查。修改范围：BIE5 中文显示钩子、CJK 字体接入、配置显示中文化、主流程/动态文案中文化。
- 本项目不包含 Unity 引擎/编辑器的 DLL，也不包含 BepInEx 核心；请从各自官方渠道取得。公开分发压缩包前请按 `THIRD_PARTY_NOTICES.md` 随附许可证并独立复核；本说明不构成法律意见。
