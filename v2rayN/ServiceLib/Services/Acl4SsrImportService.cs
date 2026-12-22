using YamlDotNet.RepresentationModel;

namespace ServiceLib.Services;

/// <summary>
/// Local patch (Clash alignment): import an ACL4SSR complete Clash config
/// (YAML with rule-providers + rules, by URL or local file) as a v2rayN
/// routing profile. Providers are downloaded and expanded entry by entry;
/// groups resolve by the file's own default choice. Anything that is not
/// that format is rejected with a message instead of being half-imported.
/// </summary>
public static class Acl4SsrImportService
{
    public sealed record ImportResult(
        bool Success,
        string Message,
        List<RulesItem> Rules,
        string FinalOutboundTag,
        int SkippedCount);

    private static ImportResult Fail(string message) => new(false, message, [], Global.ProxyTag, 0);

    /// <param name="yamlText">The complete ACL4SSR config text.</param>
    /// <param name="downloadText">Fetches a rule-provider URL; null on failure.</param>
    /// <param name="readLocalFile">Reads a type:file provider path; null on failure.</param>
    public static async Task<ImportResult> ConvertAsync(
        string? yamlText,
        Func<string, Task<string?>> downloadText,
        Func<string, string?>? readLocalFile = null)
    {
        if (yamlText.IsNullOrEmpty())
        {
            return Fail("内容为空，不是 ACL4SSR 完整配置格式");
        }

        YamlMappingNode root;
        try
        {
            root = YamlUtils.FromYaml(YamlUtils.PreprocessYaml(yamlText) ?? yamlText);
        }
        catch
        {
            return Fail("YAML 解析失败，不是 ACL4SSR 完整配置格式");
        }

        var providersNode = GetMapping(root, "rule-providers");
        var rulesNode = GetSequence(root, "rules");
        if (providersNode == null || providersNode.Children.Count == 0
            || rulesNode == null || rulesNode.Children.Count == 0)
        {
            return Fail("缺少 rule-providers 或 rules，不是 ACL4SSR 完整配置格式（不支持单个 .list）");
        }

        var groups = ParseGroups(root);
        var providers = ParseProviders(providersNode);

        var rules = new List<RulesItem>();
        var finalOutbound = Global.ProxyTag;
        var skipped = 0;
        var providerCache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var ruleNode in rulesNode.Children)
        {
            var line = ScalarValue(ruleNode)?.Trim();
            if (line.IsNullOrEmpty())
            {
                continue;
            }
            var parts = line.Split(',').Select(p => p.Trim()).ToList();
            var type = parts[0].ToUpperInvariant();

            if (type is "MATCH" or "FINAL")
            {
                if (parts.Count >= 2)
                {
                    finalOutbound = ResolveGroup(parts[1], groups);
                }
                continue;
            }
            if (parts.Count < 3)
            {
                skipped++;
                continue;
            }

            var target = parts[1];
            // The group is the last field that is not an option like no-resolve.
            var groupName = parts.Skip(2).FirstOrDefault(p => !IsRuleOption(p)) ?? parts[2];
            var outbound = ResolveGroup(groupName, groups);

            if (type == "RULE-SET")
            {
                if (!providers.TryGetValue(target, out var provider))
                {
                    skipped++;
                    continue;
                }
                if (!providerCache.TryGetValue(target, out var entries))
                {
                    entries = await LoadProviderEntriesAsync(provider, downloadText, readLocalFile);
                    providerCache[target] = entries;
                }
                if (entries.Count == 0)
                {
                    skipped++;
                    continue;
                }
                skipped += AddEntries(rules, entries, provider.Behavior, outbound, target);
            }
            else
            {
                skipped += AddEntries(rules, [line], "classical", outbound, type);
            }
        }

        // The microsoft rule list contains the github domains (Microsoft
        // owns GitHub) and ACL4SSR files put the microsoft group first, so
        // github would be captured by the direct rule. Move github provider
        // rules ahead of microsoft provider rules, like the built-in preset.
        var microsoftIndex = rules.FindIndex(r => r.Remarks?.Contains("microsoft", StringComparison.OrdinalIgnoreCase) == true);
        if (microsoftIndex >= 0)
        {
            var githubRules = rules.Where(r => r.Remarks?.Contains("github", StringComparison.OrdinalIgnoreCase) == true).ToList();
            if (githubRules.Count > 0 && rules.IndexOf(githubRules[0]) > microsoftIndex)
            {
                rules.RemoveAll(r => githubRules.Contains(r));
                rules.InsertRange(microsoftIndex, githubRules);
            }
        }

        if (rules.Count == 0)
        {
            return Fail("没有转换出任何规则，请确认是 ACL4SSR 完整配置格式");
        }
        return new ImportResult(true, $"导入 {rules.Count} 条规则", rules, finalOutbound, skipped);
    }

    private sealed record Provider(string Behavior, string Type, string? Url, string? Path);

    private static Dictionary<string, Provider> ParseProviders(YamlMappingNode node)
    {
        var result = new Dictionary<string, Provider>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in node.Children)
        {
            var name = ScalarValue(key);
            if (name.IsNullOrEmpty() || value is not YamlMappingNode map)
            {
                continue;
            }
            result[name] = new Provider(
                Behavior: (ScalarValue(GetNode(map, "behavior")) ?? "classical").ToLowerInvariant(),
                Type: (ScalarValue(GetNode(map, "type")) ?? "http").ToLowerInvariant(),
                Url: ScalarValue(GetNode(map, "url")),
                Path: ScalarValue(GetNode(map, "path")));
        }
        return result;
    }

    private static Dictionary<string, List<string>> ParseGroups(YamlMappingNode root)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var groupsNode = GetSequence(root, "proxy-groups");
        if (groupsNode == null)
        {
            return result;
        }
        foreach (var child in groupsNode.Children)
        {
            if (child is not YamlMappingNode map)
            {
                continue;
            }
            var name = ScalarValue(GetNode(map, "name"));
            if (name.IsNullOrEmpty())
            {
                continue;
            }
            var proxies = new List<string>();
            if (GetNode(map, "proxies") is YamlSequenceNode seq)
            {
                proxies.AddRange(seq.Children.Select(ScalarValue).Where(v => v.IsNotEmpty()).Cast<string>());
            }
            result[name] = proxies;
        }
        return result;
    }

    /// <summary>
    /// A group resolves to what the file itself defaults to: known ACL4SSR
    /// group names first, otherwise the group's first proxy entry, recursively.
    /// A plain node name means proxy.
    /// </summary>
    public static string ResolveGroup(string? name, Dictionary<string, List<string>> groups)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = name?.Trim();
        while (current.IsNotEmpty())
        {
            switch (current)
            {
                case "DIRECT":
                case "全球直连":
                    return Global.DirectTag;
                case "REJECT":
                case "REJECT-DROP":
                case "全球拦截":
                case "应用净化":
                    return Global.BlockTag;
                case "节点选择":
                case "漏网之鱼":
                    return Global.ProxyTag;
            }
            if (!visited.Add(current)
                || !groups.TryGetValue(current, out var proxies)
                || proxies.Count == 0)
            {
                return Global.ProxyTag;
            }
            current = proxies[0].Trim();
        }
        return Global.ProxyTag;
    }

    private static async Task<List<string>> LoadProviderEntriesAsync(
        Provider provider,
        Func<string, Task<string?>> downloadText,
        Func<string, string?>? readLocalFile)
    {
        string? text = null;
        if (provider.Type == "file" && provider.Path.IsNotEmpty())
        {
            text = readLocalFile?.Invoke(provider.Path);
        }
        else if (provider.Url.IsNotEmpty())
        {
            text = await downloadText(provider.Url);
        }
        return ParsePayload(text);
    }

    /// <summary>Provider payload: YAML payload list or plain lines.</summary>
    public static List<string> ParsePayload(string? text)
    {
        var entries = new List<string>();
        if (text.IsNullOrEmpty())
        {
            return entries;
        }
        try
        {
            var root = YamlUtils.FromYaml(text);
            if (GetNode(root, "payload") is YamlSequenceNode seq)
            {
                entries.AddRange(seq.Children.Select(ScalarValue).Where(v => v.IsNotEmpty()).Cast<string>());
                return entries;
            }
        }
        catch
        {
            // fall through to line parsing
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.StartsWith("- "))
            {
                line = line[2..].Trim();
            }
            line = line.Trim('\'', '"');
            if (line.IsNullOrEmpty() || line.StartsWith('#') || line.StartsWith("payload:"))
            {
                continue;
            }
            entries.Add(line);
        }
        return entries;
    }

    private const int ChunkSize = 5000;

    /// <summary>Convert entries into rules; returns how many were skipped.</summary>
    private static int AddEntries(
        List<RulesItem> rules, List<string> entries, string behavior, string outbound, string remarks)
    {
        var domains = new List<string>();
        var ips = new List<string>();
        var processes = new List<string>();
        var ports = new List<string>();
        var skipped = 0;

        foreach (var raw in entries)
        {
            var entry = raw.Trim();
            if (entry.IsNullOrEmpty() || entry.StartsWith('#'))
            {
                continue;
            }
            if (behavior == "domain")
            {
                domains.Add(entry.StartsWith("+.")
                    ? $"domain:{entry[2..]}"
                    : entry.StartsWith('.')
                        ? $"domain:{entry[1..]}"
                        : $"full:{entry}");
                continue;
            }
            if (behavior == "ipcidr")
            {
                ips.Add(entry);
                continue;
            }
            // classical: TYPE,value[,options]
            var parts = entry.Split(',').Select(p => p.Trim()).ToList();
            if (parts.Count < 2)
            {
                skipped++;
                continue;
            }
            var value = parts[1];
            switch (parts[0].ToUpperInvariant())
            {
                case "DOMAIN":
                    domains.Add($"full:{value}");
                    break;
                case "DOMAIN-SUFFIX":
                    domains.Add($"domain:{value.TrimStart('.')}");
                    break;
                case "DOMAIN-KEYWORD":
                    domains.Add($"keyword:{value}");
                    break;
                case "DOMAIN-WILDCARD":
                    domains.Add($"domain:{value.Replace("*.", string.Empty).TrimStart('.')}");
                    break;
                case "IP-CIDR":
                case "IP-CIDR6":
                    ips.Add(value);
                    break;
                case "GEOIP":
                    ips.Add($"{Global.GeoIPPrefix}{value.ToLowerInvariant()}");
                    break;
                case "GEOSITE":
                    domains.Add($"{Global.GeoSitePrefix}{value.ToLowerInvariant()}");
                    break;
                case "PROCESS-NAME":
                case "PROCESS-PATH":
                    processes.Add(value);
                    break;
                case "DST-PORT":
                    ports.Add(value);
                    break;
                default:
                    // SRC-IP-CIDR, IP-ASN, AND/OR/NOT logic rules etc. have no
                    // v2rayN equivalent; count them instead of guessing.
                    skipped++;
                    break;
            }
        }

        AddChunked(rules, domains, outbound, remarks, (rule, chunk) => rule.Domain = chunk);
        AddChunked(rules, ips, outbound, remarks, (rule, chunk) => rule.Ip = chunk);
        AddChunked(rules, processes, outbound, remarks, (rule, chunk) => rule.Process = chunk);
        if (ports.Count > 0)
        {
            rules.Add(NewRule(outbound, remarks, rule => rule.Port = string.Join(",", ports)));
        }
        return skipped;
    }

    private static void AddChunked(
        List<RulesItem> rules, List<string> values, string outbound, string remarks,
        Action<RulesItem, List<string>> assign)
    {
        for (var i = 0; i < values.Count; i += ChunkSize)
        {
            var chunk = values.Skip(i).Take(ChunkSize).ToList();
            rules.Add(NewRule(outbound, remarks, rule => assign(rule, chunk)));
        }
    }

    private static RulesItem NewRule(string outbound, string remarks, Action<RulesItem> fill)
    {
        var rule = new RulesItem
        {
            Id = Utils.GetGuid(false),
            Enabled = true,
            RuleType = ERuleType.ALL,
            OutboundTag = outbound,
            Remarks = remarks,
        };
        fill(rule);
        return rule;
    }

    private static bool IsRuleOption(string part)
    {
        return part.Equals("no-resolve", StringComparison.OrdinalIgnoreCase)
            || part.Equals("src", StringComparison.OrdinalIgnoreCase);
    }

    private static YamlNode? GetNode(YamlMappingNode map, string key)
    {
        foreach (var (k, v) in map.Children)
        {
            if (string.Equals(ScalarValue(k), key, StringComparison.OrdinalIgnoreCase))
            {
                return v;
            }
        }
        return null;
    }

    private static YamlMappingNode? GetMapping(YamlMappingNode map, string key)
        => GetNode(map, key) as YamlMappingNode;

    private static YamlSequenceNode? GetSequence(YamlMappingNode map, string key)
        => GetNode(map, key) as YamlSequenceNode;

    private static string? ScalarValue(YamlNode? node)
        => (node as YamlScalarNode)?.Value;
}
