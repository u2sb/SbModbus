namespace SbModbus.Tool.Localization;

/// <summary>Modbus 客户端页文案：来自 <c>i18n/SbModbus.Tool/Modbus.*.lang.json</c>。</summary>
public sealed class ModbusLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static ModbusLang Instance { get; } = new();

  private ModbusLang()
    : base("Modbus")
  {
  }

  /// <summary>Modbus</summary>
  public string Page_Title => Get("page.title");

  /// <summary>主站读写、寄存器解码与事务追溯</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>站号：从站地址 1–247，线圈块与寄存器块共用；线圈块：FC01/02 读、FC05 单写、FC15 批写；寄存器块：FC03/04 读、FC06/16 写；程序：按步骤循环执行。</summary>
  public string Guide => Get("guide");

  /// <summary>读写</summary>
  public string Tab_ReadWrite => Get("tab.readWrite");

  /// <summary>连接与站号</summary>
  public string Group_Connection => Get("group.connection");

  /// <summary>寄存器读写</summary>
  public string Group_RegisterRequest => Get("group.registerRequest");

  /// <summary>读写参数</summary>
  public string Group_Request => Get("group.request");

  /// <summary>寄存器表</summary>
  public string Group_Registers => Get("group.registers");

  /// <summary>事务</summary>
  public string Group_Transactions => Get("group.transactions");

  /// <summary>解码</summary>
  public string Group_Decode => Get("group.decode");

  /// <summary>通道</summary>
  public string Label_Channel => Get("label.channel");

  /// <summary>站号</summary>
  public string Label_Station => Get("label.station");

  /// <summary>功能码</summary>
  public string Label_Function => Get("label.function");

  /// <summary>地址</summary>
  public string Label_Address => Get("label.address");

  /// <summary>数量</summary>
  public string Label_Quantity => Get("label.quantity");

  /// <summary>值</summary>
  public string Label_Value => Get("label.value");

  /// <summary>批量值</summary>
  public string Label_Values => Get("label.values");

  /// <summary>轮询间隔</summary>
  public string Label_PollInterval => Get("label.pollInterval");

  /// <summary>超时</summary>
  public string Label_Timeout => Get("label.timeout");

  /// <summary>写入</summary>
  public string Label_WriteGroup => Get("label.writeGroup");

  /// <summary>帧类型</summary>
  public string Label_RtuFraming => Get("label.rtuFraming");

  /// <summary>RTU 帧</summary>
  public string Label_FrameRtu => Get("label.frameRtu");

  /// <summary>Modbus TCP</summary>
  public string Label_FrameTcp => Get("label.frameTcp");

  /// <summary>串口服务器透传时勾选：网络端点也使用 Modbus RTU 帧，而不是 Modbus TCP（MBAP）。</summary>
  public string Tip_RtuFraming => Get("tip.rtuFraming");

  /// <summary>复制全部解码结果</summary>
  public string Tip_CopyDecode => Get("tip.copyDecode");

  /// <summary>复制详情解码结果</summary>
  public string Tip_CopyDetailDecode => Get("tip.copyDetailDecode");

  /// <summary>复制请求帧</summary>
  public string Tip_CopyRequestFrame => Get("tip.copyRequestFrame");

  /// <summary>复制响应帧</summary>
  public string Tip_CopyResponseFrame => Get("tip.copyResponseFrame");

  /// <summary>复制该值</summary>
  public string Tip_CopyValue => Get("tip.copyValue");

  /// <summary>复制</summary>
  public string Action_Copy => Get("action.copy");

  /// <summary>读取</summary>
  public string Action_Read => Get("action.read");

  /// <summary>写入 FC06</summary>
  public string Action_Write => Get("action.write");

  /// <summary>写多个 FC16</summary>
  public string Action_WriteValues => Get("action.writeValues");

  /// <summary>开始轮询</summary>
  public string Action_StartPoll => Get("action.startPoll");

  /// <summary>停止轮询</summary>
  public string Action_StopPoll => Get("action.stopPoll");

  /// <summary>打开</summary>
  public string Action_Open => Get("action.open");

  /// <summary>关闭</summary>
  public string Action_Close => Get("action.close");

  /// <summary>刷新通道</summary>
  public string Action_Refresh => Get("action.refresh");

  /// <summary>清空</summary>
  public string Action_ClearTransactions => Get("action.clearTransactions");

  /// <summary>关闭</summary>
  public string Action_CloseDetail => Get("action.closeDetail");

  /// <summary>已复制</summary>
  public string Hint_Copied => Get("hint.copied");

  /// <summary>复制失败</summary>
  public string Hint_CopyFailed => Get("hint.copyFailed");

  /// <summary>循环间隔需在 100–60000 毫秒之间。</summary>
  public string Program_ErrInterval => Get("program.errInterval");

  /// <summary>第 {index} 步：{message}</summary>
  public string Program_StepError => Get("program.stepError");

  /// <summary>Program_StepError 的占位符内插。</summary>
  public string FormatProgram_StepError(params object?[] args)
    => Interpolate(Get("program.stepError"), args);

  /// <summary>程序名不能为空。</summary>
  public string Program_ErrName => Get("program.errName");

  /// <summary>已存在同名程序。</summary>
  public string Program_ErrNameExists => Get("program.errNameExists");

  /// <summary>无法读取程序文件。</summary>
  public string Program_ErrLoad => Get("program.errLoad");

  /// <summary>程序文件版本 {version} 高于当前支持的 {supported}。</summary>
  public string Program_ErrVersion => Get("program.errVersion");

  /// <summary>Program_ErrVersion 的占位符内插。</summary>
  public string FormatProgram_ErrVersion(params object?[] args)
    => Interpolate(Get("program.errVersion"), args);

  /// <summary>站号需在 1–247 之间。</summary>
  public string Step_ErrUnit => Get("step.errUnit");

  /// <summary>地址需在 0–65535 之间。</summary>
  public string Step_ErrAddress => Get("step.errAddress");

  /// <summary>数量不合法。</summary>
  public string Step_ErrQuantity => Get("step.errQuantity");

  /// <summary>写入值列表不能为空或超出上限。</summary>
  public string Step_ErrValues => Get("step.errValues");

  /// <summary>休眠时长需在 0–86400000 毫秒之间。</summary>
  public string Step_ErrSleep => Get("step.errSleep");

  /// <summary>未打开</summary>
  public string State_Closed => Get("state.closed");

  /// <summary>正在打开</summary>
  public string State_Opening => Get("state.opening");

  /// <summary>已打开</summary>
  public string State_Open => Get("state.open");

  /// <summary>故障</summary>
  public string State_Faulted => Get("state.faulted");

  /// <summary>读线圈</summary>
  public string Function_ReadCoils => Get("function.readCoils");

  /// <summary>读离散输入</summary>
  public string Function_ReadDiscreteInputs => Get("function.readDiscreteInputs");

  /// <summary>读保持寄存器</summary>
  public string Function_ReadHoldingRegisters => Get("function.readHoldingRegisters");

  /// <summary>读输入寄存器</summary>
  public string Function_ReadInputRegisters => Get("function.readInputRegisters");

  /// <summary>位</summary>
  public string Register_Bits => Get("register.bits");

  /// <summary>还没有寄存器数据：设置地址与数量后点读取。</summary>
  public string Register_Empty => Get("register.empty");

  /// <summary>Bit（低字节）</summary>
  public string Decode_Bit => Get("decode.bit");

  /// <summary>位序</summary>
  public string Decode_BitOrder => Get("decode.bitOrder");

  /// <summary>bit7 … bit0</summary>
  public string Decode_BitOrderHint => Get("decode.bitOrderHint");

  /// <summary>在寄存器表选中一行即可查看解码。</summary>
  public string Decode_Empty => Get("decode.empty");

  /// <summary>字节序</summary>
  public string Decode_ByteOrder => Get("decode.byteOrder");

  /// <summary>还没有事务记录。</summary>
  public string Transaction_Empty => Get("transaction.empty");

  /// <summary>成功</summary>
  public string Transaction_Ok => Get("transaction.ok");

  /// <summary>失败</summary>
  public string Transaction_Failed => Get("transaction.failed");

  /// <summary>FC{code} · 站号 {station} · {address} × {count}</summary>
  public string Transaction_Summary => Get("transaction.summary");

  /// <summary>Transaction_Summary 的占位符内插。</summary>
  public string FormatTransaction_Summary(params object?[] args)
    => Interpolate(Get("transaction.summary"), args);

  /// <summary>事务详情</summary>
  public string Transaction_DetailTitle => Get("transaction.detailTitle");

  /// <summary>FC{code} · 站号 {station} · 地址 {address} · 数量 {count}</summary>
  public string Transaction_DetailMeta => Get("transaction.detailMeta");

  /// <summary>Transaction_DetailMeta 的占位符内插。</summary>
  public string FormatTransaction_DetailMeta(params object?[] args)
    => Interpolate(Get("transaction.detailMeta"), args);

  /// <summary>发送时间</summary>
  public string Transaction_SendTime => Get("transaction.sendTime");

  /// <summary>接收时间</summary>
  public string Transaction_ReceiveTime => Get("transaction.receiveTime");

  /// <summary>耗时</summary>
  public string Transaction_Elapsed => Get("transaction.elapsed");

  /// <summary>收发帧由请求参数与响应值重建，不是链路原始抓包。</summary>
  public string Transaction_Rebuilt => Get("transaction.rebuilt");

  /// <summary>请求帧（重建）</summary>
  public string Transaction_RequestFrame => Get("transaction.requestFrame");

  /// <summary>响应帧（重建）</summary>
  public string Transaction_ResponseFrame => Get("transaction.responseFrame");

  /// <summary>请求失败，没有可重建的响应帧。</summary>
  public string Transaction_NoResponse => Get("transaction.noResponse");

  /// <summary>寄存器地址 → 值</summary>
  public string Transaction_Mapping => Get("transaction.mapping");

  /// <summary>站号、地址、数量或值不合法。</summary>
  public string Error_InvalidInput => Get("error.invalidInput");

  /// <summary>请先选择通道。</summary>
  public string Error_NoChannel => Get("error.noChannel");

  /// <summary>通道未打开。</summary>
  public string Error_NotReady => Get("error.notReady");

  /// <summary>轮询间隔需在 100–60000 毫秒之间。</summary>
  public string Error_InvalidInterval => Get("error.invalidInterval");

  /// <summary>请求超时需在 1–60000 毫秒之间。</summary>
  public string Error_InvalidTimeout => Get("error.invalidTimeout");

  /// <summary>批量值不能为空或格式非法。</summary>
  public string Error_EmptyValues => Get("error.emptyValues");

  /// <summary>请求失败：{message}</summary>
  public string Error_RequestFailed => Get("error.requestFailed");

  /// <summary>Error_RequestFailed 的占位符内插。</summary>
  public string FormatError_RequestFailed(params object?[] args)
    => Interpolate(Get("error.requestFailed"), args);

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Guide),
    nameof(Tab_ReadWrite),
    nameof(Group_Connection),
    nameof(Group_RegisterRequest),
    nameof(Group_Request),
    nameof(Group_Registers),
    nameof(Group_Transactions),
    nameof(Group_Decode),
    nameof(Label_Channel),
    nameof(Label_Station),
    nameof(Label_Function),
    nameof(Label_Address),
    nameof(Label_Quantity),
    nameof(Label_Value),
    nameof(Label_Values),
    nameof(Label_PollInterval),
    nameof(Label_Timeout),
    nameof(Label_WriteGroup),
    nameof(Label_RtuFraming),
    nameof(Label_FrameRtu),
    nameof(Label_FrameTcp),
    nameof(Tip_RtuFraming),
    nameof(Tip_CopyDecode),
    nameof(Tip_CopyDetailDecode),
    nameof(Tip_CopyRequestFrame),
    nameof(Tip_CopyResponseFrame),
    nameof(Tip_CopyValue),
    nameof(Action_Copy),
    nameof(Action_Read),
    nameof(Action_Write),
    nameof(Action_WriteValues),
    nameof(Action_StartPoll),
    nameof(Action_StopPoll),
    nameof(Action_Open),
    nameof(Action_Close),
    nameof(Action_Refresh),
    nameof(Action_ClearTransactions),
    nameof(Action_CloseDetail),
    nameof(Hint_Copied),
    nameof(Hint_CopyFailed),
    nameof(Program_ErrInterval),
    nameof(Program_StepError),
    nameof(Program_ErrName),
    nameof(Program_ErrNameExists),
    nameof(Program_ErrLoad),
    nameof(Program_ErrVersion),
    nameof(Step_ErrUnit),
    nameof(Step_ErrAddress),
    nameof(Step_ErrQuantity),
    nameof(Step_ErrValues),
    nameof(Step_ErrSleep),
    nameof(State_Closed),
    nameof(State_Opening),
    nameof(State_Open),
    nameof(State_Faulted),
    nameof(Function_ReadCoils),
    nameof(Function_ReadDiscreteInputs),
    nameof(Function_ReadHoldingRegisters),
    nameof(Function_ReadInputRegisters),
    nameof(Register_Bits),
    nameof(Register_Empty),
    nameof(Decode_Bit),
    nameof(Decode_BitOrder),
    nameof(Decode_BitOrderHint),
    nameof(Decode_Empty),
    nameof(Decode_ByteOrder),
    nameof(Transaction_Empty),
    nameof(Transaction_Ok),
    nameof(Transaction_Failed),
    nameof(Transaction_Summary),
    nameof(Transaction_DetailTitle),
    nameof(Transaction_DetailMeta),
    nameof(Transaction_SendTime),
    nameof(Transaction_ReceiveTime),
    nameof(Transaction_Elapsed),
    nameof(Transaction_Rebuilt),
    nameof(Transaction_RequestFrame),
    nameof(Transaction_ResponseFrame),
    nameof(Transaction_NoResponse),
    nameof(Transaction_Mapping),
    nameof(Error_InvalidInput),
    nameof(Error_NoChannel),
    nameof(Error_NotReady),
    nameof(Error_InvalidInterval),
    nameof(Error_InvalidTimeout),
    nameof(Error_EmptyValues),
    nameof(Error_RequestFailed),
  };
}
