using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using ZeEngine.Achievements;

namespace ZeEngine.Tests;

public sealed class AchievementTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ach" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* nothing to clean up */ }
    }

    private AchievementService Make(string file = "achievements.json")
    {
        var service = new AchievementService(Path.Combine(_dir, file));
        service.Define("a", "A", "first", null);
        service.Define("crates", "Crates", "break 3", null, goal: 3);
        return service;
    }

    private sealed class FakeProvider : IAchievementProvider
    {
        public string Name => "Fake";
        public bool IsReady { get; set; }
        public event Action Ready;
        public List<string> Unlocks { get; } = new();
        public Dictionary<string, int> Progress { get; } = new();
        public HashSet<string> Remote { get; } = new();

        public void BecomeReady() { IsReady = true; Ready?.Invoke(); }
        public void Update() { }
        public void Unlock(AchievementDef def) => Unlocks.Add(def.Id);
        public void SetProgress(AchievementDef def, int current) => Progress[def.Id] = current;
        public void Dispose() { }

        public IReadOnlyCollection<string> Sync(IReadOnlyCollection<AchievementDef> definitions, IReadOnlyCollection<string> unlockedLocally)
        {
            foreach (var id in unlockedLocally) Remote.Add(id);
            return Remote.Where(id => !unlockedLocally.Contains(id)).ToList();
        }
    }

    [Fact]
    public void Unlock_WorksOnce_AndRaisesTheEventOnce()
    {
        var service = Make();
        int raised = 0;
        service.Unlocked += _ => raised++;

        Assert.True(service.Unlock("a"));
        Assert.False(service.Unlock("a"));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void UnknownIds_AreIgnored()
    {
        var service = Make();
        Assert.False(service.Unlock("typo"));
        service.AddProgress("typo");
        Assert.False(service.IsUnlocked("typo"));
    }

    [Fact]
    public void Progress_UnlocksAtTheGoal_AndStopsThere()
    {
        var service = Make();
        service.AddProgress("crates");
        service.AddProgress("crates");
        Assert.Equal(2, service.GetProgress("crates"));
        Assert.False(service.IsUnlocked("crates"));

        service.AddProgress("crates", 10);
        Assert.True(service.IsUnlocked("crates"));
        Assert.Equal(3, service.GetProgress("crates"));
    }

    [Fact]
    public void State_SurvivesARestart()
    {
        var first = Make();
        first.Unlock("a");
        first.AddProgress("crates");
        first.Flush();

        var second = Make();
        Assert.True(second.IsUnlocked("a"));
        Assert.Equal(1, second.GetProgress("crates"));
    }

    [Fact]
    public void ACorruptFile_StartsEmpty_AndIsKept()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "bad.json");
        File.WriteAllText(path, "{not json");

        var service = Make("bad.json");
        Assert.False(service.IsUnlocked("a"));
        Assert.True(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public void Provider_IsCaughtUpWhenReady_AndRestoresRemoteUnlocksQuietly()
    {
        var service = Make();
        var provider = new FakeProvider();
        service.AddProvider(provider);

        service.Unlock("a");                       // earned before the platform was ready
        Assert.Empty(provider.Unlocks);

        provider.Remote.Add("crates");             // earned on the platform in an earlier life
        int raised = 0;
        service.Unlocked += _ => raised++;
        provider.BecomeReady();

        Assert.Contains("a", provider.Remote);     // pushed up
        Assert.True(service.IsUnlocked("crates")); // pulled down
        Assert.Equal(0, raised);                   // without a popup
    }

    [Fact]
    public void ReadyProvider_GetsUnlocksAtOnce_AndProgressOnFlush()
    {
        var service = Make();
        var provider = new FakeProvider { IsReady = true };
        service.AddProvider(provider);

        service.AddProgress("crates", 2);
        Assert.Empty(provider.Progress);           // batched, not sent per call
        service.Flush();
        Assert.Equal(2, provider.Progress["crates"]);

        service.Unlock("a");
        Assert.Equal(new[] { "a" }, provider.Unlocks);
    }
}