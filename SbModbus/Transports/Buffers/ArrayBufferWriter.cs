// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// 仅 netstandard2.0 需要本移植版：ns2.1 门面与 net6+ BCL 均自带 System.Buffers.ArrayBufferWriter<T>。
#if NETSTANDARD2_0
using System.Buffers;
using System.Diagnostics;
using CommunityToolkit.Diagnostics;

namespace System.Buffers
{
  /// <summary>
  ///   基于堆上数组的输出缓冲，可实现 <typeparamref name="T" /> 数据的写入。
  /// </summary>
  public sealed class ArrayBufferWriter<T> : IBufferWriter<T>
  {
    // Array.MaxLength 的副本。
    // 供面向 .NET Framework 的项目使用。
    private const int ArrayMaxLength = 0x7FFFFFC7;

    private const int DefaultInitialBufferSize = 256;

    private T[] _buffer;


    /// <summary>
    ///   创建 <see cref="ArrayBufferWriter{T}" /> 实例，使用默认初始容量。
    /// </summary>
    public ArrayBufferWriter()
    {
      _buffer = [];
      WrittenCount = 0;
    }

    /// <summary>
    ///   创建 <see cref="ArrayBufferWriter{T}" /> 实例，并指定初始容量。
    /// </summary>
    /// <param name="initialCapacity">底层缓冲的初始容量下限。</param>
    /// <exception cref="ArgumentException">
    ///   <paramref name="initialCapacity" /> 不为正数（小于等于 0）时抛出。
    /// </exception>
    public ArrayBufferWriter(int initialCapacity)
    {
      if (initialCapacity <= 0)
      {
        ThrowHelper.ThrowArgumentException(null, nameof(initialCapacity));
      }

      _buffer = new T[initialCapacity];
      WrittenCount = 0;
    }

    /// <summary>
    ///   以 <see cref="ReadOnlyMemory{T}" /> 形式返回目前已写入底层缓冲的数据。
    /// </summary>
    public ReadOnlyMemory<T> WrittenMemory => _buffer.AsMemory(0, WrittenCount);

    /// <summary>
    ///   以 <see cref="ReadOnlySpan{T}" /> 形式返回目前已写入底层缓冲的数据。
    /// </summary>
    public ReadOnlySpan<T> WrittenSpan => _buffer.AsSpan(0, WrittenCount);

    /// <summary>
    ///   返回目前已写入底层缓冲的数据量。
    /// </summary>
    public int WrittenCount { get; private set; }

    /// <summary>
    ///   返回底层缓冲的总容量。
    /// </summary>
    public int Capacity => _buffer.Length;

    /// <summary>
    ///   返回无需扩容就仍可写入的剩余空间。
    /// </summary>
    public int FreeCapacity => _buffer.Length - WrittenCount;

    /// <summary>
    ///   通知 <see cref="IBufferWriter{T}" /> 已向获取到的 <see cref="Span{T}" /> / <see cref="Memory{T}" />
    ///   写入了 <paramref name="count" /> 个数据。
    /// </summary>
    /// <exception cref="ArgumentException">
    ///   <paramref name="count" /> 为负数时抛出。
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///   推进量越过底层缓冲末尾时抛出。
    /// </exception>
    /// <remarks>
    ///   调用 <see cref="Advance" /> 后必须重新申请新缓冲才能继续写入，不能继续使用之前获取的缓冲。
    /// </remarks>
    public void Advance(int count)
    {
      if (count < 0)
      {
        ThrowHelper.ThrowArgumentException(null, nameof(count));
      }

      if (WrittenCount > _buffer.Length - count)
      {
        ThrowInvalidOperationException_AdvancedTooFar(_buffer.Length);
      }

      WrittenCount += count;
    }

    /// <summary>
    ///   返回一段可供写入的 <see cref="Memory{T}" />，长度至少为 <paramref name="sizeHint" />；
    ///   不提供（或传 0）时返回某段非空缓冲。
    /// </summary>
    /// <exception cref="ArgumentException">
    ///   <paramref name="sizeHint" /> 为负数时抛出。
    /// </exception>
    /// <remarks>
    ///   <para>不会返回空的 <see cref="Memory{T}" />。</para>
    ///   <para>不保证多次调用返回同一缓冲或同大小的缓冲。</para>
    ///   <para>调用 <see cref="Advance" /> 后必须重新申请新缓冲才能继续写入，不能继续使用之前获取的缓冲。</para>
    /// </remarks>
    public Memory<T> GetMemory(int sizeHint = 0)
    {
      CheckAndResizeBuffer(sizeHint);
      Debug.Assert(_buffer.Length > WrittenCount);
      return _buffer.AsMemory(WrittenCount);
    }

    /// <summary>
    ///   返回一段可供写入的 <see cref="Span{T}" />，长度至少为 <paramref name="sizeHint" />；
    ///   不提供（或传 0）时返回某段非空缓冲。
    /// </summary>
    /// <exception cref="ArgumentException">
    ///   <paramref name="sizeHint" /> 为负数时抛出。
    /// </exception>
    /// <remarks>
    ///   <para>不会返回空的 <see cref="Span{T}" />。</para>
    ///   <para>不保证多次调用返回同一缓冲或同大小的缓冲。</para>
    ///   <para>调用 <see cref="Advance" /> 后必须重新申请新缓冲才能继续写入，不能继续使用之前获取的缓冲。</para>
    /// </remarks>
    public Span<T> GetSpan(int sizeHint = 0)
    {
      CheckAndResizeBuffer(sizeHint);
      Debug.Assert(_buffer.Length > WrittenCount);
      return _buffer.AsSpan(WrittenCount);
    }

    /// <summary>
    ///   清空已写入底层缓冲的数据。
    /// </summary>
    /// <remarks>
    ///   复用前必须先清空 <see cref="ArrayBufferWriter{T}" />。
    /// </remarks>
    public void Clear()
    {
      Debug.Assert(_buffer.Length >= WrittenCount);
      _buffer.AsSpan(0, WrittenCount).Clear();
      WrittenCount = 0;
    }

    /// <summary>
    ///   把写入位置归零但不擦除底层缓冲内容。
    ///   仅旧 TFM 的移植实现提供（net6+ 的 BCL 版没有该成员）。
    /// </summary>
    public void ResetWrittenCount() => WrittenCount = 0;

    private void CheckAndResizeBuffer(int sizeHint)
    {
      if (sizeHint < 0)
      {
        ThrowHelper.ThrowArgumentException(nameof(sizeHint));
      }

      if (sizeHint == 0)
      {
        sizeHint = 1;
      }

      if (sizeHint > FreeCapacity)
      {
        var currentLength = _buffer.Length;

        // 扩容量取 sizeHint 与当前长度翻两者中的较大值
        var growBy = Math.Max(sizeHint, currentLength);

        if (currentLength == 0)
        {
          growBy = Math.Max(growBy, DefaultInitialBufferSize);
        }

        var newSize = currentLength + growBy;

        if ((uint)newSize > int.MaxValue)
        {
          // 尝试扩到 ArrayMaxLength
          var needed = (uint)(currentLength - FreeCapacity + sizeHint);
          Debug.Assert(needed > currentLength);

          if (needed > ArrayMaxLength)
          {
            ThrowOutOfMemoryException(needed);
          }

          newSize = ArrayMaxLength;
        }

        Array.Resize(ref _buffer, newSize);
      }

      Debug.Assert(FreeCapacity > 0 && FreeCapacity >= sizeHint);
    }

    private static void ThrowInvalidOperationException_AdvancedTooFar(int capacity)
    {
      ThrowHelper.ThrowInvalidOperationException($"AdvancedTooFar, capacity: {capacity}");
    }

    private static void ThrowOutOfMemoryException(uint capacity)
    {
      throw new OutOfMemoryException($"buffer maximum exceeded, capacity: {capacity}");
    }
  }
}
#endif
