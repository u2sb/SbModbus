namespace SbModbus.Tests;

/// <summary>Modbus 异常工厂/异常码纯逻辑测试。</summary>
[Trait("Kind", "Unit")]
public class ModbusExceptionTests
{
  [Fact]
  public void Throw_SimpleMessage_ExceptionContainsMessage()
  {
    var ex = Assert.Throws<ModbusException>(() =>
      ModbusException.Throw("test error message"));

    Assert.Equal("test error message", ex.Message);
  }

  [Fact]
  public void Throw_IllegalFunction_SetsExceptionCode()
  {
    var ex = Assert.Throws<ModbusException>(() =>
      ModbusException.Throw(ModbusFunctionCode.ReadCoils, ModbusExceptionCode.IllegalFunction));

    Assert.Equal(ModbusExceptionCode.IllegalFunction, ex.ExceptionCode);
  }

  [Fact]
  public void Throw_IllegalDataAddress_SetsExceptionCode()
  {
    var ex = Assert.Throws<ModbusException>(() =>
      ModbusException.Throw(ModbusFunctionCode.ReadHoldingRegisters, ModbusExceptionCode.IllegalDataAddress));

    Assert.Equal(ModbusExceptionCode.IllegalDataAddress, ex.ExceptionCode);
  }

  [Fact]
  public void Throw_WriteMultipleRegisters_IllegalDataValue_HasSpecificMessage()
  {
    var ex = Assert.Throws<ModbusException>(() =>
      ModbusException.Throw(ModbusFunctionCode.WriteMultipleRegisters, ModbusExceptionCode.IllegalDataValue));

    Assert.Equal(ModbusExceptionCode.IllegalDataValue, ex.ExceptionCode);
    Assert.Contains("123", ex.Message);
  }

  [Fact]
  public void Throw_ReadHoldingRegisters_IllegalDataValue_HasSpecificMessage()
  {
    var ex = Assert.Throws<ModbusException>(() =>
      ModbusException.Throw(ModbusFunctionCode.ReadHoldingRegisters, ModbusExceptionCode.IllegalDataValue));

    Assert.Equal(ModbusExceptionCode.IllegalDataValue, ex.ExceptionCode);
    Assert.Contains("125", ex.Message);
  }
}
