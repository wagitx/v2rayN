using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public partial class ForceRoutingWindow : WindowBase<ForceRoutingViewModel>
{
    public ForceRoutingWindow()
    {
        InitializeComponent();
        btnCancel.Click += (s, e) => Close();

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.ForceProxyText, v => v.txtForceProxy.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ForceDirectText, v => v.txtForceDirect.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SaveCmd, v => v.btnSave).DisposeWith(disposables);
        });
    }
}
