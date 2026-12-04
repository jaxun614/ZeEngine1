using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ZeEngine.Saves;

namespace ZeEngine;

/// <summary>
/// Loads, holds and saves the player's <see cref="GameOptions"/>. The file lives in the same folder as the
/// player and world saves (<see cref="SaveManager.RootDirectory"/>), so there is one place to set your game's name.
///
/// Changing options: edit <see cref="Current"/> and call <see cref="Notify"/> to apply the change right away
/// (a slider being dragged), then <see cref="Save"/> when the player is done. <see cref="Apply"/> does all of it
/// for a whole replacement object.
/// </summary>
public class OptionsService
{
    private static readonly Lazy<OptionsService> _instance = new(() => new OptionsService());
    public static OptionsService Instance => _instance.Value;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Where options.json is stored. Follows <see cref="SaveManager.GameName"/>.</summary>
    public static string SavePath => Path.Combine(SaveManager.RootDirectory, "options.json");

    public GameOptions Current { get; private set; }

    /// <summary>True if an options file existed at startup (so the player has chosen settings before).</summary>
    public bool LoadedFromFile { get; private set; }

    public event Action<GameOptions> OptionsChanged;

    private OptionsService() => Current = Load();

    private GameOptions Load()
    {
        try
        {
            if (File.Exists(SavePath))
            {
                var loaded = JsonSerializer.Deserialize<GameOptions>(File.ReadAllText(SavePath));
                if (loaded != null)
                {
                    loaded.Validate();
                    LoadedFromFile = true;
                    return loaded;
                }
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Could not read options ({e.Message}); using defaults.");
        }
        return new GameOptions();
    }

    /// <summary>Writes the options to disk. Failing to write (a read-only folder) never crashes the game.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
            File.WriteAllText(SavePath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Could not save options: {e.Message}");
        }
    }

    /// <summary>Applies the current options without saving (use while a value is changing).</summary>
    public void Notify() => OptionsChanged?.Invoke(Current);

    /// <summary>Replaces the options, applies them and saves.</summary>
    public void Apply(GameOptions updated)
    {
        updated.Validate();
        Current = updated;
        Notify();
        Save();
    }

    /// <summary>Puts every setting back to its default, applies and saves.</summary>
    public void ResetToDefaults() => Apply(new GameOptions());

    /// <summary>
    /// Copies the input map's rebound keys into the options (so they get saved). Call after the player rebinds
    /// something.
    /// </summary>
    public void CaptureBindings()
    {
        if (Core.Input == null) return;
        Current.Bindings = Core.Input.Actions.ExportOverrides();
    }
}
