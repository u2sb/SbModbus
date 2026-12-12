using System.Collections.ObjectModel;
using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusClient;
using SbModbus.Tool.Frames;
using SbModbus.Tool.Localization;

namespace SbModbus.Tool.ViewModels.Pages.Program;

/// <summary>Modbus 编程模块：嵌入客户端页的「编程」页签，按步骤循环执行读写。</summary>
public sealed partial class ProgramModuleViewModel : ObservableObject, IDisposable
{
  /// <summary>运行日志上限。</summary>
  private const int RunLogLimit = 500;

  /// <summary>单步请求超时。</summary>
  private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(3);

  private readonly Func<IModbusClient?> _getClient;

  private CancellationTokenSource? _runCts;

  /// <summary>创建编程模块。</summary>
  /// <param name="getClient">取当前通道的 Modbus 客户端；通道未打开时返回 <see langword="null" />。</param>
  public ProgramModuleViewModel(Func<IModbusClient?> getClient)
  {
    _getClient = getClient;
    ProgramName = ModbusProgramLang.Instance.Name_Default;
    RefreshPrograms();
  }

  /// <summary>程序库名称。</summary>
  public ObservableCollection<string> ProgramNames { get; } = [];

  /// <summary>步骤列表。</summary>
  public ObservableCollection<ProgramStep> Steps { get; } = [];

  /// <summary>运行日志。</summary>
  public ObservableCollection<string> RunLog { get; } = [];

  /// <summary>步骤类型列表。</summary>
  public ProgramStepType[] StepTypes { get; } = [.. Enum.GetValues<ProgramStepType>()];

  /// <summary>步骤类型显示名（随语言变化）。</summary>
  public string[] StepTypeNames =>
  [
    ModbusProgramLang.Instance.Function_Sleep,
    ModbusProgramLang.Instance.Function_ReadCoils,
    ModbusProgramLang.Instance.Function_ReadDiscreteInputs,
    ModbusProgramLang.Instance.Function_ReadHoldingRegisters,
    ModbusProgramLang.Instance.Function_ReadInputRegisters,
    ModbusProgramLang.Instance.Function_WriteSingleCoil,
    ModbusProgramLang.Instance.Function_WriteSingleRegister,
    ModbusProgramLang.Instance.Function_WriteMultipleCoils,
    ModbusProgramLang.Instance.Function_WriteMultipleRegisters
  ];

  /// <summary>程序目录提示。</summary>
  public string StoragePathHint => ModbusProgramLang.Instance.FormatHint_StoragePath(ProgramStore.PhysicalDirectory);

  /// <summary>当前选中的程序库名称。</summary>
  [ObservableProperty]
  public partial string? SelectedProgramName { get; set; }

  /// <summary>程序名。</summary>
  [ObservableProperty]
  public partial string ProgramName { get; set; } = string.Empty;

  /// <summary>循环间隔（毫秒）。</summary>
  [ObservableProperty]
  public partial int IntervalMs { get; set; } = 1000;

  /// <summary>站号。</summary>
  [ObservableProperty]
  public partial byte StationId { get; set; } = 1;

  /// <summary>出错即停。</summary>
  [ObservableProperty]
  public partial bool StopOnError { get; set; } = true;

  /// <summary>选中的步骤。</summary>
  [ObservableProperty]
  public partial ProgramStep? SelectedStep { get; set; }

  /// <summary>是否正在运行。</summary>
  [ObservableProperty]
  public partial bool IsRunning { get; set; }

  /// <summary>状态文本。</summary>
  [ObservableProperty]
  public partial string StatusText { get; set; } = string.Empty;

  /// <summary>添加步骤时选中的类型下标。</summary>
  [ObservableProperty]
  public partial int NewStepTypeIndex { get; set; } = 3;

  /// <summary>语言切换后刷新界面文本。</summary>
  public void NotifyLocalization()
  {
    foreach (var step in Steps)
    {
      step.NotifyLocalization();
    }

    OnPropertyChanged(nameof(StepTypeNames));
    OnPropertyChanged(nameof(StoragePathHint));
    StatusText = ModbusProgramLang.Instance.Status_Idle;
  }

  /// <inheritdoc />
  public void Dispose() => Stop();

  partial void OnSelectedProgramNameChanged(string? value)
  {
    if (value is not null)
    {
      LoadProgram(value);
    }
  }

  /// <summary>新建程序。</summary>
  [RelayCommand]
  private void NewProgram()
  {
    ProgramName = ModbusProgramLang.Instance.Name_Default;
    IntervalMs = 1000;
    StationId = 1;
    StopOnError = true;
    Steps.Clear();
    RunLog.Clear();
    StatusText = ModbusProgramLang.Instance.Status_Idle;
  }

  /// <summary>保存当前程序。</summary>
  [RelayCommand]
  private void SaveProgram()
  {
    var name = string.IsNullOrWhiteSpace(ProgramName)
      ? ModbusProgramLang.Instance.Name_Default
      : ProgramName.Trim();

    var document = new ProgramDocument
    {
      Name = name,
      IntervalMs = IntervalMs,
      StationId = StationId,
      StopOnError = StopOnError,
      Steps = [.. Steps]
    };

    StatusText = ProgramStore.Save(document)
      ? ModbusProgramLang.Instance.FormatStatus_Saved(name)
      : ModbusProgramLang.Instance.Error_Save;

    RefreshPrograms();
    SelectedProgramName = name;
  }

  /// <summary>删除选中的程序。</summary>
  [RelayCommand]
  private void DeleteProgram()
  {
    if (SelectedProgramName is null)
    {
      return;
    }

    var name = SelectedProgramName;
    ProgramStore.Delete(name);
    StatusText = ModbusProgramLang.Instance.FormatStatus_Deleted(name);
    SelectedProgramName = null;
    RefreshPrograms();
  }

  /// <summary>刷新程序列表。</summary>
  [RelayCommand]
  private void RefreshProgramList() => RefreshPrograms();

  /// <summary>添加步骤。</summary>
  [RelayCommand]
  private void AddStep()
  {
    var type = StepTypes[Math.Clamp(NewStepTypeIndex, 0, StepTypes.Length - 1)];
    var step = new ProgramStep { Type = type, UnitId = StationId };
    Steps.Add(step);
    SelectedStep = step;
  }

  /// <summary>删除选中步骤。</summary>
  [RelayCommand]
  private void DeleteStep()
  {
    if (SelectedStep is not null)
    {
      Steps.Remove(SelectedStep);
      SelectedStep = null;
    }
  }

  /// <summary>步骤上移。</summary>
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

  /// <summary>步骤下移。</summary>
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

  /// <summary>清空运行日志。</summary>
  [RelayCommand]
  private void ClearRunLog() => RunLog.Clear();

  /// <summary>开始或停止运行。</summary>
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

  private void LoadProgram(string name)
  {
    var document = ProgramStore.Load(name);
    if (document is null)
    {
      StatusText = ModbusProgramLang.Instance.Status_Idle;
      return;
    }

    ProgramName = document.Name;
    IntervalMs = document.IntervalMs;
    StationId = document.StationId;
    StopOnError = document.StopOnError;
    Steps.Clear();
    foreach (var step in document.Steps)
    {
      step.UnitId = document.StationId;
      Steps.Add(step);
    }

    StatusText = ModbusProgramLang.Instance.FormatStatus_Loaded(name);
  }

  private async Task RunAsync()
  {
    if (Steps.Count == 0)
    {
      StatusText = ModbusProgramLang.Instance.Error_NoSteps;
      return;
    }

    var client = _getClient();
    if (client is not { IsConnected: true })
    {
      StatusText = ModbusProgramLang.Instance.Status_ChannelLost;
      return;
    }

    IsRunning = true;
    StatusText = ModbusProgramLang.Instance.Hint_Running;
    _runCts = new CancellationTokenSource();
    var ct = _runCts.Token;
    var round = 0;

    try
    {
      while (!ct.IsCancellationRequested)
      {
        round++;
        var index = 0;
        foreach (var step in Steps)
        {
          ct.ThrowIfCancellationRequested();
          index++;
          StatusText = ModbusProgramLang.Instance.FormatStatus_Progress(round, index, Steps.Count);

          var ok = await ExecuteStepAsync(client, step, ct).ConfigureAwait(true);
          if (!ok && StopOnError)
          {
            StatusText = ModbusProgramLang.Instance.Status_Stopped;
            return;
          }
        }

        await Task.Delay(Math.Max(IntervalMs, 1), ct).ConfigureAwait(true);
      }
    }
    catch (OperationCanceledException)
    {
      StatusText = ModbusProgramLang.Instance.Status_Stopped;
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
      await Task.Delay(Math.Max(step.DelayMs, 0), ct).ConfigureAwait(true);
      Log(ModbusProgramLang.Instance.FormatStep_SummarySleep(step.DelayMs));
      return true;
    }

    try
    {
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(StepTimeout);

      var request = BuildRequest(step);
      if (request is null)
      {
        Log(ModbusProgramLang.Instance.FormatStatus_Failed(0, step.Summary));
        return false;
      }

      await using var locked = await request.LockAsync(timeout.Token).ConfigureAwait(true);
      var response = await locked.SendAsync(client, timeout.Token).ConfigureAwait(true);
      if (response.IsSucceed)
      {
        var data = response.Data.Length > 0
          ? FrameExporter.FormatHex(response.Data)
          : response.ReceivedQuantity.ToString(CultureInfo.InvariantCulture);
        Log($"{step.Summary} → {data}");
        return true;
      }

      Log(ModbusProgramLang.Instance.FormatStatus_Failed(0, response.Message));
      return false;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      Log(ModbusProgramLang.Instance.FormatStatus_Failed(0, step.Summary));
      return false;
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception ex)
    {
      Log(ModbusProgramLang.Instance.FormatStatus_Failed(0, ex.Message));
      return false;
    }
  }

  private static ModbusRequest? BuildRequest(ProgramStep step)
  {
    var station = step.UnitId;
    return step.Type switch
    {
      ProgramStepType.ReadCoils => ModbusRequest.CreateReadCoils(step.Address, step.Quantity, station),
      ProgramStepType.ReadDiscreteInputs => ModbusRequest.CreateReadDiscreteInputs(step.Address, step.Quantity,
        station),
      ProgramStepType.ReadHoldingRegisters => ModbusRequest.CreateReadHoldingRegisters(step.Address, step.Quantity,
        station),
      ProgramStepType.ReadInputRegisters => ModbusRequest.CreateReadInputRegisters(step.Address, step.Quantity,
        station),
      ProgramStepType.WriteSingleCoil => ModbusRequest.CreateWriteSingleCoil(
        step.Address, step.Value.Trim() is "1" or "true" or "on", station),
      ProgramStepType.WriteSingleRegister => TryParseUInt16(step.Value, out var register)
        ? ModbusRequest.CreateWriteSingleRegister(step.Address, register, slaveId: station)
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
  [
    .. text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
  ];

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
      while (RunLog.Count > RunLogLimit)
      {
        RunLog.RemoveAt(0);
      }
    });
  }
}
