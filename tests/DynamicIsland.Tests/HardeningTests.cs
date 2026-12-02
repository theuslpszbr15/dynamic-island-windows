using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class HardeningTests
{
    [Fact]
    public void APhoneCantBuryTheIslandInRequests()
    {
        var bucket = new TokenBucket(perSecond: 20, burst: 60);
        var t = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        // a burst of 60 goes through, the 61st waits
        Assert.Equal(60, Enumerable.Range(0, 100).Count(_ => bucket.Take(t)));
        Assert.False(bucket.Take(t));
        // then 20 per second
        Assert.Equal(10, Enumerable.Range(0, 30).Count(_ => bucket.Take(t.AddSeconds(0.5))));
        // after a quiet while the burst is back, never more
        Assert.Equal(60, Enumerable.Range(0, 100).Count(_ => bucket.Take(t.AddMinutes(5))));
    }

    [Fact]
    public void WhatThePersonAskedForShowsOverAlertsAndStays()
    {
        const IslandWindow.Transient translation = IslandWindow.Transient.Translation, alert = IslandWindow.Transient.AgentAlert;
        // "Copilot precisa de você" on show: the translation still comes up
        Assert.False(IslandWindow.TransientBlocks(alert, false, translation, asked: true));
        // the translation on show: a new alert, a notification or an info pill don't cover it
        Assert.True(IslandWindow.TransientBlocks(translation, true, alert, asked: false));
        Assert.True(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Notification, asked: false));
        Assert.True(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Info, asked: false));
        // a permission request still does
        Assert.False(IslandWindow.TransientBlocks(translation, true, IslandWindow.Transient.Approval, asked: false));
        // the old order between automatic ones stays
        Assert.True(IslandWindow.TransientBlocks(alert, false, IslandWindow.Transient.Volume, asked: false));
        Assert.False(IslandWindow.TransientBlocks(IslandWindow.Transient.Volume, false, alert, asked: false));
    }

    [Fact]
    public void OnlyTheNewestCrashDumpsAreKeptAndNewOnesAreReported()
    {
        var folder = Path.Combine(Path.GetTempPath(), "di-crash-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            var start = DateTime.UtcNow.AddHours(-5);
            for (var i = 0; i < 5; i++)
            {
                var dump = Path.Combine(folder, $"ilha-{i}.dmp");
                File.WriteAllText(dump, "x");
                File.SetLastWriteTimeUtc(dump, start.AddHours(i));
            }
            var fresh = CrashDumps.Tidy(folder, start.AddHours(3.5));
            Assert.Equal([Path.Combine(folder, "ilha-4.dmp")], fresh);
            Assert.Equal(CrashDumps.Keep, Directory.GetFiles(folder, "*.dmp").Length);
            Assert.False(File.Exists(Path.Combine(folder, "ilha-0.dmp")));
            Assert.Empty(CrashDumps.Tidy(Path.Combine(folder, "nada"), start));
        }
        finally { Directory.Delete(folder, true); }
    }
}
