# Gacha Checklist

A Windows tray app for ticking off gacha dailies. Each game unticks itself at its server's daily reset, read from
[gachalist.com/daily-resets](https://gachalist.com/daily-resets).

## Download

Get `GachaChecklist.exe` from the [latest release](https://github.com/Noragiri/Gacha_Checklist/releases/latest).
It needs 64-bit Windows; .NET is bundled, so there is nothing else to install.

## Use

- The tray icon shows how many dailies are left, or a green tick when all are done. Click it to open the list.
- **Add game** searches the games on gachalist.com. Click a game in the list to tick or untick it, or drag it to change the order.
- The play button on a game opens it, or its launcher, through the shortcut with the game's name in the Start menu or on the
  desktop. If there are several, or none, you choose once. **Change what Play opens** in the `…` menu changes it later.
- If a game has several servers you pick yours when adding it; the one for EU is listed first.
- The `…` button (or a right-click) on a game changes its server or time, changes what Play opens, opens its page, or removes it.
- The gear button opens **Settings**: add any number of reminders, at a time of day or some hours before each reset.
- To turn the app off, use **Exit Gacha Checklist** in Settings, or **Exit** in the tray menu.
- Right-click the tray icon for **Settings**, **Start with Windows**, updating reset times, and **Exit**.

## Where reset times come from

The site has no API, so the app reads the page. It suggests the first of these servers that is live and has a time:
Europe, NA/EU, West, Global. You can pick any other server, or type a time yourself.
Times are read again once a day; if the site cannot be reached, the saved ones are used.

Each release also has every game's times built in, so games can be added while the site is down. The release build fetches
them, and falls back to the copy in `src/GachaChecklist/reset-times.json` if that fails. To update that copy:

```powershell
dotnet run --project tools\UpdateResetTimes -- src\GachaChecklist\reset-times.json
```

The list is stored in `%APPDATA%\GachaChecklist\data.json`.

## Build

Needs the .NET 10 SDK. Exit the running app first, or its exe cannot be replaced.

```powershell
dotnet test tests\GachaChecklist.Tests
dotnet publish src\GachaChecklist -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

To try a build without touching your real list or the Windows startup entry, set `GACHA_CHECKLIST_DATA` to another folder.

## Release

Push a version tag. GitHub Actions runs the tests, builds the exe with that version, and publishes the release.

```powershell
git tag v1.2.3
git push origin v1.2.3
```
