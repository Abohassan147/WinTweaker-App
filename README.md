<p align="center">
  <img src="WinTweaker/Assets/AppIcon.png" width="96" alt="WinTweaker icon" />
</p>

<h1 align="center">WinTweaker</h1>

<p align="center">
  A Windows tune-up app that anyone can understand.<br />
  Plain words instead of jargon, a "?" next to every option, and everything can be undone.
</p>

## Demo

<p align="center">
  <img src="docs/media/demo.gif" width="760" alt="A short tour of WinTweaker" />
</p>

<p align="center"><a href="docs/media/demo.mp4">Watch the tour in full quality (MP4)</a></p>

## Why

Most Windows tweaking tools are written for people who already know what a registry key is.
WinTweaker is for everyone else. Each option says what will change for you ("Menus appear right away
when you point at them"), not what it is called inside Windows. The technical name is still there,
behind a small "?" button, for people who want it.

## What it does

| | |
|---|---|
| **Make it faster** | 6 switches for effects and background features that slow a PC down |
| **Ads and privacy** | 13 switches that stop ads, tips and suggestions, and share less with Microsoft |
| **Look and files** | 10 switches for dark mode, the taskbar, folders and the right-click menu |
| **Apps that start with Windows** | Choose which programs open by themselves, and switch them back on later |
| **Free up space** | Find and delete leftover temporary files, and see which folders take the most room |
| **Remove apps** | Remove apps that came with Windows, and bring them back in one click |
| **About my PC** | Processor, memory, graphics card, drives and security features, with live usage, temperature and fan speed |
| **More tools** | Power mode, network details, and one-click install of well-known free tools |

The home page shows a simple score and one button, **Improve my PC in one click**, which turns on only the
options marked as recommended. It lists them first and asks before doing anything.

## Screenshots

| Home | Make it faster |
|---|---|
| ![Home page](docs/media/home.png) | ![Make it faster page](docs/media/speed.png) |

| Ads and privacy | Look and files |
|---|---|
| ![Ads and privacy page](docs/media/privacy.png) | ![Look and files page](docs/media/look.png) |

| Live processor readings | Light mode |
|---|---|
| ![Processor page](docs/media/processor.png) | ![Home page in light mode](docs/media/home-light.png) |

Full Arabic interface, laid out right to left:

![Home page in Arabic](docs/media/home-arabic.png)

## Built to be safe

- **Every switch remembers the original value.** Before a change, the app saves what was there. Switching
  back restores exactly that, and removes anything the app had to create.
- **A Windows restore point** is created before the first change in a session.
- **It asks before deleting anything**, and tells you what will be removed.
- **Cleaning never follows links out of the temporary folder**, skips files that are in use, and leaves
  anything created in the last 10 minutes alone.
- **Removed apps are written to a list first**, so one button brings them back.
- **Extra tools are installed through winget**, which verifies each download. When the app has to
  download a tool directly, it checks the publisher's signature first.
- **If Windows blocks a change**, the app says so and opens the right Windows settings page instead of
  pretending it worked.

## Requirements

- Windows 11, or Windows 10 version 2004 or later (developed and tested on Windows 11)
- 64-bit Intel/AMD or ARM64
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build
- Administrator rights. The app asks for them when it starts, because temperature sensors, restore
  points and system-wide settings do not work without them.
- Optional: [PawnIO](https://pawnio.eu/) for processor temperature and fan speed. Without it those two
  readings show "Not available"; everything else works.

## Build and run

```
git clone https://github.com/Abohassan147/WinTweaker-App.git
cd WinTweaker-App
run.cmd
```

`run.cmd` builds the app and starts it. To build by hand:

```
dotnet build WinTweaker\WinTweaker.csproj -c Debug -p:Platform=x64
```

Keep the project in a short folder path such as `C:\Dev\WinTweaker`. The WinUI XAML compiler fails
without a clear message when the full path is very long.

## How it is built

- **WinUI 3** (Windows App SDK) and **C# / .NET 10**, unpackaged, so it runs without installing a package.
- **Data-driven tweaks.** Every switch is one entry in
  [`TweakCatalog.cs`](WinTweaker/Tweaks/TweakCatalog.cs): the registry values for "on" and "off", whether it
  is recommended, and its plain-language texts. [`TweakEngine.cs`](WinTweaker/Tweaks/TweakEngine.cs) reads
  the current state, applies a change, and restores the original. Adding a tweak means adding one entry.
- **Texts live in one file.** [`tools/ui-strings.txt`](tools/ui-strings.txt) holds every text in English
  and Arabic; [`tools/gen-ui-resx.ps1`](tools/gen-ui-resx.ps1) turns it into resource files.
- **Hardware readings** come from Windows itself (WMI, performance counters) and from
  [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) for sensors.

```mermaid
flowchart LR
    subgraph UI["Pages (WinUI 3)"]
        Home["Home: score + one-click improve"]
        Tweaks["Speed / Privacy / Look"]
        Other["Startup, Free up space, Remove apps, About my PC"]
    end
    Catalog["TweakCatalog<br/>29 switches as data"]
    Engine["TweakEngine<br/>read · apply · restore"]
    State[("tweak-state.json<br/>original values")]
    Services["Services<br/>cleanup, apps, startup, hardware"]
    Windows[["Windows<br/>registry, WMI, sensors, winget"]]

    Home --> Engine
    Tweaks --> Engine
    Catalog --> Engine
    Engine <--> State
    Engine --> Windows
    Other --> Services --> Windows
```

## How it was tested

There is no automated test suite yet. The app was checked on one Windows 11 PC by scripts that press the
app's real buttons (Windows UI Automation) and then compare the result with what Windows itself reports.

| What was checked | Result |
|---|---|
| All 29 switches turned on and back off | 28 behaved as expected and the registry was identical afterwards. 1 (hide Widgets) is blocked by Windows on that build; the app says so and opens the Windows settings page instead |
| "Improve my PC in one click", then undo | Score went to 100% (16 of 16) and back to where it started; registry identical afterwards |
| Readings against Windows (WMI, registry) | Windows version, processor, memory size/type/speed/slots, drives, graphics card, security features and startup apps all matched |
| Deleting leftover files, on 30 fake files in an isolated folder | The 27 old files were removed. A file newer than 10 minutes, a file open in another program and a file reached through a link out of the folder were left alone |
| Remove a built-in app, then restore it | Removed, then back with one click |
| Install a tool from the Tools page | Installed; publisher signature valid |
| Switching language, theme and text size on every page | No crash, no unhandled errors logged |

Not tested: Windows 10, ARM64, "remove for all users", and running without administrator rights.

## Languages

English and Arabic are complete. Hebrew is partly translated and falls back to English for newer texts.

## A word of caution

WinTweaker changes Windows settings. It is built to be reversible and it has been tested on the author's
PC, but it comes with no warranty. Read what a switch does before turning it on.

## Credits

- [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK)
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0)
- The optional tools the app can install belong to their own authors: System Informer, Bulk Crap
  Uninstaller, BleachBit, WinUtil and Sysinternals Autoruns.

## License

[MIT](LICENSE). The tools and libraries listed under Credits keep their own licenses.
