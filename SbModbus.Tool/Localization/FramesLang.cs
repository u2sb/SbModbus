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
  };
}
