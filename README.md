# UnityExplorerCNEX

**面向 AI 编程代理的 BepInEx 5 Mono 运行时探查与试验基础设施。**

UnityExplorerCNEX（项目名 `UnityExplorerCNEX`，插件名 `UnityExplorer CNEX Runtime`）基于 yukieiji UnityExplorer 4.13.6 的探索能力，把运行中的 Unity/BepInEx 5 Mono 游戏变成外部 AI 可以直接读取、验证和试验的结构化环境。它不是游戏内聊天助手、不调用模型、不需要 API Key，也不生成或自动部署插件。

> 当前版本：`0.3.0`（P0 运行时内核 + P1 工具补全 + 完整固定文案汉化 + 公开发布合规整理）。支持目标：**BepInEx 5，Mono，Windows x64**。不包含 BepInEx 6、IL2CPP、MelonLoader、Standalone 验收。

## 现在能做什么

- **35 个运行时工具**：元数据、场景/对象/组件、字段读取与写入、方法调用、C# 求值、增量日志、句柄释放与审计；P1 新增 UI 文本/按钮、数组与批量成员、IL/引用/调用追踪、对象动作。通过 **MCP stdio** 或中文 **CLI** 暴露。
- **独立 BepInEx 5 插件**：`Cnex.Runtime.dll` 不引用 UnityExplorer 主程序集，可单独加载，启动即可试验（默认 `AllowExperiments=true`）。
- **中文特化 UI**：275 条 zh-CN 显示目录；普通 UI 与 Console 使用动态中文字体（实测：Microsoft YaHei UI / NSimSun）；固定文案、配置说明、操作提示和动态状态均中文化（E2E 验证初始化缺失键为 0）；UI 仅通过薄显示钩子接入，不重写原版面板。
- **可回滚的工程**：`cnex/` 分层独立项目、固定 SDK、fail-fast 构建、无第三方测试包的协议/边车/E2E 测试、干净的新 Git 历史。

## 目录与依赖方向

```text
UnityExplorerCNEX/
├─ cnex/                               ← CNEX 自有代码的唯一位置
│  ├─ src/Cnex.Protocol/              纯 BCL：JSON / 长度帧 / 稳定错误码（net35 + net8）
│  ├─ src/Cnex.Localization/          中文目录 + CJK 动态字体（net35）
│  ├─ src/Cnex.Runtime/               独立 BepInEx 5 Mono 插件：网关/Actor/句柄/工具/审计
│  ├─ src/Cnex.Bridge/                .NET 8 边车：中文 CLI + MCP stdio
│  ├─ tests/Cnex.Protocol.Tests/      协议单测
│  ├─ tests/Cnex.Bridge.Tests/        模拟网关驱动的 CLI/MCP 契约测试
│  ├─ tests/UnityHost/                最小 Unity 2022.3 LTS Mono 测试工程
│  └─ scripts/                        fail-fast 构建、测试宿主、真实 E2E 脚本
├─ src/                               vendored 上游 UnityExplorer；仅保留极薄中文接入
├─ UniverseLib/                       vendored 上游 PG/LGPL 依赖源码（含 central 显示钩子）
├─ lib/                               上游/加载器/Unity 引用程序集
├─ docs/                              需求、架构、AI 工作流、验证记录、上游来源
├─ skills/unityexplorer-cnex/SKILL.md 给外部 AI 代理的中文操作技能
└─ global.json                        固定 .NET SDK 10.0.403（允许更高 feature band）
```

单向依赖：`Cnex.Bridge → 回环协议；Cnex.Runtime → Cnex.Protocol；Cnex.Localization → Cnex.Protocol；UnityExplorer UI → Cnex.Localization`。`Cnex.Runtime` **不引用** UnityExplorer 主程序集或 Localization；`Cnex.Localization` 不知道 Runtime。详见 [架构文档](docs/architecture.zh-CN.md)。

## 快速开始

### 1. 构建

前置：Windows、PowerShell 7、.NET SDK 10.0.4xx（`global.json` 固定 10.0.403）、可联网还原 NuGet。

**先取得本地引用程序集**：仓库**不再提交/发布** Unity、BepInEx 等第三方引用 DLL（见 [references](docs/references.md)）。在自己的上游固定提交克隆（`yukieiji/UnityExplorer` commit `a96f351…`）上运行一次：

```powershell
pwsh ./cnex/scripts/prepare-references.ps1 -UpstreamPath ..\UnityExplorer-upstream
```

这些文件落在被 `.gitignore` 忽略的 `lib/`、`UniverseLib/lib/`、`UnityEditorPackage/Runtime/*.dll`，不会进入 Git。缺少引用时构建脚本会 fail-fast 并给出指引。

```powershell
pwsh ./cnex/scripts/build-bie5.ps1
```

产物在 `Release/`（已加入 `.gitignore`）：

- `Release/UnityExplorer.BepInEx5.Mono/plugins/sinai-dev-UnityExplorer/` 与同名 zip：6 个插件文件（`UnityExplorer.BIE5.Mono.dll`、`UniverseLib.Mono.dll`、`Cnex.Runtime.dll`、`Cnex.Localization.dll`、`Cnex.Protocol.dll`、`mcs.dll`）。
- `Release/cnex-bridge/` 与 `Release/UnityExplorerCNEX.Bridge.zip`：中文 CLI/MCP 边车（需要 .NET 8 运行时可用的 Windows 环境）。

### 2. 安装进 BepInEx 5 Mono 游戏

1. 先给游戏装 **BepInEx 5 x64**（已验证 `5.4.23.6`）。
2. 解压 `Release/UnityExplorer.BepInEx5.Mono.zip`，把其中的 `plugins/sinai-dev-UnityExplorer/` 整个复制到游戏的 `BepInEx/plugins/` 下（最终路径类似 `<游戏根>\BepInEx\plugins\sinai-dev-UnityExplorer\UnityExplorer.BIE5.Mono.dll`）。
3. 启动游戏。BepInEx 日志会看到：

```text
Loading [UnityExplorer CNEX Runtime 0.3.0]
CNEX 运行时服务已启用（协议 v1，端口 <port>，AllowExperiments=True）...
CNEX 会话发现文件：<data>\sessions\<pid>.json
CNEX 审计日志：<data>\audit\audit.jsonl（已启用）
```

屏幕右上角显示 `CNEX AI: LIVE [F8]` 按钮。默认 AI 试验工具全部可用；F8、点击按钮或 `cnex pause` 可立刻停手。

> **数据目录**：默认 `%LOCALAPPDATA%\UnityExplorerCNEX`。设置环境变量 `CNEX_DATA_DIR` 可覆盖会话发现/审计目录（游戏进程和边车必须用同一个值）。令牌只写在当前用户的发现文件中，不出现在日志和 `cnex sessions` 输出里。

### 3. 使用边车（CLI 与 MCP）

从 `Release/cnex-bridge/cnex.exe` 运行，或 `dotnet Release/cnex-bridge/cnex.dll`。可把它所在目录放进 `PATH`，或 MCP 配置里写绝对路径。

```powershell
cnex sessions                      # 列出发现文件中的游戏进程（默认 JSON；--human 中文表格）
cnex doctor --pid 1234 --human     # 检查握手、暂停/试验能力、工具数
cnex tools --pid 1234 --human      # 工具注册表（单一事实源）
cnex call cnex_session_get --pid 1234 --pretty
cnex call cnex_types_search --pid 1234 --args '{\"query\":\"TestHealth\",\"limit\":5}' --pretty
cnex logs --pid 1234 --limit 20 --pretty
cnex pause --pid 1234
cnex resume --pid 1234
```

多于一个游戏会话时必须显式 `--pid`（不猜“最新进程”）。有多个 MCP 客户端时可加 `--new-session` 隔离逻辑会话。退出码：`0` 成功；`2` 用法/发现/连接错误；`3` 工具返回 `ok=false`。

MCP 客户端配置示例（stdio）：

```json
{
  "mcpServers": {
    "unityexplorer-cnex": {
      "command": "F:\\path\\to\\UnityExplorerCNEX\\Release\\cnex-bridge\\cnex.exe",
      "args": ["mcp", "--pid", "1234"]
    }
  }
}
```

**边车可先于游戏启动**：`cnex mcp` 在没有游戏时返回空工具列表，启动唯一一个已加载 CNEX 的游戏后会自动连接并发送 `notifications/tools/list_changed`，DSH 等 MCP 客户端无需重启；多个游戏同时运行时请给 DSH 的命令加 `--pid`。MCP 支持 `initialize`、`tools/list`、`tools/call`、`ping`；标准输出只写 JSON-RPC，诊断只写 stderr。

**DSH 作为 MCP 服务之一**：先把 `Release\cnex-bridge\` 整个复制到一个不会被构建覆盖的稳定目录（例如 `C:\Tools\cnex-mcp\`；不要直接指向 `Release\cnex-bridge`，DSH 运行时该 exe 被占用，之后重建发布包会因文件被锁而失败），然后在 Windows 桌面 profile 的 `cordis.patch.yml` 加入 `@deepseek-ai/dsh-mcp-manager/server` 独立行（不覆盖已有服务器）：

```yaml
- insert:
    - id: mcp-server-unityexplorer-cnex
      name: "@deepseek-ai/dsh-mcp-manager/server"
      config:
        serverName: cnex
        transport: stdio
        command: 'C:\Tools\cnex-mcp\cnex.exe'
        args: ['mcp']
        startupTimeoutMs: 15000
        toolCallTimeoutMs: 120000
        reconnect:
          enabled: true
          initialDelayMs: 500
          maxDelayMs: 30000
          maxAttempts: 10
```

DSH 中工具以 `mcp__cnex__cnex_*` 暴露（如 `mcp__cnex__cnex_session_get`）。工具描述、标题、错误和本指南均为中文，代码符号/字段/工具名保持英文。给 AI 的操作模板见 [AI 工作流](docs/AI-WORKFLOW.zh-CN.md) 与 [技能文件](skills/unityexplorer-cnex/SKILL.md)。

## 工具（0.3.0：35 个）

### P0 基础工具（14）

| 工具 | 作用 | 备注 |
|---|---|---|
| `cnex_session_get` | 游戏/Unity/插件/协议/暂停/队列/最新日志序号 | 先调用它以选对能力 |
| `cnex_assemblies_list` | 已加载程序集，分页/过滤 | 不泄露令牌 |
| `cnex_types_search` | 按名称/命名空间/程序集/基类/种类搜类型 | 默认排除编译器生成类型 |
| `cnex_types_get` | 类型摘要 + 字段/属性/方法/构造函数签名 | 返回唯一定位的 `memberRef` |
| `cnex_scenes_list` | 普通已加载场景 + DontDestroyOnLoad | 不含 HideAndDontSave 资产 |
| `cnex_scenes_tree` | 场景根节点或某对象的直接子节点 | 默认隐藏 Explorer 自身 UI；分页一层下钻 |
| `cnex_objects_search` | 按名称/typeId/场景/激活过滤搜 UnityEngine.Object | 默认只搜 GameObject |
| `cnex_objects_get` | 对象摘要、路径、Transform、组件清单 | 活对象返回不透明句柄 |
| `cnex_members_get` | 读字段/属性值，集合/字符串有界预览 | 属性 getter 会执行代码 |
| `cnex_members_set` | 写字段/可写属性并读回，返回旧值/新值 | 立即生效，无自动撤销 |
| `cnex_methods_invoke` | 调方法/构造/泛型方法，支持 out/ref | 异常结构化为 runtime_exception |
| `cnex_eval_csharp` | 会话内持久 Mono.CSharp REPL，捕获值/stdout/stderr/编译器错误 | 需要运行时有 SRE；见下 |
| `cnex_logs_tail` | 按递增序号、级别、关键字、来源读日志 | BepInEx + Unity 合并，去重 |
| `cnex_handles_release` | 释放句柄 | 会话过期/退出自动清理 |

### P1 补全工具（21）

| 组 | 工具 | 作用 |
|---|---|---|
| UI 文本/按钮 | `cnex_ui_list_texts` | 列出当前场景的 UGUI `Text` 与 `TextMesh`（含句柄、路径、文本、激活/隐藏），可按文本/路径/类型过滤、分页；默认隐藏 Explorer 自身 UI |
| | `cnex_ui_find_buttons` | 查找 UGUI `Button`（标签、interactable、onClick 目标/方法）**以及**实现 `OnMouseDown`/`OnMouseUpAsButton`/`OnPointerClick` 等方法的自定义 `MonoBehaviour` 点击处理器 |
| | `cnex_ui_set_text` | 修改 UGUI Text 或 TextMesh 文本，读回 before/after；不落盘 |
| | `cnex_ui_click` | 在主线程触发 UGUI Button.onClick.Invoke() |
| 数组/批量 | `cnex_array_get` | 对 `T[]` / `IList` 分页读取指定下标范围（字段/属性或数组句柄），解决 20 项预览限制 |
| | `cnex_members_get_batch` | 一次读取 1–50 个成员，返回每项 `ok/value/error` |
| | `cnex_members_set_batch` | 按顺序写 1–20 个成员，逐项读回；**明确非事务/无回滚**，返回 success/error 计数 |
| 代码理解 | `cnex_method_il` | 返回方法/构造函数的依赖内置 IL 指令、局部变量、异常处理子句（低级 IL，不是 C# 反编译） |
| | `cnex_find_references` | 扫描 IL token 操作数找出方法/字段/类型的调用方或引用（带回溯到调用者成员、偏移、操作码、时间预算/截断） |
| 调用追踪 | `cnex_trace_method` | Harmony Prefix 追踪：记录序号/时间/线程/实例类型/安全参数摘要（每个追踪最近 200 条） |
| | `cnex_trace_events` | 按 `traceId`、`afterSeq` 增量读取追踪事件 |
| | `cnex_trace_list` | 列出活动追踪与计数/丢弃数 |
| | `cnex_trace_remove` | 注销 Harmony 追踪并释放事件缓冲 |
| 对象动作 | `cnex_objects_create` | 创建空 GameObject 或 Unity 基础图元，可选 parent/active |
| | `cnex_objects_instantiate` | 实例化 GameObject（可选 parent/name） |
| | `cnex_objects_destroy` | 销毁对象/组件（可 `immediate=true` 立即生效） |
| | `cnex_objects_set_active` | SetActive(bool) |
| | `cnex_components_add` / `cnex_components_remove` | 添加/移除组件（类型校验、返回句柄、可设置 enabled） |
| | `cnex_transform_set` | 批量设置 position/localPosition/eulerAngles/rotation/localScale 等并读回 |
| | `cnex_scene_load` | `SceneManager.LoadScene`（name 或 buildIndex，single/additive） |

**读/写边界**：工具带有 `executesGameCode` 与 `mutatesState` 两个布尔字段。配置 `AllowExperiments=false` 时，**任一为 true 的工具**都会从 `tools/list` 消失且网关直接拒绝，只剩真正只读的观察工具。`cnex_ui_set_text`、`cnex_objects_create`、`cnex_transform_set` 等是引擎状态变更而非“执行游戏代码”；`cnex_ui_click`、`cnex_components_add`、`cnex_objects_destroy` 等会触发游戏回调。MCP `readOnlyHint` 按两者综合计算；任何写/调用工具仍可能触发游戏代码，不要当沙箱。

**句柄**：`o_...` 句柄在一个逻辑会话内有效；CLI 连续调用通过 `%data%\bridge\cli-sessions.json` 恢复逻辑会话，MCP 一个连接一个会话。会话默认 30 分钟空闲过期（TTL 滑动），对象销毁/场景卸载返回 `stale_handle`。不要跨游戏重启复用句柄。

## 权限、安全与可见性

- 默认 `AllowExperiments=true`（本地开发工具定位），**无逐次确认**。写入/`invoke`/`eval` 直接执行，可能改存档或崩溃游戏；请在可重启、有备份的离线测试环境使用。本项目不实现反作弊绕过，也不适用于未授权线上环境。
- 网关仅监听 `127.0.0.1` 临时端口；每进程随机 256-bit 令牌；帧长度、请求体、深度、队列和结果均有上限；错误令牌在握手时被拒绝。它不是沙箱：同一用户下能读取发现文件的本地进程本身就可注入/调试。
- 一键停手：F8、右上角 `CNEX AI` 按钮、`cnex pause/resume`。暂停后新工具调用立即返回 `permission_denied`；已开始执行的代码无法被主线程安全中止（timeout 的 `meta.execution` 会说明）。
- BepInEx 配置（`BepInEx/config/com.unityexplorer.cnex.runtime.cfg`）：`Enabled`、`AllowExperiments`、`PauseHotkey`（默认 F8）、`ShowStatusOverlay`。
- 本地审计：`<data>\audit\audit.jsonl`（异步、有界、2 MiB 轮转），记录工具名/关键参数/耗时/状态/是否执行代码，不抄写结果负载。审计不等于完整请求日志。
- PowerShell 里的非 ASCII 工具参数用 `--args-file <UTF8 JSON>` 或由 PowerShell 变量传递最稳妥。

## 验证

```powershell
# 1) 协议层：JSON/Unicode/转义/深度/帧大小/截断
dotnet run --project ./cnex/tests/Cnex.Protocol.Tests/Cnex.Protocol.Tests.csproj -c Release
# 2) 边车：模拟网关协议的 CLI/MCP 契约（不依赖 Unity）
dotnet run --project ./cnex/tests/Cnex.Bridge.Tests/Cnex.Bridge.Tests.csproj -c Release
# 3) 构建最小 Unity 2022.3 LTS Mono 测试宿主（需本机 Unity 编辑器）
pwsh ./cnex/scripts/build-test-host.ps1 -UnityPath 'F:\unity2022o\Editor\Unity.exe' -BepInExZip '.\path\BepInEx_win_x64_5.4.23.6.zip'
# 4) 真实宿主 E2E：启动玩家进程 → CLI/MCP 读写/调用/求值/日志/暂停/错误/退出
pwsh ./cnex/scripts/run-bie5-e2e.ps1 -SkipBuild
```

本次 P0 在本机实际通过：协议测试 9 项、边车契约 10 项、真实宿主 E2E 56 项（包括中文 UI 文本/字体、错令牌拒绝、缺参/失效句柄、C# 编译与应用异常、暂停恢复、MCP 调用、优雅退出清理）。P1 补全后真实宿主 E2E 扩展到 **84 项**，新增覆盖 UI 文本/按钮/点击、数组/批量、IL/引用、Harmony 追踪、对象动作及销毁后 `stale_handle`。0.3.0 中文化完成后再扩展到 **86 项**，并验证 `Loc.MissingCount=0` 以及原先直接赋值/切换后才出现的英文标签在真实 UGUI 中已变中文。详细环境、命令和未覆盖项见 [P0 验收记录](docs/validation/P0-acceptance.md)、[P1 工具验收记录](docs/validation/P1-tools-acceptance.md) 与 [0.3.0 中文化与合规验收](docs/validation/P2-zh-compliance.md)。

### Unity / Mono 运行时说明

- **主验收宿主：Unity 2022.3.62f3 Windows x64 Mono + BepInEx 5.4.23.6**：`Supports SRE: True`，全部工具包括 `cnex_eval_csharp` 可用。
- SRE（动态程序集/`cnex_eval_csharp`）**取决于具体游戏的运行时构建，不只是 Unity 版本号**：自建的最小 Unity 2019.4.41f2 宿主报告 `Supports SRE: False`（结构化工具可用，eval 返回 `unsupported` 并提示改用 `members_set`/`methods_invoke`，不会崩溃）；真实 Mao's Legacy（同为 Unity 2019.4.41f2）报告 `Supports SRE: True`，eval 实测成功。
- 只验收 BepInEx 5 Mono；其他上游构建配置保留在仓库但不属于 CNEX 支持面。

## 已知限制（P0 之后）

- 中文 UI/IME 的**人工窗口走查**尚未自动化（E2E 已验证中文字体被选中、275 条译文加载、`Loc.MissingCount=0`、UIFactory 钩子和实际 UGUI 文本为中文；无图形批处理不能替代真实系统输入法/最长文案逐屏检查）。
- 中文字体目前使用 Windows 已装动态字体链，不随发布包再分发字体；无 CJK 字体的系统需要后续附带开放许可字体包。
- `cnex_eval_csharp` 依赖宿主 Mono 的 Reflection.Emit/SRE；目标游戏若不支持，请使用结构化的 `methods_invoke` 等工具。
- UI 的固定文案、配置说明、操作提示、按钮和动态状态已中文化；运行时来自游戏/Unity/BepInEx 的原始日志、类型/成员/路径和业务数据按要求原样显示，不翻译（CN-2）。
- 首版不做 Hook 管理工具、快照/差异、对象创建专用工具、报告导出或自动撤销；不内置反编译器、不生成/编译/部署 Mod。
- 手动重启用 `--pid`；默认 TTL 30 分钟内有效句柄会在过期后返回 `stale_handle`，重新查询即可。

## 上游、许可与致谢

本项目是独立仓库，包含并修改了 yukieiji UnityExplorer 4.13.6（GPLv3）与固定提交的 UniverseLib（LGPLv2.1）源码；详见 [上游来源](docs/upstream.md)、`LICENSE`、`THIRDPARTY_LICENSES.md`、`UniverseLib/LICENSE`。CNEX 自有代码同样按 GPLv3 发布以保持整体兼容。感谢 [sinai-dev/UnityExplorer](https://github.com/sinai-dev/UnityExplorer)、[yukieiji/UnityExplorer](https://github.com/yukieiji/UnityExplorer)、[yukieiji/UniverseLib](https://github.com/yukieiji/UniverseLib) 与 BepInEx/Harmony 社区。
