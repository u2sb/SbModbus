using SbModbus.Tool.Tests.TestSupport;
using SbModbus.Tool.ViewModels.Pages.Program;

using Zio;
using Zio.FileSystems;

namespace SbModbus.Tool.Tests.Program;

/// <summary>程序库：保存、列出、读取与删除。</summary>
public sealed class ProgramStoreTests
{
  /// <summary>保存后能列出、读回相同内容，删除后列表为空。</summary>
  [Fact]
  public void SaveLoadListDelete_RoundTrips()
  {
    using var temp = new TempDirectory();
    using var fileSystem = CreateFileSystem(temp.FullPath);
    ProgramStore.FileSystemOverride = fileSystem;

    try
    {
      var document = new ProgramDocument
      {
        Name = "测试程序",
        IntervalMs = 500,
        StationId = 3,
        StopOnError = false,
        Steps =
        [
          new ProgramStep
          {
            Type = ProgramStepType.ReadHoldingRegisters,
            UnitId = 3,
            Address = 10,
            Quantity = 2
          },
          new ProgramStep { Type = ProgramStepType.Delay, DelayMs = 250 }
        ]
      };

      Assert.True(ProgramStore.Save(document));
      Assert.Equal(["测试程序"], ProgramStore.List());

      var loaded = ProgramStore.Load("测试程序");
      Assert.NotNull(loaded);
      Assert.Equal(500, loaded!.IntervalMs);
      Assert.Equal((byte)3, loaded.StationId);
      Assert.False(loaded.StopOnError);
      Assert.Equal(2, loaded.Steps.Count);
      Assert.Equal((ushort)10, loaded.Steps[0].Address);
      Assert.Equal(ProgramStepType.Delay, loaded.Steps[1].Type);

      ProgramStore.Delete("测试程序");
      Assert.Empty(ProgramStore.List());
      Assert.Null(ProgramStore.Load("测试程序"));
    }
    finally
    {
      ProgramStore.FileSystemOverride = null;
    }
  }

  /// <summary>在临时目录上建立 Zio 文件系统。</summary>
  private static IFileSystem CreateFileSystem(string root)
  {
    var physical = new PhysicalFileSystem();
    return new SubFileSystem(physical, physical.ConvertPathFromInternal(Path.GetFullPath(root)));
  }
}
