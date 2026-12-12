# SbModbus.Tool 重构设计（仿 Best.DebugTools）

> 参考项目：`C:\Users\mc\Documents\Code\Best.Automaton\Tools\Best.DebugTools`（下称 BDT）
> 主题参考：`BestLib\src\Best.Style\Best.Style.Avalonia`（下称 Best.Style）
> 约束：连接 / 帧记录 / 桥接 / 虚拟串口直接照抄 BDT；修复帧记录清空 bug 与实时不显示 bug；
> UI 扁平紧凑、全方角；中文 + 英文双语（手写 Lang 类 + JSON，不用源生成器）；引入 ZLogger / Zio / Generic Host。

## 1. 目标与范围

| 项 | 内容 |
| --- | --- |
| 统一连接 | 照抄 BDT 的 Connections 层：连接页统一 CRUD 通道，串口助手 / Modbus 页按协议身份取会话，不拥有连接生命周期 |
| 帧记录 | 照抄 BDT 的 Frames 子系统（采集 / 视图 / 落盘 / 历史），修两个 bug（§3）；落盘用 ZLogger，路径经 Zio |
| 桥接 | 照抄 BDT 的 Bridges 层：传输层双向转发 + 报文旁路监视；虚拟串口对管理页（§5.6 使用方法）。HHD 不引用任何 DLL：运行时检测已安装的 HHD Virtual Serial Port Tools 并经 COM 调用；未安装时给出免费版官方下载链接引导（§4.6） |
| UI | Semi.Avalonia NuGet 控件模板层 + 仿制 Best.Style token 覆盖；扁平、紧凑、全方角 |
| i18n | 中文 + 英文：手写 `LangBase` + 每页 Lang 类 + `i18n/SbModbus.Tool/*.lang.json`（嵌套键值，Content 随包分发），运行时加载与热切换 |
| 宿主 | Generic Host：DI 组合根 + `IHostedService`（帧落盘泵）+ 退排空 |
| 页面 | 7 页：连接管理 / 串口助手 / Modbus 客户端 / Modbus 服务端 / 桥接 / 虚拟串口 / 报文监视 |

**不做**（有意裁剪）：BDT 的总览 / 设置 / 关于 / Ai516P / MB660 页；Best.I18n 源生成器（手写替代）；R3 / MessagePack / ObservableCollections 等未用依赖。

## 2. 现状与差距

| 模块 | 现状（SbModbus.Tool） | 参照（BDT） | 动作 |
| --- | --- | --- | --- |
| 连接 | `Infrastructure/Channels.cs` 单文件，无状态机、无重连、无会话接口分层 | `Connections/` 11 文件：`IChannelManager` + `IChannelSessions` 双接口、单锁串行化、Faulted + 1/2/3s 退避重连 | 照抄重写（裁剪 AIBUS/MB660） |
| 帧采集 | `FrameBus` event 推送，每帧 `Dispatcher.UIThread.Post` | `FrameBus + FrameArena + FrameSubscription`：memcpy 进环形区，订阅各持独立有界 Channel | 照抄 |
| 帧显示 | `ObservableCollection` 上限 200/5000 行 | `FrameView + FrameSlot` 环形槽位，20Hz 批量搬运 ≤2000/tick | 照抄 |
| 帧落盘 | 同步写 `logs\frame-yyyyMMdd.log` | `FrameLogPump`（IHostedService，ZLogger 按通道滚动文件）+ `FrameHistoryStore`（按连接分文件读取） | 照抄（ZLogger + Zio） |
| 桥接 | 无 | `Bridges/` 10 文件：端点（串口/TCP/UDP/管道 7 种）↔ 端点转发，独立于通道池 | 照抄 |
| 虚拟串口 | 无 | `HHD/` 9 文件：hhdvspkit COM 封装、提权 API 子进程、端口对创建/删除 | 照抄逻辑，去 DLL 引用：运行时 COM 激活 + 未安装引导下载 |
| i18n | `Lang.axaml` 资源字典 + 部分硬编码中文 | Best.I18n 源生成器 + 每页 lang.json | 手写 LangBase + JSON |
| 宿主 | 纯 `ServiceCollection` | Generic Host + IHostedService + 退排空 | 引入 Host |
| 主题 | FluentTheme + 自绘样式（已直角、32px 控件高） | Semi 模板层 + 三层 token + Base 样式类 | Semi NuGet + 仿制 token 覆盖 |
| 布局 | 各页自排，留白多 | PageHeader + 工具行 + 左日志区/右表单区 | 按 BDT 骨架重排 7 页 |

## 3. 两个 bug：根因与修复

### 3.1 Bug A：SbModbus.Tool 清空帧记录不生效

根因（已在 `ViewModels/FramesPageViewModel.cs` 的 `Clear()` 确认），三重叠加：

1. **推送模式残留**：每帧经 `Dispatcher.UIThread.Post` 入队，点击「清空」时 UI 队列里还有清空之前入队的闭包，执行后把旧帧补回列表；
2. **订阅常开**：通道打开期间轮询 / 循环发送持续产帧，清空后几十毫秒内新帧涌入，`StatusText` 立即变回「共 N 帧」；
3. 清空只动 UI 集合，统计字节与订阅都未复位。

**修复**：整体换成 BDT 的拉模式 `FrameView`。清空的正确语义（`FrameView.Clear()`）：

```csharp
public void Clear()
{
  while (_subscription.Reader.TryRead(out _)) { }  // 排空积压：清空后从最新帧继续
  Slots.Clear();
  _writeIndex = 0;
}
```

订阅 Channel 是唯一入列通道，排空后不可能再有"清空前"的帧出现。同时消灭每帧一次 Post 的开销，高流量不再卡 UI。

### 3.2 Bug B：BDT 报文页实时不显示

静态审查 `FrameBus / FrameArena / FrameSubscription / TransportFrameListener / ChannelManager` 发布链路均无缺陷（监听器对全部客户端协议挂载、Arena 读写游标正确、Capture 默认 true）。最可能根因是**模式默认值一次性锁定**：

- `FramesPageViewModel` 构造时 `_isHistoryMode = 没有已打开通道`，而页面是缓存单例——先逛到报文页（无连接）→ 锁定历史模式；之后开连接跑数据，页面仍停在历史模式，表现为"实时不显示"。

**移植版防御性修复**：

1. 实时订阅在**应用启动时**创建（单例 `FrameMonitor` 持有 FrameView），不随页面首次构造时点产生丢帧窗口；
2. 页面增加 `OnNavigatedTo` 钩子，每次导航进入时重新评估默认模式（有打开通道 → 实时）；
3. `FrameOptions.Capture` 默认 true，统计条常显 `已发布 N · 丢 K`（Published > 0 而列表空 → 模式/过滤问题立刻可见）；
4. 内置合成帧源自检命令（照抄 BDT `SyntheticFrameSource`），交付前 E2E 验证：注入 1000 帧 → 1s 内实时列表出现数据。

## 4. 目标架构

### 4.1 目录结构

```
SbModbus.Tool/
  Program.cs / App.axaml(.cs)  Host 构建 → 主题/字体 → 主窗口 → 退排空
  Bootstrap/
    Bootstrap.cs               启动引导：Host 组装、主题、字体、主窗口、退出排空
    ServiceRegistration.cs     组合根：全部 DI 注册（含 IHostedService）
    StartupTimeline.cs         启动耗时打点
  Connections/                 ★ 照抄 BDT（裁剪 AIBUS/MB660）
    IChannelSessions.cs        IChannelManager / IChannelSessions / IRawSession /
                               IRawServerSession / IModbusMasterSession / ChannelState
    ChannelProfile.cs          ChannelProtocol 枚举 + ChannelProfile + ServerTransportConfig
    ChannelManager.cs          单锁状态机：Opening/Open/Faulted/Closed + 退避重连
    ChannelRuntime.cs          单通道运行时
    RawSession.cs / RawServerSession.cs / UdpRawServerSession.cs
    ModbusMasterSession.cs     包装 SbModbus 的 ModbusRtu/TcpClient
    TransportFrameListener.cs  传输→FrameBus 旁路监听（不消费接收环）
  Frames/                      ★ 照抄 BDT（含 Bug B 修复）
    FrameBus.cs / FrameArena.cs / FrameRecord.cs / FrameSubscription.cs
    FrameView.cs / FrameSlot.cs / IFrameRow.cs / FrameHistoryRow.cs
    FrameLogPump.cs            IHostedService：ZLogger 按通道滚动文件（空前缀纯文本行）
    FrameHistoryStore.cs       按连接分文件读取/清理（FileShare.ReadWrite 边写边读）
    FrameChannelNames.cs / FrameKeyAllocator.cs
    FrameExporter.cs / FramePreviewFormat.cs / FrameDisplayMode.cs / TextEncodingCatalog.cs
    SyntheticFrameSource.cs    性能自检与实时显示冒烟
  Bridges/                     ★ 照抄 BDT
    BridgeManager.cs / BridgeRuntime.cs / BridgeProfile.cs / BridgeEndpointProfile.cs
    IBridgeEndpoint.cs / BridgeEndpointFactory.cs / ServerBridgeEndpoint.cs /
    SingleTransportBridgeEndpoint.cs / HhdPipeService.cs / BridgeSessionInfo.cs / Bridge*EventArgs.cs
  HHD/                         ★ 照抄 BDT 逻辑（Windows 专用，零 DLL 引用）
    HhdVirtualSerialService.cs 端口对列表/创建/删除；未安装时返回下载引导信息
    HhdCom.cs                  COM 运行时封装：ProgID 激活 + dynamic 调用（STA 线程），
                               IDispatch 不通时回退 LoadFrom HHD 自带 interop（§4.6）
    HhdVirtualSerialPair.cs / HhdInstallation.cs / HhdPrivileges.cs /
    HhdApiHost.cs / HhdApiModels.cs / HhdPortInfo.cs
  Localization/                ★ 手写（替代 Best.I18n 源生成器）
    LangBase.cs                加载 zh-CN/en-US JSON（嵌套对象拍平）、Get(key)、回退链、NotifyAll
    Lang.cs                    主文案（导航/公共/状态栏）
    ConnectionsLang.cs / SerialLang.cs / ModbusLang.cs / ModbusServerLang.cs /
    BridgeLang.cs / VirtualSerialLang.cs / FramesLang.cs
    LocalizationService.cs     Switch("zh-CN"|"en-US") → CultureInfo + 全部单例 NotifyAll + LanguageChanged
  Configuration/
    AppSettings.cs             通道档案 / 桥接端点与定义 / 连接默认值 / 各页选项 / FrameOptions / Appearance
    SettingsService.cs         settings/app.json 便携存储 + MarkDirty + 退排空
  ViewModels/
    Shell/MainWindowViewModel.cs / NavItem.cs
    Pages/  ConnectionsPageViewModel / SerialAssistantPageViewModel / ModbusClientPageViewModel(含编程模块) /
            ModbusServerPageViewModel / BridgePageViewModel / VirtualSerialPageViewModel / FramesPageViewModel
  Views/
    Shell/MainWindow.axaml
    Pages/  （与 VM 一一对应）+ ModbusProgramModuleView
  Themes/                      ★ 仿制 Best.Style（键名保持 Best* 前缀）
    Tokens/Dimensions.axaml / Palette.Light|Dark.axaml / Semantic.Light|Dark.axaml
    Base/Text.axaml / Density.axaml / Button.axaml / Input.axaml / Misc.axaml
    Controls/PageHeader / SectionCard / EmptyState / StatusIndicator /
            BestStatusBar / BestToolBar / BestWindow
  i18n/SbModbus.Tool/          zh-CN|en-US：主文件 + 每页文件（Content 随包分发，运行时加载）
  Assets/  icon.ico / Fonts/SarasaMonoSC-Regular.ttf
```

### 4.2 依赖变更（Directory.Packages.props 新增）

| 包 | 版本 | 用途 |
| --- | --- | --- |
| `Semi.Avalonia` | 12.x（Best.Style 内嵌 12.1.0.1 佐证官方有 Avalonia 12 版本） | 控件模板层 |
| `ZLogger` | 2.6.2 | 帧日志按通道滚动文件 + 应用日志 |
| `Zio` | 0.25.0 | 虚拟文件系统根（`/Logs/Frames`、`/Logs/Exports`） |
| `Microsoft.Extensions.Hosting` | 与现有 DI 同代（11.0.1） | Generic Host + IHostedService |
| `Microsoft.Extensions.Logging`（+Console/Debug） | 11.0.1 | 宿主日志 |

`Avalonia.Themes.Fluent` 移除（被 Semi 取代）。**不引用任何 HHD DLL**（interop 与安装器都不入库）。

### 4.6 HHD 集成方案（零 DLL）

- **检测**（照抄 BDT，本就无 DLL 依赖）：注册表卸载项 / Program Files 路径找安装目录；`Type.GetTypeFromProgID("hhdvspkit.SerialPortLibrary")` 判定 COM 已注册；`{安装目录}\dll\x64\free` 判定免费版。
- **调用**：`Activator.CreateInstance(ProgID)` + `dynamic`（`getPorts / createBridgePort / deleteDevice / port / bridgePort / isVolatile / emulateBaudrate` 等成员名与 BDT interop 用法一致），固定 STA 线程执行（BDT 同款 OnSta 辅助）。
- **回退**：若 IDispatch 动态绑定不可用（纯 IUnknown 接口），`Assembly.LoadFrom("{安装目录}\api\interop\hhdvspkit.interop.dll")` + 反射调用——该 DLL 是 HHD 安装包自带的，我们仓库零负担。
- **未安装引导**：虚拟串口页显示官方免费版下载链接（常量 `https://www.hhdsoftware.com/virtual-serial-port-tools`，实施时以官网实际页面为准）+ 安装后重新检测按钮；免费版有端口对数量限制，检测到免费版时照抄 BDT 的限制提示。
- **提权**：创建/删除端口需要管理员权限，照抄 BDT 的提权 API 子进程方案（`HhdPrivileges` + `HhdApiHost`）。

### 4.3 与 SbModbus 核心库的对接

| BDT 依赖 BestLib | SbModbus.Tool 对接 |
| --- | --- |
| `TransportFactory.Create(SerialPortConfig/TcpConfig/UdpConfig/PipeConfig)` | 按 `EndpointKind` 直接 `new SerialPortTransport / TcpClientTransport / UdpClientTransport / NamedPipeClientTransport`，`Init()` 后 `ConnectAsync` |
| `ITransport.OnDataSent / OnDataReceived / OnStateChanged` | 同名事件，SbModbus 已具备 |
| `ModbusTcpClient / ModbusRtuClient(ITransport)` | `SbModbus.Protocol.Modbus.ModbusClient` 同名类 |
| `IModbusTransportServer`（服务端会话） | Modbus 服务端页保持自管（BDT 从站同样不走 ChannelManager），页面组合 `IModbusServer + IModbusTransportServer` |
| `ChannelProtocol` | 裁剪为 `Raw / RawServer / ModbusRtuMaster / ModbusTcpMaster` |
| `BestZio.FileSystem` | Zio `PhysicalFileSystem` 根 = 程序目录，封装 `SbZio.FileSystem` 等价访问点 |
| `Best.Extensions`（Lock/AsyncLock 等） | net9+ 用 BCL `System.Threading.Lock`；其余用 SbBitConverter 随包的 `Sb.Extensions` |

### 4.4 i18n 手写方案（替代 Best.I18n 源生成器）

- **文件**：`i18n/SbModbus.Tool/{culture}.lang.json`（主文件）+ `{Page}.{culture}.lang.json`（每页），嵌套对象（`"nav": { "serial": "串口助手" }`），加载时拍平为 `section.key → value`；Content 随包分发，运行时读取（BDT 同款目录结构，便于对照翻译）。
- **LangBase**：`Get(key)`（当前语言 → zh-CN 回退 → 键名兜底）；`INotifyPropertyChanged`；`NotifyAll()` 抛 `PropertyChanged(null)`。
- **每页 Lang 类**：手写强类型属性，如 `public string Nav_Serial => Get("nav.serial");`；单例 `Instance`。
- **切换协议**：`LocalizationService.Switch("en-US")` → `CultureInfo` + 持久化 → 全部 Lang 单例 `NotifyAll()` + `LanguageChanged` 事件 → Shell 重建导航、逐页 `NotifyLocalization()`（页面订阅页 Lang 的 PropertyChanged，用首个标题键变化作切换信号，BDT 同款）。
- **XAML 用法**与 BDT 完全一致：`Content="{Binding SerialNav_Serial, Source={x:Static sloc:SerialLang.Instance}}"`。

### 4.5 有意简化（与 BDT 的差异清单）

1. i18n 手写类 + JSON（不用 Best.I18n 源生成器）；文案键结构与 BDT 逐键对应，便于复用其翻译。
2. 页面裁剪：无 总览/设置/关于/Ai516P/MB660；保留 7 页（§1）。
3. Modbus 编程沿用现有 ProgramModuleViewModel（等价 BDT Modbus Program），并入客户端页「编程」页签。
4. token 键名保持 `Best*` 前缀：页面 XAML 从 BDT 原样拷贝零改名，后续与 BestLib 逐字 diff 同步。
5. 设置迁移：新 schema 与旧 `app.json` 不兼容，版本变更后丢弃重建（调试工具可接受）。
6. 应用日志：ZLogger 滚动文件 `/Logs/App/app-{date}.log`（Best.Hosting 的 AddBestLogging 不可用，用 MEL 原生装配）。

## 5. UI 设计

### 5.1 主题分层

```
Application.Styles:
  <SemiTheme />                       ← Semi.Avalonia（官方存在 Avalonia 12 版本；Best.Style 3.0 即内嵌 12.1.0.1）
  <StyleInclude Themes/Best.axaml />  ← 仿制覆盖层（最后挂载），内部顺序：
       Resources.ThemeDictionaries:  Semantic.Light / Semantic.Dark
       MergedDictionaries:           Tokens/Dimensions.axaml → Controls/_index.axaml
       StyleInclude:                 Base/_index.axaml（Text/Density/Button/Input 类）
       Style:  :is(TopLevel) { FontFamily=BestFontFamily; FontSize=14 }
```

方角约束落地：`BestRadius*` 全 0（Card/Control/Button/Input/Popup/Dialog/Tag/Focus）+ 阴影 none；Semi 自带圆角资源键在覆盖层一并压 0；**页面与控件模板禁止非 0 圆角**（唯一例外：状态圆点）。

### 5.2 关键 token（决定紧凑度的值）

| token | 值 | 说明 |
| --- | --- | --- |
| `BestControlHeight` | 32 | 输入/按钮/下拉同高（Small 28 / Large 36 / 行内 Compact 22） |
| `BestRowHeightDense` | 22 | 帧列表/列表行 |
| `BestDataGridRowHeight` / Header | 26 / 30 | 绑定表、寄存器表 |
| `BestTitleBarHeight` / `BestStatusBarHeight` / `BestToolBarHeight` | 34 / 26 / 36 | 外壳 |
| `BestNavWidth` / Collapsed / ItemHeight | 220 / 56 / 32 | 导航 |
| `BestPagePadding` / `BestCardPadding` / `BestSectionGap` / `BestFormRowGap` | 12 / 12 / 8 / 8 | 4px 间距基线 |
| 字号 Body / Small / Micro / Mono | 14 / 13 / 12 / 13 | 帧/日志一律 `Classes="Mono"` |
| 配色 | BestBlue5 `#2374BE`；TX `#1B5E9C` / RX `#1E7B42`；日志底 `#F7F8FA` | 钢蓝工业色系（取 Best.Style 色板） |
| 圆角 / 阴影 | 全 0 / none | 方角扁平 |

### 5.3 页面骨架规范（所有页统一）

```xml
<Grid Margin="{DynamicResource BestPagePadding}" RowDefinitions="Auto,Auto,*">
  <bc:PageHeader  Grid.Row="0" Title Subtitle />
  <StackPanel     Grid.Row="1">
    <WrapPanel ItemSpacing="8" LineSpacing="4"> 通道/参数 + Small 按钮 … </WrapPanel>
  </StackPanel>
  <Grid           Grid.Row="2" ColumnDefinitions="*,320" ColumnSpacing="12">
    <Border  Column="0" Background="{DynamicResource BestLogBackground}"> 帧记录/列表 </Border>
    <bc:SectionCard Column="1" Title="参数"> 表单 </bc:SectionCard>
  </Grid>
</Grid>
```

工具行按钮一律 `Classes="Small"`，标签 `Classes="Small Secondary"`，数据一律 `Classes="Mono"`；空态 `bc:EmptyState IsCompact="True"`。

### 5.4 外壳

```
┌──────────────────────────────────────────────────────────────────┐
│ ▤ SbModbus 调试工具 · 连接管理                     中 EN  ☀  ─ □ × │ ← BestWindow 34px 品牌蓝实底标题栏
├────────┬─────────────────────────────────────────────────────────┤
│ ⇆ 连接  │                                                         │
│ ⌨ 串口  │                    页面内容区（padding 12）                │
│ ▦ Modbus│                                                         │
│ ⇅ 服务端 │                                                         │
│ ⇄ 桥接  │                                                         │
│ ⎔ 虚串口 │                                                         │
│ ⌁ 报文  │                                                         │
│ «折叠   │                                                         │
├────────┴─────────────────────────────────────────────────────────┤
│ ● 2 通道 · 1 打开 │ 帧 12,345 · 丢 0                [帧日志目录]   │ ← 26px 状态栏
└──────────────────────────────────────────────────────────────────┘
```

导航 7 项：ListBox + glyph 图标、通栏高亮 + 左侧 2px 品牌条、220/56 折叠（持久化）。标题栏：中/EN 语言按钮（30×22，照抄 BDT 尺寸）+ 主题 ☀/◐。状态栏：通道/帧计数 + 帧日志目录入口。

### 5.5 各页布局设计稿

**① 连接管理**（左列表右表单）

```
连接管理 │ 统一管理串口/TCP/UDP/管道通道；协议身份在功能页打开时指定
[+ 新建▾] [复制] [删除] [刷新串口]                    ○未开 ●已开 ◐打开中 ▲故障
┌─────────────────────┬───────────────────────────────────────────┐
│ ● COM3-调试          │ SectionCard「通道」                          │
│   串口 · COM3 @115200│  名称 [COM3-调试 ] 自动打开[×] 自动重连[×]     │
│ ○ TCP-502           │ SectionCard「端点」                          │
│   TCP · 127.0.0.1:502│  类型[串口▾] 端口[COM3▾] 波特率[115200▾]      │
│ ▲ UDP-9000          │  数据位[8▾] 校验[无▾] 停止位[1▾] DTR[×] RTS[×]│
│                     │ （网络端点：主机/端口/本地绑定；管道/UDS 相应区块）│
│                     │ SectionCard「超时」 读[2000]ms 写[2000]ms     │
│                     │            [ 打开 ]  [ 关闭 ]  状态: ▲ …     │
└─────────────────────┴───────────────────────────────────────────┘
```

**② 串口助手**（左帧记录右操作）

```
串口助手 │ 绑定 Raw 通道收发原始字节
通道 [● COM3-调试 ▾] [打开] [关闭] │ HEX[•]文本[ ] │ 暂停 清空 导出 │ 收 1.2KB 发 0.8KB
┌───────────────────────────────────────────┬───────────────────────────┐
│ 12:00:01.123 COM3 TX    8  01 03 00 00 00… │ SectionCard「会话」（服务端通道）│
│ 12:00:01.130 COM3 RX    7  03 04 02 12 34… │  ○ 客户端1  [指定▾|广播]     │
│ …（2万帧就地循环覆盖）                       │ SectionCard「发送」          │
│                                            │  [HEX|文本] [UTF8▾] 行尾[LF]│
│                                            │  [发送] 循环[×] 间隔[1000]ms│
│                                            │ SectionCard「历史/片段」     │
│                                            │  发送历史(50) · 快捷片段     │
└───────────────────────────────────────────┴───────────────────────────┘
```

**③ Modbus 客户端**（顶部帧类型 + 通道；Tab：读写 / 编程）

```
Modbus 客户端 │ [RTU|TCP] 帧类型过滤通道；同通道可被其它页以其它协议打开
帧类型 [RTU•|TCP]  通道 [● COM3-Modbus ▾] [打开] [关闭]  超时[1000]ms
┌─ [读写• | 编程] ─────────────────────────────────────────────────────┐
│ ┌─────────────────────────────────────────┬─────────────────────────┐ │
│ │ 读寄存器表（FC03/04，行内多端序解码）        │ SectionCard「读参数」      │ │
│ │ Addr  U16   S16   ABCD  DCBA  BADC  CDAB │  站号[1] 功能[FC03▾]      │ │
│ │ 0     4660  4660  1234  3412  …         │  地址[0] [DEC•|HEX] 数量[10]│ │
│ │ …                                        │  [读取] 轮询[×][1000]ms  │ │
│ │ 事务记录（最新在前，≤200 条）               │ SectionCard「写参数」      │ │
│ │ FC03 @0 ×10 → OK 12ms                    │  功能[FC06▾] 值类型[U16▾] │ │
│ │ FC06 @1 = 1234 → OK 8ms                  │  端序[ABCD▾] 值[0] [写入] │ │
│ └─────────────────────────────────────────┴─────────────────────────┘ │
└─ [编程] ── 程序参数 │ 步骤列表 │ 步骤编辑 + 运行日志（三栏紧凑，沿用现有模块）──┘
```

**④ Modbus 服务端**（页面自管，不并入 ChannelManager）

```
Modbus 服务端 │ 从站模拟：RTU over 串口 / TCP 监听 / TCP 连接 / UDP
协议 [RTU•|TCP]  传输 [串口▾]  站号 [1,2]  [启动] [停止]  会话 N
┌───────────────────────────────────────────┬───────────────────────────┐
│ 数据区绑定表（26px 行，行内编辑即时生效）      │ SectionCard「添加绑定」     │
│ 区域        地址 值类型 端序  预置   当前     │  区域[保持寄存器▾] 地址[0]  │
│ 保持寄存器  0    U16   ABCD  0      4660    │  值类型[U16▾] 端序[ABCD▾]  │
│ 线圈        0    bit   —    off    on      │  预置值[0]  [+ 添加]       │
│ 写入回显（≤200 条）                           │ SectionCard「状态」        │
│ 12:00:01 写 保持寄存器@1 = 1234              │  监听: COM3 @115200 ●运行  │
└───────────────────────────────────────────┴───────────────────────────┘
```

**⑤ 桥接**（照抄 BDT：左端点/定义 右监视）

```
桥接 │ 独立端点间传输层双向转发；桥接帧进报文监视（通道名「桥接 X」），不进入普通通道池
┌───────────────────────┬───────────────────────────────────────────────┐
│ SectionCard「端点」440px │ SectionCard「监视」                              │
│ ● 串口 COM3 115200     │  桥接 [桥接 1▾] 方向 [A→B|B→A|双向] HEX[•]文本   │
│ ○ TCP 127.0.0.1:9000   │ ┌───────────────────────────────────────────┐ │
│ ○ Pipe 服务端 pipe 名   │ │ 12:00:01 A→B   8  01 03 00 00 00 0A …     │ │
│ [+ 端点] [删除] [刷新]   │ │ 12:00:01 B→A   7  03 04 02 12 34 …        │ │
│ （选中端点 → 下方编辑     │ │ …                                         │ │
│   类型/参数表单按类型显隐）│ └───────────────────────────────────────────┘ │
│ SectionCard「桥接」      │  状态 ●运行中 · 会话 2 · 转发 1,234 帧         │
│ ○ 桥接1: COM3⇄TCP:9000  │                                               │
│   [启动][停止][删除][+桥接]│                                              │
└───────────────────────┴───────────────────────────────────────────────┘
```

**⑥ 虚拟串口**（HHD，Windows）

```
虚拟串口 │ HHD Virtual Serial Port Tools：创建 COM 端口对供桥接与外部应用使用
安装状态 ● 已安装（免费版） [重新检测]    （未安装时：提示 + [打开下载页] 安装后回来重新检测）
┌───────────────────────────────────────┬─────────────────────────────┐
│ SectionCard「端口对」（22px 行）          │ SectionCard「创建端口对」      │
│ COM3 ⇄ COM4  备注: 调试A    [删除]      │  应用侧 COM [3] 外部侧 [4]    │
│ COM5 ⇄ COM6  备注: 调试B    [删除]      │  备注 [调试A] 模拟波特率[×]   │
│ …                                      │  [创建]                      │
│                                        │  结果: 成功 / 提权失败原因 …    │
└───────────────────────────────────────┴─────────────────────────────┘
```

**⑦ 报文监视**（实时 + 历史；Bug B 修复点所在页）

```
报文监视 │ 全部通道收发旁路汇总（含桥接帧）；连接问题以 INFO 帧呈现
[实时•|历史] [HEX•|文本] 编码[UTF8▾] │ 复制 暂停 清空 导出 │ 已发布 1234 · 丢 0
（历史模式第二行：连接 [全部连接▾] [刷新] [清空历史]  N 帧 · M 文件 · 跳过坏行 K）
┌───────────────────────────────────────────┬───────────────────────────┐
│ 实时：环形槽位（2 万帧）/ 历史：日志解析行    │ SectionCard「详情」         │
│ 12:00:01.123 COM3  TX    8  01 03 00 00 00 │  时间/通道/方向/长度        │
│ 12:00:01.130 桥接1 RX    7  03 04 02 12 34 │  HEX（完整，可复制）        │
│ 12:00:01.131 —     INFO  12  通道已打开。    │  多编码解码（UTF8/ASCII…）  │
└───────────────────────────────────────────┴───────────────────────────┘
```

清空行为：实时「清空」= 排空订阅 + 清槽位（§3.1），落盘不受影响；历史「清空」= 版本号作废在途加载 + 清内存列表，不删日志文件。

### 5.6 桥接使用方法（随应用内置到桥接页「使用说明」折叠区 + README）

桥接端点独立于普通通道池，两个端点都由工具打开并双向转发，全部流量以「桥接 X」通道进报文监视与帧日志。三种典型用法：

**用法 1：一对虚拟串口（两应用互连，工具居中监视）**

```
应用 A ── COM4 ──[虚拟串口对]── COM3 ── 工具桥接 ── COM5 ──[虚拟串口对]── COM6 ── COM4' ── 应用 B
                     （虚拟串口页创建两对端口，桥接 Serial(COM3) ⇄ Serial(COM5)）
```

1. 虚拟串口页创建两对端口：COM3⇄COM4、COM5⇄COM6；
2. 桥接页建两个串口端点（COM3、COM5），建一条桥接 COM3⇄COM5 并启动；
3. 应用 A 打开 COM4、应用 B 打开 COM6：两应用经工具互连，报文监视全量旁路记录（可暂停/清空/导出）。

**用法 2：虚拟串口 + 管道（本机进程间）**

```
外部应用 ── COM4 ──[虚拟串口对]── COM3 ── 工具桥接 ── Pipe 服务端 ──[命名管道]── 另一进程/HHD PipePort
```

1. 虚拟串口页创建 COM3⇄COM4；桥接页建串口端点（COM3）+ 管道服务端端点（管道名）；
2. 桥接 COM3 ⇄ Pipe 服务端并启动；外部应用开 COM4，另一进程连 `\\.\pipe\{管道名}`；
3. 串口侧数据透传进管道，反之亦然；适合把只有串口界面的老工具接入新管线。

**用法 3：虚拟串口 + TCP（串口透传网络，软件串口服务器）**

```
外部应用 ── COM4 ──[虚拟串口对]── COM3 ── 工具桥接 ── TCP 客户端 ── 远程设备 / TCP 服务端 ── 远程主站
```

1. 虚拟串口页创建 COM3⇄COM4；桥接页建串口端点（COM3）+ TCP 客户端（远程 IP:端口）或 TCP 服务端（本机监听）；
2. 启动桥接后即等效一台"串口服务器"：外部应用照常操作串口，实际流量经网络直达远程设备；
3. 全程报文监视可查，配合 Modbus 客户端页可在不干扰外部应用的前提下另开协议身份调试。

> 提示：虚拟串口对需 HHD Virtual Serial Port Tools（免费版即可，Windows 提权）。工具不随包分发任何 HHD 组件：未安装时虚拟串口页给出官方下载链接，安装后重新检测即可；无 HHD 时桥接仍支持真实串口 / TCP / UDP / 管道任意组合。

## 6. 实施步骤

| 阶段 | 内容 | 验证 |
| --- | --- | --- |
| P0 连接层 | `Bootstrap/`（Host 组装）+ `Connections/` 9 文件 + `Configuration/` + `FrameBus/FrameKeyAllocator/FrameChannelNames` | 编译过；冒烟：打开 TCP 通道收发帧进总线 |
| P1 帧子系统 | `Frames/` 其余文件（Arena/View/Slot/LogPump(ZLogger)/HistoryStore/Exporter/SyntheticSource）+ Zio 根注册 | 合成帧 5000fps×10s 自检；清空排空语义单测 |
| P2 桥接与虚拟串口 | `Bridges/` + `HHD/` + HHD 资产复制；TCP↔TCP 桥接先行验证，HHD 流程照抄 | TCP 桥 E2E 转发 + 帧旁路；HHD 页可检测安装状态 |
| P3 主题与 i18n | Semi.Avalonia 引包 + `Themes/` + App.axaml 改造 + BestWindow + `Localization/` + i18n JSON 全量翻译 | 亮/暗切换、中英热切换、方角与密度核查 |
| P4 页面 | MainWindow 外壳 + 7 页 VM/View 按设计稿重写（连接→串口→Modbus→服务端→桥接→虚拟串口→报文） | 每页完成后可运行走查 |
| P5 验证 | 全量编译；E2E：TCP 回环 FC03 读 0x1234/0x5678（127.0.0.1）+ 合成帧实时显示冒烟 + 清空回归 + 桥接转发回归 | 全绿后提交 |

## 7. 风险与对策

1. **Semi NuGet 兼容性**：官方存在 Avalonia 12 版本（Best.Style 内嵌 12.1.0.1 佐证）；若有出入，回退 = 从 BestLib vendored 副本抄所需控件模板子集（仅十余个控件）。
2. **Best.Style 控件移植**：`PageHeader/SectionCard/EmptyState/StatusIndicator` 若引用 `BestVendored*` 键，移植时改指我们的 token；`BestWindow` 风险最高放 P3 末尾，失败回退标准 Window。
3. **覆盖顺序**：SemiTheme 先挂、Best 覆盖层最后挂（Best.Style 官方路径同规则）；覆盖层内禁止 hex 字面量。
4. **HHD 运行时绑定**：`dynamic` COM 依赖 IDispatch（HHD API 面向脚本开放，预期支持）；不通则回退 LoadFrom HHD 自带 interop 反射调用；两条路都失败 → 页面明确提示版本不兼容 + 下载链接。免费版有端口对数量限制，照抄 BDT 的免费版提示；仅 Windows 生效，检测失败优雅降级。
5. **帧监听与协议客户端并存**：旁路监听不消费接收环；断开回调发生在传输锁内，故障处理必须 `Task.Run` 移出回调路径（BDT 踩坑守则）。
6. **桥接端点互斥**：同一端点同时只能被一条运行中的桥接引用（`EndpointInUse` 校验照抄）。
7. **帧日志文件名**：用稳定档案 Id 前 8 位派生，运行时通道键只作内存键（BDT 教训）。
8. **git**：不新增本地参考副本，只读外部路径；HHD 安装器（8.8MB）与 interop.dll 复制进 Assets 前确认用户接受入库体积；提交前照例确认 `参考/` 不入库。
