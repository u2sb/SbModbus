namespace SbModbus.Tests;

/// <summary>Modbus 寄存器存储纯逻辑测试。</summary>
[Trait("Kind", "Unit")]
public class ModbusRegistersTests
{
  [Fact]
  public void Lock_Unlock_AllowsReentrantAccess()
  {
    var registers = new ModbusRegisters();
    using (var locked = registers.Lock())
    {
      locked[0] = 0xABCD;
    }

    // 释放锁后可再次获取，数据保持
    using var lockedAgain = registers.Lock();
    Assert.Equal((ushort)0xABCD, lockedAgain[0]);
  }

  [Fact]
  public void LockedRegisters_ReadWrite()
  {
    var registers = new ModbusRegisters();
    using var locked = registers.Lock();

    locked[0] = 0xABCD;
    Assert.Equal((ushort)0xABCD, locked[0]);
  }

  [Fact]
  public void LockedRegisters_DefaultIsZero()
  {
    var registers = new ModbusRegisters();
    using var locked = registers.Lock();

    Assert.Equal((ushort)0, locked[10]);
  }

  [Fact]
  public void LockedRegisters_MultipleIndependent()
  {
    var registers = new ModbusRegisters();
    using var locked = registers.Lock();

    locked[0] = 0x1111;
    locked[1] = 0x2222;
    locked[2] = 0x3333;

    Assert.Equal((ushort)0x1111, locked[0]);
    Assert.Equal((ushort)0x2222, locked[1]);
    Assert.Equal((ushort)0x3333, locked[2]);
  }

  [Fact]
  public void LockedRegisters_HighAddress_Works()
  {
    var registers = new ModbusRegisters();
    using var locked = registers.Lock();

    locked[50] = 0xBEEF;
    Assert.Equal((ushort)0xBEEF, locked[50]);
  }

  [Fact]
  public void LockedRegisters_MaxAddress_Works()
  {
    var registers = new ModbusRegisters();
    using var locked = registers.Lock();

    // 地址空间 0–65535 全部可用（原数组 131070 字节缺末尾 1 个寄存器）
    locked[ushort.MaxValue] = 0xCAFE;
    Assert.Equal((ushort)0xCAFE, locked[ushort.MaxValue]);
  }
}
