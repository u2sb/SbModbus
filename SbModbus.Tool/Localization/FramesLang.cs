namespace SbModbus.Tool.Localization;

/// <summary>报文监视页文案：来自 <c>i18n/SbModbus.Tool/Frames.*.lang.json</c>。</summary>
public sealed class FramesLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static FramesLang Instance { get; } = new();

  private FramesLang()
    : base("Frames")
  {
  }

  /// <summary>报文监视</summary>
  public string Page_Title => Get("page.title");

  /// <summary>全部通道的收发报文</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>暂停</summary>
  public string Toolbar_Pause => Get("toolbar.pause");

  /// <summary>继续</summary>
  public string Toolbar_Resume => Get("toolbar.resume");

  /// <summary>清空</summary>
  public string Toolbar_Clear => Get("toolbar.clear");

  /// <summary>导出</summary>
  public string Toolbar_Export => Get("toolbar.export");

  /// <summary>打开导出目录</summary>
  public string Toolbar_OpenFolder => Get("toolbar.openFolder");

  /// <summary>性能自检</summary>
  public string Toolbar_SelfTest => Get("toolbar.selfTest");

  /// <summary>复制</summary>
  public string Toolbar_Copy => Get("toolbar.copy");

  /// <summary>复制选中帧（Ctrl+C）；焦点在输入框时不拦截。</summary>
  public string Toolbar_CopyHint => Get("toolbar.copyHint");

  /// <summary>实时</summary>
  public string Mode_Live => Get("mode.live");

  /// <summary>历史</summary>
  public string Mode_History => Get("mode.history");

  /// <summary>显示</summary>
  public string Display_Group => Get("display.group");

  /// <summary>HEX</summary>
  public string Display_Hex => Get("display.hex");

  /// <summary>文本</summary>
  public string Display_Text => Get("display.text");

  /// <summary>编码</summary>
  public string Display_Encoding => Get("display.encoding");

  /// <summary>文本显示与详情解码使用的字符编码。</summary>
  public string Display_EncodingHint => Get("display.encodingHint");

  /// <summary>连接</summary>
  public string History_Connection => Get("history.connection");

  /// <summary>全部连接</summary>
  public string History_All => Get("history.all");

  /// <summary>刷新</summary>
  public string History_Refresh => Get("history.refresh");

  /// <summary>清空</summary>
  public string History_Clear => Get("history.clear");

  /// <summary>正在读取历史…</summary>
  public string History_Loading => Get("history.loading");

  /// <summary>暂无历史报文</summary>
  public string History_EmptyTitle => Get("history.emptyTitle");

  /// <summary>选择连接后点「刷新」从帧日志读取；日志按连接分文件保存在 /Logs/Frames。</summary>
  public string History_Empty => Get("history.empty");

  /// <summary>未找到该连接的日志文件</summary>
  public string History_NoFiles => Get("history.noFiles");

  /// <summary>{rows} 条 · {files} 个文件</summary>
  public string History_Status => Get("history.status");

  /// <summary>History_Status 的占位符内插。</summary>
  public string FormatHistory_Status(params object?[] args)
    => Interpolate(Get("history.status"), args);

  /// <summary>跳过 {count} 行坏行</summary>
  public string History_Skipped => Get("history.skipped");

  /// <summary>History_Skipped 的占位符内插。</summary>
  public string FormatHistory_Skipped(params object?[] args)
    => Interpolate(Get("history.skipped"), args);

  /// <summary>读取失败：{message}</summary>
  public string History_ReadError => Get("history.readError");

  /// <summary>History_ReadError 的占位符内插。</summary>
  public string FormatHistory_ReadError(params object?[] args)
    => Interpolate(Get("history.readError"), args);

  /// <summary>暂无报文</summary>
  public string List_EmptyTitle => Get("list.emptyTitle");

  /// <summary>打开一个通道并收发数据后，这里会实时显示。</summary>
  public string List_Empty => Get("list.empty");

  /// <summary>帧详情</summary>
  public string Detail_Title => Get("detail.title");

  /// <summary>未选择帧</summary>
  public string Detail_EmptyTitle => Get("detail.emptyTitle");

  /// <summary>在左侧选择一帧，查看完整内容并复制。</summary>
  public string Detail_Empty => Get("detail.empty");

  /// <summary>帧信息</summary>
  public string Detail_Info => Get("detail.info");

  /// <summary>{time}  {channel}  {direction}  长度 {length} B</summary>
  public string Detail_InfoFormat => Get("detail.infoFormat");

  /// <summary>Detail_InfoFormat 的占位符内插。</summary>
  public string FormatDetail_InfoFormat(params object?[] args)
    => Interpolate(Get("detail.infoFormat"), args);

  /// <summary>十六进制</summary>
  public string Detail_Hex => Get("detail.hex");

  /// <summary>ASCII</summary>
  public string Detail_Ascii => Get("detail.ascii");

  /// <summary>编码解析</summary>
  public string Detail_Encodings => Get("detail.encodings");

  /// <summary>每种编码只解码前 1 KB，控制字符以转义或点显示。</summary>
  public string Detail_EncodingHint => Get("detail.encodingHint");

  /// <summary>复制</summary>
  public string Detail_CopyEncoding => Get("detail.copyEncoding");

  /// <summary>复制 HEX</summary>
  public string Detail_CopyHex => Get("detail.copyHex");

  /// <summary>复制 ASCII</summary>
  public string Detail_CopyAscii => Get("detail.copyAscii");

  /// <summary>整帧内容复制到剪贴板。</summary>
  public string Detail_CopyHint => Get("detail.copyHint");

  /// <summary>{time}  {channel}  {direction}  {length} B  {hex}</summary>
  public string Copy_Line => Get("copy.line");

  /// <summary>Copy_Line 的占位符内插。</summary>
  public string FormatCopy_Line(params object?[] args)
    => Interpolate(Get("copy.line"), args);

  /// <summary>请先在左侧选择一帧。</summary>
  public string Copy_NoSelection => Get("copy.noSelection");

  /// <summary>已复制到剪贴板。</summary>
  public string Copy_Done => Get("copy.done");

  /// <summary>复制失败：当前平台剪贴板不可用。</summary>
  public string Copy_Failed => Get("copy.failed");

  /// <summary>该帧的 payload 已被环形缓冲区覆盖，无法复制完整内容。</summary>
  public string Copy_Overwritten => Get("copy.overwritten");

  /// <summary>Modbus 解析</summary>
  public string Modbus_Title => Get("modbus.title");

  /// <summary>RTU</summary>
  public string Modbus_Rtu => Get("modbus.rtu");

  /// <summary>TCP</summary>
  public string Modbus_Tcp => Get("modbus.tcp");

  /// <summary>请求</summary>
  public string Modbus_Request => Get("modbus.request");

  /// <summary>响应</summary>
  public string Modbus_Response => Get("modbus.response");

  /// <summary>不是可识别的 Modbus 帧</summary>
  public string Modbus_Unknown => Get("modbus.unknown");

  /// <summary>CRC 正常</summary>
  public string Modbus_CrcOk => Get("modbus.crcOk");

  /// <summary>CRC 错误</summary>
  public string Modbus_CrcBad => Get("modbus.crcBad");

  /// <summary>异常响应</summary>
  public string Modbus_Exception => Get("modbus.exception");

  /// <summary>站号</summary>
  public string Modbus_Unit => Get("modbus.unit");

  /// <summary>FC01 读线圈</summary>
  public string Modbus_Fn01 => Get("modbus.fn01");

  /// <summary>FC02 读离散输入</summary>
  public string Modbus_Fn02 => Get("modbus.fn02");

  /// <summary>FC03 读保持寄存器</summary>
  public string Modbus_Fn03 => Get("modbus.fn03");

  /// <summary>FC04 读输入寄存器</summary>
  public string Modbus_Fn04 => Get("modbus.fn04");

  /// <summary>FC05 写单个线圈</summary>
  public string Modbus_Fn05 => Get("modbus.fn05");

  /// <summary>FC06 写单个寄存器</summary>
  public string Modbus_Fn06 => Get("modbus.fn06");

  /// <summary>FC15 写多个线圈</summary>
  public string Modbus_Fn0F => Get("modbus.fn0F");

  /// <summary>FC16 写多个寄存器</summary>
  public string Modbus_Fn10 => Get("modbus.fn10");

  /// <summary>其他功能码模板。</summary>
  public string Modbus_FnOther => Get("modbus.fnOther");

  /// <summary>其他功能码的占位符内插。</summary>
  /// <param name="args">功能码。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_FnOther(params object?[] args) => Interpolate(Get("modbus.fnOther"), args);

  /// <summary>解析摘要模板。</summary>
  public string Modbus_Summary => Get("modbus.summary");

  /// <summary>解析摘要的占位符内插。</summary>
  /// <param name="args">封装类型、请求或响应、功能名称。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_Summary(params object?[] args) => Interpolate(Get("modbus.summary"), args);

  /// <summary>地址与数量模板。</summary>
  public string Modbus_AddressDetail => Get("modbus.addressDetail");

  /// <summary>地址与数量的占位符内插。</summary>
  /// <param name="args">地址、数量。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_AddressDetail(params object?[] args) =>
    Interpolate(Get("modbus.addressDetail"), args);

  /// <summary>地址与写入值模板。</summary>
  public string Modbus_ValueDetail => Get("modbus.valueDetail");

  /// <summary>地址与写入值的占位符内插。</summary>
  /// <param name="args">地址、值。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_ValueDetail(params object?[] args) => Interpolate(Get("modbus.valueDetail"), args);

  /// <summary>数据字节数模板。</summary>
  public string Modbus_BytesDetail => Get("modbus.bytesDetail");

  /// <summary>数据字节数的占位符内插。</summary>
  /// <param name="args">字节数。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_BytesDetail(params object?[] args) => Interpolate(Get("modbus.bytesDetail"), args);

  /// <summary>TCP 事务与站号模板。</summary>
  public string Modbus_TransactionDetail => Get("modbus.transactionDetail");

  /// <summary>TCP 事务与站号的占位符内插。</summary>
  /// <param name="args">事务标识、站号。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_TransactionDetail(params object?[] args) =>
    Interpolate(Get("modbus.transactionDetail"), args);

  /// <summary>异常码模板。</summary>
  public string Modbus_ExceptionDetail => Get("modbus.exceptionDetail");

  /// <summary>异常码的占位符内插。</summary>
  /// <param name="args">异常码。</param>
  /// <returns>文本。</returns>
  public string FormatModbus_ExceptionDetail(params object?[] args) =>
    Interpolate(Get("modbus.exceptionDetail"), args);

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Toolbar_Pause),
    nameof(Toolbar_Resume),
    nameof(Toolbar_Clear),
    nameof(Toolbar_Export),
    nameof(Toolbar_OpenFolder),
    nameof(Toolbar_SelfTest),
    nameof(Toolbar_Copy),
    nameof(Toolbar_CopyHint),
    nameof(Mode_Live),
    nameof(Mode_History),
    nameof(Display_Group),
    nameof(Display_Hex),
    nameof(Display_Text),
    nameof(Display_Encoding),
    nameof(Display_EncodingHint),
    nameof(History_Connection),
    nameof(History_All),
    nameof(History_Refresh),
    nameof(History_Clear),
    nameof(History_Loading),
    nameof(History_EmptyTitle),
    nameof(History_Empty),
    nameof(History_NoFiles),
    nameof(History_Status),
    nameof(History_Skipped),
    nameof(History_ReadError),
    nameof(List_EmptyTitle),
    nameof(List_Empty),
    nameof(Detail_Title),
    nameof(Detail_EmptyTitle),
    nameof(Detail_Empty),
    nameof(Detail_Info),
    nameof(Detail_InfoFormat),
    nameof(Detail_Hex),
    nameof(Detail_Ascii),
    nameof(Detail_Encodings),
    nameof(Detail_EncodingHint),
    nameof(Detail_CopyEncoding),
    nameof(Detail_CopyHex),
    nameof(Detail_CopyAscii),
    nameof(Detail_CopyHint),
    nameof(Copy_Line),
    nameof(Copy_NoSelection),
    nameof(Copy_Done),
    nameof(Copy_Failed),
    nameof(Copy_Overwritten),
    nameof(Modbus_Title),
    nameof(Modbus_Rtu),
    nameof(Modbus_Tcp),
    nameof(Modbus_Request),
    nameof(Modbus_Response),
    nameof(Modbus_Unknown),
    nameof(Modbus_CrcOk),
    nameof(Modbus_CrcBad),
    nameof(Modbus_Exception),
    nameof(Modbus_Unit),
    nameof(Modbus_Fn01),
    nameof(Modbus_Fn02),
    nameof(Modbus_Fn03),
    nameof(Modbus_Fn04),
    nameof(Modbus_Fn05),
    nameof(Modbus_Fn06),
    nameof(Modbus_Fn0F),
    nameof(Modbus_Fn10),
    nameof(Modbus_FnOther),
    nameof(Modbus_Summary),
    nameof(Modbus_AddressDetail),
    nameof(Modbus_ValueDetail),
    nameof(Modbus_BytesDetail),
    nameof(Modbus_TransactionDetail),
    nameof(Modbus_ExceptionDetail),
  };
}
