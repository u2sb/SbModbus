using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using SbModbus.Tool.ViewModels;

namespace SbModbus.Tool.Infrastructure;

/// <summary>连接状态到文本：true = 已连接，false = 未连接。</summary>
public class BoolTextConverter : IValueConverter
{
  public static readonly BoolTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value is true ? "已连接" : "未连接";

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>Modbus 帧类型到中文标签。</summary>
public class ModbusFramingTextConverter : IValueConverter
{
  public static readonly ModbusFramingTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      ModbusFraming.Rtu => "Modbus RTU",
      ModbusFraming.Tcp => "Modbus TCP",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>连接/协议枚举到中文标签。</summary>
public class LinkTypeTextConverter : IValueConverter
{
  public static readonly LinkTypeTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      ModbusServerProtocol.Rtu => "RTU",
      ModbusServerProtocol.Tcp => "TCP",
      ModbusServerLinkType.SerialPort => "串口",
      ModbusServerLinkType.TcpListener => "TCP 监听",
      ModbusServerLinkType.TcpConnector => "TCP 客户端连接",
      ModbusServerLinkType.UdpListener => "UDP 监听",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>服务端数据区/协议枚举到中文标签。</summary>
public class AreaTypeTextConverter : IValueConverter
{
  public static readonly AreaTypeTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      ModbusAreaType.Coil => "线圈",
      ModbusAreaType.DiscreteInput => "离散输入",
      ModbusAreaType.HoldingRegister => "保持寄存器",
      ModbusAreaType.InputRegister => "输入寄存器",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>Modbus 功能码名称到中文标签。</summary>
public class FunctionTextConverter : IValueConverter
{
  public static readonly FunctionTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value?.ToString() switch
    {
      "ReadCoils" => "01 读线圈",
      "ReadDiscreteInputs" => "02 读离散输入",
      "ReadHoldingRegisters" => "03 读保持寄存器",
      "ReadInputRegisters" => "04 读输入寄存器",
      "WriteSingleCoil" => "05 写单线圈",
      "WriteSingleRegister" => "06 写单寄存器",
      "WriteMultipleRegisters" => "16 写多寄存器",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>编程步骤类型到中文标签。</summary>
public class ProgramStepTextConverter : IValueConverter
{
  public static readonly ProgramStepTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      ProgramStepType.Delay => "休眠",
      ProgramStepType.ReadCoils => "读线圈 FC01",
      ProgramStepType.ReadDiscreteInputs => "读离散输入 FC02",
      ProgramStepType.ReadHoldingRegisters => "读保持寄存器 FC03",
      ProgramStepType.ReadInputRegisters => "读输入寄存器 FC04",
      ProgramStepType.WriteSingleCoil => "写单线圈 FC05",
      ProgramStepType.WriteSingleRegister => "写单寄存器 FC06",
      ProgramStepType.WriteMultipleCoils => "写多线圈 FC15",
      ProgramStepType.WriteMultipleRegisters => "写多寄存器 FC16",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>端点类型到中文标签。</summary>
public class EndpointTextConverter : IValueConverter
{
  public static readonly EndpointTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      EndpointKind.Serial => "串口",
      EndpointKind.TcpClient => "TCP 客户端",
      EndpointKind.TcpServer => "TCP 服务端",
      EndpointKind.UdpClient => "UDP 客户端",
      EndpointKind.UdpServer => "UDP 服务端",
      EndpointKind.NamedPipeClient => "命名管道客户端",
      EndpointKind.NamedPipeServer => "命名管道服务端",
      EndpointKind.UdsClient => "Unix 域套接字",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>通道协议到中文标签。</summary>
public class ProtocolTextConverter : IValueConverter
{
  public static readonly ProtocolTextConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value switch
    {
      ChannelProtocol.Raw => "原始字节",
      ChannelProtocol.RawServer => "原始字节（服务端）",
      ChannelProtocol.ModbusRtuMaster => "Modbus RTU 主站",
      ChannelProtocol.ModbusTcpMaster => "Modbus TCP 主站",
      _ => value?.ToString()
    };

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    throw new NotSupportedException();
}

/// <summary>枚举与字符串参数的互转（RadioButton/ComboBox 绑定用）：Convert 判断 value.ToString() 是否等于参数；
/// 参数支持分号分隔的多值（如 <c>TcpClient;UdpClient</c>）；ConvertBack 把参数解析回枚举。</summary>
public class EnumMatchConverter : IValueConverter
{
  public static readonly EnumMatchConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
  {
    if (value is null)
    {
      return false;
    }

    var name = value.ToString();
    var parameterText = parameter?.ToString();
    if (string.IsNullOrEmpty(parameterText))
    {
      return false;
    }

    foreach (var candidate in parameterText.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      if (string.Equals(name, candidate, StringComparison.Ordinal))
      {
        return true;
      }
    }

    return false;
  }

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value is true && targetType.IsEnum
      ? Enum.Parse(targetType, parameter?.ToString()!)
      : BindingOperations.DoNothing;
}

/// <summary>枚举到整数（ComboBox SelectedIndex 绑定）。</summary>
public class EnumToIntConverter : IValueConverter
{
  public static readonly EnumToIntConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value is Enum e ? System.Convert.ToInt32(e) : 0;

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    targetType.IsEnum && value is int i
      ? Enum.ToObject(targetType, i)
      : BindingOperations.DoNothing;
}

/// <summary>整数相等判断（SelectedIndex 与参数相等时为 true），双向。</summary>
public class IntEqualsConverter : IValueConverter
{
  public static readonly IntEqualsConverter Instance = new();

  public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
    value is int i && int.TryParse(parameter?.ToString(), out var p) && i == p;

  public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
  {
    if (value is true && int.TryParse(parameter?.ToString(), out var p))
    {
      return p;
    }

    return BindingOperations.DoNothing;
  }
}
