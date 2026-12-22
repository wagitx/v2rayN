namespace ServiceLib.ViewModels;

/// <summary>
/// Local patch (Clash alignment): forced proxy/direct lists, one entry per
/// line, stored in the local config only. They are prepended to every
/// routing profile at generation time and DNS follows them automatically.
/// </summary>
public partial class ForceRoutingViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    [Reactive] public partial string ForceProxyText { get; set; }
    [Reactive] public partial string ForceDirectText { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> SaveCmd { get; }

    public ForceRoutingViewModel()
    {
        _config = ConfigTextHandler.Config;
        ForceProxyText = _config.RoutingBasicItem.ForceProxyDomains ?? string.Empty;
        ForceDirectText = _config.RoutingBasicItem.ForceDirectDomains ?? string.Empty;
        SaveCmd = ReactiveCommand.CreateFromTask(SaveAsync);
    }

    private async Task SaveAsync()
    {
        _config.RoutingBasicItem.ForceProxyDomains = ForceProxyText?.Trim();
        _config.RoutingBasicItem.ForceDirectDomains = ForceDirectText?.Trim();
        await ConfigTextHandler.SaveConfig();
        NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
        RequestClose?.Invoke(this, EventArgs.Empty);
    }
}
