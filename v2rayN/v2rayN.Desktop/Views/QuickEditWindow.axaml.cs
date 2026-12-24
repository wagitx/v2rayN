using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public partial class QuickEditWindow : WindowBase<QuickEditViewModel>
{
    public QuickEditWindow()
    {
        InitializeComponent();
        btnCancel.Click += (s, e) => Close();

        this.WhenActivated(disposables =>
        {
            if (ViewModel is { IsReplace: false })
            {
                lblOldText.IsVisible = false;
                txtOldText.IsVisible = false;
                lblNewText.Text = "覆盖为";
            }

            this.Bind(ViewModel, vm => vm.OldText, v => v.txtOldText.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.NewText, v => v.txtNewText.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ConfirmCmd, v => v.btnConfirm).DisposeWith(disposables);

            (ViewModel is { IsReplace: true } ? txtOldText : txtNewText).Focus();
        });
    }
}
