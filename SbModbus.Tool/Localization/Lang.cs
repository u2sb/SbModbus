namespace SbModbus.Tool.Localization;

/// <summary>界面文案（主文件）：来自 <c>i18n/SbModbus.Tool/*.lang.json</c>。</summary>
public sealed class Lang : LangBase
{
  /// <summary>单例实例。</summary>
  public static Lang Instance { get; } = new();

  private Lang()
    : base("")
  {
  }

  /// <summary>SbModbus 调试工具</summary>
  public string App_Title => Get("app.title");

  /// <summary>连接管理</summary>
  public string Nav_Connections => Get("nav.connections");

  /// <summary>串口助手</summary>
  public string Nav_Serial => Get("nav.serial");

  /// <summary>Modbus 客户端</summary>
  public string Nav_Modbus => Get("nav.modbus");

  /// <summary>Modbus 服务端</summary>
  public string Nav_Server => Get("nav.server");

  /// <summary>桥接</summary>
  public string Nav_Bridge => Get("nav.bridge");

  /// <summary>虚拟串口</summary>
  public string Nav_Vserial => Get("nav.vserial");

  /// <summary>报文监视</summary>
  public string Nav_Frames => Get("nav.frames");

  /// <summary>折叠导航</summary>
  public string Nav_Collapse => Get("nav.collapse");

  /// <summary>展开导航</summary>
  public string Nav_Expand => Get("nav.expand");

  /// <summary>连接管理</summary>
  public string Page_ConnectionsTitle => Get("page.connectionsTitle");

  /// <summary>统一管理串口/TCP/UDP/管道通道；协议身份在功能页打开时指定</summary>
  public string Page_ConnectionsSubtitle => Get("page.connectionsSubtitle");

  /// <summary>通道</summary>
  public string Connections_Channels => Get("connections.channels");

  /// <summary>端点</summary>
  public string Connections_Endpoint => Get("connections.endpoint");

  /// <summary>新建通道</summary>
  public string Connections_NewChannel => Get("connections.newChannel");

  /// <summary>复制</summary>
  public string Connections_Copy => Get("connections.copy");

  /// <summary>删除</summary>
  public string Connections_Delete => Get("connections.delete");

  /// <summary>全部关闭</summary>
  public string Connections_CloseAll => Get("connections.closeAll");

  /// <summary>通道</summary>
  public string Connections_DefaultName => Get("connections.defaultName");

  /// <summary>副本</summary>
  public string Connections_CopySuffix => Get("connections.copySuffix");

  /// <summary>还没有通道</summary>
  public string Connections_EmptyChannelsTitle => Get("connections.emptyChannelsTitle");

  /// <summary>新建一个通道，描述端点与协议身份。</summary>
  public string Connections_EmptyChannelsDescription => Get("connections.emptyChannelsDescription");

  /// <summary>未选择通道</summary>
  public string Connections_EmptySelectionTitle => Get("connections.emptySelectionTitle");

  /// <summary>在左侧选择一个通道，编辑它的端点。</summary>
  public string Connections_EmptySelectionDescription => Get("connections.emptySelectionDescription");

  /// <summary>名称</summary>
  public string Connections_Name => Get("connections.name");

  /// <summary>协议身份</summary>
  public string Connections_Protocol => Get("connections.protocol");

  /// <summary>客户端类型</summary>
  public string Connections_ClientKind => Get("connections.clientKind");

  /// <summary>服务端类型</summary>
  public string Connections_ServerKind => Get("connections.serverKind");

  /// <summary>读超时（毫秒）</summary>
  public string Connections_ReadTimeout => Get("connections.readTimeout");

  /// <summary>写超时（毫秒）</summary>
  public string Connections_WriteTimeout => Get("connections.writeTimeout");

  /// <summary>启动时自动打开</summary>
  public string Connections_AutoOpen => Get("connections.autoOpen");

  /// <summary>断开后自动重连</summary>
  public string Connections_AutoReconnect => Get("connections.autoReconnect");

  /// <summary>打开</summary>
  public string Connections_Open => Get("connections.open");

  /// <summary>关闭</summary>
  public string Connections_Close => Get("connections.close");

  /// <summary>保存</summary>
  public string Connections_Save => Get("connections.save");

  /// <summary>未打开</summary>
  public string Connections_StateClosed => Get("connections.stateClosed");

  /// <summary>正在打开</summary>
  public string Connections_StateOpening => Get("connections.stateOpening");

  /// <summary>已打开</summary>
  public string Connections_StateOpen => Get("connections.stateOpen");

  /// <summary>故障</summary>
  public string Connections_StateFaulted => Get("connections.stateFaulted");

  /// <summary>原始字节</summary>
  public string Connections_ProtocolRaw => Get("connections.protocolRaw");

  /// <summary>原始字节（服务端）</summary>
  public string Connections_ProtocolRawServer => Get("connections.protocolRawServer");

  /// <summary>Modbus RTU 主站</summary>
  public string Connections_ProtocolModbusRtuMaster => Get("connections.protocolModbusRtuMaster");

  /// <summary>Modbus TCP 主站</summary>
  public string Connections_ProtocolModbusTcpMaster => Get("connections.protocolModbusTcpMaster");

  /// <summary>串口</summary>
  public string Connections_TransportSerial => Get("connections.transportSerial");

  /// <summary>TCP 客户端</summary>
  public string Connections_TransportTcp => Get("connections.transportTcp");

  /// <summary>UDP 客户端</summary>
  public string Connections_TransportUdp => Get("connections.transportUdp");

  /// <summary>命名管道</summary>
  public string Connections_TransportNamedPipe => Get("connections.transportNamedPipe");

  /// <summary>Unix 域套接字</summary>
  public string Connections_TransportUds => Get("connections.transportUds");

  /// <summary>TCP 服务端</summary>
  public string Connections_ServerTcp => Get("connections.serverTcp");

  /// <summary>UDP 服务端</summary>
  public string Connections_ServerUdp => Get("connections.serverUdp");

  /// <summary>主机</summary>
  public string Connections_Host => Get("connections.host");

  /// <summary>端口</summary>
  public string Connections_Port => Get("connections.port");

  /// <summary>串口</summary>
  public string Connections_PortName => Get("connections.portName");

  /// <summary>波特率</summary>
  public string Connections_BaudRate => Get("connections.baudRate");

  /// <summary>校验位</summary>
  public string Connections_Parity => Get("connections.parity");

  /// <summary>数据位</summary>
  public string Connections_DataBits => Get("connections.dataBits");

  /// <summary>停止位</summary>
  public string Connections_StopBits => Get("connections.stopBits");

  /// <summary>流控</summary>
  public string Connections_Handshake => Get("connections.handshake");

  /// <summary>管道名</summary>
  public string Connections_PipeName => Get("connections.pipeName");

  /// <summary>服务端机器</summary>
  public string Connections_ServerName => Get("connections.serverName");

  /// <summary>连接超时（毫秒）</summary>
  public string Connections_ConnectTimeout => Get("connections.connectTimeout");

  /// <summary>缓冲区（字节）</summary>
  public string Connections_BufferSize => Get("connections.bufferSize");

  /// <summary>套接字路径</summary>
  public string Connections_SocketPath => Get("connections.socketPath");

  /// <summary>绑定地址</summary>
  public string Connections_BindAddress => Get("connections.bindAddress");

  /// <summary>刷新</summary>
  public string Connections_RefreshPorts => Get("connections.refreshPorts");

  /// <summary>无</summary>
  public string Connections_ParityNone => Get("connections.parityNone");

  /// <summary>奇</summary>
  public string Connections_ParityOdd => Get("connections.parityOdd");

  /// <summary>偶</summary>
  public string Connections_ParityEven => Get("connections.parityEven");

  /// <summary>标记</summary>
  public string Connections_ParityMark => Get("connections.parityMark");

  /// <summary>空格</summary>
  public string Connections_ParitySpace => Get("connections.paritySpace");

  /// <summary>1</summary>
  public string Connections_StopOne => Get("connections.stopOne");

  /// <summary>1.5</summary>
  public string Connections_StopOnePointFive => Get("connections.stopOnePointFive");

  /// <summary>2</summary>
  public string Connections_StopTwo => Get("connections.stopTwo");

  /// <summary>无</summary>
  public string Connections_HandshakeNone => Get("connections.handshakeNone");

  /// <summary>XON/XOFF</summary>
  public string Connections_HandshakeXOnXOff => Get("connections.handshakeXOnXOff");

  /// <summary>RTS/CTS</summary>
  public string Connections_HandshakeRts => Get("connections.handshakeRts");

  /// <summary>RTS/CTS + XON/XOFF</summary>
  public string Connections_HandshakeRtsXOnXOff => Get("connections.handshakeRtsXOnXOff");

  /// <summary>名称不能为空。</summary>
  public string Connections_ErrNameRequired => Get("connections.errNameRequired");

  /// <summary>请先选择通道。</summary>
  public string Connections_ErrNoChannel => Get("connections.errNoChannel");

  /// <summary>主机必须是 IP 字面量。</summary>
  public string Connections_ErrHostNotIp => Get("connections.errHostNotIp");

  /// <summary>端口必须在 1 到 65535 之间。</summary>
  public string Connections_ErrPortRange => Get("connections.errPortRange");

  /// <summary>串口名不能为空。</summary>
  public string Connections_ErrPortNameRequired => Get("connections.errPortNameRequired");

  /// <summary>管道名不能为空。</summary>
  public string Connections_ErrPipeNameRequired => Get("connections.errPipeNameRequired");

  /// <summary>套接字路径不能为空。</summary>
  public string Connections_ErrSocketPathRequired => Get("connections.errSocketPathRequired");

  /// <summary>读/写超时必须大于 0。</summary>
  public string Connections_ErrTimeoutRange => Get("connections.errTimeoutRange");

  /// <summary>端点配置缺失。</summary>
  public string Connections_ErrNoEndpoint => Get("connections.errNoEndpoint");

  /// <summary>该协议的会话尚未实现。</summary>
  public string Connections_ErrUnsupportedProtocol => Get("connections.errUnsupportedProtocol");

  /// <summary>配置为只读，无法保存。</summary>
  public string Connections_ErrReadOnly => Get("connections.errReadOnly");

  /// <summary>端点角色</summary>
  public string Connections_EndpointRole => Get("connections.endpointRole");

  /// <summary>客户端</summary>
  public string Connections_EndpointClient => Get("connections.endpointClient");

  /// <summary>服务端</summary>
  public string Connections_EndpointServer => Get("connections.endpointServer");

  /// <summary>未选择通道</summary>
  public string Serial_NoChannel => Get("serial.noChannel");

  /// <summary>正在打开</summary>
  public string Serial_Opening => Get("serial.opening");

  /// <summary>通道故障</summary>
  public string Serial_Faulted => Get("serial.faulted");

  /// <summary>通道未就绪</summary>
  public string Serial_NotReady => Get("serial.notReady");

  /// <summary>HEX 内容非法</summary>
  public string Serial_InvalidHex => Get("serial.invalidHex");

  /// <summary>间隔需在 50–60000 毫秒之间</summary>
  public string Serial_InvalidInterval => Get("serial.invalidInterval");

  /// <summary>打开</summary>
  public string Serial_Open => Get("serial.open");

  /// <summary>关闭</summary>
  public string Serial_Close => Get("serial.close");

  /// <summary>发送</summary>
  public string Serial_Send => Get("serial.send");

  /// <summary>清空</summary>
  public string Serial_Clear => Get("serial.clear");

  /// <summary>循环</summary>
  public string Serial_Loop => Get("serial.loop");

  /// <summary>间隔(ms)</summary>
  public string Serial_Interval => Get("serial.interval");

  /// <summary>历史</summary>
  public string Serial_History => Get("serial.history");

  /// <summary>输入要发送的内容</summary>
  public string Serial_InputHint => Get("serial.inputHint");

  /// <summary>模式</summary>
  public string Serial_Mode => Get("serial.mode");

  /// <summary>编码</summary>
  public string Serial_Encoding => Get("serial.encoding");

  /// <summary>行尾</summary>
  public string Serial_LineEnding => Get("serial.lineEnding");

  /// <summary>就绪</summary>
  public string Common_Ready => Get("common.ready");

  /// <summary>已暂停</summary>
  public string Common_Paused => Get("common.paused");

  /// <summary>重试</summary>
  public string Common_Retry => Get("common.retry");

  /// <summary>加载中</summary>
  public string Common_Loading => Get("common.loading");

  /// <summary>暂无数据</summary>
  public string Common_Empty => Get("common.empty");

  /// <summary>打开 / 关闭</summary>
  public string Common_OpenClose => Get("common.openClose");

  /// <summary>搜索</summary>
  public string Common_Search => Get("common.search");

  /// <summary>启动</summary>
  public string Common_Start => Get("common.start");

  /// <summary>停止</summary>
  public string Common_Stop => Get("common.stop");

  /// <summary>已连接</summary>
  public string Status_Connected => Get("status.connected");

  /// <summary>未连接</summary>
  public string Status_Disconnected => Get("status.disconnected");

  /// <summary>通道</summary>
  public string Status_Channels => Get("status.channels");

  /// <summary>帧</summary>
  public string Status_Frames => Get("status.frames");

  /// <summary>丢弃</summary>
  public string Status_Dropped => Get("status.dropped");

  /// <summary>中</summary>
  public string Language_Zh => Get("language.zh");

  /// <summary>EN</summary>
  public string Language_En => Get("language.en");

  /// <summary>切换界面语言</summary>
  public string Language_Tip => Get("language.tip");

  /// <summary>亮色</summary>
  public string Theme_Light => Get("theme.light");

  /// <summary>暗色</summary>
  public string Theme_Dark => Get("theme.dark");

  /// <summary>跟随系统</summary>
  public string Theme_System => Get("theme.system");

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(App_Title),
    nameof(Nav_Connections),
    nameof(Nav_Serial),
    nameof(Nav_Modbus),
    nameof(Nav_Server),
    nameof(Nav_Bridge),
    nameof(Nav_Vserial),
    nameof(Nav_Frames),
    nameof(Nav_Collapse),
    nameof(Nav_Expand),
    nameof(Page_ConnectionsTitle),
    nameof(Page_ConnectionsSubtitle),
    nameof(Connections_Channels),
    nameof(Connections_Endpoint),
    nameof(Connections_NewChannel),
    nameof(Connections_Copy),
    nameof(Connections_Delete),
    nameof(Connections_CloseAll),
    nameof(Connections_DefaultName),
    nameof(Connections_CopySuffix),
    nameof(Connections_EmptyChannelsTitle),
    nameof(Connections_EmptyChannelsDescription),
    nameof(Connections_EmptySelectionTitle),
    nameof(Connections_EmptySelectionDescription),
    nameof(Connections_Name),
    nameof(Connections_Protocol),
    nameof(Connections_ClientKind),
    nameof(Connections_ServerKind),
    nameof(Connections_ReadTimeout),
    nameof(Connections_WriteTimeout),
    nameof(Connections_AutoOpen),
    nameof(Connections_AutoReconnect),
    nameof(Connections_Open),
    nameof(Connections_Close),
    nameof(Connections_Save),
    nameof(Connections_StateClosed),
    nameof(Connections_StateOpening),
    nameof(Connections_StateOpen),
    nameof(Connections_StateFaulted),
    nameof(Connections_ProtocolRaw),
    nameof(Connections_ProtocolRawServer),
    nameof(Connections_ProtocolModbusRtuMaster),
    nameof(Connections_ProtocolModbusTcpMaster),
    nameof(Connections_TransportSerial),
    nameof(Connections_TransportTcp),
    nameof(Connections_TransportUdp),
    nameof(Connections_TransportNamedPipe),
    nameof(Connections_TransportUds),
    nameof(Connections_ServerTcp),
    nameof(Connections_ServerUdp),
    nameof(Connections_Host),
    nameof(Connections_Port),
    nameof(Connections_PortName),
    nameof(Connections_BaudRate),
    nameof(Connections_Parity),
    nameof(Connections_DataBits),
    nameof(Connections_StopBits),
    nameof(Connections_Handshake),
    nameof(Connections_PipeName),
    nameof(Connections_ServerName),
    nameof(Connections_ConnectTimeout),
    nameof(Connections_BufferSize),
    nameof(Connections_SocketPath),
    nameof(Connections_BindAddress),
    nameof(Connections_RefreshPorts),
    nameof(Connections_ParityNone),
    nameof(Connections_ParityOdd),
    nameof(Connections_ParityEven),
    nameof(Connections_ParityMark),
    nameof(Connections_ParitySpace),
    nameof(Connections_StopOne),
    nameof(Connections_StopOnePointFive),
    nameof(Connections_StopTwo),
    nameof(Connections_HandshakeNone),
    nameof(Connections_HandshakeXOnXOff),
    nameof(Connections_HandshakeRts),
    nameof(Connections_HandshakeRtsXOnXOff),
    nameof(Connections_ErrNameRequired),
    nameof(Connections_ErrNoChannel),
    nameof(Connections_ErrHostNotIp),
    nameof(Connections_ErrPortRange),
    nameof(Connections_ErrPortNameRequired),
    nameof(Connections_ErrPipeNameRequired),
    nameof(Connections_ErrSocketPathRequired),
    nameof(Connections_ErrTimeoutRange),
    nameof(Connections_ErrNoEndpoint),
    nameof(Connections_ErrUnsupportedProtocol),
    nameof(Connections_ErrReadOnly),
    nameof(Connections_EndpointRole),
    nameof(Connections_EndpointClient),
    nameof(Connections_EndpointServer),
    nameof(Serial_NoChannel),
    nameof(Serial_Opening),
    nameof(Serial_Faulted),
    nameof(Serial_NotReady),
    nameof(Serial_InvalidHex),
    nameof(Serial_InvalidInterval),
    nameof(Serial_Open),
    nameof(Serial_Close),
    nameof(Serial_Send),
    nameof(Serial_Clear),
    nameof(Serial_Loop),
    nameof(Serial_Interval),
    nameof(Serial_History),
    nameof(Serial_InputHint),
    nameof(Serial_Mode),
    nameof(Serial_Encoding),
    nameof(Serial_LineEnding),
    nameof(Common_Ready),
    nameof(Common_Paused),
    nameof(Common_Retry),
    nameof(Common_Loading),
    nameof(Common_Empty),
    nameof(Common_OpenClose),
    nameof(Common_Search),
    nameof(Common_Start),
    nameof(Common_Stop),
    nameof(Status_Connected),
    nameof(Status_Disconnected),
    nameof(Status_Channels),
    nameof(Status_Frames),
    nameof(Status_Dropped),
    nameof(Language_Zh),
    nameof(Language_En),
    nameof(Language_Tip),
    nameof(Theme_Light),
    nameof(Theme_Dark),
    nameof(Theme_System),
  };
}
