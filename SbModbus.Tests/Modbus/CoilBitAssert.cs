using Sb.Extensions.System;

namespace SbModbus.Tests;

/// <summary>
///   线圈/离散输入位视图（<see cref="BitMemory" />）检查辅助：
///   <see cref="BitMemory.Length" /> 是点数量而非字节数，位索引为 LSB0，索引 <c>i</c> 对应读取起始地址加 <c>i</c>；
///   原始位图字节通过 <see cref="BitMemory.Memory" /> 或 <see cref="BitMemory.Span" /> 访问。
/// </summary>
internal static class CoilBitAssert
{
  /// <summary>检查位视图长度与逐位值（LSB0）。</summary>
  public static void Equal(BitMemory bits, params bool[] expected)
  {
    Assert.Equal(expected.Length, bits.Length);
    for (var i = 0; i < expected.Length; i++)
    {
      Assert.Equal(expected[i], bits.Get(i));
    }
  }

  /// <summary>检查长度等于 <paramref name="expectedLength" />，且仅 <paramref name="trueIndices" /> 为 true。</summary>
  public static void OnlyTrueAt(BitMemory bits, int expectedLength, params int[] trueIndices)
  {
    Assert.Equal(expectedLength, bits.Length);
    var expected = new bool[expectedLength];
    foreach (var index in trueIndices)
    {
      expected[index] = true;
    }

    for (var i = 0; i < expectedLength; i++)
    {
      Assert.Equal(expected[i], bits.Get(i));
    }
  }

  /// <summary>检查底层原始位图字节（长度 <c>ceil(Length / 8)</c>；LSB0 连续布局）。</summary>
  public static void RawBytes(BitMemory bits, params byte[] expected)
  {
    Assert.Equal(expected.Length, bits.Memory.Length);
    Assert.Equal(expected, bits.Memory.ToArray());
  }

  /// <summary>
  ///   检查尾部 padding 位为 0：<see cref="BitMemory.Length" /> 非 8 倍数时，
  ///   末字节中 <c>[Length % 8, 8)</c> 位必须为 0（协议填充位不进入视图）。
  /// </summary>
  public static void PaddingBitsAreZero(BitMemory bits)
  {
    var remainder = bits.Length & 7;
    if (remainder == 0)
    {
      return;
    }

    var paddingMask = (byte)(0xFF << remainder);
    Assert.Equal(0, bits.Span[^1] & paddingMask);
  }
}
