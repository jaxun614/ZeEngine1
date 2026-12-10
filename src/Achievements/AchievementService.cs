using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using ZeEngine.Saves;
using Microsoft.Xna.Framework.Graphics;

namespace ZeEngine.Achievements;

/// <summary>
/// Keeps track of what the player has earned. Gameplay code calls <see cref="Unlock"/> or
/// <see cref="AddProgress"/>; this class remembers it in a file, tells the game (<see cref="Unlocked"/>, which
/// drives the popup) and tells every platform provider such as Steam. The local file is the source of truth,
/// so nothing is lost when the game runs offline or without Steam.
///
/// Use it through <c>Core.Achievements</c>:
/// <code>
/// Core.Achievements.Define("first_light", "Let there be light", "Place your first light.");
/// Core.Achievements.Define("crates", "Demolition", "Break 50 crates.", goal: 50);
/// ...
/// Core.Achievements.Unlock("first_light");
/// Core.Achievements.AddProgress("crates");
/// </code>
/// An unknown id is logged and ignored, never an exception, so a typo cannot crash the game.
/// </summary>
public sealed class AchievementService : IDisposable
{
    /// <summary>What is remembered about one achievement.</summary>
    public sealed class AchievementState
    {
        public int Progress { get; set; }
        public DateTime? UnlockedUtc { get; set; }
    }

    private sealed class SaveFile
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, AchievementState> Achievements { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, AchievementDef> _defs = new();
    private readonly List<AchievementDef> _order = new();
    private readonly Dictionary<string, AchievementState> _state = new();
    private readonly List<IAchievementProvider> _providers = new();
    private readonly HashSet<string> _progressToSend = new();

    private readonly string _savePath;
    private bool _loaded;
    private bool _saveDirty;
    private double _flushTimer;

    /// <summary>How often progress is written to disk and sent to the providers. Unlocks are always immediate.</summary>
    public double FlushIntervalSeconds { get; set; } = 2.0;

    /// <summary>Raised once when an achievement is earned. Not raised for ones restored from a platform.</summary>
    public event Action<AchievementDef> Unlocked;

    /// <param name="savePath">Where to keep the file. Null means achievements.json in the game's save folder.</param>
    public AchievementService(string savePath = null) => _savePath = savePath;

    /// <summary>The file the state is kept in.</summary>
    public string SavePath => _savePath ?? Path.Combine(SaveManager.RootDirectory, "achievements.json");

    /// <summary>All defined achievements, in the order they were defined.</summary>
    public IReadOnlyList<AchievementDef> Definitions => _order;

    public IReadOnlyList<IAchievementProvider> Providers => _providers;

    // ------------------------------------------------------------ Defining

    /// <summary>Adds an achievement. Defining the same id again replaces the earlier definition.</summary>
    public AchievementDef Define(AchievementDef def)
    {
        if (def == null) throw new ArgumentNullException(nameof(def));

        if (_defs.TryGetValue(def.Id, out var old))
            _order[_order.IndexOf(old)] = def;
        else
            _order.Add(def);

        _defs[def.Id] = def;
        return def;
    }

    public AchievementDef Define(string id, string title, string description, Texture2D icon, int goal = 0, bool hidden = false, string steamStat = null) =>
        Define(new AchievementDef(id, title, description, icon, goal, hidden, steamStat));

    // The shape of one entry in a definitions file. Names are matched without regard to case.
    private sealed class DefinitionEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public Texture2D Icon { get; set; }
        public int Goal { get; set; }
        public bool Hidden { get; set; }
        public string SteamStat { get; set; }
    }

    private sealed class DefinitionFile
    {
        public List<DefinitionEntry> Achievements { get; set; } = new();
    }

    private static readonly JsonSerializerOptions DefinitionOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Defines the achievements listed in a JSON file, so they live in data instead of code:
    /// <code>
    /// { "achievements": [
    ///   { "id": "first_light", "title": "Let There Be Light", "description": "Place your first light." },
    ///   { "id": "crates", "title": "Demolition", "description": "Break 50 crates.", "goal": 50, "steamStat": "crates_broken" },
    ///   { "id": "secret", "title": "Hidden", "description": "Find the room.", "hidden": true }
    /// ] }
    /// </code>
    /// Returns how many were defined. A missing or unreadable file is logged and gives 0, never an exception,
    /// so the game still starts (it just has no achievements).
    /// </summary>
    public int LoadDefinitions(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                DefinitionsReport = $"File not found: {path}";
                Debug.WriteLine(DefinitionsReport);
                return 0;
            }

            return LoadDefinitionsFromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            DefinitionsReport = $"Could not read '{path}': {ex.Message}";
            Debug.WriteLine(DefinitionsReport);
            return 0;
        }
    }

    /// <summary>Same as <see cref="LoadDefinitions"/>, from the text of the file.</summary>
    public int LoadDefinitionsFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            DefinitionsReport = "The definitions text is empty.";
            Debug.WriteLine(DefinitionsReport);
            return 0;
        }

        DefinitionFile file;
        try
        {
            file = JsonSerializer.Deserialize<DefinitionFile>(json, DefinitionOptions);
        }
        catch (JsonException ex)
        {
            DefinitionsReport = $"The definitions are not valid JSON: {ex.Message}";
            Debug.WriteLine(DefinitionsReport);
            return 0;
        }

        int count = 0;
        foreach (var entry in file?.Achievements ?? new List<DefinitionEntry>())
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Id))
            {
                Debug.WriteLine("Skipped an achievement without an id.");
                continue;
            }

            Define(entry.Id, entry.Title, entry.Description, entry.Icon, entry.Goal, entry.Hidden, entry.SteamStat);
            count++;
        }

        DefinitionsReport = count > 0
            ? $"{count} achievements defined."
            : "The text is valid JSON but has no entries under \"achievements\".";
        return count;
    }

    /// <summary>What the last <see cref="LoadDefinitions"/> / <see cref="LoadDefinitionsFromJson"/> did, in words (for a screen or a log).</summary>
    public string DefinitionsReport { get; private set; } = "Nothing has been loaded yet.";

    public AchievementDef Get(string id) => _defs.TryGetValue(id ?? "", out var def) ? def : null;

    // ------------------------------------------------------------ Earning

    /// <summary>Earns an achievement. Returns true only the first time; later calls do nothing.</summary>
    public bool Unlock(string id) => UnlockInternal(id, notify: true, sendToProviders: true);

    /// <summary>Adds to the progress of an achievement that has a goal, and earns it on reaching the goal.</summary>
    public void AddProgress(string id, int amount = 1)
    {
        if (amount <= 0 || !TryGet(id, out _)) return;
        SetProgress(id, GetProgress(id) + amount);
    }

    /// <summary>Sets the progress outright (for a stat the game already counts).</summary>
    public void SetProgress(string id, int value)
    {
        if (!TryGet(id, out var def)) return;

        if (!def.HasProgress)
        {
            Debug.WriteLine($"Achievement '{id}' has no goal, so it cannot take progress. Use Unlock.");
            return;
        }

        EnsureLoaded();
        var state = GetState(id);
        if (state.UnlockedUtc != null) return;

        value = Math.Clamp(value, 0, def.Goal);
        if (value >= def.Goal)
        {
            UnlockInternal(id, notify: true, sendToProviders: true);
            return;
        }

        if (value == state.Progress) return;
        state.Progress = value;
        _saveDirty = true;
        _progressToSend.Add(id);
    }

    // ------------------------------------------------------------ Asking

    public bool IsUnlocked(string id)
    {
        EnsureLoaded();
        return _state.TryGetValue(id ?? "", out var state) && state.UnlockedUtc != null;
    }

    /// <summary>The progress so far (the goal once it is earned, 1 for an achievement without a goal that is earned).</summary>
    public int GetProgress(string id)
    {
        EnsureLoaded();
        if (!_state.TryGetValue(id ?? "", out var state)) return 0;
        if (state.UnlockedUtc != null) return _defs.TryGetValue(id, out var def) && def.HasProgress ? def.Goal : 1;
        return state.Progress;
    }

    public DateTime? GetUnlockedUtc(string id)
    {
        EnsureLoaded();
        return _state.TryGetValue(id ?? "", out var state) ? state.UnlockedUtc : null;
    }

    public int UnlockedCount => _order.Count(d => IsUnlocked(d.Id));

    // ------------------------------------------------------------ Platforms

    /// <summary>
    /// Adds a platform. It is brought level with the local state as soon as it is ready (right away when it
    /// already is).
    /// </summary>
    public void AddProvider(IAchievementProvider provider)
    {
        if (provider == null || _providers.Contains(provider)) return;

        _providers.Add(provider);
        provider.Ready += () => SyncProvider(provider);
        if (provider.IsReady) SyncProvider(provider);
    }

    private void SyncProvider(IAchievementProvider provider)
    {
        EnsureLoaded();

        try
        {
            var unlocked = _order.Where(d => IsUnlocked(d.Id)).Select(d => d.Id).ToList();
            var fromPlatform = provider.Sync(_order, unlocked);

            // Earned on the platform before (a reinstall, another computer): take it over without a popup.
            if (fromPlatform != null)
                foreach (var id in fromPlatform)
                    UnlockInternal(id, notify: false, sendToProviders: false);

            // Progress that was made while the platform was not listening.
            foreach (var def in _order)
                if (def.HasProgress && !IsUnlocked(def.Id) && GetProgress(def.Id) > 0)
                    provider.SetProgress(def, GetProgress(def.Id));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Achievement provider '{provider.Name}' failed to sync: {ex.Message}");
        }
    }

    // ------------------------------------------------------------ Frame + saving

    /// <summary>Call once a frame (Core does). Pumps the providers and writes pending progress now and then.</summary>
    public void Update(double elapsedSeconds)
    {
        foreach (var provider in _providers.ToArray())
        {
            try { provider.Update(); }
            catch (Exception ex) { Debug.WriteLine($"Achievement provider '{provider.Name}' failed: {ex.Message}"); }
        }

        _flushTimer += elapsedSeconds;
        if (_flushTimer >= FlushIntervalSeconds)
        {
            _flushTimer = 0;
            Flush();
        }
    }

    /// <summary>Writes the file and sends the progress made since the last time.</summary>
    public void Flush()
    {
        if (_progressToSend.Count > 0)
        {
            foreach (var id in _progressToSend)
            {
                if (!_defs.TryGetValue(id, out var def) || IsUnlocked(id)) continue;
                int progress = GetProgress(id);

                foreach (var provider in _providers)
                {
                    if (!provider.IsReady) continue;
                    try { provider.SetProgress(def, progress); }
                    catch (Exception ex) { Debug.WriteLine($"Achievement provider '{provider.Name}' failed: {ex.Message}"); }
                }
            }

            _progressToSend.Clear();
        }

        if (_saveDirty) Save();
    }

    /// <summary>
    /// Replaces what is earned with the state in a save file's text (the format of achievements.json), without
    /// popups and without telling the platforms. For trying out screens with sample progress. Returns how many
    /// entries it took. Bad text changes nothing and gives 0.
    /// </summary>
    public int ImportState(string json)
    {
        SaveFile file;
        try
        {
            file = JsonSerializer.Deserialize<SaveFile>(json ?? "", JsonOptions);
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"Could not import achievement state: {ex.Message}");
            return 0;
        }

        if (file?.Achievements == null) return 0;

        EnsureLoaded();   // so the file on disk is not read over this afterwards
        _state.Clear();
        _progressToSend.Clear();

        foreach (var pair in file.Achievements)
            if (pair.Value != null) _state[pair.Key] = pair.Value;

        Save();
        return _state.Count;
    }

    /// <summary>Forgets everything earned (here, not on the platforms). For testing.</summary>
    public void ResetAll()
    {
        EnsureLoaded();
        _state.Clear();
        _progressToSend.Clear();
        Save();
    }

    public void Dispose()
    {
        Flush();
        foreach (var provider in _providers)
        {
            try { provider.Dispose(); }
            catch (Exception ex) { Debug.WriteLine($"Achievement provider '{provider.Name}' failed to close: {ex.Message}"); }
        }

        _providers.Clear();
    }

    // ------------------------------------------------------------ Internals

    private bool TryGet(string id, out AchievementDef def)
    {
        if (id != null && _defs.TryGetValue(id, out def)) return true;

        Debug.WriteLine($"Unknown achievement '{id}'. Define it first.");
        def = null;
        return false;
    }

    private AchievementState GetState(string id)
    {
        if (!_state.TryGetValue(id, out var state))
            _state[id] = state = new AchievementState();
        return state;
    }

    private bool UnlockInternal(string id, bool notify, bool sendToProviders)
    {
        if (!TryGet(id, out var def)) return false;

        EnsureLoaded();
        var state = GetState(id);
        if (state.UnlockedUtc != null) return false;

        state.UnlockedUtc = DateTime.UtcNow;
        if (def.HasProgress) state.Progress = def.Goal;
        _progressToSend.Remove(id);

        Save();   // an unlock is never left waiting

        if (sendToProviders)
        {
            foreach (var provider in _providers)
            {
                if (!provider.IsReady) continue;   // it is caught up by Sync when it becomes ready
                try { provider.Unlock(def); }
                catch (Exception ex) { Debug.WriteLine($"Achievement provider '{provider.Name}' failed: {ex.Message}"); }
            }
        }

        if (notify) Unlocked?.Invoke(def);
        return true;
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            if (!File.Exists(SavePath)) return;

            var file = JsonSerializer.Deserialize<SaveFile>(File.ReadAllText(SavePath), JsonOptions);
            if (file?.Achievements == null) return;

            foreach (var pair in file.Achievements)
                if (pair.Value != null) _state[pair.Key] = pair.Value;
        }
        catch (Exception ex)
        {
            // Keep the unreadable file for inspection instead of overwriting it with an empty one.
            Debug.WriteLine($"Could not read achievements file: {ex.Message}");
            try { File.Move(SavePath, SavePath + ".corrupt", overwrite: true); } catch { /* nothing more to do */ }
        }
    }

    private void Save()
    {
        _saveDirty = false;

        try
        {
            string path = SavePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var file = new SaveFile();
            foreach (var pair in _state)
                if (pair.Value.Progress > 0 || pair.Value.UnlockedUtc != null)
                    file.Achievements[pair.Key] = pair.Value;

            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not write achievements file: {ex.Message}");
            _saveDirty = true;   // try again next flush
        }
    }
}
