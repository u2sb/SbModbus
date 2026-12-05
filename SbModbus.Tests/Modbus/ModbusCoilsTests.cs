namespace SbModbus.Tests;

/// <summary>Modbus 线圈存储（<see cref="BitMemory" /> 位视图）纯逻辑测试。</summary>
[Trait("Kind", "Unit")]
public class ModbusCoilsTests
{
  [Fact]
  public void Lock_Unlock_AllowsReentrantAccess()
  {
    var coils = new ModbusCoils();
    using (var locked = coils.Lock())
    {
      locked[0] = true;
    }

    // 释放锁后可再次获取，数据保持
    using var lockedAgain = coils.Lock();
    Assert.True(lockedAgain[0]);
  }

  [Fact]
  public void LockedCoils_ReadWriteBit()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    locked[5] = true;
    Assert.True(locked[5]);
  }

  [Fact]
  public void LockedCoils_DefaultIsFalse()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    Assert.False(locked[10]);
  }

  [Fact]
  public void LockedCoils_MultipleBitsIndependent()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    locked[0] = true;
    locked[1] = false;
    locked[2] = true;

    Assert.True(locked[0]);
    Assert.False(locked[1]);
    Assert.True(locked[2]);
  }

  [Fact]
  public void LockedCoils_HighAddress_Works()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    locked[100] = true;
    Assert.True(locked[100]);
  }

  [Fact]
  public void LockedCoils_MaxAddress_Works()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    // 地址空间 0–65535 全部可用（原数组 8191 字节缺末尾 8 位）
    locked[ushort.MaxValue] = true;
    Assert.True(locked[ushort.MaxValue]);
    locked[ushort.MaxValue] = false;
    Assert.False(locked[ushort.MaxValue]);
  }

  [Fact]
  public void LockedCoils_Data_IsBitMemoryView()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();

    locked[5] = true;
    var data = locked.Data;

    // 服务端存储暴露 BitMemory：Length = 65536 点（不是字节数），LSB0。
    Assert.Equal(ModbusCoils.MaxCount, data.Length);
    Assert.True(data.Get(5));
    Assert.False(data.Get(4));

    // 通过 BitMemory 写回同一底层存储。
    data.Set(6, true);
    Assert.True(locked[6]);
  }

  [Fact]
  public void CoilsWriteHandlerArgs_OldData_IsBitSnapshot()
  {
    var coils = new ModbusCoils();
    using var locked = coils.Lock();
    locked[3] = true;
    locked[4] = false;
    locked[5] = true;

    var args = new ModbusCoilsHandlerArgs(locked, offset: 3, count: 3);

    // 旧值快照：Length = 写入线圈数，索引 0 对应 offset。
    Assert.Equal(3, args.OldData.Length);
    Assert.True(args.OldData.Get(0));
    Assert.False(args.OldData.Get(1));
    Assert.True(args.OldData.Get(2));
    Assert.Equal(1, args.OldData.Memory.Length);   // ceil(3/8)=1
  }
}
