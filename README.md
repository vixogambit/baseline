# Baseline

A small, quiet app that cleans up Windows 10 and 11 and sets it up for games. It asks what it may touch, shows every change before making it, and keeps a record so settings can be put back.

![The permission screen](docs/permissions.png)

![The list of gaming changes, shown with sample data](docs/gaming.png)

> **Early version.** It is tested against a simulated Windows, not on many real PCs. Keep the restore point switched on, and read each change before you apply it.

## Download

Get `Baseline.exe` from [the latest release](../../releases/latest). Put it in its own folder and run it.

- Windows 10 or 11, 64-bit. It asks for administrator rights because it changes system settings.
- The file is not code-signed, so Windows SmartScreen will warn you. If you got it from this repository's Releases page, choose **More info**, then **Run anyway**.
- To check the download, run `Get-FileHash Baseline.exe` in PowerShell and compare it with `SHA256.txt` from the same release.

## What it does

- Removes preinstalled apps and, through their own uninstallers, desktop programs you pick
- Turns off ads, suggestions and some data collection
- Game settings: Game Mode, background recording, mouse acceleration, power plan and more
- Turns off background services, scheduled tasks and startup programs you don't need
- Deletes temporary files and other leftovers

## What can be undone

| Change | Undo |
| --- | --- |
| Settings, services, tasks, startup, power plan | Yes, from the **Undo** page |
| Preinstalled apps | Most can be installed again from the Microsoft Store |
| Desktop programs | No. Install them again yourself |
| Deleted files and Recycle Bin | No |

Baseline has no account and no tracking, and sends nothing anywhere itself. It uses Microsoft Edge WebView2 to draw its window.

## Build it yourself

On Windows with Visual Studio 2022 or its Build Tools:

    powershell -ExecutionPolicy Bypass -File build.ps1

The engine tests run on Linux with Mono and the .NET SDK: `sh dev/test.sh`.

The code: `src/Catalog.cs` lists every change, `src/Engine.cs` makes them, and `src/ui.html` is the window.

## Problems and security

For bugs, open an issue and include your Windows version and the message you saw. For security problems, see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE). The files in `vendor/` belong to Microsoft and have [their own license](THIRD-PARTY.md).
