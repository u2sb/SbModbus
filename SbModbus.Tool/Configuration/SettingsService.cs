using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SbModbus.Tool.Bootstrap;
using Zio;

namespace SbModbus.Tool.Configuration;

/// <summary>配置的唯一读写者：加载、去抖保存、退出前排空。</summary>
/// <remarks>
///   宿主构建前就要读取配置，因此 <see cref="Load" /> 是静态入口，
///   日志在宿主就绪后经 <see cref="AttachLogger" /> 补上。
/// </remarks>
public sealed class SettingsService : IAsyncDisposable
{
  /// <summary>配置文件路径（ZIO 根内，随程序目录便携部署）。</summary>
  public static readonly UPath FilePath = new("/settings/app.json");

  private static readonly UPath DirectoryPath = new("/settings");

  private static readonly UPath OldFilePath = new("/settings/app.json.old");

  /// <summary>程序支持的 schema 版本；配置文件不符时丢弃重建。</summary>
  private const int CurrentVersion = 1;

  private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter() }
  };

  private readonly IFileSystem _fileSystem;

  private readonly SemaphoreSlim _saveGate = new(1, 1);

  private ILogger<SettingsService> _logger = NullLogger<SettingsService>.Instance;

  private CancellationTokenSource? _pendingSave;

  private bool _dirty;

  /// <summary>创建配置服务（测试注入文件系统，不得触达真实应用目录）。</summary>
  /// <param name="settings">配置根对象。</param>
  /// <param name="fileSystem">配置所在的文件系统。</param>
  internal SettingsService(AppSettings settings, IFileSystem fileSystem)
  {
    Settings = settings;
    _fileSystem = fileSystem;
  }

  /// <summary>当前配置。</summary>
  public AppSettings Settings { get; private set; }

  /// <summary>本次加载未命中已有文件（首次启动或旧文件改名重建），需要在宿主就绪后落盘。</summary>
  public bool NeedsInitialSave { get; private set; }

  /// <summary>保存成功；参数为触发变更的区块名（为空表示整体）。</summary>
  public event EventHandler? Saved;

  /// <summary>加载配置；文件缺失返回默认值，版本不符或损坏时把旧文件改名为 app.json.old 后用默认值重建。</summary>
  /// <returns>配置服务。</returns>
  public static SettingsService Load() => Load(SbZio.FileSystem);

  /// <summary>加载配置（测试注入文件系统）。</summary>
  /// <param name="fileSystem">配置所在的文件系统。</param>
  /// <returns>配置服务。</returns>
  internal static SettingsService Load(IFileSystem fileSystem)
  {
    var service = new SettingsService(new AppSettings(), fileSystem);
    service.Read();
    return service;
  }

  /// <summary>补上日志（宿主构建后调用）。</summary>
  /// <param name="logger">日志。</param>
  public void AttachLogger(ILogger<SettingsService> logger) => _logger = logger;

  /// <summary>标记配置已变更，延迟合并写盘。</summary>
  /// <param name="section">变更区块（用于事件通知，可为空）。</param>
  public void MarkDirty(string section = "")
  {
    _dirty = true;

    _pendingSave?.Cancel();
    _pendingSave?.Dispose();
    _pendingSave = new CancellationTokenSource();

    _ = SaveAfterDelayAsync(_pendingSave.Token);
  }

  /// <summary>立即写盘（退出前调用，跳过去抖）。</summary>
  /// <returns>写入任务。</returns>
  public async Task FlushAsync()
  {
    _pendingSave?.Cancel();
    await SaveAsync(true).ConfigureAwait(false);
  }

  /// <inheritdoc />
  public async ValueTask DisposeAsync()
  {
    await FlushAsync().ConfigureAwait(false);
    _pendingSave?.Dispose();
    _saveGate.Dispose();
  }

  /// <summary>读取配置文件；任何不兼容场景统一走默认值重建。</summary>
  private void Read()
  {
    if (!_fileSystem.FileExists(FilePath))
    {
      // 首次启动：默认值先用起来，宿主就绪后再落盘，避免在日志未就绪时写文件。
      UseDefaults();
      return;
    }

    AppSettings? loaded = null;
    int? fileVersion = null;
    try
    {
      using var stream = _fileSystem.OpenFile(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
      using var document = JsonDocument.Parse(stream);

      // 版本从原始 JSON 读取：属性缺失（旧文件）时不能依赖反序列化结果，否则鉴别不出来。
      if (document.RootElement.ValueKind == JsonValueKind.Object
          && document.RootElement.TryGetProperty("SchemaVersion", out var version)
          && version.ValueKind == JsonValueKind.Number)
      {
        fileVersion = version.GetInt32();
      }

      loaded = document.Deserialize<AppSettings>(JsonOptions);
    }
    catch (Exception ex) when (ex is JsonException or IOException)
    {
      Trace($"配置读取失败：{ex.Message}");
    }

    if (loaded is null || fileVersion != CurrentVersion)
    {
      // 新 schema 与旧文件不兼容：改名保留现场，用默认值重建（调试工具可接受）。
      Trace($"配置版本不符（期望 {CurrentVersion}，实际 {fileVersion?.ToString() ?? "缺失/无法解析"}），改名重建。");
      RenameOldFile();
      UseDefaults();
      return;
    }

    Settings = loaded;
    Normalize();
  }

  /// <summary>回退到默认值；落盘推迟到宿主就绪后（NeedsInitialSave）。</summary>
  private void UseDefaults()
  {
    Settings = new AppSettings();
    _dirty = true;
    NeedsInitialSave = true;
  }

  /// <summary>把旧配置文件改名为 app.json.old；已存在同名备份时先删除。</summary>
  private void RenameOldFile()
  {
    try
    {
      if (_fileSystem.FileExists(OldFilePath))
      {
        _fileSystem.DeleteFile(OldFilePath);
      }

      _fileSystem.MoveFile(FilePath, OldFilePath);
    }
    catch (Exception ex)
    {
      Trace($"旧配置改名失败：{ex.Message}");
    }
  }

  /// <summary>加载后兜底：范围超界的数值收紧，缺失的区块补默认值。</summary>
  private void Normalize()
  {
    var frames = Settings.Frames;
    frames.ArenaBytes = Math.Clamp(frames.ArenaBytes, 4 * 1024 * 1024, 512 * 1024 * 1024);
    frames.MaxFrameBytes = Math.Clamp(frames.MaxFrameBytes, 64, 64 * 1024);
    frames.MaxRows = Math.Clamp(frames.MaxRows, 100, 200_000);
    frames.UiRefreshHz = Math.Clamp(frames.UiRefreshHz, 5, 60);
    frames.RetentionDays = Math.Clamp(frames.RetentionDays, 0, 90);
    frames.FileMaxMB = Math.Clamp(frames.FileMaxMB, 8, 1024);

    Settings.Channels ??= [];
    Settings.BridgeEndpoints ??= [];
    Settings.Bridges ??= [];
    Settings.Pages ??= new PageOptions();
    Settings.Pages.Serial ??= new SerialPageOptions();
    Settings.Pages.Frames ??= new FramesPageOptions();
    Settings.Pages.Modbus ??= new ModbusPageOptions();
    Settings.Pages.ModbusServer ??= new ModbusServerPageOptions();
  }

  private async Task SaveAfterDelayAsync(CancellationToken ct)
  {
    try
    {
      await Task.Delay(SaveDelay, ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
      return;
    }

    await SaveAsync(false).ConfigureAwait(false);
  }

  private async Task SaveAsync(bool force)
  {
    if (!force && !_dirty)
    {
      return;
    }

    await _saveGate.WaitAsync().ConfigureAwait(false);
    try
    {
      if (!force && !_dirty)
      {
        return;
      }

      // 首次启动时目录还不存在，写文件前先建目录。
      _fileSystem.CreateDirectory(DirectoryPath);

      var json = JsonSerializer.Serialize(Settings, JsonOptions);
      using (var stream = _fileSystem.OpenFile(FilePath, FileMode.Create, FileAccess.Write))
      using (var writer = new StreamWriter(stream))
      {
        await writer.WriteAsync(json).ConfigureAwait(false);
      }

      _dirty = false;
      Saved?.Invoke(this, EventArgs.Empty);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "保存配置失败：{Path}", FilePath);
    }
    finally
    {
      _saveGate.Release();
    }
  }

  private static void Trace(string message) => System.Diagnostics.Trace.WriteLine($"[Settings] {message}");
}
