using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class AclImportWindow : WindowBase<AclImportViewModel>
{
    public AclImportWindow()
    {
        InitializeComponent();
        btnCancel.Click += (s, e) => Close();

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.Url, v => v.txtUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.FilePath, v => v.txtFilePath.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.IsBusy, v => v.btnImport.IsEnabled, isBusy => !isBusy).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.BrowseFileCmd, v => v.btnBrowse).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ImportCmd, v => v.btnImport).DisposeWith(disposables);

            ViewModel.BrowseFileInteraction.RegisterHandler(async interaction =>
            {
                var fileName = await UI.OpenFileDialog(null);
                interaction.SetOutput(fileName);
            }).DisposeWith(disposables);
        });
    }
}
