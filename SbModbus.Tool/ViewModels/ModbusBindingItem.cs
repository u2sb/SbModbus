using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Sb.Extensions.System;
using SbModbus.Protocol.Modbus;
using SbModbus.Protocol.Modbus.ModbusServer;
using SbModbus.Tool.Infrastructure;

namespace SbModbus.Tool.ViewModels.Pages;

/// <summary>数据区类型。</summary>
public enum ModbusAreaType
{
  Coil,
  DiscreteInput,
  HoldingRegister,
  InputRegister
}

/// <summary>数据区绑定：把一个预置值写入服务端数据区，并监听该范围的写入事件用于回显。</summary>
public partial class ModbusBindingItem : ObservableObject
{
  private ModbusCoilsWriteHandler? _coilsHandler;
  private ModbusRegistersWriteHandler? _registersHandler;

  /// <summary>数据区类型。</summary>
  [ObservableProperty]
  public partial ModbusAreaType AreaType { get; set; } = ModbusAreaType.HoldingRegister;

  /// <summary>起始地址。</summary>
  [ObservableProperty]
  public partial int Address { get; set; }

  /// <summary>地址文本（十进制或十六进制，随进制切换改写）。</summary>
  [ObservableProperty]
  public partial string AddressString { get; set; } = "0";

  /// <summary>地址进制：0 = 十进制，1 = 十六进制。</summary>
  [ObservableProperty]
  public partial int AddressBase { get; set; }

  partial void OnAddressBaseChanged(int value)
  {
    if (AddressString.Length > 0)
    {
      AddressString = Address.ToString(value == 0 ? "D" : "X4");
    }
  }

  partial void OnAddressStringChanged(string value)
  {
    if (int.TryParse(value, AddressBase == 0 ? NumberStyles.None : NumberStyles.HexNumber,
          CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= ushort.MaxValue)
    {
      Address = v;
    }
  }

  /// <summary>值类型（线圈区固定为 Bit）。</summary>
  [ObservableProperty]
  public partial ModbusValueType ValueType { get; set; } = ModbusValueType.UShort;

  /// <summary>值类型名称（与 ValueType 同步，供 ComboBox 绑定）。</summary>
  [ObservableProperty]
  public partial string ValueTypeName { get; set; } = "UShort";

  partial void OnValueTypeNameChanged(string value)
  {
    if (Enum.TryParse<ModbusValueType>(value, out var vt))
    {
      ValueType = vt;
    }
  }

  /// <summary>字节序：DCBA / ABCD / BADC / CDAB。</summary>
  [ObservableProperty]
  public partial string EndianName { get; set; } = "ABCD";

  /// <summary>数据区类型选项。</summary>
  public ModbusAreaType[] AreaTypes { get; } = [.. Enum.GetValues<ModbusAreaType>()];

  public string[] ValueTypeNames { get; } =
    ["Bit", "Short", "UShort", "Int", "UInt", "Long", "ULong", "Float", "Double"];

  public string[] EndianNames { get; } = ["DCBA", "ABCD", "BADC", "CDAB"];

  /// <summary>预置值（十进制 / 十六进制 / 布尔）。</summary>
  [ObservableProperty]
  public partial string PresetValue { get; set; } = "0";

  /// <summary>线圈当前值（线圈区绑定时用于双向显示）。</summary>
  [ObservableProperty]
  public partial bool CoilValue { get; set; }

  /// <summary>外部写入后的回显文本。</summary>
  [ObservableProperty]
  public partial string? DisplayValue { get; set; }

  /// <summary>是否为寄存器类数据区（否则为线圈类）。</summary>
  public bool IsRegisterArea =>
    AreaType is ModbusAreaType.HoldingRegister or ModbusAreaType.InputRegister;

  partial void OnAreaTypeChanged(ModbusAreaType value)
  {
    if (!IsRegisterArea)
    {
      ValueType = ModbusValueType.Bit;
      ValueTypeName = ModbusValueType.Bit.ToString();
    }

    OnPropertyChanged(nameof(IsRegisterArea));
  }

  /// <summary>绑定占用的寄存器数（线圈类为 1 位）。</summary>
  public int RegisterCount => ValueType switch
  {
    ModbusValueType.Int or ModbusValueType.UInt or ModbusValueType.Float => 2,
    ModbusValueType.Long or ModbusValueType.ULong or ModbusValueType.Double => 4,
    _ => 1
  };

  private BigAndSmallEndianEncodingMode Endian => EndianName switch
  {
    "DCBA" => BigAndSmallEndianEncodingMode.DCBA,
    "BADC" => BigAndSmallEndianEncodingMode.BADC,
    "CDAB" => BigAndSmallEndianEncodingMode.CDAB,
    _ => BigAndSmallEndianEncodingMode.ABCD
  };

  /// <summary>把预置值写入服务端数据区（启动时调用；幂等）。</summary>
  public void Apply(IModbusServer server)
  {
    var isCoilArea = AreaType is ModbusAreaType.Coil or ModbusAreaType.DiscreteInput;
    var coils = AreaType == ModbusAreaType.Coil ? server.Coils
      : AreaType == ModbusAreaType.DiscreteInput ? server.DiscreteInputs
      : null;
    var registers = AreaType == ModbusAreaType.HoldingRegister ? server.HoldingRegisters
      : AreaType == ModbusAreaType.InputRegister ? server.InputRegisters
      : null;

    if (isCoilArea && coils is not null)
    {
      using var locked = coils.Lock();
      locked.Data.Set(Address, ParseBool(PresetValue));
    }
    else if (!isCoilArea && registers is not null)
    {
      var bytes = GetPresetBytes();
      if (bytes.Length > 0)
      {
        using var locked = registers.Lock();
        bytes.CopyTo(locked.Data.Slice(Address * 2, bytes.Length));
      }
    }
  }

  /// <summary>注册写入事件（启动时调用）。</summary>
  public void Activate(IModbusServer? server)
  {
    if (server is null)
    {
      return;
    }

    if (AreaType == ModbusAreaType.Coil)
    {
      // 写事件回调发生在服务端持锁的上下文内，args.Data 已是锁定句柄，直接读取
      _coilsHandler = new ModbusCoilsWriteHandler(Address, 1,
        args => CoilValue = args.Data.Data.Get(Address));
      server.AddHandler(_coilsHandler);
    }
    else if (AreaType == ModbusAreaType.HoldingRegister)
    {
      var count = RegisterCount;
      _registersHandler = new ModbusRegistersWriteHandler(Address, count,
        args => RefreshDisplay(args.Data.Data.Slice(Address * 2, count * 2).ToArray()));
      server.AddHandler(_registersHandler);
    }
  }

  /// <summary>注销写入事件（停止时调用）。</summary>
  public void Deactivate(IModbusServer? server)
  {
    if (server is null)
    {
      return;
    }

    if (_coilsHandler is not null)
    {
      server.RemoveHandler(_coilsHandler);
      _coilsHandler = null;
    }

    if (_registersHandler is not null)
    {
      server.RemoveHandler(_registersHandler);
      _registersHandler = null;
    }

    DisplayValue = null;
  }

  private void RefreshDisplay(byte[] bytes)
  {

    DisplayValue = ValueType switch
    {
      ModbusValueType.Short => bytes.AsSpan().ToT<short>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.UShort => bytes.AsSpan().ToT<ushort>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.Int => bytes.AsSpan().ToT<int>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.UInt => bytes.AsSpan().ToT<uint>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.Long => bytes.AsSpan().ToT<long>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.ULong => bytes.AsSpan().ToT<ulong>(Endian).ToString(CultureInfo.InvariantCulture),
      ModbusValueType.Float => bytes.AsSpan().ToT<float>(Endian).ToString("G9", CultureInfo.InvariantCulture),
      ModbusValueType.Double => bytes.AsSpan().ToT<double>(Endian).ToString("G17", CultureInfo.InvariantCulture),
      _ => bytes.AsSpan().ToT<ushort>(Endian).ToString(CultureInfo.InvariantCulture)
    };
  }

  private byte[] GetPresetBytes()
  {
    var text = PresetValue.Trim();
    if (text.Length == 0)
    {
      return [];
    }

    var fromBase = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : 10;
    if (fromBase == 16)
    {
      text = text[2..];
    }

    try
    {
      return ValueType switch
      {
        ModbusValueType.Short => Convert.ToInt16(text, fromBase).ToByteArray(Endian),
        ModbusValueType.UShort => Convert.ToUInt16(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Int => Convert.ToInt32(text, fromBase).ToByteArray(Endian),
        ModbusValueType.UInt => Convert.ToUInt32(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Long => Convert.ToInt64(text, fromBase).ToByteArray(Endian),
        ModbusValueType.ULong => Convert.ToUInt64(text, fromBase).ToByteArray(Endian),
        ModbusValueType.Float => float.Parse(text, CultureInfo.InvariantCulture).ToByteArray(Endian),
        ModbusValueType.Double => double.Parse(text, CultureInfo.InvariantCulture).ToByteArray(Endian),
        _ => []
      };
    }
    catch
    {
      return [];
    }
  }

  private static bool ParseBool(string text) => text.Trim() switch
  {
    "1" or "on" or "On" or "ON" or "true" or "True" or "TRUE" => true,
    _ => false
  };

  /// <summary>导出为持久化形态。</summary>
  public BindingSettings ToSaved() => new()
  {
    AreaType = AreaType.ToString(),
    Address = Address,
    ValueType = ValueType.ToString(),
    Endian = EndianName,
    PresetValue = PresetValue
  };

  /// <summary>从持久化形态恢复。</summary>
  public static ModbusBindingItem FromSaved(BindingSettings saved)
  {
    var item = new ModbusBindingItem();
    if (Enum.TryParse<ModbusAreaType>(saved.AreaType, out var area))
    {
      item.AreaType = area;
    }

    item.Address = saved.Address;
    item.AddressString = saved.Address.ToString();
    if (Enum.TryParse<ModbusValueType>(saved.ValueType, out var vt))
    {
      item.ValueType = vt;
      item.ValueTypeName = vt.ToString();
    }

    item.EndianName = saved.Endian;
    item.PresetValue = saved.PresetValue;
    return item;
  }
}
