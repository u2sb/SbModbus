using SbModbus.Compatibility;

namespace SbModbus.Protocol.Modbus;

/// <summary>
///   Modbus请求的返回
/// </summary>
public class ModbusResponse
{
  /// <summary>
  ///   响应状态
  /// </summary>
  public enum ResponseStatus
  {
    /// <summary>
    ///   准备
    /// </summary>
    Ready = 0,

    /// <summary>
    ///   请求中
    /// </summary>
    Requesting = 1,

    /// <summary>
    ///   成功
    /// </summary>
    Success = 2,

    /// <summary>
    ///   超时
    /// </summary>
    Timeout = 3,

    /// <summary>
    ///   失败（包括通信异常和Modbus异常）
    /// </summary>
    Exception = 4
  }

  /// <summary>
  ///   从请求构造响应
  /// </summary>
  /// <param name="request"></param>
  public ModbusResponse(ModbusRequest request)
  {
    SlaveId = request.SlaveId;
    FunctionCode = request.FunctionCode;
    StartingAddress = request.StartingAddress;
    Quantity = request.Quantity;
  }

  /// <summary>无请求上下文构造（监听模式观察帧使用：观察到的帧不对应任何 <see cref="ModbusRequest" />）。</summary>
  public ModbusResponse()
  {
  }

  /// <summary>
  ///   从站地址
  /// </summary>
  public byte SlaveId { get; set; } = 1;

  /// <summary>
  ///   功能码
  /// </summary>
  public ModbusFunctionCode FunctionCode { get; set; }

  /// <summary>
  ///   地址
  ///   0-based
  /// </summary>
  public ushort StartingAddress { get; set; }

  /// <summary>
  ///   读请求数量（期望值）
  /// </summary>
  public ushort Quantity { get; set; } = 1;

  /// <summary>
  ///   响应帧自报的数据字节数（读功能 FC01-04 的 byteCount 字段）；写功能响应没有该字段，为 0。
  /// </summary>
  public int ReceivedByteCount { get; set; }

  /// <summary>
  ///   真实返回的寄存器/线圈数量：按响应帧自报的字节数换算（寄存器 2 字节/个，线圈 8 位/字节），
  ///   与请求的 <see cref="Quantity" /> 可能不同——设备允许返回多于请求的数据；写功能取请求数量。
  /// </summary>
  public ushort ReceivedQuantity { get; set; }

  /// <summary>
  ///   当前状态
  /// </summary>
  public ResponseStatus Status { get; set; } = ResponseStatus.Ready;

  /// <summary>
  ///   结果数据
  /// </summary>
  /// <remarks>
  ///   <para>
  ///     通过 <see cref="ModbusRequest" /> 发送时，本数组由 <see cref="ModbusRequest" /> 从响应视图复制并拥有
  ///     （读线圈 / 离散输入为 <c>BitMemory.Memory.ToArray()</c>，读寄存器为
  ///     <c>ReadOnlyMemory&lt;byte&gt;.ToArray()</c>），生命周期完全独立于传输缓冲区：请求返回后可在任意时间读取、
  ///     缓存或跨线程传递。
  ///   </para>
  ///   <para>
  ///     代价是每次请求多一次拷贝；需要零拷贝时请直接调用
  ///     <see cref="SbModbus.Protocol.Modbus.ModbusClient.IModbusClient.ReadCoilsAsync" /> /
  ///     <see cref="SbModbus.Protocol.Modbus.ModbusClient.IModbusClient.ReadDiscreteInputsAsync" />
  ///     （返回 <see cref="Sb.Extensions.System.BitMemory" /> 视图，生命周期随返回值）或
  ///     <see cref="SbModbus.Protocol.Modbus.ModbusClient.IModbusClient.ReadHoldingRegistersAsync" />
  ///     等底层方法。取舍详见 <c>docs/modbus-guide.md</c>“ModbusRequest 与底层 API 的选择”。
  ///   </para>
  /// </remarks>
  public byte[] Data { get; set; } = [];

  /// <summary>
  ///   附加信息（如超时原因、异常说明）
  /// </summary>
  public string? Message { get; set; }

  /// <summary>
  ///   Modbus异常码（异常响应时可用）
  /// </summary>
  public ModbusExceptionCode? ExceptionCode { get; set; }

  /// <summary>
  ///   异常对象（本地调用异常）
  /// </summary>
  public Exception? Error { get; set; }

  /// <summary>
  ///   已经成功
  /// </summary>
  public bool IsSucceed => Status == ResponseStatus.Success;

  /// <summary>
  ///   已经失败
  /// </summary>
  public bool IsBreakdown => Status is ResponseStatus.Timeout or ResponseStatus.Exception;
}
