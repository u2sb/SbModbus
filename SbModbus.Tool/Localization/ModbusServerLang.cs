namespace SbModbus.Tool.Localization;

/// <summary>Modbus 服务端页文案：来自 <c>i18n/SbModbus.Tool/ModbusServer.*.lang.json</c>。</summary>
public sealed class ModbusServerLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static ModbusServerLang Instance { get; } = new();

  private ModbusServerLang()
    : base("ModbusServer")
  {
  }

  /// <summary>Modbus 服务端</summary>
  public string Page_Title => Get("page.title");

  /// <summary>从站模拟：RTU over 串口 / TCP 监听 / TCP 连接 / UDP</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>协议</summary>
  public string Protocol_Label => Get("protocol.label");

  /// <summary>RTU</summary>
  public string Protocol_Rtu => Get("protocol.rtu");

  /// <summary>TCP</summary>
  public string Protocol_Tcp => Get("protocol.tcp");

  /// <summary>传输方式</summary>
  public string Transport_Label => Get("transport.label");

  /// <summary>串口</summary>
  public string Transport_Serial => Get("transport.serial");

  /// <summary>TCP 监听</summary>
  public string Transport_TcpListener => Get("transport.tcpListener");

  /// <summary>TCP 连接</summary>
  public string Transport_TcpConnector => Get("transport.tcpConnector");

  /// <summary>UDP</summary>
  public string Transport_UdpListener => Get("transport.udpListener");

  /// <summary>串口</summary>
  public string Serial_PortName => Get("serial.portName");

  /// <summary>波特率</summary>
  public string Serial_BaudRate => Get("serial.baudRate");

  /// <summary>数据位</summary>
  public string Serial_DataBits => Get("serial.dataBits");

  /// <summary>校验位</summary>
  public string Serial_Parity => Get("serial.parity");

  /// <summary>停止位</summary>
  public string Serial_StopBits => Get("serial.stopBits");

  /// <summary>流控</summary>
  public string Serial_Handshake => Get("serial.handshake");

  /// <summary>刷新串口</summary>
  public string Serial_RefreshPorts => Get("serial.refreshPorts");

  /// <summary>本地地址</summary>
  public string Network_LocalAddress => Get("network.localAddress");

  /// <summary>本地端口</summary>
  public string Network_LocalPort => Get("network.localPort");

  /// <summary>目标地址</summary>
  public string Network_TargetAddress => Get("network.targetAddress");

  /// <summary>目标端口</summary>
  public string Network_TargetPort => Get("network.targetPort");

  /// <summary>站号</summary>
  public string Station_Label => Get("station.label");

  /// <summary>1,2,3</summary>
  public string Station_Placeholder => Get("station.placeholder");

  /// <summary>多个站号用英文逗号分隔</summary>
  public string Station_Hint => Get("station.hint");

  /// <summary>启动</summary>
  public string Action_Start => Get("action.start");

  /// <summary>停止</summary>
  public string Action_Stop => Get("action.stop");

  /// <summary>清空</summary>
  public string Action_Clear => Get("action.clear");

  /// <summary>数据区绑定</summary>
  public string Binding_Group => Get("binding.group");

  /// <summary>添加绑定</summary>
  public string Binding_Add => Get("binding.add");

  /// <summary>删除</summary>
  public string Binding_Delete => Get("binding.delete");

  /// <summary>区域</summary>
  public string Binding_Area => Get("binding.area");

  /// <summary>线圈</summary>
  public string Binding_AreaCoil => Get("binding.areaCoil");

  /// <summary>离散输入</summary>
  public string Binding_AreaDiscreteInput => Get("binding.areaDiscreteInput");

  /// <summary>保持寄存器</summary>
  public string Binding_AreaHoldingRegister => Get("binding.areaHoldingRegister");

  /// <summary>输入寄存器</summary>
  public string Binding_AreaInputRegister => Get("binding.areaInputRegister");

  /// <summary>地址</summary>
  public string Binding_Address => Get("binding.address");

  /// <summary>十进制</summary>
  public string Binding_Dec => Get("binding.dec");

  /// <summary>十六进制</summary>
  public string Binding_Hex => Get("binding.hex");

  /// <summary>值类型</summary>
  public string Binding_ValueType => Get("binding.valueType");

  /// <summary>字节序</summary>
  public string Binding_ByteOrder => Get("binding.byteOrder");

  /// <summary>预置值</summary>
  public string Binding_Preset => Get("binding.preset");

  /// <summary>写入回显</summary>
  public string Binding_Echo => Get("binding.echo");

  /// <summary>绑定应用失败：{message}</summary>
  public string Binding_ApplyFailed => Get("binding.applyFailed");

  /// <summary>Binding_ApplyFailed 的占位符内插。</summary>
  public string FormatBinding_ApplyFailed(params object?[] args)
    => Interpolate(Get("binding.applyFailed"), args);

  /// <summary>状态</summary>
  public string Status_Group => Get("status.group");

  /// <summary>运行中</summary>
  public string Status_Running => Get("status.running");

  /// <summary>已停止</summary>
  public string Status_Stopped => Get("status.stopped");

  /// <summary>会话数</summary>
  public string Status_Sessions => Get("status.sessions");

  /// <summary>监听：{endpoint}</summary>
  public string Status_Listening => Get("status.listening");

  /// <summary>Status_Listening 的占位符内插。</summary>
  public string FormatStatus_Listening(params object?[] args)
    => Interpolate(Get("status.listening"), args);

  /// <summary>启动失败：{message}</summary>
  public string Status_StartFailed => Get("status.startFailed");

  /// <summary>Status_StartFailed 的占位符内插。</summary>
  public string FormatStatus_StartFailed(params object?[] args)
    => Interpolate(Get("status.startFailed"), args);

  /// <summary>本地地址无效：{address}</summary>
  public string Status_InvalidLocalAddress => Get("status.invalidLocalAddress");

  /// <summary>Status_InvalidLocalAddress 的占位符内插。</summary>
  public string FormatStatus_InvalidLocalAddress(params object?[] args)
    => Interpolate(Get("status.invalidLocalAddress"), args);

  /// <summary>目标地址无效：{address}</summary>
  public string Status_InvalidTargetAddress => Get("status.invalidTargetAddress");

  /// <summary>Status_InvalidTargetAddress 的占位符内插。</summary>
  public string FormatStatus_InvalidTargetAddress(params object?[] args)
    => Interpolate(Get("status.invalidTargetAddress"), args);

  /// <summary>会话接入：{endpoint}</summary>
  public string Status_SessionConnected => Get("status.sessionConnected");

  /// <summary>Status_SessionConnected 的占位符内插。</summary>
  public string FormatStatus_SessionConnected(params object?[] args)
    => Interpolate(Get("status.sessionConnected"), args);

  /// <summary>会话断开：{endpoint}</summary>
  public string Status_SessionDisconnected => Get("status.sessionDisconnected");

  /// <summary>Status_SessionDisconnected 的占位符内插。</summary>
  public string FormatStatus_SessionDisconnected(params object?[] args)
    => Interpolate(Get("status.sessionDisconnected"), args);

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Protocol_Label),
    nameof(Protocol_Rtu),
    nameof(Protocol_Tcp),
    nameof(Transport_Label),
    nameof(Transport_Serial),
    nameof(Transport_TcpListener),
    nameof(Transport_TcpConnector),
    nameof(Transport_UdpListener),
    nameof(Serial_PortName),
    nameof(Serial_BaudRate),
    nameof(Serial_DataBits),
    nameof(Serial_Parity),
    nameof(Serial_StopBits),
    nameof(Serial_Handshake),
    nameof(Serial_RefreshPorts),
    nameof(Network_LocalAddress),
    nameof(Network_LocalPort),
    nameof(Network_TargetAddress),
    nameof(Network_TargetPort),
    nameof(Station_Label),
    nameof(Station_Placeholder),
    nameof(Station_Hint),
    nameof(Action_Start),
    nameof(Action_Stop),
    nameof(Action_Clear),
    nameof(Binding_Group),
    nameof(Binding_Add),
    nameof(Binding_Delete),
    nameof(Binding_Area),
    nameof(Binding_AreaCoil),
    nameof(Binding_AreaDiscreteInput),
    nameof(Binding_AreaHoldingRegister),
    nameof(Binding_AreaInputRegister),
    nameof(Binding_Address),
    nameof(Binding_Dec),
    nameof(Binding_Hex),
    nameof(Binding_ValueType),
    nameof(Binding_ByteOrder),
    nameof(Binding_Preset),
    nameof(Binding_Echo),
    nameof(Binding_ApplyFailed),
    nameof(Status_Group),
    nameof(Status_Running),
    nameof(Status_Stopped),
    nameof(Status_Sessions),
    nameof(Status_Listening),
    nameof(Status_StartFailed),
    nameof(Status_InvalidLocalAddress),
    nameof(Status_InvalidTargetAddress),
    nameof(Status_SessionConnected),
    nameof(Status_SessionDisconnected),
  };
}
