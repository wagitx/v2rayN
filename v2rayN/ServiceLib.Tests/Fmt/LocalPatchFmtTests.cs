namespace ServiceLib.Tests.Fmt;

// Local patch tests (P1/P2 in LOCAL-PATCHES.md): self-signed TLS parameters
// must survive share-link import and export round trips.
public class LocalPatchFmtTests
{
    private const string Pcs = "ab4a2554c6caac78031ce5ee2ab70024501db07336eed59798d73583f2e0207c";

    [Test]
    public async Task Vless_ImportExport_ShouldKeepAllowInsecureAndPcs()
    {
        var uri = $"vless://681f385c-ab37-4b94-9c98-4b44fe1fac94@[2602:294:0:dc:1234:4321:639:1]:18443?encryption=none&security=tls&sni=ws-node&fp=chrome&alpn=http%2F1.1&allowInsecure=1&pcs={Pcs}&type=ws&host=2602%3A294%3A0%3Adc%3A1234%3A4321%3A639%3A1&path=%2F681f385c#test";

        var item = FmtHandler.ResolveConfig(uri, out var msg);

        await item.Should().NotBeNull().Because(msg);
        await item!.GetAllowInsecure().Should().BeTrue();
        await item.CertSha.Should().BeEqualTo(Pcs);
        await item.Sni.Should().BeEqualTo("ws-node");

        var exported = FmtHandler.GetShareUri(item);
        await exported.Should().NotBeNull();
        await exported!.Should().Contain("allowInsecure=1");
        await exported.Should().Contain($"pcs={Pcs}");

        var roundTrip = FmtHandler.ResolveConfig(exported, out _);
        await roundTrip.Should().NotBeNull();
        await roundTrip!.GetAllowInsecure().Should().BeTrue();
        await roundTrip.CertSha.Should().BeEqualTo(Pcs);
    }

    [Test]
    public async Task Shadowsocks_ImportExport_ShouldKeepSniAndSkipCertVerify()
    {
        var plugin = Uri.EscapeDataString("v2ray-plugin;mode=websocket;host=2602:294:0:dc:1234:4321:639:1;path=/681f385c;tls;sni=ws-node;skip-cert-verify=true;mux=0");
        var userInfo = Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:681f385c-ab37-4b94-9c98-4b44fe1fac94")).TrimEnd('=');
        var uri = $"ss://{userInfo}@[2602:294:0:dc:1234:4321:639:1]:18443?plugin={plugin}#test";

        var item = FmtHandler.ResolveConfig(uri, out var msg);

        await item.Should().NotBeNull().Because(msg);
        await item!.Sni.Should().BeEqualTo("ws-node");
        await item.GetAllowInsecure().Should().BeTrue();
        await item.StreamSecurity.Should().BeEqualTo(Global.StreamSecurity);

        var exported = FmtHandler.GetShareUri(item);
        await exported.Should().NotBeNull();
        var exportedPlugin = Uri.UnescapeDataString(exported!);
        await exportedPlugin.Should().Contain("sni=ws-node");
        await exportedPlugin.Should().Contain("skip-cert-verify=true");

        var roundTrip = FmtHandler.ResolveConfig(exported, out _);
        await roundTrip.Should().NotBeNull();
        await roundTrip!.Sni.Should().BeEqualTo("ws-node");
        await roundTrip.GetAllowInsecure().Should().BeTrue();
    }
}
