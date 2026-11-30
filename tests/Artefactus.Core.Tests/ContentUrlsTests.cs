using Artefactus.Core;

namespace Artefactus.Core.Tests;

public class ContentUrlsTests
{
    const string Id = "01JABCDEFGHJKMNPQRSTVWXYZ0";

    [Fact]
    public void For_uses_one_origin_per_artifact_and_per_version()
    {
        Assert.Equal("http://01jabcdefghjkmnpqrstvwxyz0.localhost:39301/index.html", ContentUrls.For(Id, null, "index.html", 39301));
        Assert.Equal("http://01jabcdefghjkmnpqrstvwxyz0-v3.localhost:39301/sub/a%20b.html", ContentUrls.For(Id, 3, "sub\\a b.html", 39301));
    }

    [Theory]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0.localhost:39301", true, null)]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0-v12.localhost", true, 12)]
    [InlineData("localhost:39301", false, null)]
    [InlineData("evil.01jabcdefghjkmnpqrstvwxyz0.localhost", false, null)]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0-v0.localhost", false, null)]
    [InlineData("01jabcdefghjkmnpqrstvwxyz0.example.com", false, null)]
    public void TryParseHost_accepts_only_artifact_hosts(string host, bool ok, int? version)
    {
        Assert.Equal(ok, ContentUrls.TryParseHost(host, out var id, out var v));
        if (ok)
        {
            Assert.Equal(Id, id);
            Assert.Equal(version, v);
        }
    }
}
