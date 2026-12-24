namespace ServiceLib.Tests.Handler;

public class QuickEditHandlerTests
{
    private static ProfileItem CreateNode(string remarks, string address)
    {
        var node = new ProfileItem
        {
            IndexId = Guid.NewGuid().ToString(),
            ConfigType = EConfigType.VLESS,
            Remarks = remarks,
            Address = address,
            Port = 443,
            Password = "11111111-2222-3333-4444-555555555555",
            Username = "user-old.example.com",
            Sni = "old.example.com",
            PublicKey = "old.example.com",
            VerifyPeerCertByName = "old.example.com",
            Network = nameof(ETransport.ws),
        };
        node.SetTransportExtra(new TransportExtraItem
        {
            Host = "old.example.com",
            Path = "/old.example.com/ws",
            GrpcAuthority = "old.example.com",
            GrpcServiceName = "old.example.com",
        });
        return node;
    }

    [Test]
    public async Task RemarksOverwrite_ChangesAllSelected()
    {
        var items = new List<ProfileItem> { CreateNode("a", "1.1.1.1"), CreateNode("b", "2.2.2.2") };

        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Remarks, EQuickEditMode.Overwrite, null, "我的节点");

        await changed.Should().BeEqualTo(2);
        await items.All(t => t.Remarks == "我的节点").Should().BeTrue();
        await items[0].Address.Should().BeEqualTo("1.1.1.1");
    }

    [Test]
    public async Task RemarksReplace_OnlyMatchedPart()
    {
        var items = new List<ProfileItem> { CreateNode("ws-US-Railway", "1.1.1.1") };

        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Remarks, EQuickEditMode.Replace, "Railway", "VPS");

        await changed.Should().BeEqualTo(1);
        await items[0].Remarks.Should().BeEqualTo("ws-US-VPS");
    }

    [Test]
    public async Task AddressOverwrite_AndReplace()
    {
        var items = new List<ProfileItem> { CreateNode("a", "old.example.com") };

        QuickEditHandler.Apply(items, EQuickEditTarget.Address, EQuickEditMode.Overwrite, null, "worker.example.dev");
        await items[0].Address.Should().BeEqualTo("worker.example.dev");
        await items[0].Sni.Should().BeEqualTo("old.example.com");

        QuickEditHandler.Apply(items, EQuickEditTarget.Address, EQuickEditMode.Replace, "worker", "cdn");
        await items[0].Address.Should().BeEqualTo("cdn.example.dev");
    }

    [Test]
    public async Task GlobalReplace_AllNonCredentialFields()
    {
        var items = new List<ProfileItem> { CreateNode("old.example.com-node", "old.example.com") };

        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Global, EQuickEditMode.Replace, "old.example.com", "worker.example.dev");

        var item = items[0];
        await changed.Should().BeEqualTo(1);
        await item.Remarks.Should().BeEqualTo("worker.example.dev-node");
        await item.Address.Should().BeEqualTo("worker.example.dev");
        await item.Sni.Should().BeEqualTo("worker.example.dev");
        await item.VerifyPeerCertByName.Should().BeEqualTo("worker.example.dev");
        var transport = item.GetTransportExtra();
        await transport.Host.Should().BeEqualTo("worker.example.dev");
        await transport.Path.Should().BeEqualTo("/worker.example.dev/ws");
        await transport.GrpcAuthority.Should().BeEqualTo("worker.example.dev");
        await transport.GrpcServiceName.Should().BeEqualTo("worker.example.dev");
        // Credentials and keys are never touched.
        await item.Password.Should().BeEqualTo("11111111-2222-3333-4444-555555555555");
        await item.Username.Should().BeEqualTo("user-old.example.com");
        await item.PublicKey.Should().BeEqualTo("old.example.com");
    }

    [Test]
    public async Task GlobalOverwrite_IsRejected()
    {
        var items = new List<ProfileItem> { CreateNode("a", "old.example.com") };

        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Global, EQuickEditMode.Overwrite, null, "worker.example.dev");

        await changed.Should().BeEqualTo(0);
        await items[0].Address.Should().BeEqualTo("old.example.com");
    }

    [Test]
    public async Task EmptyValues_AreRejectedExceptReplaceNewText()
    {
        var items = new List<ProfileItem> { CreateNode("ws-US-Railway", "old.example.com") };

        await QuickEditHandler.Apply(items, EQuickEditTarget.Remarks, EQuickEditMode.Overwrite, null, "")
            .Should().BeEqualTo(0);
        await QuickEditHandler.Apply(items, EQuickEditTarget.Remarks, EQuickEditMode.Replace, "", "x")
            .Should().BeEqualTo(0);
        await items[0].Remarks.Should().BeEqualTo("ws-US-Railway");

        // Empty new text deletes the matched part.
        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Remarks, EQuickEditMode.Replace, "-Railway", "");
        await changed.Should().BeEqualTo(1);
        await items[0].Remarks.Should().BeEqualTo("ws-US");
    }

    [Test]
    public async Task Replace_NoMatch_ChangesNothing()
    {
        var items = new List<ProfileItem> { CreateNode("a", "1.1.1.1") };

        var changed = QuickEditHandler.Apply(
            items, EQuickEditTarget.Global, EQuickEditMode.Replace, "not-present", "x");

        await changed.Should().BeEqualTo(0);
    }
}
