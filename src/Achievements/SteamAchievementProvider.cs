#region Includes
using System;
using System.Collections.Generic;
using System.Diagnostics;

#if STEAMWORKS
using Steamworks;
#endif

namespace ZeEngine.Achievements;
#endregion

/// <summary>
/// Creates the platform providers without the game having to know whether they were compiled in. Steam support
/// is optional: build the engine with <c>-p:UseSteam=true</c> (see ZeEngine.csproj) to include it. Without
/// that, <see cref="TryCreateSteam"/> just returns null and the game runs on its local achievements alone.
/// </summary>
public static class AchievementProviders
{
    /// <summary>True when the engine was built with Steam support.</summary>
    public static bool SteamCompiledIn =>
#if STEAMWORKS
        true;
#else
        false;
#endif

    /// <summary>
    /// Call first thing in Main, for a release build sold on Steam. Returns true when the game was started
    /// without Steam and has asked Steam to start it again: the game must exit immediately then.
    /// </summary>
    public static bool RestartThroughSteamIfNeeded(uint appId)
    {
#if STEAMWORKS
        try { return SteamAPI.RestartAppIfNecessary(new AppId_t(appId)); }
        catch (Exception ex) { Debug.WriteLine($"Steam restart check failed: {ex.Message}"); }
#endif
        return false;
    }

    /// <summary>
    /// Connects to the running Steam client. Returns null when Steam support is not compiled in, Steam is not
    /// running, or the native steam_api library is missing; the game then keeps working without it.
    /// </summary>
    public static IAchievementProvider TryCreateSteam()
    {
#if STEAMWORKS
        return SteamAchievementProvider.TryCreate();
#else
        return null;
#endif
    }
}

#if STEAMWORKS
/// <summary>
/// Passes achievements on to Steam. Needs steam_appid.txt next to the executable while developing, the
/// steam_api64 native library next to it, and the achievements defined on the Steamworks partner site with
/// the same ids as <see cref="AchievementDef.Id"/>.
/// </summary>
public sealed class SteamAchievementProvider : IAchievementProvider
{
    // Steam does not answer until it has sent this player's stats. If the answer never comes (newer Steam SDKs
    // load the stats at login), go ahead anyway after this long.
    private const double StatsTimeoutSeconds = 5.0;

    private Callback<UserStatsReceived_t> _statsReceived;
    private readonly Dictionary<string, int> _lastQuarter = new();
    private readonly Stopwatch _sinceStart = Stopwatch.StartNew();
    private bool _readyRaised;
    private bool _disposed;

    public string Name => "Steam";
    public bool IsReady { get; private set; }
    public event Action Ready;

    private SteamAchievementProvider() { }

    internal static SteamAchievementProvider TryCreate()
    {
        try
        {
            if (!SteamAPI.Init())
            {
                Debug.WriteLine("Steam is not running (or steam_appid.txt is missing); Steam achievements are off.");
                return null;
            }
        }
        catch (Exception ex)
        {
            // Usually a missing steam_api64.dll / libsteam_api.so.
            Debug.WriteLine($"Could not start the Steam API: {ex.Message}");
            return null;
        }

        var provider = new SteamAchievementProvider();
        provider._statsReceived = Callback<UserStatsReceived_t>.Create(provider.OnStatsReceived);
        SteamUserStats.RequestCurrentStats();
        return provider;
    }

    private void OnStatsReceived(UserStatsReceived_t result)
    {
        if (result.m_nGameID != SteamUtils.GetAppID().m_AppId) return;   // another game's stats

        if (result.m_eResult == EResult.k_EResultOK) MarkReady();
        else Debug.WriteLine($"Steam could not load the player's stats: {result.m_eResult}");
    }

    private void MarkReady()
    {
        IsReady = true;
        if (_readyRaised) return;
        _readyRaised = true;
        Ready?.Invoke();
    }

    public void Update()
    {
        if (_disposed) return;

        SteamAPI.RunCallbacks();

        if (!IsReady && _sinceStart.Elapsed.TotalSeconds > StatsTimeoutSeconds)
            MarkReady();
    }

    public void Unlock(AchievementDef def)
    {
        if (!IsReady) return;

        if (SteamUserStats.SetAchievement(def.Id))
            SteamUserStats.StoreStats();
        else
            Debug.WriteLine($"Steam does not know an achievement called '{def.Id}'.");
    }

    public void SetProgress(AchievementDef def, int current)
    {
        if (!IsReady || !def.HasProgress) return;

        if (def.SteamStat != null)
        {
            SteamUserStats.SetStat(def.SteamStat, current);
            SteamUserStats.StoreStats();
        }

        // Steam's own "17/50" popup, shown only at each quarter of the way so it does not flash all the time.
        int quarter = current * 4 / def.Goal;
        _lastQuarter.TryGetValue(def.Id, out int last);
        if (quarter > last)
        {
            _lastQuarter[def.Id] = quarter;
            SteamUserStats.IndicateAchievementProgress(def.Id, (uint)current, (uint)def.Goal);
        }
    }

    public IReadOnlyCollection<string> Sync(IReadOnlyCollection<AchievementDef> definitions, IReadOnlyCollection<string> unlockedLocally)
    {
        var local = new HashSet<string>(unlockedLocally);
        var fromSteam = new List<string>();
        bool pushed = false;

        foreach (var def in definitions)
        {
            // false means Steam has no achievement with this id: a typo, or not published on the partner site yet.
            if (!SteamUserStats.GetAchievement(def.Id, out bool doneOnSteam)) continue;

            if (doneOnSteam && !local.Contains(def.Id))
            {
                fromSteam.Add(def.Id);
            }
            else if (!doneOnSteam && local.Contains(def.Id))
            {
                SteamUserStats.SetAchievement(def.Id);
                pushed = true;
            }
        }

        if (pushed) SteamUserStats.StoreStats();
        return fromSteam;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _statsReceived?.Dispose();
        SteamAPI.Shutdown();
    }
}
#endif
