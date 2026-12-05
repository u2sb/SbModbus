using System.Collections;

namespace SbModbus.Tests;

/// <summary>
///   ModbusRequest 单元测试：静态工厂、参数校验边界。
/// </summary>
[Trait("Kind", "Unit")]
public class ModbusRequestTests
{
  [Fact]
  public void CreateReadHoldingRegisters_Defaults_SlaveIdOne()
  {
    var req = ModbusRequest.CreateReadHoldingRegisters(0, 1);

    Assert.Equal(ModbusFunctionCode.ReadHoldingRegisters, req.FunctionCode);
    Assert.Equal((ushort)0, req.StartingAddress);
    Assert.Equal((ushort)1, req.Quantity);
    Assert.Equal((byte)1, req.SlaveId);
  }

  [Fact]
  public void CreateReadCoils_CustomSlaveId_Applied()
  {
    var req = ModbusRequest.CreateReadCoils(10, 5, slaveId: 7);

    Assert.Equal(ModbusFunctionCode.ReadCoils, req.FunctionCode);
    Assert.Equal((ushort)10, req.StartingAddress);
    Assert.Equal((ushort)5, req.Quantity);
    Assert.Equal((byte)7, req.SlaveId);
  }

  [Fact]
  public void CreateReadCoils_QuantityZero_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRequest.CreateReadCoils(0, 0));
  }

  [Fact]
  public void CreateReadCoils_QuantityAbove2000_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRequest.CreateReadCoils(0, 2001));
  }

  [Fact]
  public void CreateReadHoldingRegisters_QuantityAbove125_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRequest.CreateReadHoldingRegisters(0, 126));
  }

  [Fact]
  public void CreateReadHoldingRegisters_MaxQuantity125_Ok()
  {
    var req = ModbusRequest.CreateReadHoldingRegisters(0, 125);
    Assert.Equal((ushort)125, req.Quantity);
  }

  [Fact]
  public void CreateReadCoils_MaxQuantity2000_Ok()
  {
    var req = ModbusRequest.CreateReadCoils(0, 2000);
    Assert.Equal((ushort)2000, req.Quantity);
  }

  [Fact]
  public void CreateReadHoldingRegisters_AddressOverflow_Throws()
  {
    // 起始地址 65535 + 数量 2 - 1 超出 ushort 范围
    Assert.Throws<ArgumentOutOfRangeException>(
      () => ModbusRequest.CreateReadHoldingRegisters(ushort.MaxValue, 2));
  }

  [Fact]
  public void CreateWriteSingleCoil_InvalidPayload_Throws()
  {
    Assert.Throws<ArgumentException>(() => ModbusRequest.CreateWriteSingleCoil(0, [0x01, 0x02]));
  }

  [Fact]
  public void CreateWriteSingleCoil_True_ProducesFF00()
  {
    var req = ModbusRequest.CreateWriteSingleCoil(0, true);

    Assert.Equal(ModbusFunctionCode.WriteSingleCoil, req.FunctionCode);
    Assert.Equal(new byte[] { 0xFF, 0x00 }, req.Data);
  }

  [Fact]
  public void CreateWriteSingleRegister_Value_BigEndianPayload()
  {
    var req = ModbusRequest.CreateWriteSingleRegister(5, 0x1234);

    Assert.Equal(ModbusFunctionCode.WriteSingleRegister, req.FunctionCode);
    Assert.Equal(new byte[] { 0x12, 0x34 }, req.Data);
  }

  [Fact]
  public void CreateWriteMultipleRegisters_OddLength_Throws()
  {
    Assert.Throws<ArgumentException>(
      () => ModbusRequest.CreateWriteMultipleRegisters(0, new byte[] { 0x01, 0x02, 0x03 }));
  }

  [Fact]
  public void CreateWriteMultipleRegisters_EvenLength_QuantityDerived()
  {
    var req = ModbusRequest.CreateWriteMultipleRegisters(0, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD });

    Assert.Equal(ModbusFunctionCode.WriteMultipleRegisters, req.FunctionCode);
    Assert.Equal((ushort)2, req.Quantity);
    Assert.Equal(4, req.Data.Length);
  }

  [Fact]
  public void CreateWriteMultipleCoils_BitArray_ByteCountDerived()
  {
    var req = ModbusRequest.CreateWriteMultipleCoils(0, new BitArray(10, true));

    Assert.Equal(ModbusFunctionCode.WriteMultipleCoils, req.FunctionCode);
    Assert.Equal((ushort)10, req.Quantity);
    Assert.Equal(2, req.Data.Length);
  }

  [Fact]
  public void CreateWriteMultipleCoils_MaxQuantity1968_Ok()
  {
    var req = ModbusRequest.CreateWriteMultipleCoils(0, new BitArray(1968, false));
    Assert.Equal((ushort)1968, req.Quantity);
  }

  [Fact]
  public void CreateWriteMultipleRegisters_MaxRegisters123_Ok()
  {
    var req = ModbusRequest.CreateWriteMultipleRegisters(0, new byte[246]);
    Assert.Equal((ushort)123, req.Quantity);
  }
}
