using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SbModbus.Compatibility;

namespace SbModbus.Transports.Utils.Checks;

/// <summary>Modbus CRC16 计算类（CRC-16/MODBUS，反射多项式 <c>0xA001</c>，初值 <c>0xFFFF</c>）。</summary>
/// <remarks>slicing-by-4 大表（4 × 256 = 1024 项，运行时构建）：基础表加三级派生，每 4 字节 4 次查表。</remarks>
public static class ModbusCrc16
{
  // slicing-by-4 大表：前 256 项为基础表，之后每 256 项一级派生表
  private static readonly ushort[] Table = BuildTable();

  /// <summary>
  ///   运行时构建 1024 项查表（替代硬编码常量表，逻辑等价）。
  /// </summary>
  private static ushort[] BuildTable()
  {
    var table = new ushort[1024];

    // 基础反射表（多项式 0xA001）
    for (var i = 0; i < 256; i++)
    {
      var crc = (ushort)i;
      for (var j = 0; j < 8; j++)
      {
        crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
      }

      table[i] = crc;
    }

    // 偏移 0x100/0x200/0x300：三级逐级派生表
    for (var k = 1; k < 4; k++)
    {
      for (var i = 0; i < 256; i++)
      {
        var prev = table[(k - 1) * 256 + i];
        table[k * 256 + i] = (ushort)((prev >> 8) ^ table[prev & 0xFF]);
      }
    }

    return table;
  }

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  private static unsafe ushort CrcN4(ushort crc, byte* data)
  {
    crc = (ushort)(crc ^ data[0] ^ (data[1] << 8));
    var part1 = Table[(crc & 0xFF) + 0x300];
    var part2 = Table[((crc >> 8) & 0xFF) + 0x200];
    var part3 = Table[data[2] + 0x100];
    var part4 = Table[data[3]];

    return (ushort)(part1 ^ part2 ^ part3 ^ part4);
  }

  [MethodImpl(MethodImplOptions.AggressiveInlining)]
  private static ushort CrcN4(ushort crc, byte data)
  {
    crc = (ushort)(crc ^ data);
    return (ushort)(Table[crc & 0xFF] ^ (crc >> 8));
  }


  /// <summary>
  ///   计算CRC16 (切片4法)
  /// </summary>
  public static ushort CalculateCrc16(ReadOnlySpan<byte> data)
  {
    unsafe
    {
      ushort crc = 0xFFFF;
      var i = 0;
      var length = data.Length;
      fixed (byte* pData = &MemoryMarshal.GetReference(data))
      {
        var ptr = pData;

        // 每次处理 4 字节
        for (; i + 4 <= length; i += 4, ptr += 4)
        {
          crc = CrcN4(crc, ptr);
        }

        // 处理剩余字节
        for (; i < length; i++, ptr++)
        {
          crc = CrcN4(crc, *ptr);
        }
      }

      return crc;
    }
  }

  /// <summary>
  ///   写入CRC16
  /// </summary>
  public static void WriteCrc16(this ArrayBufferWriter<byte> writer)
  {
    var crc = CalculateCrc16(writer.WrittenSpan);

    var crcBytes = writer.GetSpan(2);
    crcBytes[0] = (byte)crc; // 低字节在前 (小端模式)
    crcBytes[1] = (byte)(crc >> 8); // 高字节在后
    writer.Advance(2);
  }
}
