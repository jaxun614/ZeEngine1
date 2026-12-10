using Microsoft.Xna.Framework.Graphics;
namespace ZeEngine.Achievements;

/// <summary>
/// What an achievement is: its id, what the player sees, and how it is earned. The id is the one name
/// everything uses (your code, the save file, and the "API name" on Steam), so pick it once and keep it.
/// </summary>
public sealed class AchievementDef
{
    /// <summary>Unique and stable, e.g. "first_light". On Steam this must match the achievement's API name exactly.</summary>
    public string Id { get; }

    public string Title { get; }
    public string Description { get; }

    public Texture2D Icon { get; }

    /// <summary>
    /// How much progress earns it (50 for "break 50 crates"). 0 or 1 means it is earned in one step with
    /// <see cref="AchievementService.Unlock"/>.
    /// </summary>
    public int Goal { get; }

    /// <summary>A hidden achievement shows no title or description in a list until it is earned.</summary>
    public bool Hidden { get; }

    /// <summary>
    /// The name of the Steam stat that counts toward this achievement, when Steam should do the counting
    /// (set up in the Steamworks partner site as an INT stat with a "max change" and an achievement at the goal).
    /// Leave null for achievements without progress.
    /// </summary>
    public string SteamStat { get; }

    /// <summary>True when it takes more than one step.</summary>
    public bool HasProgress => Goal > 1;

    public AchievementDef(string id, string title, string description, Texture2D icon, int goal = 0, bool hidden = false, string steamStat = null)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new System.ArgumentException("An achievement needs an id.", nameof(id));
        Id = id;
        Title = title ?? id;
        Description = description ?? "";
        Icon = icon;
        Goal = goal < 0 ? 0 : goal;
        Hidden = hidden;
        SteamStat = steamStat;
    }
}
