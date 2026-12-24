namespace ServiceLib.ViewModels;

/// <summary>
/// Local patch: quick edit dialog for the selected profiles. Overwrite
/// shows one text box, replace shows the old and new text boxes.
/// </summary>
public partial class QuickEditViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    public EQuickEditTarget Target { get; }
    public EQuickEditMode Mode { get; }
    public bool IsReplace => Mode == EQuickEditMode.Replace;
    public string Title { get; }
    public string Hint { get; }

    [Reactive] public partial string OldText { get; set; }
    [Reactive] public partial string NewText { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> ConfirmCmd { get; }

    public QuickEditViewModel(EQuickEditTarget target, EQuickEditMode mode, int selectedCount)
    {
        Target = target;
        Mode = mode;
        OldText = string.Empty;
        NewText = string.Empty;

        var targetName = target switch
        {
            EQuickEditTarget.Remarks => "备注",
            EQuickEditTarget.Address => "主机",
            _ => "全局",
        };
        var modeName = mode == EQuickEditMode.Overwrite ? "覆盖" : "替换";
        Title = $"快捷编辑 · {targetName} · {modeName}（已选 {selectedCount} 个）";
        Hint = target == EQuickEditTarget.Global
            ? "在备注、主机、SNI、Host、路径等字段中查找并替换，不修改 UUID、密码等凭据。新文本留空表示删除匹配到的内容。"
            : mode == EQuickEditMode.Overwrite
                ? $"选中节点的{targetName}将全部改为填写的内容，不能为空。"
                : $"只替换{targetName}中匹配到的内容，新文本留空表示删除匹配到的内容。";

        ConfirmCmd = ReactiveCommand.Create(Confirm);
    }

    private void Confirm()
    {
        if (Mode == EQuickEditMode.Overwrite && NewText.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue("覆盖内容不能为空");
            return;
        }

        if (Mode == EQuickEditMode.Replace && OldText.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue("原文本不能为空");
            return;
        }

        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
