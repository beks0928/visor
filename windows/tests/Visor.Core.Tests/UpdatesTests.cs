using Visor.Core;

namespace Visor.Core.Tests;

public sealed class UpdatesTests
{
    [Fact]
    public void OffersOnlyPublishedReleaseWithThisSystemsFile()
    {
        const string release = """{"tag_name":"v0.1.13","draft":false,"prerelease":false,"html_url":"https://github.com/x/releases/v0.1.13","assets":[{"name":"Visor.zip"},{"name":"Visor-Windows-x64.zip"}]}""";
        var found = Updates.Parse(release, Updates.Asset(arm: false))!;
        Assert.Equal("0.1.13", found.Version);
        Assert.Equal("https://github.com/x/releases/v0.1.13", found.Page);
        // В релизе нет ARM-архива или только Mac-версия: не предлагаем.
        Assert.Null(Updates.Parse(release, Updates.Asset(arm: true)));
        Assert.Null(Updates.Parse("""{"tag_name":"v0.1.14","assets":[{"name":"Visor.zip"}]}""", "Visor-Windows-x64.zip"));
        Assert.Null(Updates.Parse("""{"tag_name":"v0.2.0","draft":true,"assets":[{"name":"Visor-Windows-x64.zip"}]}""", "Visor-Windows-x64.zip"));
        Assert.Null(Updates.Parse("""{"tag_name":"v0.2.0","prerelease":true,"assets":[{"name":"Visor-Windows-x64.zip"}]}""", "Visor-Windows-x64.zip"));
        Assert.Null(Updates.Parse("{\"message\":\"Not Found\"}", "Visor-Windows-x64.zip"));
        Assert.Null(Updates.Parse("не json", "Visor-Windows-x64.zip"));
    }

    [Theory]
    [InlineData("0.1.10", "0.1.9", true)]
    [InlineData("v0.2", "0.1.12", true)]
    [InlineData("0.1.12", "0.1.12", false)]
    [InlineData("0.1.12", "0.1.12.0", false)]
    [InlineData("0.1.9", "0.1.10", false)]
    [InlineData("1.0.0", "0.9.99", true)]
    public void ComparesVersionsByNumbers(string candidate, string installed, bool newer) =>
        Assert.Equal(newer, Updates.IsNewer(candidate, installed));

    [Fact]
    public void ChecksOncePerDay()
    {
        var now = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        Assert.True(Updates.Due(null, now));
        Assert.False(Updates.Due(now.AddHours(-23), now));
        Assert.True(Updates.Due(now.AddHours(-24), now));
    }
}
