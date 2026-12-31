namespace ServiceLib.Tests.CoreConfig;

// Local patch tests (Clash alignment, LOCAL-PATCHES.md P6-P10): forced
// proxy/direct lists, ACL4SSR-effect preset, all-direct DNS, global fake-ip,
// ACL4SSR import and the one-time migration for old/restored configs.
public class ClashAlignTests
{
    private static Config CreateMigratedConfig(ECoreType coreType)
    {
        var config = CoreConfigTestFactory.CreateConfig(coreType);
        ConfigDbHandler.ApplyClashAlignConfig(config);
        config.RoutingBasicItem.ForceProxyDomains = "pages.dev\nworkers.dev";
        config.RoutingBasicItem.ForceDirectDomains = "jd.com\nkeyword:example-direct\n127.0.0.0/8\n::1/128";
        CoreConfigTestFactory.BindAppManagerConfig(config);
        return config;
    }

    private static RoutingItem PresetRoutingItem()
    {
        return new RoutingItem
        {
            Id = "preset",
            Remarks = ConfigDbHandler.ClashAlignPresetRemarks,
            RuleSet = EmbedUtils.GetEmbedText(Global.CustomRoutingFileName + "clashalign"),
            DomainStrategy = Global.IPIfNonMatch,
            FinalOutboundTag = Global.ProxyTag,
        };
    }

    [Test]
    public async Task ForcedLists_ParseAndOrder_ProxyBeforeDirect_DomainIpSplit()
    {
        var basic = new RoutingBasicItem
        {
            ForceProxyDomains = "pages.dev\n# comment\n\nfull:exact.example.com",
            ForceDirectDomains = "jd.com\nkeyword:foo\n127.0.0.0/8\n::1/128\ngeosite:cn",
        };

        var rules = RoutingRuleUtils.BuildForcedRules(basic);

        await rules.Count.Should().BeEqualTo(3);
        await rules[0].OutboundTag.Should().BeEqualTo(Global.ProxyTag);
        await rules[0].Domain.Should().Contain("domain:pages.dev");
        await rules[0].Domain.Should().Contain("full:exact.example.com");
        await rules[1].OutboundTag.Should().BeEqualTo(Global.DirectTag);
        await rules[1].Domain.Should().Contain("domain:jd.com");
        await rules[1].Domain.Should().Contain("keyword:foo");
        await rules[1].Domain.Should().Contain("geosite:cn");
        await rules[1].Ip.Should().BeNull();
        await rules[2].OutboundTag.Should().BeEqualTo(Global.DirectTag);
        await rules[2].Ip.Should().Contain("127.0.0.0/8");
        await rules[2].Ip.Should().Contain("::1/128");
        await rules.All(r => r.RuleType == ERuleType.ALL).Should().BeTrue();
    }

    [Test]
    public async Task Preset_MicrosoftAppleDirect_AdsBlock_CnDirect_NoUdp443Block()
    {
        var rules = JsonUtils.Deserialize<List<RulesItem>>(PresetRoutingItem().RuleSet)!;

        await rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Domain?.Contains("geosite:microsoft") == true).Should().BeTrue();
        await rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Domain?.Contains("geosite:apple") == true).Should().BeTrue();
        await rules.Any(r => r.OutboundTag == Global.BlockTag
            && r.Domain?.Contains("geosite:category-ads-all") == true).Should().BeTrue();
        await rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Domain?.Contains("geosite:cn") == true).Should().BeTrue();
        await rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Ip?.Contains("geoip:cn") == true).Should().BeTrue();
        await rules.Any(r => r.Port == "443" && r.Network == "udp").Should().BeFalse();
        // geosite:microsoft contains the github domains, so the foreign
        // proxy rule must be evaluated before the microsoft direct rule.
        var githubIndex = rules.FindIndex(r => r.OutboundTag == Global.ProxyTag
            && r.Domain?.Contains("geosite:github") == true);
        var microsoftIndex = rules.FindIndex(r => r.Domain?.Contains("geosite:microsoft") == true);
        await (githubIndex >= 0 && githubIndex < microsoftIndex).Should().BeTrue();
    }

    [Test]
    public async Task Migration_OldConfig_AppliesOnce_AndKeepsUserData()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.RoutingBasicItem.ForceDirectDomains = "keep.example.com";
        config.SimpleDNSItem.RemoteDNS = "https://cloudflare-dns.com/dns-query";
        config.Inbound.First().AllowLANConn = true;
        config.TunModeItem.EnableIPv6Address = true;

        var applied = ConfigDbHandler.ApplyClashAlignConfig(config);

        await applied.Should().BeTrue();
        await config.RoutingBasicItem.ClashAlignVersion.Should().BeEqualTo(1);
        await config.RoutingBasicItem.DomainStrategy.Should().BeEqualTo(Global.IPIfNonMatch);
        await config.RoutingBasicItem.ForceDirectDomains.Should().BeEqualTo("keep.example.com");
        await config.SimpleDNSItem.AllDirectDns.Should().BeTrue();
        await config.SimpleDNSItem.DirectDNS.Should().Contain("223.5.5.5");
        await config.SimpleDNSItem.RemoteDNS.Should().Contain("119.29.29.29");
        await config.SimpleDNSItem.FakeIP.Should().BeTrue();
        await config.SimpleDNSItem.GlobalFakeIp.Should().BeTrue();
        await config.SimpleDNSItem.BlockAAAAQuery.Should().BeTrue();
        await config.SimpleDNSItem.AddCommonHosts.Should().BeTrue();
        await config.Inbound.First().SniffingEnabled.Should().BeTrue();
        await config.Inbound.First().DestOverride.Should().Contain("quic");
        await config.Inbound.First().RouteOnly.Should().BeFalse();
        await config.Inbound.First().AllowLANConn.Should().BeFalse();
        await config.TunModeItem.EnableIPv6Address.Should().BeFalse();
        await config.Mux4RayUIItem.XudpProxyUDP443.Should().BeEqualTo("allow");

        // Idempotent: a migrated config is never touched again, and a user
        // change made after migration survives.
        config.SimpleDNSItem.AllDirectDns = false;
        var appliedAgain = ConfigDbHandler.ApplyClashAlignConfig(config);
        await appliedAgain.Should().BeFalse();
        await config.SimpleDNSItem.AllDirectDns.Should().BeFalse();
    }

    [Test]
    public async Task Xray_ForcedFirst_AllDirectDns_FakeIpBlacklist_BlockAAAA()
    {
        var config = CreateMigratedConfig(ECoreType.Xray);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with
        {
            RoutingItem = PresetRoutingItem(),
        };

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        await result.Success.Should().BeTrue();
        var cfg = JsonUtils.Deserialize<V2rayConfig>(result.Data!.ToString())!;

        // Forced proxy rule comes before forced direct and before the preset.
        var ruleDomains = cfg.routing.rules
            .Where(r => r.domain is { Count: > 0 })
            .Select(r => (r.outboundTag, Domains: string.Join(",", r.domain!)))
            .ToList();
        var proxyIndex = ruleDomains.FindIndex(r => r.Domains.Contains("domain:pages.dev"));
        var directIndex = ruleDomains.FindIndex(r => r.Domains.Contains("domain:jd.com"));
        var presetIndex = ruleDomains.FindIndex(r => r.Domains.Contains("geosite:microsoft"));
        await (proxyIndex >= 0 && proxyIndex < directIndex && directIndex < presetIndex).Should().BeTrue();
        await ruleDomains[proxyIndex].outboundTag.Should().BeEqualTo(Global.ProxyTag);
        await ruleDomains[directIndex].outboundTag.Should().BeEqualTo(Global.DirectTag);
        await cfg.routing.domainStrategy.Should().BeEqualTo(Global.IPIfNonMatch);

        // Sniffing http/tls/quic (+fakedns), RouteOnly off.
        var inbound = cfg.inbounds.First();
        await inbound.sniffing.destOverride.Should().Contain("http");
        await inbound.sniffing.destOverride.Should().Contain("tls");
        await inbound.sniffing.destOverride.Should().Contain("quic");
        await inbound.sniffing.routeOnly.Should().BeFalse();

        // DNS: domestic servers only, DNS traffic direct, AAAA blocked,
        // fake-ip blacklist with exclusions served before fakedns.
        var dns = JsonUtils.Deserialize<Dns4Ray>(JsonUtils.Serialize(cfg.dns))!;
        var servers = dns.servers
            .Select(s => JsonUtils.Deserialize<DnsServer4Ray>(JsonUtils.Serialize(s))!)
            .ToList();
        var addresses = servers.Select(s => s.address).ToList();
        await addresses.Any(a => a != null && a.Contains("cloudflare")).Should().BeFalse();
        await addresses.Should().Contain("223.5.5.5");
        await dns.queryStrategy.Should().BeEqualTo("UseIPv4");
        var fakeIndex = servers.FindIndex(s => s.address == "fakedns");
        await fakeIndex.Should().BeGreaterThan(0);
        await servers[fakeIndex].domains.Should().Contain("keyword:.");
        var exclusionIndex = servers.FindIndex(s => s.domains?.Contains("domain:lan") == true);
        await (exclusionIndex >= 0 && exclusionIndex < fakeIndex).Should().BeTrue();
        await servers[exclusionIndex].tag.Should().BeEqualTo(Global.DirectDnsTag);
        await cfg.routing.rules.Any(r =>
            r.inboundTag?.Contains(Global.DnsTag) == true
            && r.outboundTag == Global.DirectTag).Should().BeTrue();
    }

    [Test]
    public async Task Singbox_ForcedFirst_AllDirectDns_BlockAAAABeforeFakeIp()
    {
        var config = CreateMigratedConfig(ECoreType.sing_box);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box) with
        {
            RoutingItem = PresetRoutingItem(),
        };

        var result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
        await result.Success.Should().BeTrue();
        var cfg = JsonUtils.Deserialize<SingboxConfig>(result.Data!.ToString())!;

        // Forced lists are named inline rule-sets, referenced by name so
        // the connections view shows 强制代理/强制直连, not the domain list.
        var forcedRules = cfg.route.rules
            .Where(r => r.rule_set?.Any(t => t is "强制代理" or "强制直连") == true)
            .Select(r => (r.outbound, Tag: r.rule_set!.First(t => t is "强制代理" or "强制直连")))
            .ToList();
        var proxyIndex = forcedRules.FindIndex(r => r.Tag == "强制代理");
        var directIndex = forcedRules.FindIndex(r => r.Tag == "强制直连");
        await (proxyIndex >= 0 && proxyIndex < directIndex).Should().BeTrue();
        await forcedRules[proxyIndex].outbound.Should().BeEqualTo(Global.ProxyTag);
        await forcedRules[directIndex].outbound.Should().BeEqualTo(Global.DirectTag);
        var inlineProxy = cfg.route.rule_set!.First(r => r.tag == "强制代理");
        await inlineProxy.type.Should().BeEqualTo("inline");
        await inlineProxy.rules!.Any(r => r.domain_suffix?.Contains("pages.dev") == true).Should().BeTrue();
        var inlineDirect = cfg.route.rule_set!.First(r => r.tag == "强制直连");
        await inlineDirect.rules!.Any(r => r.domain_suffix?.Contains("jd.com") == true).Should().BeTrue();
        await inlineDirect.rules!.Any(r => r.domain_keyword?.Contains("example-direct") == true).Should().BeTrue();
        await inlineDirect.rules!.Any(r => r.ip_cidr?.Contains("127.0.0.0/8") == true).Should().BeTrue();
        await cfg.route.final.Should().BeEqualTo(Global.ProxyTag);

        // Every DNS server is domestic and none detours through the proxy.
        var dnsServers = cfg.dns!.servers
            .Where(s => s.type is "udp" or "https" or "tls")
            .ToList();
        await dnsServers.All(s => s.detour.IsNullOrEmpty()).Should().BeTrue();
        await dnsServers.All(s => s.server is "223.5.5.5" or "119.29.29.29").Should().BeTrue();
        await cfg.dns.final.Should().BeEqualTo(Global.SingboxDirectDNSTag);

        // AAAA predefined-empty comes before the fake-ip rule.
        var aaaaIndex = cfg.dns.rules.FindIndex(r =>
            r.query_type?.Contains(28) == true && r.action == "predefined");
        var fakeIndex = cfg.dns.rules.FindIndex(r => r.server == Global.SingboxFakeDNSTag);
        await (aaaaIndex >= 0 && fakeIndex > aaaaIndex).Should().BeTrue();
    }

    [Test]
    public async Task ClashAlignStore_RoundTrip_ListsAndMarker()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clashAlign-{Guid.NewGuid():N}.json");
        try
        {
            await ClashAlignStore.Load(path).Should().BeNull();
            ClashAlignStore.Save(new ClashAlignStore.Data
            {
                Version = 1,
                ForceProxyDomains = "pages.dev",
                ForceDirectDomains = "jd.com",
            }, path);
            var loaded = ClashAlignStore.Load(path);
            await loaded.Should().NotBeNull();
            await loaded!.Version.Should().BeEqualTo(1);
            await loaded.ForceProxyDomains.Should().BeEqualTo("pages.dev");
            await loaded.ForceDirectDomains.Should().BeEqualTo("jd.com");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string AclYaml = """
        mixed-port: 7890
        proxy-groups:
          - name: 节点选择
            type: select
            proxies: [DIRECT]
          - name: 全球直连
            type: select
            proxies: [DIRECT, 节点选择]
          - name: 全球拦截
            type: select
            proxies: [REJECT, DIRECT]
          - name: 微软服务
            type: select
            proxies: [全球直连, 节点选择]
          - name: 漏网之鱼
            type: select
            proxies: [节点选择, 全球直连]
        rule-providers:
          Reject:
            type: http
            behavior: domain
            url: https://example.com/reject.yaml
          ChinaDomain:
            type: http
            behavior: domain
            url: https://example.com/china.yaml
          ChinaIp:
            type: http
            behavior: ipcidr
            url: https://example.com/chinaip.yaml
          Microsoft:
            type: http
            behavior: classical
            url: https://example.com/ms.yaml
          Github:
            type: http
            behavior: domain
            url: https://example.com/github.yaml
        rules:
          - RULE-SET,Reject,全球拦截
          - RULE-SET,Microsoft,微软服务
          - RULE-SET,Github,节点选择
          - DOMAIN-SUFFIX,example.org,节点选择
          - PROCESS-NAME,WeChat.exe,全球直连
          - RULE-SET,ChinaDomain,全球直连
          - RULE-SET,ChinaIp,全球直连,no-resolve
          - GEOIP,CN,全球直连,no-resolve
          - MATCH,漏网之鱼
        """;

    [Test]
    public async Task AclImport_Convert_GroupsByFileDefault()
    {
        var payloads = new Dictionary<string, string>
        {
            ["https://example.com/reject.yaml"] = "payload:\n  - '+.ads.example.com'\n",
            ["https://example.com/china.yaml"] = "payload:\n  - '+.cn-example.com'\n  - 'exact.example.cn'\n",
            ["https://example.com/chinaip.yaml"] = "payload:\n  - '203.0.113.0/24'\n",
            ["https://example.com/github.yaml"] = "payload:\n  - '+.github.com'\n",
            ["https://example.com/ms.yaml"] = "payload:\n  - 'DOMAIN-SUFFIX,microsoft.com'\n  - 'IP-CIDR,198.51.100.0/24,no-resolve'\n  - 'SRC-IP-CIDR,10.0.0.0/8'\n",
        };

        var result = await Acl4SsrImportService.ConvertAsync(
            AclYaml,
            url => Task.FromResult(payloads.GetValueOrDefault(url)));

        await result.Success.Should().BeTrue().Because(result.Message);
        // Known ACL4SSR names map directly (漏网之鱼 -> proxy); other groups
        // follow the file's own first entry (微软服务 -> 全球直连 -> direct).
        await result.FinalOutboundTag.Should().BeEqualTo(Global.ProxyTag);
        await result.Rules.Any(r => r.OutboundTag == Global.BlockTag
            && r.Domain?.Contains("domain:ads.example.com") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Domain?.Contains("domain:microsoft.com") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.ProxyTag
            && r.Domain?.Contains("domain:example.org") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Process?.Contains("WeChat.exe") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Domain?.Contains("domain:cn-example.com") == true
            && r.Domain?.Contains("full:exact.example.cn") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Ip?.Contains("203.0.113.0/24") == true).Should().BeTrue();
        await result.Rules.Any(r => r.OutboundTag == Global.DirectTag
            && r.Ip?.Contains("geoip:cn") == true).Should().BeTrue();
        await result.SkippedCount.Should().BeEqualTo(1);
        // Github rules move ahead of microsoft rules (microsoft list
        // contains github domains and would capture them as direct).
        var githubIndex = result.Rules.FindIndex(r => r.Domain?.Contains("domain:github.com") == true);
        var microsoftIndex = result.Rules.FindIndex(r => r.Domain?.Contains("domain:microsoft.com") == true);
        await (githubIndex >= 0 && githubIndex < microsoftIndex).Should().BeTrue();
    }

    [Test]
    public async Task AclImport_RejectsNonAclFormat()
    {
        var singleList = await Acl4SsrImportService.ConvertAsync(
            "payload:\n  - '+.example.com'\n",
            _ => Task.FromResult<string?>(null));
        await singleList.Success.Should().BeFalse();
        await singleList.Message.Should().Contain("ACL4SSR");

        var noProviders = await Acl4SsrImportService.ConvertAsync(
            "rules:\n  - MATCH,DIRECT\n",
            _ => Task.FromResult<string?>(null));
        await noProviders.Success.Should().BeFalse();
    }
}
