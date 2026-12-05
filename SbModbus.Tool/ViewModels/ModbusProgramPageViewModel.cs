using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Sb.Extensions.System;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Tool.Infrastructure;

namespace SbModbus.Tool.ViewModels;

/// <summary>编程步骤类型。</summary>
public enum ProgramStepType
{
  Delay,
  ReadCoils,
  ReadDiscreteInputs,
  ReadHoldingRegisters,
  ReadInputRegisters,
  WriteSingleCoil,
  WriteSingleRegister,
  WriteMultipleCoils,
  WriteMultipleRegisters
}

/// <summary>编程步骤。</summary>
public partial class ProgramStep : ObservableObject
{
  [ObservableProperty]
  public partial ProgramStepType Type { get; set; } = ProgramStepType.ReadHoldingRegisters;

  [ObservableProperty]
  public partial ushort Address { get; set; }

  [ObservableProperty]
  public partial ushort Quantity { get; set; } = 1;

  /// <summary>写入值：单值，或多个值用逗号分隔。</summary>
  [ObservableProperty]
  public partial string Value { get; set; } = "0";

  [ObservableProperty]
  public partial int DelayMs { get; set; } = 100;

  partial void OnTypeChanged(ProgramStepType value) => OnPropertyChanged(nameof(Summary));

  partial void OnAddressChanged(ushort value) => OnPropertyChanged(nameof(Summary));

  partial void OnQuantityChanged(ushort value) => OnPropertyChanged(nameof(Summary));

  partial void OnValueChanged(string value) => OnPropertyChanged(nameof(Summary));

  partial void OnDelayMsChanged(int value) => OnPropertyChanged(nameof(Summary));

  [JsonIgnore]
  public string Summary => Type switch
  {
    ProgramStepType.Delay => $"休眠 {DelayMs} ms",
    ProgramStepType.ReadCoils or ProgramStepType.ReadDiscreteInputs => $"{Type} 地址 {Address} 数量 {Quantity}",
    ProgramStepType.ReadHoldingRegisters or ProgramStepType.ReadInputRegisters => $"{Type} 地址 {Address} 数量 {Quantity}",
    ProgramStepType.WriteSingleCoil => $"{Type} 地址 {Address} 值 {Value}",
    ProgramStepType.WriteSingleRegister => $"{Type} 地址 {Address} 值 {Value}",
    ProgramStepType.WriteMultipleCoils or ProgramStepType.WriteMultipleRegisters => $"{Type} 地址 {Address} 值 {Value}",
    _ => Type.ToString()
  };
}

/// <summary>程序文档。</summary>
public sealed class ProgramDocument
{
  public string Name { get; set; } = "新程序";

  public int IntervalMs { get; set; } = 1000;

  public byte StationId { get; set; } = 1;

  public bool StopOnError { get; set; } = true;

  public List<ProgramStep> Steps { get; set; } = [];
}

/// <summary>程序库：程序文件的读写。</summary>
public static class ProgramStore
{
  private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

  public static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "programs");

  public static IEnumerable<string> List()
  {
    if (!Directory.Exists(DirectoryPath))
    {
      return [];
    }

    return Directory.GetFiles(DirectoryPath, "*.json")
      .Select(Path.GetFileNameWithoutExtension)
      .Where(n => !string.IsNullOrEmpty(n))
      .Select(n => n!)
      .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
  }

  public static ProgramDocument? Load(string name)
  {
    var path = Path.Combine(DirectoryPath, name + ".json");
    if (!File.Exists(path))
    {
      return null;
    }

    try
    {
      return JsonSerializer.Deserialize<ProgramDocument>(File.ReadAllText(path), Options);
    }
    catch
    {
      return null;
    }
  }

  public static bool Save(ProgramDocument document)
  {
    try
    {
      Directory.CreateDirectory(DirectoryPath);
      File.WriteAllText(Path.Combine(DirectoryPath, document.Name + ".json"),
        JsonSerializer.Serialize(document, Options));
      return true;
    }
    catch
    {
      return false;
    }
  }

  public static void Delete(string name)
  {
    var path = Path.Combine(DirectoryPath, name + ".json");
    if (File.Exists(path))
    {
      File.Delete(path);
    }
  }
}

/// <summary>Modbus 编程页：按程序批量执行读写步骤。</summary>
public partial class ModbusProgramPageViewModel : ObservableObject, IDisposable
{
  private readonly ChannelManager _channels;
  private CancellationTokenSource? _runCts;

  public ModbusProgramPageViewModel()
  {
    _channels = App.Services.GetRequiredService<ChannelManager>();
    _channels.Changed += OnChannelsChanged;
    RebuildChannels();
    SelectedChannel = Channels.FirstOrDefault();
    RefreshPrograms();
  }

  /// <summary>可选通道（Modbus 主站类）。</summary>
  public ObservableCollection<ChannelProfile> Channels { get; } = [];

  [ObservableProperty]
  public partial ChannelProfile? SelectedChannel { get; set; }

  /// <summary>程序库名称。</summary>
  public ObservableCollection<string> ProgramNames { get; } = [];

  [ObservableProperty]
  public partial string? SelectedProgramName { get; set; }

  [ObservableProperty]
  public partial string ProgramName { get; set; } = "新程序";

  [ObservableProperty]
  public partial int IntervalMs { get; set; } = 1000;

  [ObservableProperty]
  public partial byte StationId { get; set; } = 1;

  [ObservableProperty]
  public partial bool StopOnError { get; set; } = true;

  /// <summary>步骤列表。</summary>
  public ObservableCollection<ProgramStep> Steps { get; } = [];

  [ObservableProperty]
  public partial ProgramStep? SelectedStep { get; set; }

  /// <summary>运行日志。</summary>
  public ObservableCollection<string> RunLog { get; } = [];

  [ObservableProperty]
  public partial bool IsRunning { get; set; }

  [ObservableProperty]
  public partial string StatusText { get; set; } = "就绪";

  public ProgramStepType[] StepTypes { get; } = [.. Enum.GetValues<ProgramStepType>()];

  public string[] StepTypeNames { get; } =
  [
    "休眠", "读线圈 FC01", "读离散输入 FC02", "读保持寄存器 FC03", "读输入寄存器 FC04",
    "写单线圈 FC05", "写单寄存器 FC06", "写多线圈 FC15", "写多寄存器 FC16"
  ];

  [ObservableProperty]
  public partial int NewStepTypeIndex { get; set; }

  public void Dispose()
  {
    _channels.Changed -= OnChannelsChanged;
    Stop();
  }

  private void OnChannelsChanged()
  {
    RebuildChannels();
    if (SelectedChannel is null || !Channels.Contains(SelectedChannel))
    {
      SelectedChannel = Channels.FirstOrDefault();
    }
  }

  private void RebuildChannels()
  {
    Channels.Clear();
    foreach (var profile in _channels.Profiles.Where(p => p.IsModbusMaster))
    {
      Channels.Add(profile);
    }
  }

  partial void OnSelectedProgramNameChanged(string? value)
  {
    if (value is not null)
    {
      LoadProgram(value);
    }
  }

  #region 程序管理

  private void RefreshPrograms()
  {
    var current = SelectedProgramName;
    ProgramNames.Clear();
    foreach (var name in ProgramStore.List())
    {
      ProgramNames.Add(name);
    }

    if (current is not null && ProgramNames.Contains(current))
    {
      SelectedProgramName = current;
    }
  }

  [RelayCommand]
  private void NewProgram()
  {
    ProgramName = "新程序";
    IntervalMs = 1000;
    StationId = 1;
    StopOnError = true;
    Steps.Clear();
    RunLog.Clear();
    StatusText = "已新建程序";
  }

  [RelayCommand]
  private void SaveProgram()
  {
    var name = string.IsNullOrWhiteSpace(ProgramName) ? "新程序" : ProgramName.Trim();
    var document = new ProgramDocument
    {
      Name = name,
      IntervalMs = IntervalMs,
      StationId = StationId,
      StopOnError = StopOnError,
      Steps = [.. Steps]
    };

    StatusText = ProgramStore.Save(document) ? $"已保存：{name}" : "保存失败";
    RefreshPrograms();
    SelectedProgramName = name;
  }

  private void LoadProgram(string name)
  {
    var document = ProgramStore.Load(name);
    if (document is null)
    {
      StatusText = $"加载失败：{name}";
      return;
    }

    ProgramName = document.Name;
    IntervalMs = document.IntervalMs;
    StationId = document.StationId;
    StopOnError = document.StopOnError;
    Steps.Clear();
    foreach (var step in document.Steps)
    {
      Steps.Add(step);
    }

    StatusText = $"已加载：{name}";
  }

  [RelayCommand]
  private void DeleteProgram()
  {
    if (SelectedProgramName is null)
    {
      return;
    }

    ProgramStore.Delete(SelectedProgramName);
    StatusText = $"已删除：{SelectedProgramName}";
    SelectedProgramName = null;
    RefreshPrograms();
  }

  [RelayCommand]
  private void RefreshProgramList() => RefreshPrograms();

  #endregion

  #region 步骤编辑

  [RelayCommand]
  private void AddStep()
  {
    var type = StepTypes[Math.Clamp(NewStepTypeIndex, 0, StepTypes.Length - 1)];
    var step = new ProgramStep { Type = type };
    Steps.Add(step);
    SelectedStep = step;
  }

  [RelayCommand]
  private void DeleteStep()
  {
    if (SelectedStep is not null)
    {
      Steps.Remove(SelectedStep);
      SelectedStep = null;
    }
  }

  [RelayCommand]
  private void MoveStepUp()
  {
    if (SelectedStep is null)
    {
      return;
    }

    var index = Steps.IndexOf(SelectedStep);
    if (index > 0)
    {
      Steps.Move(index, index - 1);
    }
  }

  [RelayCommand]
  private void MoveStepDown()
  {
    if (SelectedStep is null)
    {
      return;
    }

    var index = Steps.IndexOf(SelectedStep);
    if (index >= 0 && index < Steps.Count - 1)
    {
      Steps.Move(index, index + 1);
    }
  }

  #endregion

  #region 运行

  [RelayCommand]
  private void ToggleRun()
  {
    if (IsRunning)
    {
      Stop();
      return;
    }

    _ = RunAsync();
  }

  private void Stop()
  {
    _runCts?.Cancel();
    _runCts?.Dispose();
    _runCts = null;
    IsRunning = false;
  }

  private async Task RunAsync()
  {
    if (SelectedChannel is null)
    {
      StatusText = "未选择通道";
      return;
    }

    if (Steps.Count == 0)
    {
      StatusText = "程序为空";
      return;
    }

    var runtime = _channels.GetRuntime(SelectedChannel);
    if (!runtime.IsOpen && !await _channels.OpenAsync(SelectedChannel))
    {
      StatusText = $"打开通道失败：{runtime.LastError}";
      return;
    }

    var client = runtime.ModbusClient;
    if (client is not { IsConnected: true })
    {
      StatusText = "通道不可用";
      return;
    }

    IsRunning = true;
    StatusText = "运行中";
    _runCts = new CancellationTokenSource();
    var ct = _runCts.Token;

    try
    {
      while (!ct.IsCancellationRequested)
      {
        foreach (var step in Steps)
        {
          ct.ThrowIfCancellationRequested();
          var ok = await ExecuteStepAsync(client, step, ct);
          if (!ok && StopOnError)
          {
            StatusText = "运行出错，已停止";
            return;
          }
        }

        await Task.Delay(Math.Max(IntervalMs, 1), ct);
      }
    }
    catch (OperationCanceledException)
    {
      StatusText = "已停止";
    }
    finally
    {
      IsRunning = false;
    }
  }

  private async Task<bool> ExecuteStepAsync(IModbusClient client, ProgramStep step, CancellationToken ct)
  {
    if (step.Type == ProgramStepType.Delay)
    {
      await Task.Delay(Math.Max(step.DelayMs, 0), ct);
      Log($"休眠 {step.DelayMs} ms");
      return true;
    }

    try
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(TimeSpan.FromSeconds(3));

      var request = BuildRequest(step);
      if (request is null)
      {
        Log($"{step.Type} 参数无效，已跳过");
        return false;
      }

      await using var locked = await request.LockAsync(timeout.Token);
      var response = await locked.SendAsync(client, timeout.Token);
      if (response.IsSucceed)
      {
        var data = response.Data.Length > 0
          ? FrameLog.FormatHex(response.Data)
          : $"{response.ReceivedQuantity}";
        Log($"{step.Summary} → {data}");
        return true;
      }

      Log($"{step.Summary} → 失败：{response.Message}");
      return false;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      Log($"{step.Summary} → 超时");
      return false;
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      Log($"{step.Summary} → 异常：{ex.Message}");
      return false;
    }
  }

  private ModbusRequest? BuildRequest(ProgramStep step)
  {
    var station = StationId;
    return step.Type switch
    {
      ProgramStepType.ReadCoils => ModbusRequest.CreateReadCoils(step.Address, step.Quantity, station),
      ProgramStepType.ReadDiscreteInputs => ModbusRequest.CreateReadDiscreteInputs(step.Address, step.Quantity, station),
      ProgramStepType.ReadHoldingRegisters => ModbusRequest.CreateReadHoldingRegisters(step.Address, step.Quantity, station),
      ProgramStepType.ReadInputRegisters => ModbusRequest.CreateReadInputRegisters(step.Address, step.Quantity, station),
      ProgramStepType.WriteSingleCoil => ModbusRequest.CreateWriteSingleCoil(
        step.Address, step.Value.Trim() is "1" or "true" or "on", station),
      ProgramStepType.WriteSingleRegister => TryParseUInt16(step.Value, out var reg)
        ? ModbusRequest.CreateWriteSingleRegister(step.Address, reg, slaveId: station)
        : null,
      ProgramStepType.WriteMultipleRegisters => BuildWriteMultipleRegisters(step, station),
      ProgramStepType.WriteMultipleCoils => BuildWriteMultipleCoils(step, station),
      _ => null
    };
  }

  private static ModbusRequest? BuildWriteMultipleRegisters(ProgramStep step, byte station)
  {
    var values = ParseValues(step.Value);
    if (values.Count == 0)
    {
      return null;
    }

    var bytes = new byte[values.Count * 2];
    for (var i = 0; i < values.Count; i++)
    {
      if (!TryParseUInt16(values[i], out var value))
      {
        return null;
      }

      bytes[i * 2] = (byte)(value >> 8);
      bytes[i * 2 + 1] = (byte)value;
    }

    return ModbusRequest.CreateWriteMultipleRegisters(step.Address, bytes, station);
  }

  private static ModbusRequest? BuildWriteMultipleCoils(ProgramStep step, byte station)
  {
    var values = ParseValues(step.Value);
    if (values.Count == 0)
    {
      return null;
    }

    var bytes = new byte[(values.Count + 7) / 8];
    for (var i = 0; i < values.Count; i++)
    {
      if (values[i] is "1" or "true" or "on")
      {
        bytes[i >> 3] |= (byte)(1 << (i & 7));
      }
    }

    return ModbusRequest.CreateWriteRequest(ModbusFunctionCode.WriteMultipleCoils, step.Address, bytes,
      (ushort)values.Count, station);
  }

  private static List<string> ParseValues(string text) =>
    [.. text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

  private static bool TryParseUInt16(string text, out ushort value)
  {
    text = text.Trim();
    var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
    if (hex)
    {
      text = text[2..];
    }

    return ushort.TryParse(text, hex ? NumberStyles.HexNumber : NumberStyles.Integer,
      CultureInfo.InvariantCulture, out value);
  }

  private void Log(string message)
  {
    Dispatcher.UIThread.Post(() =>
    {
      RunLog.Add($"{DateTime.Now:HH:mm:ss.fff}  {message}");
      while (RunLog.Count > 500)
      {
        RunLog.RemoveAt(0);
      }
    });
  }

  [RelayCommand]
  private void ClearRunLog() => RunLog.Clear();

  #endregion
}
