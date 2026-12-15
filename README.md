# KnobAssist

Map the volume knob on an **Ajazz AK820 MAX** (or any keyboard with a media knob) to the actions you choose: scrolling, volume, screen brightness, zoom, media keys, keyboard shortcuts, commands and macros. Windows only.

![Mode page](docs/mode-dark.png)

## Download

From [Releases](../../releases), pick one:

- **Installer** (`KnobAssist-L-<version>-setup.exe`): installs for your account only (no admin rights) to `%LOCALAPPDATA%\Programs\KnobAssist`, adds a Start menu shortcut, and by default starts KnobAssist in the tray when you sign in. Uninstall from **Settings → Apps**; your settings are kept.
- **Portable** (`KnobAssist-L-<version>-win-x64.exe`): a single file you run from anywhere. Turn on **Open at sign-in** in the app to start it with Windows.

Both are self-contained; no .NET install is needed. The settings window uses the Microsoft Edge WebView2 Runtime, which ships with Windows 11; the installer offers the download page if it's missing.

The files are not code-signed, so Windows SmartScreen may warn the first time. Choose **More info → Run anyway**.

## How it works

The AK820 MAX knob sends Volume Up, Volume Down and Mute. KnobAssist catches those keys with a low-level keyboard hook and runs the action you mapped instead. It lives in the notification area; left-click the icon for settings.

- **Modes**: each mode maps *turn right*, *turn left* and *press*. Set *press* to **Next mode** to cycle modes with the knob. A small on-screen popup slides to the new mode.
- **Per-app modes**: list process names (e.g. `chrome, code`) and that mode is used while one of those apps is in front.
- **Actions**: volume up/down/mute, scroll up/down/left/right, zoom (Ctrl + wheel), brightness up/down (laptop panel via WMI, external monitors via DDC/CI), play/pause, next/previous track, send keys, run command, run macro, next/previous mode.
- **Send keys**: click the field and press the shortcut. Keys are captured below Windows, so system shortcuts like Win+D are recorded, not run.
- **Macros**: steps of shortcuts, typed text, waits and commands. Record them by typing, then test with a 3-second countdown.
- **Only this keyboard**: optionally react only to the knob's keyboard, so a laptop's own volume keys keep working.
- **Preview dial**: drag the dial to try a mode. Volume, brightness and mode changes run for real; scrolling, shortcuts, macros and commands are only shown in a mock preview window, so nothing is sent to the settings window.
- **Appearance**: Automatic, Light or Dark.
- **Connections**: the knob mappings work over the USB cable, the 2.4 GHz dongle and Bluetooth. Each can be turned off on the Knob page, and so can volume keys from other keyboards; a key from a turned-off connection works as usual.
- **Lights & Sound** (USB cable or 2.4 GHz dongle; Bluetooth can't change lighting):
  - **Effect**: the keyboard's 16 built-in effects with colour, brightness, speed and direction.
  - **Per key**: paint each key's colour on a keyboard map (click or drag; right-click turns a key off), with quick fills. Colours are saved on the keyboard.
  - **Sound**: lights react to what the PC is playing or to the microphone, as a spectrum, a pulse or ripples, with sensitivity and a quiet glow. Audio is analysed in memory and never recorded or saved.
  - **Mode number key**: the knob mode's number key (1 for the first mode, 2 for the second…) in that mode's colour, solid, breathing or blinking. With a built-in effect, KnobAssist draws the effect itself with the number key on top, so the key stays lit.
  - **Don't change** (default): KnobAssist leaves the keyboard's lighting alone.

![Send-keys preview](docs/preview-keys-light.png)
![Macro editor](docs/macro-dark.png)

Settings are saved to `%APPDATA%\KnobAssist\config.json`. Settings from earlier builds named Knob Mapper (`%APPDATA%\KnobMapper`) are copied over on first launch.

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build -c Release
# Self-contained single-file exe:
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
# Installer (needs Inno Setup 6):
ISCC.exe /DAppVersion=1.2.1 /DEdition=-L /DSourceExe=..\publish\KnobAssist.exe installer\KnobAssist.iss
```

## Self-test

```powershell
KnobAssist.exe --selftest   # writes selftest.log next to the exe; exit code 0 = all passed
```

It drives the hook pipeline with harmless F13–F24 keys, so run it on an unlocked desktop (Windows blocks simulated input while the session is locked).

`scripts/shots.ps1` renders every settings page to PNG (`--shot`) in both themes and reports any script errors.

## Credits

The keyboard lighting protocol and LED map come from [openajazz](https://github.com/shrey715/openajazz) by shrey715 (MIT License), which reverse-engineered them from the vendor's Windows driver. KnobAssist only sends the lighting and status packets the vendor app sends; it never touches firmware. Audio capture uses [NAudio](https://github.com/naudio/NAudio) (MIT License).

Easing helpers in `ui/living-ui.js` are adapted from [anatomy](https://github.com/wheresryan22/anatomy) by Ryan (MIT License).
