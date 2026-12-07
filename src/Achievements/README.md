# Achievements

`Core.Achievements` keeps what the player has earned in `achievements.json` (in the game's save folder), shows
an "Achievement unlocked" popup, and passes everything on to Steam when it is connected. The local file is the
source of truth, so the game works the same offline, without Steam, or on other stores.

## In the game

```csharp
// once, e.g. in the first scene's Initialize (defining again just replaces)
Core.Achievements.Define("first_light", "Let There Be Light", "Place your first light.");
Core.Achievements.Define("crates", "Demolition", "Break 50 crates.", goal: 50, steamStat: "crates_broken");
Core.Achievements.Define("secret", "???", "Find the hidden room.", hidden: true);

// wherever it happens
Core.Achievements.Unlock("first_light");
Core.Achievements.AddProgress("crates");          // earns it at 50
```

Ids are permanent: they name the achievement in the save file and on Steam. An unknown id is logged, never thrown.
The popup needs `Core.OverlayFont`; turn it off with `Core.AchievementToasts.Enabled = false`.
`Core.Achievements.Definitions`, `IsUnlocked`, `GetProgress` and `GetUnlockedUtc` are there to build a list screen.

## Steam

1. **Partner site.** In Steamworks > your app > Stats & Achievements, create each achievement. The **API Name**
   must equal the `Id` in code. Upload the locked and unlocked icons, and *publish* the changes (unpublished
   achievements do not exist for the game). For progress achievements, also create an INT stat (the name goes
   in `steamStat:`) and an achievement that unlocks when the stat reaches the goal.
2. **Build with Steam.** `dotnet build -p:UseSteam=true` (or put `<UseSteam>true</UseSteam>` in your game's
   `Directory.Build.props`). This adds the Steamworks.NET package and the `STEAMWORKS` symbol to the engine.
   If that version cannot be restored, change the version in `ZeEngine.csproj` to the current one.
3. **Native library.** Copy `steam_api64.dll` (Windows), `libsteam_api.so` (Linux) or `libsteam_api.dylib`
   (macOS) from the Steamworks SDK (`redistributable_bin`) next to the game's executable.
4. **App id while developing.** Put `steam_appid.txt` (just the number) next to the executable. `480` is
   Valve's test app, but your own achievements will not exist under it; use your real id once you have one.
   The Steam client must be running and logged in.
5. **Start it** (in your Game class or Program):

```csharp
// Program.Main, release builds only: if the game was not started by Steam, let Steam start it and quit.
if (AchievementProviders.RestartThroughSteamIfNeeded(YOUR_APP_ID)) return;

// after the engine is up (Initialize):
var steam = AchievementProviders.TryCreateSteam();      // null when Steam is off or missing: carry on
if (steam != null) Core.Achievements.AddProvider(steam);
```

When Steam has sent the player's stats, the service catches both sides up: achievements earned offline are
pushed up, and ones Steam already has (a reinstall) are restored without a popup. Steam shows its own overlay
popup as well; set `Core.AchievementToasts.Enabled = false` if you only want that.

## Another platform

Implement `IAchievementProvider` (Unlock, SetProgress, Sync, Update, Ready) and `AddProvider` it.
