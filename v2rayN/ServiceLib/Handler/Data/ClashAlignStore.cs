namespace ServiceLib.Handler.Data;

/// <summary>
/// Local patch (Clash alignment): forced lists and the migration marker live
/// in their own file inside guiConfigs, so they travel with the backup zip
/// (local and WebDAV) and the official build, which does not know the file,
/// leaves it untouched when switching back and forth. The marker is also
/// kept in guiNConfig.json: restoring an old backup removes it there, which
/// is what re-triggers the one-time migration on the restored config.
/// </summary>
public static class ClashAlignStore
{
    public const string FileName = "clashAlign.json";

    public sealed class Data
    {
        public int Version { get; set; }
        public string? ForceProxyDomains { get; set; }
        public string? ForceDirectDomains { get; set; }
    }

    public static string DefaultPath => Utils.GetConfigPath(FileName);

    public static Data? Load(string? path = null)
    {
        try
        {
            var text = EmbedUtils.LoadResource(path ?? DefaultPath);
            return text.IsNullOrEmpty() ? null : JsonUtils.Deserialize<Data>(text);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ClashAlignStore), ex);
            return null;
        }
    }

    public static void Save(Data data, string? path = null)
    {
        try
        {
            File.WriteAllText(path ?? DefaultPath, JsonUtils.Serialize(data, true, true));
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ClashAlignStore), ex);
        }
    }
}
