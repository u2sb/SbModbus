using System.Text.Json;
using System.Text.Json.Serialization;

using CommunityToolkit.Mvvm.ComponentModel;

using SbModbus.Tool.Bootstrap;
using SbModbus.Tool.Localization;

using Zio;

namespace SbModbus.Tool.ViewModels.Pages.Program;

/// <summary>编程步骤类型。</summary>
public enum ProgramStepType
{
  /// <summary>休眠。</summary>
  Delay,

  /// <summary>读线圈 FC01。</summary>
  ReadCoils,

  /// <summary>读离散输入 FC02。</summary>
  ReadDiscreteInputs,

  /// <summary>读保持寄存器 FC03。</summary>
  ReadHoldingRegisters,

  /// <summary>读输入寄存器 FC04。</summary>
  ReadInputRegisters,

  /// <summary>写单个线圈 FC05。</summary>
  WriteSingleCoil,

  /// <summary>写单个寄存器 FC06。</summary>
  WriteSingleRegister,

  /// <summary>写多个线圈 FC15。</summary>
  WriteMultipleCoils,

  /// <summary>写多个寄存器 FC16。</summary>
  WriteMultipleRegisters
}

/// <summary>编程步骤。</summary>
public partial class ProgramStep : ObservableObject
{
  /// <summary>步骤功能。</summary>
  [ObservableProperty]
  public partial ProgramStepType Type { get; set; } = ProgramStepType.ReadHoldingRegisters;

  /// <summary>站号。</summary>
  [ObservableProperty]
  public partial byte UnitId { get; set; } = 1;

  /// <summary>起始地址。</summary>
  [ObservableProperty]
  public partial ushort Address { get; set; }

  /// <summary>数量。</summary>
  [ObservableProperty]
  public partial ushort Quantity { get; set; } = 1;

  /// <summary>写入值：单值，或多个值用逗号分隔。</summary>
  [ObservableProperty]
  public partial string Value { get; set; } = "0";

  /// <summary>休眠毫秒数。</summary>
  [ObservableProperty]
  public partial int DelayMs { get; set; } = 100;

  /// <summary>功能显示名（随语言变化）。</summary>
  [JsonIgnore]
  public string FunctionName => Type switch
  {
    ProgramStepType.Delay => ModbusProgramLang.Instance.Function_Sleep,
    ProgramStepType.ReadCoils => ModbusProgramLang.Instance.Function_ReadCoils,
    ProgramStepType.ReadDiscreteInputs => ModbusProgramLang.Instance.Function_ReadDiscreteInputs,
    ProgramStepType.ReadHoldingRegisters => ModbusProgramLang.Instance.Function_ReadHoldingRegisters,
    ProgramStepType.ReadInputRegisters => ModbusProgramLang.Instance.Function_ReadInputRegisters,
    ProgramStepType.WriteSingleCoil => ModbusProgramLang.Instance.Function_WriteSingleCoil,
    ProgramStepType.WriteSingleRegister => ModbusProgramLang.Instance.Function_WriteSingleRegister,
    ProgramStepType.WriteMultipleCoils => ModbusProgramLang.Instance.Function_WriteMultipleCoils,
    _ => ModbusProgramLang.Instance.Function_WriteMultipleRegisters
  };

  /// <summary>单行摘要（随语言变化）。</summary>
  [JsonIgnore]
  public string Summary => Type switch
  {
    ProgramStepType.Delay => ModbusProgramLang.Instance.FormatStep_SummarySleep(DelayMs),
    ProgramStepType.WriteSingleCoil or ProgramStepType.WriteSingleRegister
      => ModbusProgramLang.Instance.FormatStep_SummaryValue(FunctionName, UnitId, Address, Value),
    _ => ModbusProgramLang.Instance.FormatStep_Summary(FunctionName, UnitId, Address, Quantity)
  };

  /// <summary>语言切换后刷新显示文本。</summary>
  public void NotifyLocalization()
  {
    OnPropertyChanged(nameof(FunctionName));
    OnPropertyChanged(nameof(Summary));
  }

  partial void OnTypeChanged(ProgramStepType value) => RaiseTexts();

  partial void OnUnitIdChanged(byte value) => RaiseTexts();

  partial void OnAddressChanged(ushort value) => RaiseTexts();

  partial void OnQuantityChanged(ushort value) => RaiseTexts();

  partial void OnValueChanged(string value) => RaiseTexts();

  partial void OnDelayMsChanged(int value) => RaiseTexts();

  private void RaiseTexts()
  {
    OnPropertyChanged(nameof(FunctionName));
    OnPropertyChanged(nameof(Summary));
  }
}

/// <summary>程序文档。</summary>
public sealed class ProgramDocument
{
  /// <summary>程序名。</summary>
  public string Name { get; set; } = string.Empty;

  /// <summary>循环间隔（毫秒）。</summary>
  public int IntervalMs { get; set; } = 1000;

  /// <summary>站号。</summary>
  public byte StationId { get; set; } = 1;

  /// <summary>出错即停。</summary>
  public bool StopOnError { get; set; } = true;

  /// <summary>步骤。</summary>
  public List<ProgramStep> Steps { get; set; } = [];
}

/// <summary>程序库：程序文件的读写。</summary>
public static class ProgramStore
{
  /// <summary>程序文件扩展名。</summary>
  private const string Extension = ".json";

  private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

  /// <summary>测试用文件系统覆盖；为空时用程序目录。</summary>
  internal static IFileSystem? FileSystemOverride { get; set; }

  /// <summary>程序目录（Zio 路径）。</summary>
  public static UPath DirectoryPath => new("/programs");

  /// <summary>程序目录的系统绝对路径（用于界面提示）。</summary>
  public static string PhysicalDirectory =>
    FileSystem?.ConvertPathToInternal(DirectoryPath) ?? string.Empty;

  /// <summary>当前文件系统；启动早期尚未注册根目录时为 <see langword="null" />，各操作按空处理。</summary>
  private static IFileSystem? FileSystem =>
    FileSystemOverride ?? (SbZio.TryGetFileSystem(out var fileSystem) ? fileSystem : null);

  /// <summary>列出全部程序名（不含扩展名）。</summary>
  /// <returns>程序名。</returns>
  public static IEnumerable<string> List()
  {
    if (FileSystem is not { } fileSystem || !fileSystem.DirectoryExists(DirectoryPath))
    {
      return [];
    }

    return fileSystem.EnumerateFiles(DirectoryPath, "*" + Extension)
      .Select(path => path.GetNameWithoutExtension())
      .Where(name => !string.IsNullOrEmpty(name))
      .Select(name => name!)
      .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
      .ToArray();
  }

  /// <summary>读取程序。</summary>
  /// <param name="name">程序名。</param>
  /// <returns>程序文档；不存在或解析失败时为 <see langword="null" />。</returns>
  public static ProgramDocument? Load(string name)
  {
    var path = DirectoryPath / (name + Extension);
    var fileSystem = FileSystem;
    if (fileSystem is null || !fileSystem.FileExists(path))
    {
      return null;
    }

    try
    {
      using var stream = fileSystem.OpenFile(path, FileMode.Open, FileAccess.Read);
      using var reader = new StreamReader(stream);
      return JsonSerializer.Deserialize<ProgramDocument>(reader.ReadToEnd(), Options);
    }
    catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
    {
      return null;
    }
  }

  /// <summary>保存程序。</summary>
  /// <param name="document">程序文档。</param>
  /// <returns>保存成功返回 <see langword="true" />。</returns>
  public static bool Save(ProgramDocument document)
  {
    if (FileSystem is not { } fileSystem)
    {
      return false;
    }

    var path = DirectoryPath / (document.Name + Extension);

    try
    {
      fileSystem.CreateDirectory(DirectoryPath);
      using var stream = fileSystem.OpenFile(path, FileMode.Create, FileAccess.Write);
      using var writer = new StreamWriter(stream);
      writer.Write(JsonSerializer.Serialize(document, Options));
      return true;
    }
    catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
    {
      return false;
    }
  }

  /// <summary>删除程序。</summary>
  /// <param name="name">程序名。</param>
  public static void Delete(string name)
  {
    var fileSystem = FileSystem;
    var path = DirectoryPath / (name + Extension);
    if (fileSystem is not null && fileSystem.FileExists(path))
    {
      fileSystem.DeleteFile(path);
    }
  }
}
