using System;
using System.Collections.Generic;

namespace ZeEngine.Achievements;

/// <summary>
/// A platform that keeps its own achievements (Steam, a console, ...). The <see cref="AchievementService"/> stays
/// the source of truth and tells every provider what happens; a provider only passes it on.
/// </summary>
public interface IAchievementProvider : IDisposable
{
    string Name { get; }

    /// <summary>
    /// True once the platform can take achievements. Until then the service holds back, and then catches the
    /// platform up with <see cref="Sync"/> when <see cref="Ready"/> is raised.
    /// </summary>
    bool IsReady { get; }

    /// <summary>Raised when the platform becomes ready (on the game thread, from <see cref="Update"/>).</summary>
    event Action Ready;

    /// <summary>Called every frame. Platforms that deliver their results through callbacks pump them here.</summary>
    void Update();

    /// <summary>The player earned this one.</summary>
    void Unlock(AchievementDef def);

    /// <summary>Progress toward an achievement that has a goal. Called at most every couple of seconds.</summary>
    void SetProgress(AchievementDef def, int current);

    /// <summary>
    /// Brings both sides level: pushes everything in <paramref name="unlockedLocally"/> that the platform lacks
    /// (earned offline, say), and returns the ids the platform has that the game does not (a reinstall).
    /// </summary>
    IReadOnlyCollection<string> Sync(IReadOnlyCollection<AchievementDef> definitions, IReadOnlyCollection<string> unlockedLocally);
}
