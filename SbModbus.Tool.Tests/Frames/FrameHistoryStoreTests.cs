using SbModbus.Tool.Frames;
using SbModbus.Tool.Tests.TestSupport;

namespace SbModbus.Tool.Tests.Frames;

/// <summary>帧日志存储测试：写入行的解析、坏行容错、按连接过滤与过期清理。</summary>
public sealed class FrameHistoryStoreTests
{
  private static readonly Guid ProfileId = Guid.Parse("0123456789abcdef0123456789abcdef");

  /// <summary>把若干行写入临时目录下的日志文件。</summary>
  private static void WriteFile(TempDirectory directory, string fileName, params string[] lines) =>
    File.WriteAllText(
      Path.Combine(directory.FullPath, fileName),
      string.Join(Environment.NewLine, lines) + Environment.NewLine);

  /// <summary>创建指向临时目录的存储。</summary>
  private static FrameHistoryStore CreateStore(TempDirectory directory) => new(directory.FullPath, 7);

  /// <summary>写日志行后 Load 解析出行数与内容。</summary>
  [Fact]
  public void Load_ParsesRowsAndContent()
  {
    using var directory = new TempDirectory();
    var store = CreateStore(directory);
    var fileName = FrameHistoryStore.BuildFileName(
      FrameHistoryStore.BuildFilePrefix("Raw 1", ProfileId), DateTime.Today, 0);
    WriteFile(directory, fileName,
      "2026-12-12 08:00:00.000\tRaw 1\tTX\t3\t01 02 03",
      "2026-12-12 08:00:01.000\tRaw 1\tRX\t1\tFF");

    var result = store.Load(null, 100);

    Assert.Equal(2, result.Rows.Count);
    Assert.Equal(1, result.FileCount);
    Assert.Equal(0, result.SkippedLines);

    var first = result.Rows[0];
    Assert.Equal(new DateTime(2026, 12, 12, 8, 0, 0), first.Timestamp);
    Assert.Equal("Raw 1", first.ChannelText);
    Assert.Equal(FrameDirection.Tx, first.Direction);
    Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, first.Payload);
    Assert.Equal("01 02 03", first.Hex);
    Assert.Equal("08:00:00.000", first.TimeText);
  }

  /// <summary>超过 maxRows 时保留最新的尾部行。</summary>
  [Fact]
  public void Load_KeepsNewestRowsWithinMaxRows()
  {
    using var directory = new TempDirectory();
    var store = CreateStore(directory);
    var fileName = FrameHistoryStore.BuildFileName(
      FrameHistoryStore.BuildFilePrefix("Raw 1", ProfileId), DateTime.Today, 0);
    WriteFile(directory, fileName,
      "2026-12-12 08:00:00.000\tRaw 1\tTX\t1\t01",
      "2026-12-12 08:00:01.000\tRaw 1\tTX\t1\t02",
      "2026-12-12 08:00:02.000\tRaw 1\tTX\t1\t03");

    var result = store.Load(null, 2);

    Assert.Equal(2, result.Rows.Count);
    Assert.Equal(new DateTime(2026, 12, 12, 8, 0, 1), result.Rows[0].Timestamp);
    Assert.Equal(new DateTime(2026, 12, 12, 8, 0, 2), result.Rows[1].Timestamp);
  }

  /// <summary>坏行跳过并计数；空行直接忽略不计数。</summary>
  [Fact]
  public void Load_SkipsBadLinesAndCountsThem()
  {
    using var directory = new TempDirectory();
    var store = CreateStore(directory);
    var fileName = FrameHistoryStore.BuildFileName(
      FrameHistoryStore.BuildFilePrefix("Raw 1", ProfileId), DateTime.Today, 0);
    WriteFile(directory, fileName,
      "2026-12-12 08:00:00.000\tRaw 1\tTX\t2\t01 02",
      "",
      "garbage",
      "2026-12-12 08:00:01.000\tRaw 1\tXX\t1\t01",
      "2026-12-12 08:00:02.000\tRaw 1\tTX\t5\t01 02");

    var result = store.Load(null, 100);

    Assert.Single(result.Rows);
    Assert.Equal(1, result.FileCount);
    Assert.Equal(3, result.SkippedLines);
  }

  /// <summary>Load 按连接标识过滤文件；不带标识读取全部连接。</summary>
  [Fact]
  public void Load_FiltersFilesByProfileToken()
  {
    using var directory = new TempDirectory();
    var store = CreateStore(directory);
    var idA = Guid.Parse("0123456789abcdef0123456789abcdef");
    var idB = Guid.Parse("fedcba9876543210fedcba9876543210");
    var fileA = FrameHistoryStore.BuildFileName(FrameHistoryStore.BuildFilePrefix("A", idA), DateTime.Today, 0);
    var fileB = FrameHistoryStore.BuildFileName(FrameHistoryStore.BuildFilePrefix("B", idB), DateTime.Today, 0);
    WriteFile(directory, fileA, "2026-12-12 08:00:00.000\tA\tTX\t1\t01");
    WriteFile(directory, fileB, "2026-12-12 08:00:00.000\tB\tTX\t1\t02");

    var onlyA = store.Load(idA, 100);

    Assert.Single(onlyA.Rows);
    Assert.Equal("A", onlyA.Rows[0].ChannelText);
    Assert.Equal(1, onlyA.FileCount);

    var all = store.Load(null, 100);

    Assert.Equal(2, all.Rows.Count);
    Assert.Equal(2, all.FileCount);
  }

  /// <summary>CleanupOldFiles 删除超过保留天数的文件，保留当天文件。</summary>
  [Fact]
  public void CleanupOldFiles_DeletesOnlyExpiredFiles()
  {
    using var directory = new TempDirectory();
    var store = CreateStore(directory);
    var prefix = FrameHistoryStore.BuildFilePrefix("Raw 1", ProfileId);
    var oldFile = Path.Combine(directory.FullPath,
      FrameHistoryStore.BuildFileName(prefix, DateTime.Today.AddDays(-30), 0));
    var freshFile = Path.Combine(directory.FullPath,
      FrameHistoryStore.BuildFileName(prefix, DateTime.Today, 0));
    File.WriteAllText(oldFile, "2020-11-12 08:00:00.000\tRaw 1\tTX\t1\t01" + Environment.NewLine);
    File.WriteAllText(freshFile, "2026-12-12 08:00:00.000\tRaw 1\tTX\t1\t01" + Environment.NewLine);

    Assert.Equal(1, store.CleanupOldFiles());

    Assert.False(File.Exists(oldFile));
    Assert.True(File.Exists(freshFile));
  }

  /// <summary>文件名规则：前缀净化 + 8 位连接标识，按日期与序号滚动。</summary>
  [Fact]
  public void BuildFileName_CombinesPrefixDateAndIndex()
  {
    Assert.Equal("01234567", FrameHistoryStore.BuildToken(ProfileId));
    Assert.Equal("COM_1-01234567", FrameHistoryStore.BuildFilePrefix("COM:1", ProfileId));
    Assert.Equal("COM_1", FrameHistoryStore.BuildFilePrefix("COM:1", null));
    Assert.Equal(
      "COM_1-01234567-20261212-003.log",
      FrameHistoryStore.BuildFileName("COM_1-01234567", new DateTime(2026, 12, 12), 3));
  }

  /// <summary>TryParseLine 解析完整行；零长度 payload（HEX 段为空）也有效。</summary>
  [Fact]
  public void TryParseLine_ParsesValidAndZeroLengthLines()
  {
    Assert.True(FrameHistoryStore.TryParseLine("2026-12-12 08:00:00.000\tCH\tTX\t2\tAA BB", out var row));
    Assert.NotNull(row);
    Assert.Equal(FrameDirection.Tx, row!.Direction);
    Assert.Equal("CH", row.ChannelText);
    Assert.Equal(2, row.Payload.Length);

    Assert.True(FrameHistoryStore.TryParseLine("2026-12-12 08:00:00.000\tCH\tINFO\t0\t", out var emptyRow));
    Assert.NotNull(emptyRow);
    Assert.Empty(emptyRow!.Payload);
  }

  /// <summary>TryParseLine 拒绝各种坏行并输出空行对象。</summary>
  [Theory]
  [InlineData("garbage")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tTX")]
  [InlineData("2026/12/12 08:00:00.000\tCH\tTX\t1\t01")]
  [InlineData("2026-12-12 08:00:00.000\t\tTX\t1\t01")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tXX\t1\t01")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tTX\t-1\t01")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tTX\t5\t01 02")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tTX\t1\tZZ")]
  [InlineData("2026-12-12 08:00:00.000\tCH\tTX\t2\t012")]
  public void TryParseLine_RejectsBadLines(string line)
  {
    Assert.False(FrameHistoryStore.TryParseLine(line, out var row));
    Assert.Null(row);
  }
}
