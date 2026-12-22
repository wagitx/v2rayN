namespace ServiceLib.ViewModels;

/// <summary>
/// Local patch (Clash alignment): import an ACL4SSR complete config by URL
/// or local file. Creates a new routing profile, keeps the old ones, and
/// switches to the new profile. The source URL is kept on the profile so it
/// can be re-fetched later.
/// </summary>
public partial class AclImportViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    public Interaction<RxVoid, string?> BrowseFileInteraction { get; } = new();

    [Reactive] public partial string Url { get; set; } = string.Empty;
    [Reactive] public partial string FilePath { get; set; } = string.Empty;
    [Reactive] public partial string StatusText { get; set; } = string.Empty;
    [Reactive] public partial bool IsBusy { get; set; }

    public ReactiveCommand<RxVoid, RxVoid> BrowseFileCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> ImportCmd { get; }

    public AclImportViewModel()
    {
        _config = ConfigTextHandler.Config;
        BrowseFileCmd = ReactiveCommand.CreateFromTask(async () =>
        {
            var fileName = await BrowseFileInteraction.HandleSafe(RxVoid.Default);
            if (fileName.IsNotEmpty())
            {
                FilePath = fileName;
            }
        });
        ImportCmd = ReactiveCommand.CreateFromTask(ImportAsync);
    }

    private async Task ImportAsync()
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        try
        {
            string? yamlText;
            string remarks;
            string? sourceUrl = null;
            string? baseDir = null;
            using var downloadHandle = await DownloadService.CreateDownloadServiceWithCheck();
            if (FilePath.IsNotEmpty())
            {
                yamlText = EmbedUtils.LoadResource(FilePath);
                remarks = $"ACL4SSR-{Path.GetFileNameWithoutExtension(FilePath)}";
                baseDir = Path.GetDirectoryName(Path.GetFullPath(FilePath));
            }
            else if (Url.IsNotEmpty())
            {
                sourceUrl = Url.Trim();
                StatusText = "正在下载配置…";
                yamlText = await downloadHandle.TryDownloadString(sourceUrl);
                remarks = "ACL4SSR-导入";
                if (Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri))
                {
                    var name = Path.GetFileNameWithoutExtension(uri.AbsolutePath);
                    if (name.IsNotEmpty())
                    {
                        remarks = $"ACL4SSR-{name}";
                    }
                }
            }
            else
            {
                StatusText = "请贴链接或选择本地文件";
                return;
            }

            StatusText = "正在下载 rule-provider 并转换…";
            var result = await Acl4SsrImportService.ConvertAsync(
                yamlText,
                url => downloadHandle.TryDownloadString(url),
                path =>
                {
                    var full = Path.IsPathRooted(path) || baseDir.IsNullOrEmpty()
                        ? path
                        : Path.Combine(baseDir, path);
                    return File.Exists(full) ? File.ReadAllText(full) : null;
                });
            if (!result.Success)
            {
                StatusText = result.Message;
                NoticeManager.Instance.Enqueue(result.Message);
                return;
            }

            var items = await ConfigDbQuery.RoutingItems();
            var item = new RoutingItem
            {
                Remarks = remarks,
                Url = sourceUrl ?? string.Empty,
                Sort = items.Count + 1,
                RuleVersion = RoutingItem.CurrentRuleVersion,
                DomainStrategy = Global.IPIfNonMatch,
                FinalOutboundTag = result.FinalOutboundTag,
                RuleNum = result.Rules.Count,
                RuleSet = JsonUtils.Serialize(result.Rules, false),
            };
            if (await ConfigDbHandler.SaveRoutingItem(item) != 0)
            {
                StatusText = ResUI.OperationFailed;
                return;
            }
            await ConfigDbHandler.SetDefaultRouting(item);
            var skipped = result.SkippedCount > 0 ? $"，跳过 {result.SkippedCount} 条不支持的规则" : string.Empty;
            NoticeManager.Instance.Enqueue($"{result.Message}{skipped}，已切换为当前规则集");
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(AclImportViewModel), ex);
            StatusText = $"导入失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
