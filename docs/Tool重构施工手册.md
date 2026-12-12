# SbModbus.Tool 重构施工手册

> 总负责人内部工作文件，施工结束后删除。设计依据：《设计稿》`docs/Tool重构设计.md`。
> 施工者、验收者开工前必须读完本手册，并读《设计稿》中与自己任务相关的章节。

## 0. 组织与升级协议

| 角色 | 谁 | 职责 |
| --- | --- | --- |
| 总负责人 | 主会话 | 拆任务卡、定契约、裁决、波次集成与提交 |
| 施工者 | 子代理 | 按任务卡施工，自测，交《完工报告》 |
| 验收者 | 子代理 | 独立复核，可直接修小缺陷并复测 |

遇到以下情况不要硬扛，立即停止并在报告里写清楚：

1. 同一个错误修了 2 次还没过 → 停。
2. 需要改任务卡没有分配给你的文件 → 停（归属见 §4）。
3. 需要做任务卡 / 手册 / 设计稿都没覆盖的决定：只影响自己的文件 → 选最简单的做法继续，报告里标【待裁决】；影响公共契约或别人的文件 → 停。
4. 参考实现（BDT / Best.Style）与任务卡冲突 → 以任务卡为准，报告里记录差异。

报告阻塞时必须给出：错误原文、已尝试的做法、你的判断。不确定就写不确定。

## 1. 硬规则

**路径**

- 仓库 `c:\Users\mc\Documents\Code\SbModbus`（分支 master）。工具项目 `SbModbus.Tool`（单数）。
- 参考代码只读，禁止修改：
  - BDT：`C:\Users\mc\Documents\Code\Best.Automaton\Tools\Best.DebugTools`
  - Best.Style：`C:\Users\mc\Documents\Code\Best.Automaton\BestLib\src\Best.Style\Best.Style.Avalonia`
  - Best.Hardware 传输配置：`C:\Users\mc\Documents\Code\Best.Automaton\BestLib\src\Best.Hardware\Best.Hardware.Transports\Configuration`
  - BestZio：`C:\Users\mc\Documents\Code\Best.Automaton\BestLib\src\Best.Extensions\Best.Extensions\Extensions\Utils\System\IO\BestZio.cs`
- 仓库内的 `参考/` 目录（若存在）是私有库副本，任何情况下不得加入 git。

**编码**：UTF-8 无 BOM、LF、文件末尾换行、行尾无空白、2 空格缩进；链式续行再多缩 2 空格（与 BDT 一致）。

**注释**：所有类及公开成员都要 `/// <summary>`，方法带 `<param>` / `<returns>`；关键逻辑处写行注释。一句话说清"是什么 / 为什么"，不出现"我们""注意""这里用来"之类口语。照抄 BDT 文件时保留原注释。测试类与测试方法各一行 summary。

**界面**：全方角。XAML 里 `CornerRadius` 只允许 0 或 `BestRadius*` token，唯一例外是状态圆点。扁平紧凑，不留大片空白。

**文案**：界面文案一律走 Localization，XAML 和 VM 里不得硬编码界面字符串；日志与异常消息可以用中文。

**测试**：网络只用 `IPAddress.Loopback` / `127.0.0.1` 加端口 0；不触发防火墙弹窗，不访问外网。

**禁止**：`git add` / `commit` / `push` / `stash` / `reset` / `checkout`；结束不是自己启动的进程；修改任务卡未分配的文件；改动 `Directory.Packages.props` 里已有行的版本号（那是用户刚升级的）；修改 `docs/` 下的文档。

**移植原则**：能照抄就照抄（结构、命名、注释、算法），只改命名空间、依赖类型和任务卡指明的差异。不要"顺手优化"。

## 2. 环境事实（已验证，直接用）

- SDK 11.0.101；Tool 目标 net10.0，csproj 写死自包含 win-x64，不要改。
- 并行施工必须隔离构建产物：每个任务用自己的 `--artifacts-path $env:TEMP\sbm-art-<任务代号>`，否则互相抢文件锁。

```powershell
# 构建（会一并构建 SbModbus.Tool）
dotnet build SbModbus.Tool.Tests\SbModbus.Tool.Tests.csproj --artifacts-path $env:TEMP\sbm-art-<代号> -v q -nologo
# 测试：退出码 0 = 全过，输出末尾有 TEST EXECUTION SUMMARY
dotnet run --project SbModbus.Tool.Tests\SbModbus.Tool.Tests.csproj --no-build --artifacts-path $env:TEMP\sbm-art-<代号>
```

- 不要用 `dotnet test`：这台机器的 SDK 上 VSTest 模式不可用。
- 测试工程引用自包含 WinExe 必须加 `ValidateExecutableReferencesMatchSelfContained=false`，否则 NETSDK1151。
- 运行应用：`<产物目录>\bin\SbModbus.Tool\debug_win-x64\SbModbus.Tool.exe`。
- 截图（会自动启动应用、截图、关闭）：

```powershell
.\docs\Tool重构截图.ps1 -Exe <exe路径> -StartPage <导航key> -Out <png> [-Lang zh-CN|en-US] [-Env @{ SBMODBUS_SELF_TEST = '1' }]
```

截图后用 Read 工具查看 png。脚本只关闭它自己启动的进程。

- NuGet 版本：Semi.Avalonia 12.1.0.2、ZLogger 2.6.2、Zio 0.25.0、Microsoft.Extensions.Hosting / Logging 11.0.1、Avalonia.Headless 12.2.1。

## 3. 架构契约

**3.1 工程**：只有 `SbModbus.Tool`（应用）和 `SbModbus.Tool.Tests`（测试），不新增其它工程。

**3.2 命名空间**

| 目录 | 命名空间 |
| --- | --- |
| `Bootstrap/` | `SbModbus.Tool.Bootstrap` |
| `Configuration/` | `SbModbus.Tool.Configuration` |
| `Connections/` | `SbModbus.Tool.Connections` |
| `Frames/` | `SbModbus.Tool.Frames` |
| `Bridges/` | `SbModbus.Tool.Bridges` |
| `HHD/` | `SbModbus.Tool.HHD` |
| `Localization/` | `SbModbus.Tool.Localization` |
| `Themes/` | `SbModbus.Tool.Themes`，控件类 `SbModbus.Tool.Themes.Controls` |
| `ViewModels/` | `SbModbus.Tool.ViewModels`（外壳 `.Shell`，页面 `.Pages`） |
| `Views/` | `SbModbus.Tool.Views`（页面 `.Pages`） |

**3.3 依赖注入**：`SbModbus.Tool.Bootstrap.ServiceRegistration`（internal static partial）。`Configure(IServiceCollection, SettingsService)` 依次调用 RegisterCore / RegisterConnections / RegisterFrames / RegisterBridges / RegisterLocalization / RegisterPages。各子系统只改自己的 `Bootstrap/ServiceRegistration.<子系统>.cs`。

**3.4 宿主**：Generic Host。`Bootstrap` 负责：加载配置 → 建 Host → 启动 → 显示主窗口 → 退出时停 Host（排空配置与落盘）。页面不拥有连接生命周期，只通过 `IChannelSessions` 取会话。

**3.5 文件路径**：一律经 `Bootstrap/SbZio`（移植 BestZio 的最小子集，UPath `/` 对应 `AppContext.BaseDirectory`）。帧日志 `/Logs/Frames`，导出 `/Logs/Exports`，应用日志 `/Logs/App`，配置 `/settings/app.json`。

**3.6 配置**：`Configuration/AppSettings.cs` + `SettingsService`（移植 BDT：脏标记 + 退排空）。`SchemaVersion` 不匹配时把旧文件改名为 `app.json.old`，用默认值重建。

**3.7 传输配置**：SbModbus 没有 TransportConfig / TransportFactory，由 Tool 自带。`Connections/TransportConfig.cs` 已就绪：抽象 `TransportConfig`（Name / ReadTimeout / WriteTimeout，JSON 按 `$type` 多态）+ `SerialPortConfig` / `TcpConfig` / `UdpConfig` / `UdsConfig` / `NamedPipeConfig`。`Connections/TransportFactory.cs`（W1 conn 交付）把配置变成 SbModbus 的传输实例。`Bootstrap/SbZio.cs` 已就绪：`Initialize()` 幂等，`FileSystem` 为 IFileSystem，`ConvertPathToInternal` 返回系统绝对路径。

**3.8 通道**：照抄 BDT。`ChannelProtocol` = Raw / RawServer / ModbusRtuMaster / ModbusTcpMaster。客户端端点：串口、TCP、UDP、命名管道、UDS；服务端端点：TCP、UDP（RawServerSession / UdpRawServerSession）。命名管道服务端不作为通道，由桥接端点承担。打开失败不抛异常，转成 Faulted 状态并把原因作为 INFO 帧发布。

**3.9 i18n**：手写 `Localization/LangBase.cs`，每页一个 `XxxLang.cs`，文案在 `i18n/SbModbus.Tool/*.lang.json`（主文件 `{culture}.lang.json`，页面文件 `{Page}.{culture}.lang.json`）。JSON 嵌套对象拍平成键（`nav.serial`），属性名 `节名_键名`（`Nav_Serial`），成员名与 BDT 对应文案保持一致。回退链：当前语言 → zh-CN → 键名。带占位符的文案写成 `FormatXxx(...)` 方法。语言切换协议照抄 BDT：`LocalizationService.Switch` → 各 Lang 单例通知 → 外壳重建导航、页面 `NotifyLocalization()`。

**3.10 主题**：App.axaml 先挂 `<semi:SemiTheme />`，最后挂 `Themes/BestTheme.axaml`。token 键名保持 `Best*` 前缀；移植文件里出现的 `BestVendored*` 键用别名资源指向官方 Semi 的同名键。XAML 命名空间 `bc="using:SbModbus.Tool.Themes.Controls"`。

**3.11 页面约定（UI 波次）**

- 页面 VM：`SbModbus.Tool.ViewModels.Pages.<X>PageViewModel : PageViewModelBase`（Title / Subtitle / NotifyLocalization() / OnNavigatedTo()）。
- 页面 View：`SbModbus.Tool.Views.Pages.<X>PageView`，根节点带 `x:DataType`。
- ViewLocator 按名字约定 `<X>PageViewModel → <X>PageView`。
- 导航 key：connections / serial / modbus / server / bridge / vserial / frames。
- 骨架、token、样式类用法见《设计稿》§5.2、§5.3。
- 诊断环境变量：`SBMODBUS_START_PAGE`（导航 key）、`SBMODBUS_LANGUAGE`（zh-CN / en-US）、`SBMODBUS_SELF_TEST=1`（启动后自动注入合成帧）。

**3.12 新旧共存**：旧代码（`Infrastructure/`、`Views/Pages/` 下不带 View 后缀的旧页面、`ViewModels/` 根目录旧 VM、`Resources/Lang.axaml`、`Themes/Palette.axaml`、`Themes/Controls.axaml`）在"外壳切换"前保持可用、不得修改；切换后成为孤儿代码，由"清理"波次统一删除。新代码放在 §3.2 的新目录，类名用 BDT 的 `XxxPageView` / `XxxPageViewModel`，与旧类名不冲突。

## 4. 波次与文件归属

同一波次内的任务并行执行，只能改自己名下的文件。

| 波次 | 代号 | 内容 | 独占文件 |
| --- | --- | --- | --- |
| W0 | prep | 地基 | `Directory.Packages.props`、两个 csproj、`SbModbus.slnx`、`Configuration/*`、`Bootstrap/*`、`Connections/ChannelProfile.cs`、`Connections/TransportConfig.cs`、`Bridges/BridgeEndpointProfile.cs`、`Bridges/BridgeProfile.cs`、`SbModbus.Tool.Tests/TestSupport/*`、`SbModbus.Tool.Tests/Configuration/*` |
| W1 | conn | 连接层 | `Connections/*`（不含 prep 的两个契约文件）、`Bootstrap/ServiceRegistration.Connections.cs`、`Tests/Connections/*` |
| W1 | frames | 帧子系统 | `Frames/*`、`Bootstrap/ServiceRegistration.Frames.cs`、`Tests/Frames/*` |
| W1 | loc | 双语 | `Localization/*`、`i18n/**`、`Bootstrap/ServiceRegistration.Localization.cs`、`Tests/Localization/*` |
| W1 | theme | 主题 | `Themes/**`、`Tests/Themes/*`、测试 csproj（只允许加 Avalonia.Headless） |
| W2 | bridge | 桥接与虚拟串口 | `Bridges/*`（不含两个契约文件）、`HHD/*`、`Bootstrap/ServiceRegistration.Bridges.cs`、`Tests/Bridges/*`、`Tests/HHD/*` |
| W2 | shell | 外壳切换 | `App.axaml(.cs)`、`Program.cs`、`Bootstrap/*`（子系统注册文件除外）、`Views/MainWindow.*`、`Views/Shell/*`、`ViewModels/MainWindowViewModel.cs`、`ViewModels/Shell/*`、`ViewModels/Pages/PageViewModelBase.cs`、7 个占位页面、`Bootstrap/ServiceRegistration.Pages.cs`、Tool csproj |
| W2 | program | 编程模块 | `ViewModels/Pages/Program/*`、`Views/Pages/ModbusProgramView.axaml(.cs)`、`Localization/ModbusProgramLang.cs`、i18n 的 `ModbusProgram.*.json` |
| W3 | p-conn / p-serial / p-modbus / p-server / p-bridge / p-vserial / p-frames | 7 个页面 | 该页的 VM、View、Lang 类、两个 JSON、页面私有转换器 |
| W4 | cleanup | 清理旧代码 | §3.12 列出的旧目录 |
| W4 | e2e | 端到端验证 | `Tests/E2e/*` |

表中 `Tests/` 指 `SbModbus.Tool.Tests/`。波次验收通过后，该波次的文件转为"已集成"；后续任务不得再改，确有需要按 §0 第 3 条处理。

## 5. 任务卡与完工报告

任务卡由总负责人随任务下发，包含：目标、必读文件、交付清单、验收标准。完工报告格式：

```markdown
## 完工报告：<任务代号>
状态：完成 / 部分完成 / 阻塞
构建：<命令> → 退出码
测试：<命令> → Total / Failed
交付文件：<逐个列出>
与任务卡的差异：<无 / 逐条列出>
【待裁决】：<无 / 逐条，含你的建议>
遗留与建议：<对后续波次的提示>
```

## 6. 验收清单

验收者逐条核对，任何一条不通过都要回到施工者：

1. 构建退出码 0，新增代码没有警告。
2. 全部测试通过。
3. 只改了任务卡名下的文件；`git status` 里没有意外的改动（`Directory.Packages.props` 的既有版本升级和 `docs/` 属于用户与总负责人，不算）。
4. §1 硬规则逐条成立：编码、注释、方角、文案不硬编码、测试只用回环地址。
5. 任务卡里的验收标准逐条有证据（命令输出、截图、测试名）。
6. 照抄部分与参考实现的差异有记录，且都有任务卡依据。

## 7. 进度看板

| 波次 | 状态 | 备注 |
| --- | --- | --- |
| W0 prep | 完成（提交 0442efa） | 遗留给 W2 shell：`Bootstrap` 类与命名空间同名，改名为 `AppBootstrap`；删除 `App.Services` 的 internal setter 与 Legacy 注册 |
| W1 conn / frames / loc / theme | 完成（提交 1d14ee8） | 已批准的与 BDT 的差异：`FrameSubscription` 满时策略用 Wait 以统计丢帧；`LangManager` 加显式静态构造修复语言不切换 |
| W2 bridge / shell / program | 完成（提交 2cc0eba、6e2cb27、1a75bea） | 外壳更名 `AppBootstrap`；页面启动时一次性创建；诊断变量 `SBMODBUS_START_PAGE` / `SBMODBUS_LANGUAGE` / `SBMODBUS_THEME` / `SBMODBUS_SELF_TEST` |
| W3 七个页面 | 完成（提交 927e393、00f163a、408400b、1c7ed7e、d65a784、2ad45b2、见 W4 提交） | 连接管理、串口助手、Modbus 客户端、服务端、桥接、虚拟串口、报文监视 |
| W4 cleanup / e2e | 完成 | 删除旧 Infrastructure / 旧页面 / 旧主题资源 / Legacy 注册与 `App.Services`；125 个测试全绿；截图核对中英文与暗色主题、实时帧显示与清空 |

**两处已修的原 bug**

- 清空不生效：`FrameView.Clear()` 先排空订阅再清槽位；截图核验注入 2000 帧后清空列表为空。
- 实时不显示：报文页默认实时，不再因页面构造时无连接而锁死历史模式；`OnNavigatedTo` 重评。

**遗留项（后续可做）**

- HHD 的 PipePort 托管代理（`HhdPipeService`）未移植；虚拟串口页只管理 COM 端口对，管道端点用普通命名管道。
- 服务端页绑定表为简化版（区域 / 地址 / 预置值），未含值类型与端序选择。
- 串口助手帧记录未按当前通道过滤。
