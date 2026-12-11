using System.IO.Compression;
using Visor.Core;

namespace Visor.Core.Tests;

/// <summary>Обновление из острова: когда спрашивать, что скачивать и когда не ставить.</summary>
public sealed class UpdateInstallTests : IDisposable
{
    private const string Asset = "Visor-Windows-x64.zip";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "visor-update-" + Guid.NewGuid().ToString("N"));
    private string Exe => Path.Combine(_dir, "Visor.exe");

    public UpdateInstallTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Exe, "старая версия");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private string Zip(string entry = "Visor.exe", string content = "новая версия")
    {
        var path = Path.Combine(_dir, Asset);
        File.Delete(path);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(content);
        }
        return path;
    }

    private static string Sum(string path)
    {
        using var file = File.OpenRead(path);
        return Updates.Sha256(file);
    }

    [Theory]
    [InlineData("0.1.14", "0.1.13", false, true)]   // новее → вопрос
    [InlineData("0.1.13", "0.1.13", false, false)]  // та же версия → тишина
    [InlineData("0.1.12", "0.1.13", false, false)]
    [InlineData("0.1.14", "0.1.13", true, false)]   // «Позже» → до следующего запуска
    [InlineData(null, "0.1.13", false, false)]
    public void AsksOnlyAboutNewerVersion(string? latest, string current, bool postponed, bool asks) =>
        Assert.Equal(asks, Updates.ShouldPrompt(latest, current, postponed));

    [Fact]
    public void StaysSilentWithoutArchiveForThisArchitecture()
    {
        const string release = """{"tag_name":"v0.1.14","assets":[{"name":"Visor.zip","browser_download_url":"https://github.com/beks0928/visor/releases/download/v0.1.14/Visor.zip"},{"name":"Visor-Windows-x64.zip","browser_download_url":"https://github.com/beks0928/visor/releases/download/v0.1.14/Visor-Windows-x64.zip"},{"name":"SHA256SUMS-windows","browser_download_url":"https://github.com/beks0928/visor/releases/download/v0.1.14/SHA256SUMS-windows"}]}""";
        Assert.Null(Updates.Parse(release, Updates.Asset(arm: true)));
        var found = Updates.Parse(release, Updates.Asset(arm: false))!;
        Assert.Equal("https://github.com/beks0928/visor/releases/download/v0.1.14/Visor-Windows-x64.zip", found.AssetUrl);
        Assert.Equal("https://github.com/beks0928/visor/releases/download/v0.1.14/SHA256SUMS-windows", found.SumsUrl);
        Assert.True(Updates.ShouldPrompt(found.Version, "0.1.13", false));

        // Ссылка не со страницы релизов этого репозитория: скачивать по ней нельзя.
        var foreign = Updates.Parse("""{"tag_name":"v0.1.14","assets":[{"name":"Visor-Windows-x64.zip","browser_download_url":"https://example.com/Visor-Windows-x64.zip"}]}""", Asset)!;
        Assert.Null(foreign.AssetUrl);
        Assert.Null(foreign.SumsUrl);
    }

    [Fact]
    public void ReadsSumsFile()
    {
        var a = new string('a', 64);
        var b = new string('B', 64);
        var sums = $"{a}  Visor-Windows-x64.zip\n{b} *Visor-Windows-arm64.zip\r\nмусор\n";
        Assert.Equal(a, Updates.ExpectedSum(sums, "Visor-Windows-x64.zip"));
        Assert.Equal(b.ToLowerInvariant(), Updates.ExpectedSum(sums, "Visor-Windows-arm64.zip"));
        Assert.Null(Updates.ExpectedSum(sums, "Visor.zip"));
        Assert.Null(Updates.ExpectedSum("короткая  Visor-Windows-x64.zip", "Visor-Windows-x64.zip"));
    }

    [Fact]
    public void InstallsVerifiedArchiveAndKeepsOldVersionAside()
    {
        var zip = Zip();
        UpdateInstaller.Apply(zip, $"{Sum(zip)}  {Asset}\n", Asset, Exe);
        Assert.Equal("новая версия", File.ReadAllText(Exe));
        Assert.Equal("старая версия", File.ReadAllText(UpdateInstaller.OldPath(Exe)));
        Assert.False(File.Exists(Exe + ".new"));

        // Следующее обновление заменяет и прежнюю копию; после запуска она убирается.
        zip = Zip(content: "ещё новее");
        UpdateInstaller.Apply(zip, $"{Sum(zip)}  {Asset}\n", Asset, Exe);
        Assert.Equal("ещё новее", File.ReadAllText(Exe));
        Assert.Equal("новая версия", File.ReadAllText(UpdateInstaller.OldPath(Exe)));
        UpdateInstaller.CleanUp(Exe);
        Assert.False(File.Exists(UpdateInstaller.OldPath(Exe)));
    }

    [Fact]
    public void RefusesArchiveWhenSumDoesNotMatch()
    {
        var zip = Zip();
        var error = Assert.Throws<UpdateInstaller.Failure>(() => UpdateInstaller.Apply(zip, $"{new string('0', 64)}  {Asset}\n", Asset, Exe));
        Assert.Contains("не сошлась", error.Message);
        Assert.Equal("старая версия", File.ReadAllText(Exe));
        Assert.False(File.Exists(UpdateInstaller.OldPath(Exe)));
        Assert.False(File.Exists(Exe + ".new"));
    }

    [Fact]
    public void RefusesArchiveWithoutSumOrWithoutProgram()
    {
        var zip = Zip();
        Assert.Contains("нет контрольной суммы",
            Assert.Throws<UpdateInstaller.Failure>(() => UpdateInstaller.Apply(zip, $"{Sum(zip)}  Visor-Windows-arm64.zip\n", Asset, Exe)).Message);

        File.Delete(zip);
        zip = Zip(entry: "readme.txt");
        Assert.Contains("нет Visor.exe",
            Assert.Throws<UpdateInstaller.Failure>(() => UpdateInstaller.Apply(zip, $"{Sum(zip)}  {Asset}\n", Asset, Exe)).Message);
        Assert.Equal("старая версия", File.ReadAllText(Exe));
        Assert.False(File.Exists(UpdateInstaller.OldPath(Exe)));
    }
}
