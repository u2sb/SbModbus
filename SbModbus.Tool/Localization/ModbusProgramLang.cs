namespace SbModbus.Tool.Localization;

/// <summary>Modbus 编程模块文案：来自 <c>i18n/SbModbus.Tool/ModbusProgram.*.lang.json</c>。</summary>
public sealed class ModbusProgramLang : LangBase
{
  /// <summary>单例实例。</summary>
  public static ModbusProgramLang Instance { get; } = new();

  private ModbusProgramLang()
    : base("ModbusProgram")
  {
  }

  /// <summary>程序块</summary>
  public string Group_Program => Get("group.program");

  /// <summary>程序库</summary>
  public string Group_Library => Get("group.library");

  /// <summary>步骤</summary>
  public string Group_Steps => Get("group.steps");

  /// <summary>步骤参数</summary>
  public string Group_StepEdit => Get("group.stepEdit");

  /// <summary>程序名</summary>
  public string Label_Name => Get("label.name");

  /// <summary>循环间隔</summary>
  public string Label_Interval => Get("label.interval");

  /// <summary>出错即停</summary>
  public string Label_StopOnError => Get("label.stopOnError");

  /// <summary>功能码</summary>
  public string Label_Function => Get("label.function");

  /// <summary>站号</summary>
  public string Label_UnitId => Get("label.unitId");

  /// <summary>地址</summary>
  public string Label_Address => Get("label.address");

  /// <summary>数量</summary>
  public string Label_Quantity => Get("label.quantity");

  /// <summary>值</summary>
  public string Label_Value => Get("label.value");

  /// <summary>批量值</summary>
  public string Label_Values => Get("label.values");

  /// <summary>休眠</summary>
  public string Label_Sleep => Get("label.sleep");

  /// <summary>{count} 步</summary>
  public string Item_Steps => Get("item.steps");

  /// <summary>Item_Steps 的占位符内插。</summary>
  public string FormatItem_Steps(params object?[] args)
    => Interpolate(Get("item.steps"), args);

  /// <summary>Modbus 程序</summary>
  public string FileType_Flow => Get("fileType.flow");

  /// <summary>新建</summary>
  public string Action_New => Get("action.new");

  /// <summary>保存</summary>
  public string Action_Save => Get("action.save");

  /// <summary>另存为</summary>
  public string Action_SaveAs => Get("action.saveAs");

  /// <summary>删除</summary>
  public string Action_Delete => Get("action.delete");

  /// <summary>导入</summary>
  public string Action_Import => Get("action.import");

  /// <summary>导出</summary>
  public string Action_Export => Get("action.export");

  /// <summary>刷新</summary>
  public string Action_Refresh => Get("action.refresh");

  /// <summary>添加步骤</summary>
  public string Action_AddStep => Get("action.addStep");

  /// <summary>上移</summary>
  public string Action_MoveUp => Get("action.moveUp");

  /// <summary>下移</summary>
  public string Action_MoveDown => Get("action.moveDown");

  /// <summary>复制</summary>
  public string Action_Duplicate => Get("action.duplicate");

  /// <summary>删除步骤</summary>
  public string Action_DeleteStep => Get("action.deleteStep");

  /// <summary>运行</summary>
  public string Action_Run => Get("action.run");

  /// <summary>停止</summary>
  public string Action_Stop => Get("action.stop");

  /// <summary>确认</summary>
  public string Action_Confirm => Get("action.confirm");

  /// <summary>取消</summary>
  public string Action_Cancel => Get("action.cancel");

  /// <summary>还没有程序：点“新建”创建，或从 .flow 文件导入。</summary>
  public string Hint_EmptyLibrary => Get("hint.emptyLibrary");

  /// <summary>还没有步骤：选择功能码后点“添加步骤”。</summary>
  public string Hint_EmptySteps => Get("hint.emptySteps");

  /// <summary>在步骤列表选中一行即可编辑参数。</summary>
  public string Hint_SelectStep => Get("hint.selectStep");

  /// <summary>切换程序会丢弃未保存的修改。</summary>
  public string Hint_Unsaved => Get("hint.unsaved");

  /// <summary>程序运行中，先停止再编辑。</summary>
  public string Hint_Running => Get("hint.running");

  /// <summary>程序目录：{path}</summary>
  public string Hint_StoragePath => Get("hint.storagePath");

  /// <summary>Hint_StoragePath 的占位符内插。</summary>
  public string FormatHint_StoragePath(params object?[] args)
    => Interpolate(Get("hint.storagePath"), args);

  /// <summary>批量值用逗号或空格分隔；线圈写 0/1，寄存器写十进制或 0x 十六进制。</summary>
  public string Hint_Values => Get("hint.values");

  /// <summary>未运行</summary>
  public string Status_Idle => Get("status.idle");

  /// <summary>第 {round} 轮 · 步骤 {index}/{total}</summary>
  public string Status_Progress => Get("status.progress");

  /// <summary>Status_Progress 的占位符内插。</summary>
  public string FormatStatus_Progress(params object?[] args)
    => Interpolate(Get("status.progress"), args);

  /// <summary>已保存：{name}</summary>
  public string Status_Saved => Get("status.saved");

  /// <summary>Status_Saved 的占位符内插。</summary>
  public string FormatStatus_Saved(params object?[] args)
    => Interpolate(Get("status.saved"), args);

  /// <summary>已另存为：{name}</summary>
  public string Status_SavedAs => Get("status.savedAs");

  /// <summary>Status_SavedAs 的占位符内插。</summary>
  public string FormatStatus_SavedAs(params object?[] args)
    => Interpolate(Get("status.savedAs"), args);

  /// <summary>已导入：{name}</summary>
  public string Status_Imported => Get("status.imported");

  /// <summary>Status_Imported 的占位符内插。</summary>
  public string FormatStatus_Imported(params object?[] args)
    => Interpolate(Get("status.imported"), args);

  /// <summary>已导出到：{path}</summary>
  public string Status_Exported => Get("status.exported");

  /// <summary>Status_Exported 的占位符内插。</summary>
  public string FormatStatus_Exported(params object?[] args)
    => Interpolate(Get("status.exported"), args);

  /// <summary>已删除：{name}</summary>
  public string Status_Deleted => Get("status.deleted");

  /// <summary>Status_Deleted 的占位符内插。</summary>
  public string FormatStatus_Deleted(params object?[] args)
    => Interpolate(Get("status.deleted"), args);

  /// <summary>已载入：{name}</summary>
  public string Status_Loaded => Get("status.loaded");

  /// <summary>Status_Loaded 的占位符内插。</summary>
  public string FormatStatus_Loaded(params object?[] args)
    => Interpolate(Get("status.loaded"), args);

  /// <summary>已停止</summary>
  public string Status_Stopped => Get("status.stopped");

  /// <summary>通道已断开，程序已停止。</summary>
  public string Status_ChannelLost => Get("status.channelLost");

  /// <summary>第 {index} 步失败：{message}</summary>
  public string Status_Failed => Get("status.failed");

  /// <summary>Status_Failed 的占位符内插。</summary>
  public string FormatStatus_Failed(params object?[] args)
    => Interpolate(Get("status.failed"), args);

  /// <summary>{count} 个程序文件无法读取，已跳过。</summary>
  public string Status_Skipped => Get("status.skipped");

  /// <summary>Status_Skipped 的占位符内插。</summary>
  public string FormatStatus_Skipped(params object?[] args)
    => Interpolate(Get("status.skipped"), args);

  /// <summary>未保存</summary>
  public string Status_Dirty => Get("status.dirty");

  /// <summary>程序没有步骤，无法运行。</summary>
  public string Error_NoSteps => Get("error.noSteps");

  /// <summary>轮询进行中，先停止轮询再运行程序。</summary>
  public string Error_Polling => Get("error.polling");

  /// <summary>请先新建或选中程序。</summary>
  public string Error_NoProgram => Get("error.noProgram");

  /// <summary>请先选中一个步骤。</summary>
  public string Error_NoSelection => Get("error.noSelection");

  /// <summary>保存失败：{message}</summary>
  public string Error_Save => Get("error.save");

  /// <summary>Error_Save 的占位符内插。</summary>
  public string FormatError_Save(params object?[] args)
    => Interpolate(Get("error.save"), args);

  /// <summary>导入失败：{message}</summary>
  public string Error_Import => Get("error.import");

  /// <summary>Error_Import 的占位符内插。</summary>
  public string FormatError_Import(params object?[] args)
    => Interpolate(Get("error.import"), args);

  /// <summary>导出失败：{message}</summary>
  public string Error_Export => Get("error.export");

  /// <summary>Error_Export 的占位符内插。</summary>
  public string FormatError_Export(params object?[] args)
    => Interpolate(Get("error.export"), args);

  /// <summary>程序目录不可用：{message}</summary>
  public string Error_Storage => Get("error.storage");

  /// <summary>Error_Storage 的占位符内插。</summary>
  public string FormatError_Storage(params object?[] args)
    => Interpolate(Get("error.storage"), args);

  /// <summary>启动失败：{message}</summary>
  public string Error_Run => Get("error.run");

  /// <summary>Error_Run 的占位符内插。</summary>
  public string FormatError_Run(params object?[] args)
    => Interpolate(Get("error.run"), args);

  /// <summary>删除程序“{name}”？删除后无法恢复。</summary>
  public string Confirm_DeleteProgram => Get("confirm.deleteProgram");

  /// <summary>Confirm_DeleteProgram 的占位符内插。</summary>
  public string FormatConfirm_DeleteProgram(params object?[] args)
    => Interpolate(Get("confirm.deleteProgram"), args);

  /// <summary>休眠</summary>
  public string Function_Sleep => Get("function.sleep");

  /// <summary>读线圈</summary>
  public string Function_ReadCoils => Get("function.readCoils");

  /// <summary>读离散输入</summary>
  public string Function_ReadDiscreteInputs => Get("function.readDiscreteInputs");

  /// <summary>读保持寄存器</summary>
  public string Function_ReadHoldingRegisters => Get("function.readHoldingRegisters");

  /// <summary>读输入寄存器</summary>
  public string Function_ReadInputRegisters => Get("function.readInputRegisters");

  /// <summary>写单个线圈</summary>
  public string Function_WriteSingleCoil => Get("function.writeSingleCoil");

  /// <summary>写单个寄存器</summary>
  public string Function_WriteSingleRegister => Get("function.writeSingleRegister");

  /// <summary>写多个线圈</summary>
  public string Function_WriteMultipleCoils => Get("function.writeMultipleCoils");

  /// <summary>写多个寄存器</summary>
  public string Function_WriteMultipleRegisters => Get("function.writeMultipleRegisters");

  /// <summary>{name} · 站号 {unit} · {address} × {count}</summary>
  public string Step_Summary => Get("step.summary");

  /// <summary>Step_Summary 的占位符内插。</summary>
  public string FormatStep_Summary(params object?[] args)
    => Interpolate(Get("step.summary"), args);

  /// <summary>{name} · 站号 {unit} · {address} = {value}</summary>
  public string Step_SummaryValue => Get("step.summaryValue");

  /// <summary>Step_SummaryValue 的占位符内插。</summary>
  public string FormatStep_SummaryValue(params object?[] args)
    => Interpolate(Get("step.summaryValue"), args);

  /// <summary>休眠 {ms} ms</summary>
  public string Step_SummarySleep => Get("step.summarySleep");

  /// <summary>Step_SummarySleep 的占位符内插。</summary>
  public string FormatStep_SummarySleep(params object?[] args)
    => Interpolate(Get("step.summarySleep"), args);

  /// <summary>程序</summary>
  public string Name_Default => Get("name.default");

  /// <summary>全部属性名（切换语言时逐个通知）。</summary>
  protected override string[] PropertyNames => new[]
  {
    nameof(Group_Program),
    nameof(Group_Library),
    nameof(Group_Steps),
    nameof(Group_StepEdit),
    nameof(Label_Name),
    nameof(Label_Interval),
    nameof(Label_StopOnError),
    nameof(Label_Function),
    nameof(Label_UnitId),
    nameof(Label_Address),
    nameof(Label_Quantity),
    nameof(Label_Value),
    nameof(Label_Values),
    nameof(Label_Sleep),
    nameof(Item_Steps),
    nameof(FileType_Flow),
    nameof(Action_New),
    nameof(Action_Save),
    nameof(Action_SaveAs),
    nameof(Action_Delete),
    nameof(Action_Import),
    nameof(Action_Export),
    nameof(Action_Refresh),
    nameof(Action_AddStep),
    nameof(Action_MoveUp),
    nameof(Action_MoveDown),
    nameof(Action_Duplicate),
    nameof(Action_DeleteStep),
    nameof(Action_Run),
    nameof(Action_Stop),
    nameof(Action_Confirm),
    nameof(Action_Cancel),
    nameof(Hint_EmptyLibrary),
    nameof(Hint_EmptySteps),
    nameof(Hint_SelectStep),
    nameof(Hint_Unsaved),
    nameof(Hint_Running),
    nameof(Hint_StoragePath),
    nameof(Hint_Values),
    nameof(Status_Idle),
    nameof(Status_Progress),
    nameof(Status_Saved),
    nameof(Status_SavedAs),
    nameof(Status_Imported),
    nameof(Status_Exported),
    nameof(Status_Deleted),
    nameof(Status_Loaded),
    nameof(Status_Stopped),
    nameof(Status_ChannelLost),
    nameof(Status_Failed),
    nameof(Status_Skipped),
    nameof(Status_Dirty),
    nameof(Error_NoSteps),
    nameof(Error_Polling),
    nameof(Error_NoProgram),
    nameof(Error_NoSelection),
    nameof(Error_Save),
    nameof(Error_Import),
    nameof(Error_Export),
    nameof(Error_Storage),
    nameof(Error_Run),
    nameof(Confirm_DeleteProgram),
    nameof(Function_Sleep),
    nameof(Function_ReadCoils),
    nameof(Function_ReadDiscreteInputs),
    nameof(Function_ReadHoldingRegisters),
    nameof(Function_ReadInputRegisters),
    nameof(Function_WriteSingleCoil),
    nameof(Function_WriteSingleRegister),
    nameof(Function_WriteMultipleCoils),
    nameof(Function_WriteMultipleRegisters),
    nameof(Step_Summary),
    nameof(Step_SummaryValue),
    nameof(Step_SummarySleep),
    nameof(Name_Default),
  };
}
