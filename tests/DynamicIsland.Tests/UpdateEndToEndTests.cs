using System.Security.Cryptography;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>
/// The real update path against the real latest release on GitHub: pretends to be an old version, finds the release,
/// checks SHA256SUMS.sig with the release key and the GitHub digest, downloads and checks the file. Needs internet, so
/// it only runs when asked: $env:UPDATE_E2E="1"; dotnet test --filter "FullyQualifiedName~UpdateEndToEnd"
/// </summary>
public class UpdateEndToEndTests
{
    [Fact]
    public async Task AnOlderVersionFindsAndDownloadsTheSignedLatestRelease()
    {
        if (Environment.GetEnvironmentVariable("UPDATE_E2E") != "1") return;
        Updater.CurrentOverride = new Version(1, 0, 0);
        // the installed island (unsigned like the releases) stands in for the running exe
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DynamicIsland", "DynamicIsland.exe");
        Assert.True(File.Exists(installed), "instale a ilha antes: " + installed);
        Updater.CurrentExeOverride = installed;
        try
        {
            var update = await Updater.CheckAsync();
            Assert.NotNull(update); // null = no release, no signature, bad signature or digest mismatch (see error.log)
            var file = await Updater.DownloadAsync(update);
            try
            {
                Assert.Equal(update.Sha256, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(file))), ignoreCase: true);
                Console.WriteLine($"ok: {update.Version} {Path.GetFileName(new Uri(update.Url).LocalPath)} sha256 {update.Sha256}");
            }
            finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }

            Assert.NotNull(await Updater.DownloadAndroidAppAsync());
        }
        finally
        {
            Updater.CurrentOverride = null;
            Updater.CurrentExeOverride = null;
        }
    }
}
