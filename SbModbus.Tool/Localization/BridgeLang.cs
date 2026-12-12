namespace SbModbus.Tool.Localization;

/// <summary>桥接页文案：来自 <c>i18n/SbModbus.Tool/Bridge.*.lang.json</c>。</summary>
public sealed class BridgeLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static BridgeLang Instance { get; } = new();

  private BridgeLang()
    : base("Bridge")
  {
  }

  /// <summary>桥接</summary>
  public string Page_Title => Get("page.title");

  /// <summary>独立端点间传输层双向转发；桥接帧进报文监视（通道名「桥接 X」），不进入普通通道池</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>桥接端点</summary>
  public string Endpoint_Group => Get("endpoint.group");

  /// <summary>新建端点</summary>
  public string Endpoint_Add => Get("endpoint.add");

  /// <summary>删除端点</summary>
  public string Endpoint_Delete => Get("endpoint.delete");

  /// <summary>桥接端点独立于“连接”页的通道，只供桥接使用。</summary>
  public string Endpoint_Hint => Get("endpoint.hint");

  /// <summary>还没有桥接端点。</summary>
  public string Endpoint_Empty => Get("endpoint.empty");

  /// <summary>名称</summary>
  public string Endpoint_Name => Get("endpoint.name");

  /// <summary>类型</summary>
  public string Endpoint_Kind => Get("endpoint.kind");

  /// <summary>串口</summary>
  public string Endpoint_KindSerial => Get("endpoint.kindSerial");

  /// <summary>TCP 客户端</summary>
  public string Endpoint_KindTcpClient => Get("endpoint.kindTcpClient");

  /// <summary>UDP 客户端</summary>
  public string Endpoint_KindUdpClient => Get("endpoint.kindUdpClient");

  /// <summary>TCP 服务端</summary>
  public string Endpoint_KindTcpServer => Get("endpoint.kindTcpServer");

  /// <summary>UDP 服务端</summary>
  public string Endpoint_KindUdpServer => Get("endpoint.kindUdpServer");

  /// <summary>Pipe 客户端</summary>
  public string Endpoint_KindPipeClient => Get("endpoint.kindPipeClient");

  /// <summary>Pipe 服务端</summary>
  public string Endpoint_KindPipeServer => Get("endpoint.kindPipeServer");

  /// <summary>管道名</summary>
  public string Endpoint_PipeName => Get("endpoint.pipeName");

  /// <summary>HHD PipePort 的管道名，可填 NAME 或 \\.\pipe\NAME。Pipe 客户端连接 HHD 创建的管道；Pipe 服务端创建管道供 HHD 连接。</summary>
  public string Endpoint_PipeHint => Get("endpoint.pipeHint");

  /// <summary>串口</summary>
  public string Endpoint_SerialPort => Get("endpoint.serialPort");

  /// <summary>波特率</summary>
  public string Endpoint_BaudRate => Get("endpoint.baudRate");

  /// <summary>读超时（毫秒）</summary>
  public string Endpoint_ReadTimeout => Get("endpoint.readTimeout");

  /// <summary>写超时（毫秒）</summary>
  public string Endpoint_WriteTimeout => Get("endpoint.writeTimeout");

  /// <summary>主机</summary>
  public string Endpoint_Host => Get("endpoint.host");

  /// <summary>端口</summary>
  public string Endpoint_Port => Get("endpoint.port");

  /// <summary>绑定地址</summary>
  public string Endpoint_BindAddress => Get("endpoint.bindAddress");

  /// <summary>监听端口</summary>
  public string Endpoint_ServerPort => Get("endpoint.serverPort");

  /// <summary>保存端点</summary>
  public string Endpoint_Save => Get("endpoint.save");

  /// <summary>刷新串口</summary>
  public string Endpoint_RefreshPorts => Get("endpoint.refreshPorts");

  /// <summary>会话</summary>
  public string Endpoint_Sessions => Get("endpoint.sessions");

  /// <summary>桥接</summary>
  public string Bridge_Group => Get("bridge.group");

  /// <summary>新建桥接</summary>
  public string Bridge_Add => Get("bridge.add");

  /// <summary>删除桥接</summary>
  public string Bridge_Delete => Get("bridge.delete");

  /// <summary>还没有桥接。</summary>
  public string Bridge_Empty => Get("bridge.empty");

  /// <summary>名称</summary>
  public string Bridge_Name => Get("bridge.name");

  /// <summary>端点 A</summary>
  public string Bridge_EndpointA => Get("bridge.endpointA");

  /// <summary>端点 B</summary>
  public string Bridge_EndpointB => Get("bridge.endpointB");

  /// <summary>启动应用后自动开始</summary>
  public string Bridge_AutoStart => Get("bridge.autoStart");

  /// <summary>保存桥接</summary>
  public string Bridge_Save => Get("bridge.save");

  /// <summary>启动</summary>
  public string Bridge_Start => Get("bridge.start");

  /// <summary>停止</summary>
  public string Bridge_Stop => Get("bridge.stop");

  /// <summary>状态</summary>
  public string Bridge_State => Get("bridge.state");

  /// <summary>A→B</summary>
  public string Bridge_BytesAToB => Get("bridge.bytesAToB");

  /// <summary>B→A</summary>
  public string Bridge_BytesBToA => Get("bridge.bytesBToA");

  /// <summary>丢弃</summary>
  public string Bridge_Dropped => Get("bridge.dropped");

  /// <summary>会话</summary>
  public string Bridge_Sessions => Get("bridge.sessions");

  /// <summary>未启动</summary>
  public string Bridge_StateStopped => Get("bridge.stateStopped");

  /// <summary>启动中</summary>
  public string Bridge_StateStarting => Get("bridge.stateStarting");

  /// <summary>运行中</summary>
  public string Bridge_StateRunning => Get("bridge.stateRunning");

  /// <summary>故障</summary>
  public string Bridge_StateFaulted => Get("bridge.stateFaulted");

  /// <summary>桥接监视</summary>
  public string Monitor_Group => Get("monitor.group");

  /// <summary>HEX</summary>
  public string Monitor_Hex => Get("monitor.hex");

  /// <summary>文本</summary>
  public string Monitor_Text => Get("monitor.text");

  /// <summary>编码</summary>
  public string Monitor_Encoding => Get("monitor.encoding");

  /// <summary>文本显示使用的字符编码。</summary>
  public string Monitor_EncodingHint => Get("monitor.encodingHint");

  /// <summary>清空</summary>
  public string Monitor_Clear => Get("monitor.clear");

  /// <summary>暂停</summary>
  public string Monitor_Pause => Get("monitor.pause");

  /// <summary>继续</summary>
  public string Monitor_Resume => Get("monitor.resume");

  /// <summary>暂无桥接报文</summary>
  public string Monitor_EmptyTitle => Get("monitor.emptyTitle");

  /// <summary>启动桥接后，经过的数据会显示在这里。</summary>
  public string Monitor_Empty => Get("monitor.empty");

  /// <summary>TX 表示 A→B，RX 表示 B→A。</summary>
  public string Monitor_DirectionHint => Get("monitor.directionHint");

  /// <summary>使用方法</summary>
  public string Guide_Title => Get("guide.title");

  /// <summary>使用说明</summary>
  public string Guide_Toggle => Get("guide.toggle");

  /// <summary>虚拟串口对：两应用互连，工具居中监视</summary>
  public string Guide_PairTitle => Get("guide.pairTitle");

  /// <summary>虚拟串口页创建两对端口：COM3⇄COM4、COM5⇄COM6。</summary>
  public string Guide_PairStep1 => Get("guide.pairStep1");

  /// <summary>桥接页新建两个串口端点（COM3、COM5），建一条桥接 COM3⇄COM5 并启动。</summary>
  public string Guide_PairStep2 => Get("guide.pairStep2");

  /// <summary>应用 A 打开 COM4、应用 B 打开 COM6：两应用经工具互连，报文监视全量旁路记录（可暂停、清空、导出）。</summary>
  public string Guide_PairStep3 => Get("guide.pairStep3");

  /// <summary>虚拟串口 + 管道：本机进程间</summary>
  public string Guide_PipeTitle => Get("guide.pipeTitle");

  /// <summary>虚拟串口页创建 COM3⇄COM4；桥接页新建串口端点（COM3）和管道服务端端点（管道名）。</summary>
  public string Guide_PipeStep1 => Get("guide.pipeStep1");

  /// <summary>建一条桥接 COM3⇄Pipe 服务端并启动；外部应用打开 COM4，另一进程连接 \\.\pipe\ 下的该管道名。</summary>
  public string Guide_PipeStep2 => Get("guide.pipeStep2");

  /// <summary>串口侧数据透传进管道，反之亦然；适合把只有串口界面的老工具接入新管线。</summary>
  public string Guide_PipeStep3 => Get("guide.pipeStep3");

  /// <summary>虚拟串口 + TCP：串口透传网络，软件串口服务器</summary>
  public string Guide_TcpTitle => Get("guide.tcpTitle");

  /// <summary>虚拟串口页创建 COM3⇄COM4；桥接页新建串口端点（COM3）和 TCP 客户端（远程 IP:端口）或 TCP 服务端（本机监听）。</summary>
  public string Guide_TcpStep1 => Get("guide.tcpStep1");

  /// <summary>启动桥接后即等效一台“串口服务器”：外部应用照常操作串口，实际流量经网络直达远程设备。</summary>
  public string Guide_TcpStep2 => Get("guide.tcpStep2");

  /// <summary>全程报文监视可查；配合 Modbus 客户端页可在不干扰外部应用的前提下另开协议身份调试。</summary>
  public string Guide_TcpStep3 => Get("guide.tcpStep3");

  /// <summary>虚拟串口对需要 HHD Virtual Serial Port Tools（免费版即可，创建时请求管理员权限）；无 HHD 时桥接仍支持真实串口 / TCP / UDP / 管道任意组合。</summary>
  public string Guide_Note => Get("guide.note");

  /// <summary>请选择两个不同的端点。</summary>
  public string Error_SelectEndpoints => Get("error.selectEndpoints");

  /// <summary>端点已被其他运行中的桥接占用。</summary>
  public string Error_EndpointInUse => Get("error.endpointInUse");

  /// <summary>端点已被桥接引用，不能删除。</summary>
  public string Error_EndpointReferenced => Get("error.endpointReferenced");

  /// <summary>名称不能为空。</summary>
  public string Error_NameRequired => Get("error.nameRequired");

  /// <summary>串口名不能为空。</summary>
  public string Error_SerialRequired => Get("error.serialRequired");

  /// <summary>主机必须是 IP 字面量。</summary>
  public string Error_HostRequired => Get("error.hostRequired");

  /// <summary>端口必须在 1 到 65535 之间。</summary>
  public string Error_PortRange => Get("error.portRange");

  /// <summary>管道名不能为空。</summary>
  public string Error_PipeRequired => Get("error.pipeRequired");

  /// <summary>读/写超时不能为负。</summary>
  public string Error_TimeoutRange => Get("error.timeoutRange");

  /// <summary>启动失败：{message}</summary>
  public string Error_StartFailed => Get("error.startFailed");

  /// <summary>Error_StartFailed 的占位符内插。</summary>
  public string FormatError_StartFailed(params object?[] args)
    => Interpolate(Get("error.startFailed"), args);

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Endpoint_Group),
    nameof(Endpoint_Add),
    nameof(Endpoint_Delete),
    nameof(Endpoint_Hint),
    nameof(Endpoint_Empty),
    nameof(Endpoint_Name),
    nameof(Endpoint_Kind),
    nameof(Endpoint_KindSerial),
    nameof(Endpoint_KindTcpClient),
    nameof(Endpoint_KindUdpClient),
    nameof(Endpoint_KindTcpServer),
    nameof(Endpoint_KindUdpServer),
    nameof(Endpoint_KindPipeClient),
    nameof(Endpoint_KindPipeServer),
    nameof(Endpoint_PipeName),
    nameof(Endpoint_PipeHint),
    nameof(Endpoint_SerialPort),
    nameof(Endpoint_BaudRate),
    nameof(Endpoint_ReadTimeout),
    nameof(Endpoint_WriteTimeout),
    nameof(Endpoint_Host),
    nameof(Endpoint_Port),
    nameof(Endpoint_BindAddress),
    nameof(Endpoint_ServerPort),
    nameof(Endpoint_Save),
    nameof(Endpoint_RefreshPorts),
    nameof(Endpoint_Sessions),
    nameof(Bridge_Group),
    nameof(Bridge_Add),
    nameof(Bridge_Delete),
    nameof(Bridge_Empty),
    nameof(Bridge_Name),
    nameof(Bridge_EndpointA),
    nameof(Bridge_EndpointB),
    nameof(Bridge_AutoStart),
    nameof(Bridge_Save),
    nameof(Bridge_Start),
    nameof(Bridge_Stop),
    nameof(Bridge_State),
    nameof(Bridge_BytesAToB),
    nameof(Bridge_BytesBToA),
    nameof(Bridge_Dropped),
    nameof(Bridge_Sessions),
    nameof(Bridge_StateStopped),
    nameof(Bridge_StateStarting),
    nameof(Bridge_StateRunning),
    nameof(Bridge_StateFaulted),
    nameof(Monitor_Group),
    nameof(Monitor_Hex),
    nameof(Monitor_Text),
    nameof(Monitor_Encoding),
    nameof(Monitor_EncodingHint),
    nameof(Monitor_Clear),
    nameof(Monitor_Pause),
    nameof(Monitor_Resume),
    nameof(Monitor_EmptyTitle),
    nameof(Monitor_Empty),
    nameof(Monitor_DirectionHint),
    nameof(Guide_Title),
    nameof(Guide_Toggle),
    nameof(Guide_PairTitle),
    nameof(Guide_PairStep1),
    nameof(Guide_PairStep2),
    nameof(Guide_PairStep3),
    nameof(Guide_PipeTitle),
    nameof(Guide_PipeStep1),
    nameof(Guide_PipeStep2),
    nameof(Guide_PipeStep3),
    nameof(Guide_TcpTitle),
    nameof(Guide_TcpStep1),
    nameof(Guide_TcpStep2),
    nameof(Guide_TcpStep3),
    nameof(Guide_Note),
    nameof(Error_SelectEndpoints),
    nameof(Error_EndpointInUse),
    nameof(Error_EndpointReferenced),
    nameof(Error_NameRequired),
    nameof(Error_SerialRequired),
    nameof(Error_HostRequired),
    nameof(Error_PortRange),
    nameof(Error_PipeRequired),
    nameof(Error_TimeoutRange),
    nameof(Error_StartFailed),
  };
}
