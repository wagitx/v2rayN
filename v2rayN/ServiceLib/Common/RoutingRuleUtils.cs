namespace ServiceLib.Common;

public record RoutingRuleNormalizeResult(List<RulesItem> Rules, string? FinalOutboundTag, bool Changed, int RemovedCount);

public static class RoutingRuleUtils
{
    private static readonly string[] _wildcardIps = ["0.0.0.0/0", "::/0"];
    private static readonly string[] _wildcardPorts = ["0-65535", "1-65535"];
    private static readonly string[] _wildcardNetworks = ["tcp,udp", "udp,tcp"];

    /// <summary>
    /// A rule without any effective constraint: it matches every connection and therefore can
    /// only act as the fallback outbound. Regular expressions are not inspected on purpose.
    /// </summary>
    public static bool IsCatchAllRule(RulesItem? rule, bool ignoreEnabled = false)
    {
        if (rule is null || rule.RuleType == ERuleType.DNS)
        {
            return false;
        }
        if (!rule.Enabled && !ignoreEnabled)
        {
            return false;
        }

        if (rule.InboundTag is { Count: > 0 }
            || rule.Domain is { Count: > 0 }
            || rule.Protocol is { Count: > 0 }
            || rule.Process is { Count: > 0 })
        {
            return false;
        }

        var isWildcardIp = rule.Ip is not { Count: > 0 }
            || rule.Ip.All(it => it is not null && _wildcardIps.Contains(it.Trim()));
        var isWildcardPort = rule.Port.IsNullOrEmpty() || _wildcardPorts.Contains(rule.Port.Trim());
        var isWildcardNetwork = rule.Network.IsNullOrEmpty() || _wildcardNetworks.Contains(rule.Network.Trim());

        return isWildcardIp && isWildcardPort && isWildcardNetwork;
    }

    public static string GetFinalOutboundTag(RoutingItem? routing)
    {
        return routing?.FinalOutboundTag.NullIfEmpty() ?? Global.ProxyTag;
    }

    /// <summary>
    /// Moves the first catch-all rule to the final outbound and drops the routing rules that
    /// became unreachable. DNS rules are kept because they are consumed by the DNS generators.
    /// </summary>
    public static RoutingRuleNormalizeResult Normalize(List<RulesItem>? rules, string? existingFinal = null)
    {
        var list = rules ?? [];
        var index = list.FindIndex(it => IsCatchAllRule(it));
        if (index < 0)
        {
            return new(list, existingFinal.NullIfEmpty(), false, 0);
        }

        var finalTag = list[index].OutboundTag.NullIfEmpty() ?? existingFinal.NullIfEmpty() ?? Global.ProxyTag;
        var normalized = list.Take(index)
            .Concat(list.Skip(index + 1).Where(it => it.RuleType == ERuleType.DNS))
            .ToList();

        return new(normalized, finalTag, true, list.Count - normalized.Count);
    }

    // ---- Local patch (Clash alignment): forced proxy/direct lists ----

    /// <summary>
    /// Rules built from the forced proxy/direct lists. They always come first
    /// (proxy list before direct list, like the owner's Clash script) and apply
    /// to both routing and DNS derivation (RuleType ALL).
    /// </summary>
    public static List<RulesItem> BuildForcedRules(RoutingBasicItem? basic)
    {
        var rules = new List<RulesItem>();
        AddForcedRule(rules, basic?.ForceProxyDomains, Global.ProxyTag, "强制代理");
        AddForcedRule(rules, basic?.ForceDirectDomains, Global.DirectTag, "强制直连");
        return rules;
    }

    private static void AddForcedRule(List<RulesItem> rules, string? text, string outboundTag, string remarks)
    {
        var (domains, ips) = ParseForcedList(text);
        // Domain and IP conditions in one rule are ANDed by both cores, so the
        // two kinds get separate rules with the same outbound.
        if (domains.Count > 0)
        {
            rules.Add(new RulesItem
            {
                Id = $"forced-{outboundTag}-domain",
                Enabled = true,
                RuleType = ERuleType.ALL,
                OutboundTag = outboundTag,
                Remarks = remarks,
                Domain = domains,
            });
        }
        if (ips.Count > 0)
        {
            rules.Add(new RulesItem
            {
                Id = $"forced-{outboundTag}-ip",
                Enabled = true,
                RuleType = ERuleType.ALL,
                OutboundTag = outboundTag,
                Remarks = remarks,
                Ip = ips,
            });
        }
    }

    /// <summary>
    /// One entry per line. Bare domains match by suffix (domain:), keyword:/full:/
    /// domain:/regexp:/geosite: pass through, IPs and CIDRs become IP conditions.
    /// Blank lines and #-comments are ignored.
    /// </summary>
    public static (List<string> Domains, List<string> Ips) ParseForcedList(string? text)
    {
        var domains = new List<string>();
        var ips = new List<string>();
        if (text.IsNullOrEmpty())
        {
            return (domains, ips);
        }
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r').Trim();
            if (line.IsNullOrEmpty() || line.StartsWith('#'))
            {
                continue;
            }
            // Allow comma/semicolon separated entries on one line too.
            foreach (var part in line.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var entry = part.Trim();
                if (entry.IsNullOrEmpty())
                {
                    continue;
                }
                if (entry.StartsWith("keyword:", StringComparison.OrdinalIgnoreCase)
                    || entry.StartsWith("full:", StringComparison.OrdinalIgnoreCase)
                    || entry.StartsWith("domain:", StringComparison.OrdinalIgnoreCase)
                    || entry.StartsWith("regexp:", StringComparison.OrdinalIgnoreCase)
                    || entry.StartsWith(Global.GeoSitePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    domains.Add(entry);
                }
                else if (entry.StartsWith(Global.GeoIPPrefix, StringComparison.OrdinalIgnoreCase)
                    || IPAddress.TryParse(entry, out _)
                    || IsCidr(entry))
                {
                    ips.Add(entry);
                }
                else
                {
                    domains.Add($"domain:{entry.TrimStart('.', '*')}");
                }
            }
        }
        return (domains.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            ips.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static bool IsCidr(string entry)
    {
        var slash = entry.IndexOf('/');
        return slash > 0
            && IPAddress.TryParse(entry[..slash], out _)
            && int.TryParse(entry[(slash + 1)..], out _);
    }

    /// <summary>
    /// The rules a core config is generated from: forced lists first, then the
    /// selected routing profile. DNS derivation reads the same list, so DNS
    /// follows the forced lists without a separate setting.
    /// </summary>
    public static List<RulesItem> GetEffectiveRules(RoutingItem? routing, RoutingBasicItem? basic)
    {
        var rules = BuildForcedRules(basic);
        if (routing?.RuleSet.IsNotEmpty() == true)
        {
            rules.AddRange(JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet) ?? []);
        }
        return rules;
    }
}
