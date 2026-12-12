namespace SbModbus.Tool.Localization;

/// <summary>虚拟串口页文案：来自 <c>i18n/SbModbus.Tool/VirtualSerial.*.lang.json</c>。</summary>
public sealed class VirtualSerialLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static VirtualSerialLang Instance { get; } = new();

  private VirtualSerialLang()
    : base("VirtualSerial")
  {
  }

  /// <summary>虚拟串口</summary>
  public string Page_Title => Get("page.title");

  /// <summary>HHD 虚拟串口对的创建、改名与删除</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>已安装 HHD Virtual Serial Port Tools</summary>
  public string Status_Installed => Get("status.installed");

  /// <summary>未安装 HHD Virtual Serial Port Tools</summary>
  public string Status_NotInstalled => Get("status.notInstalled");

  /// <summary>正在读取端口对…</summary>
  public string Status_Loading => Get("status.loading");

  /// <summary>还没有 HHD 虚拟串口对。</summary>
  public string Status_NoPairs => Get("status.noPairs");

  /// <summary>创建、删除和改 COM 号会请求管理员权限；备注名直接保存。HHD 使用用户态虚拟串口，不需要安装驱动证书。</summary>
  public string Status_AdminHint => Get("status.adminHint");

  /// <summary>若端口对没有出现在设备管理器，请确认 HHD 安装完整；创建/删除需要管理员授权。</summary>
  public string Status_DriverHint => Get("status.driverHint");

  /// <summary>HHD 免费版：SbModbus 调试工具创建管道，HHD 连接管道。</summary>
  public string Status_GuiGuide => Get("status.guiGuide");

  /// <summary>PipePort 使用方式</summary>
  public string Status_PipeGuideTitle => Get("status.pipeGuideTitle");

  /// <summary>管道名</summary>
  public string Status_PipeNameLabel => Get("status.pipeNameLabel");

  /// <summary>
  /// 1. 设置或复制管道名，点“启动服务”；SbModbus 调试工具创建管道并等待 HHD。
  /// 2. HHD GUI 新建 PipePort，选择 Connect to existing pipe，粘贴管道名；HHD 连接后创建虚拟 COM。
  /// 3. 服务运行期间，桥接页会自动出现 HHD Pipe 端点；用它和真实 COM/TCP 建桥接。
  /// 4. 第三方打开 HHD 虚拟 COM。
  /// 5. 停止服务后该端点从桥接端点列表移除。
  /// </summary>
  public string Status_PipeGuide => Get("status.pipeGuide");

  /// <summary>管道名已复制。</summary>
  public string Status_PipeCopied => Get("status.pipeCopied");

  /// <summary>管道名已保存。</summary>
  public string Status_PipeNameSaved => Get("status.pipeNameSaved");

  /// <summary>Pipe 服务运行中，等待 HHD 连接；桥接页已出现 HHD Pipe 端点。</summary>
  public string Status_ServiceRunning => Get("status.serviceRunning");

  /// <summary>Pipe 服务已停止。</summary>
  public string Status_ServiceStopped => Get("status.serviceStopped");

  /// <summary>下载安装 HHD Virtual Serial Port Tools</summary>
  public string Download_Title => Get("download.title");

  /// <summary>工具不内置安装程序：免费版即可满足虚拟串口对需求。到官网下载并安装后，回到本页点「重新检测」。</summary>
  public string Download_Hint => Get("download.hint");

  /// <summary>打开下载页</summary>
  public string Download_Open => Get("download.open");

  /// <summary>端口对</summary>
  public string Pair_Group => Get("pair.group");

  /// <summary>应用侧</summary>
  public string Pair_AppPort => Get("pair.appPort");

  /// <summary>外部侧</summary>
  public string Pair_ExternalPort => Get("pair.externalPort");

  /// <summary>备注名</summary>
  public string Pair_Alias => Get("pair.alias");

  /// <summary>创建端口对</summary>
  public string Create_Group => Get("create.group");

  /// <summary>应用侧端口</summary>
  public string Create_AppPort => Get("create.appPort");

  /// <summary>留空自动选择空闲 COM 号；例如 COM10 或 10。</summary>
  public string Create_AppPortHint => Get("create.appPortHint");

  /// <summary>外部侧端口</summary>
  public string Create_ExternalPort => Get("create.externalPort");

  /// <summary>留空自动选择空闲 COM 号。</summary>
  public string Create_ExternalPortHint => Get("create.externalPortHint");

  /// <summary>备注名</summary>
  public string Create_Alias => Get("create.alias");

  /// <summary>启用波特率模拟（EmuBR）</summary>
  public string Create_EmuBr => Get("create.emuBr");

  /// <summary>创建</summary>
  public string Create_Action => Get("create.action");

  /// <summary>编辑端口对</summary>
  public string Edit_Group => Get("edit.group");

  /// <summary>备注名</summary>
  public string Edit_Alias => Get("edit.alias");

  /// <summary>保存备注名</summary>
  public string Edit_SaveAlias => Get("edit.saveAlias");

  /// <summary>要改名的端口</summary>
  public string Edit_RenameSide => Get("edit.renameSide");

  /// <summary>应用侧</summary>
  public string Edit_SideApp => Get("edit.sideApp");

  /// <summary>外部侧</summary>
  public string Edit_SideExternal => Get("edit.sideExternal");

  /// <summary>新 COM 号</summary>
  public string Edit_NewPort => Get("edit.newPort");

  /// <summary>例如 20 或 COM20，范围 1–255。</summary>
  public string Edit_NewPortHint => Get("edit.newPortHint");

  /// <summary>应用 COM 号</summary>
  public string Edit_Rename => Get("edit.rename");

  /// <summary>删除端口对</summary>
  public string Edit_Delete => Get("edit.delete");

  /// <summary>改名会先删除原端口对再按新 COM 号重建，正在运行的桥接会断开；删除只影响选中的端口对。</summary>
  public string Edit_DeleteHint => Get("edit.deleteHint");

  /// <summary>重新检测</summary>
  public string Actions_Refresh => Get("actions.refresh");

  /// <summary>打开 HHD GUI</summary>
  public string Actions_OpenGui => Get("actions.openGui");

  /// <summary>复制管道名</summary>
  public string Actions_CopyPipe => Get("actions.copyPipe");

  /// <summary>重新生成</summary>
  public string Actions_NewPipe => Get("actions.newPipe");

  /// <summary>保存管道名</summary>
  public string Actions_SavePipe => Get("actions.savePipe");

  /// <summary>启动服务</summary>
  public string Actions_StartService => Get("actions.startService");

  /// <summary>停止服务</summary>
  public string Actions_StopService => Get("actions.stopService");

  /// <summary>请先选择一个端口对。</summary>
  public string Error_NoSelection => Get("error.noSelection");

  /// <summary>未安装 HHD Virtual Serial Port Tools，请先安装。</summary>
  public string Error_NotInstalled => Get("error.notInstalled");

  /// <summary>应用侧端口名非法。</summary>
  public string Error_AppPortInvalid => Get("error.appPortInvalid");

  /// <summary>外部侧端口名非法。</summary>
  public string Error_ExternalPortInvalid => Get("error.externalPortInvalid");

  /// <summary>新 COM 号非法或与原值相同。</summary>
  public string Error_NewPortInvalid => Get("error.newPortInvalid");

  /// <summary>两个 COM 号不能相同。</summary>
  public string Error_DuplicatePort => Get("error.duplicatePort");

  /// <summary>没有找到足够多的空闲 COM 号。</summary>
  public string Error_NoFreePort => Get("error.noFreePort");

  /// <summary>创建失败：{message}</summary>
  public string Error_CreateFailed => Get("error.createFailed");

  /// <summary>Error_CreateFailed 的占位符内插。</summary>
  public string FormatError_CreateFailed(params object?[] args)
    => Interpolate(Get("error.createFailed"), args);

  /// <summary>删除失败：{message}</summary>
  public string Error_RemoveFailed => Get("error.removeFailed");

  /// <summary>Error_RemoveFailed 的占位符内插。</summary>
  public string FormatError_RemoveFailed(params object?[] args)
    => Interpolate(Get("error.removeFailed"), args);

  /// <summary>改名失败：{message}</summary>
  public string Error_RenameFailed => Get("error.renameFailed");

  /// <summary>Error_RenameFailed 的占位符内插。</summary>
  public string FormatError_RenameFailed(params object?[] args)
    => Interpolate(Get("error.renameFailed"), args);

  /// <summary>读取失败：{message}</summary>
  public string Error_LoadFailed => Get("error.loadFailed");

  /// <summary>Error_LoadFailed 的占位符内插。</summary>
  public string FormatError_LoadFailed(params object?[] args)
    => Interpolate(Get("error.loadFailed"), args);

  /// <summary>打开 HHD GUI 失败：{message}</summary>
  public string Error_OpenGuiFailed => Get("error.openGuiFailed");

  /// <summary>Error_OpenGuiFailed 的占位符内插。</summary>
  public string FormatError_OpenGuiFailed(params object?[] args)
    => Interpolate(Get("error.openGuiFailed"), args);

  /// <summary>复制管道名失败。</summary>
  public string Error_CopyFailed => Get("error.copyFailed");

  /// <summary>管道名不能为空。</summary>
  public string Error_PipeNameInvalid => Get("error.pipeNameInvalid");

  /// <summary>请先停止 Pipe 服务。</summary>
  public string Error_StopServiceFirst => Get("error.stopServiceFirst");

  /// <summary>Pipe 服务操作失败：{message}</summary>
  public string Error_ServiceFailed => Get("error.serviceFailed");

  /// <summary>Error_ServiceFailed 的占位符内插。</summary>
  public string FormatError_ServiceFailed(params object?[] args)
    => Interpolate(Get("error.serviceFailed"), args);

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Status_Installed),
    nameof(Status_NotInstalled),
    nameof(Status_Loading),
    nameof(Status_NoPairs),
    nameof(Status_AdminHint),
    nameof(Status_DriverHint),
    nameof(Status_GuiGuide),
    nameof(Status_PipeGuideTitle),
    nameof(Status_PipeNameLabel),
    nameof(Status_PipeGuide),
    nameof(Status_PipeCopied),
    nameof(Status_PipeNameSaved),
    nameof(Status_ServiceRunning),
    nameof(Status_ServiceStopped),
    nameof(Download_Title),
    nameof(Download_Hint),
    nameof(Download_Open),
    nameof(Pair_Group),
    nameof(Pair_AppPort),
    nameof(Pair_ExternalPort),
    nameof(Pair_Alias),
    nameof(Create_Group),
    nameof(Create_AppPort),
    nameof(Create_AppPortHint),
    nameof(Create_ExternalPort),
    nameof(Create_ExternalPortHint),
    nameof(Create_Alias),
    nameof(Create_EmuBr),
    nameof(Create_Action),
    nameof(Edit_Group),
    nameof(Edit_Alias),
    nameof(Edit_SaveAlias),
    nameof(Edit_RenameSide),
    nameof(Edit_SideApp),
    nameof(Edit_SideExternal),
    nameof(Edit_NewPort),
    nameof(Edit_NewPortHint),
    nameof(Edit_Rename),
    nameof(Edit_Delete),
    nameof(Edit_DeleteHint),
    nameof(Actions_Refresh),
    nameof(Actions_OpenGui),
    nameof(Actions_CopyPipe),
    nameof(Actions_NewPipe),
    nameof(Actions_SavePipe),
    nameof(Actions_StartService),
    nameof(Actions_StopService),
    nameof(Error_NoSelection),
    nameof(Error_NotInstalled),
    nameof(Error_AppPortInvalid),
    nameof(Error_ExternalPortInvalid),
    nameof(Error_NewPortInvalid),
    nameof(Error_DuplicatePort),
    nameof(Error_NoFreePort),
    nameof(Error_CreateFailed),
    nameof(Error_RemoveFailed),
    nameof(Error_RenameFailed),
    nameof(Error_LoadFailed),
    nameof(Error_OpenGuiFailed),
    nameof(Error_CopyFailed),
    nameof(Error_PipeNameInvalid),
    nameof(Error_StopServiceFirst),
    nameof(Error_ServiceFailed),
  };
}
