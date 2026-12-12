namespace SbModbus.Tool.Localization;

/// <summary>串口助手页面文案：来自 <c>i18n/SbModbus.Tool/Serial.*.lang.json</c>。</summary>
public sealed class SerialLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static SerialLang Instance { get; } = new();

  private SerialLang()
    : base("Serial")
  {
  }

  /// <summary>串口助手</summary>
  public string Page_Title => Get("page.title");

  /// <summary>原始字节收发</summary>
  public string Page_Subtitle => Get("page.subtitle");

  /// <summary>通道</summary>
  public string Header_Channel => Get("header.channel");

  /// <summary>选择要打开的通道</summary>
  public string Header_ChannelPlaceholder => Get("header.channelPlaceholder");

  /// <summary>刷新通道列表</summary>
  public string Header_Refresh => Get("header.refresh");

  /// <summary>暂无报文</summary>
  public string Header_FramesEmptyTitle => Get("header.framesEmptyTitle");

  /// <summary>打开通道并收发数据后，这里会实时显示。</summary>
  public string Header_FramesEmpty => Get("header.framesEmpty");

  /// <summary>还没有可用通道</summary>
  public string Empty_Title => Get("empty.title");

  /// <summary>先在「连接」页新建一个原始字节通道，回到这里即可收发数据。</summary>
  public string Empty_Description => Get("empty.description");

  /// <summary>服务端会话</summary>
  public string Session_Group => Get("session.group");

  /// <summary>广播到全部会话</summary>
  public string Session_Broadcast => Get("session.broadcast");

  /// <summary>仅服务端通道有会话时可用。</summary>
  public string Session_Hint => Get("session.hint");

  /// <summary>显示</summary>
  public string Display_Group => Get("display.group");

  /// <summary>HEX</summary>
  public string Display_Hex => Get("display.hex");

  /// <summary>文本</summary>
  public string Display_Text => Get("display.text");

  /// <summary>编码</summary>
  public string Display_Encoding => Get("display.encoding");

  /// <summary>文本显示使用的字符编码。</summary>
  public string Display_EncodingHint => Get("display.encodingHint");

  /// <summary>发送内容</summary>
  public string Send_Group => Get("send.group");

  /// <summary>内容</summary>
  public string Send_Label => Get("send.label");

  /// <summary>HEX 模式支持空格、逗号、冒号与 0x 前缀；Text 模式按所选编码发送。</summary>
  public string Send_Hint => Get("send.hint");

  /// <summary>发送</summary>
  public string Send_Action => Get("send.action");

  /// <summary>清空</summary>
  public string Send_Clear => Get("send.clear");

  /// <summary>清空接收</summary>
  public string Send_ClearReceived => Get("send.clearReceived");

  /// <summary>最近发送</summary>
  public string Send_History => Get("send.history");

  /// <summary>选择一条历史记录即可回填到输入框。</summary>
  public string Send_HistoryHint => Get("send.historyHint");

  /// <summary>通道未就绪</summary>
  public string Send_NotReady => Get("send.notReady");

  /// <summary>HEX 内容非法</summary>
  public string Send_InvalidHex => Get("send.invalidHex");

  /// <summary>编码与行尾</summary>
  public string Encoding_Group => Get("encoding.group");

  /// <summary>模式</summary>
  public string Encoding_Mode => Get("encoding.mode");

  /// <summary>HEX 按十六进制解析输入，Text 按字符编码发送。</summary>
  public string Encoding_ModeHint => Get("encoding.modeHint");

  /// <summary>编码</summary>
  public string Encoding_Charset => Get("encoding.charset");

  /// <summary>Text 模式使用的字符编码。</summary>
  public string Encoding_CharsetHint => Get("encoding.charsetHint");

  /// <summary>行尾</summary>
  public string Encoding_LineEnding => Get("encoding.lineEnding");

  /// <summary>仅 Text 模式在末尾追加的换行符。</summary>
  public string Encoding_LineEndingHint => Get("encoding.lineEndingHint");

  /// <summary>循环发送</summary>
  public string Loop_Group => Get("loop.group");

  /// <summary>间隔（毫秒）</summary>
  public string Loop_Interval => Get("loop.interval");

  /// <summary>取值范围 50 到 60000 毫秒。</summary>
  public string Loop_IntervalHint => Get("loop.intervalHint");

  /// <summary>开始循环</summary>
  public string Loop_Start => Get("loop.start");

  /// <summary>停止循环</summary>
  public string Loop_Stop => Get("loop.stop");

  /// <summary>循环发送中</summary>
  public string Loop_Running => Get("loop.running");

  /// <summary>未循环</summary>
  public string Loop_Idle => Get("loop.idle");

  /// <summary>快捷片段</summary>
  public string Snippets_Group => Get("snippets.group");

  /// <summary>还没有片段。把常用报文保存下来，之后一键发送。</summary>
  public string Snippets_Empty => Get("snippets.empty");

  /// <summary>发送</summary>
  public string Snippets_Send => Get("snippets.send");

  /// <summary>删除</summary>
  public string Snippets_Delete => Get("snippets.delete");

  /// <summary>片段名称</summary>
  public string Snippets_Name => Get("snippets.name");

  /// <summary>留空时自动取内容的前 16 个字符。</summary>
  public string Snippets_NameHint => Get("snippets.nameHint");

  /// <summary>例如：读取状态</summary>
  public string Snippets_NamePlaceholder => Get("snippets.namePlaceholder");

  /// <summary>保存当前内容</summary>
  public string Snippets_Save => Get("snippets.save");

  /// <summary>把「发送内容」里的文本保存为片段。</summary>
  public string Snippets_SaveHint => Get("snippets.saveHint");

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Page_Title),
    nameof(Page_Subtitle),
    nameof(Header_Channel),
    nameof(Header_ChannelPlaceholder),
    nameof(Header_Refresh),
    nameof(Header_FramesEmptyTitle),
    nameof(Header_FramesEmpty),
    nameof(Empty_Title),
    nameof(Empty_Description),
    nameof(Session_Group),
    nameof(Session_Broadcast),
    nameof(Session_Hint),
    nameof(Display_Group),
    nameof(Display_Hex),
    nameof(Display_Text),
    nameof(Display_Encoding),
    nameof(Display_EncodingHint),
    nameof(Send_Group),
    nameof(Send_Label),
    nameof(Send_Hint),
    nameof(Send_Action),
    nameof(Send_Clear),
    nameof(Send_ClearReceived),
    nameof(Send_History),
    nameof(Send_HistoryHint),
    nameof(Send_NotReady),
    nameof(Send_InvalidHex),
    nameof(Encoding_Group),
    nameof(Encoding_Mode),
    nameof(Encoding_ModeHint),
    nameof(Encoding_Charset),
    nameof(Encoding_CharsetHint),
    nameof(Encoding_LineEnding),
    nameof(Encoding_LineEndingHint),
    nameof(Loop_Group),
    nameof(Loop_Interval),
    nameof(Loop_IntervalHint),
    nameof(Loop_Start),
    nameof(Loop_Stop),
    nameof(Loop_Running),
    nameof(Loop_Idle),
    nameof(Snippets_Group),
    nameof(Snippets_Empty),
    nameof(Snippets_Send),
    nameof(Snippets_Delete),
    nameof(Snippets_Name),
    nameof(Snippets_NameHint),
    nameof(Snippets_NamePlaceholder),
    nameof(Snippets_Save),
    nameof(Snippets_SaveHint),
  };
}
