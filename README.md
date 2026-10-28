# GAKURAN AUTO AWAKENING TRAINING APP

A minimal Windows training utility with a monochrome dark interface, keyboard automation, mouse auto clicking, fixed Gakuran routines and built-in awakening references.

[Download the Windows app](https://github.com/Kruewaa/Gakuranawakening/raw/refs/heads/main/downloads/Lifium.exe)

## Use

Open `Lifium.exe`. The executable keeps its original filename so existing installations can be updated in place. Requires Windows 10/11 and .NET Framework 4.8; no installation or third-party packages.

- **Keyboard:** assign one or two keys. Choose Hold or Repeat and type an interval in milliseconds.
- **Auto Clicker:** choose left or right click and type an interval.
- **Gakuran:** choose a preset card. TAIJUTSU RUN holds W + Left Shift for 20 seconds, rests for 10 seconds and repeats. M1 COMBO repeats left clicks with a 1 ms target interval. Either Alt or Windows key stops either preset, including during the Taijutsu rest period; presets cannot start while these keys are held.
- **Guide:** Hourly caps per player/npc's, Awakening guide (static PNG), and Trello for awakening. Images open in a scrollable viewer; the Trello category opens the reference in your browser.

There is one shared configurable toggle shortcut, initially **P**. Click its button to change it; Escape cancels assignment. No keyboard actions or mouse button are preselected. Use the same shortcut or Stop to end a macro. Starting with the on-screen button includes a three-second countdown. Changing tabs, clicking Back or closing the app stops automation. Mouse actions stop when the pointer enters the app.

All modes stop on Alt or Windows, switching the foreground window, moving the pointer to another display, display reconfiguration, session lock or suspend. Starting is blocked while Alt or Windows is held. The target window is captured when the countdown ends, so switch to the intended window before that. Window/display checks run every 100 ms, with an additional check before each normal repeated input.

Intervals accept positive whole milliseconds. Actual timing depends on Windows and the target application; a 1 ms target does not guarantee 1000 clicks per second. Standard Windows SendInput is used. Some games block simulated input; if the target runs as administrator, the app may need the same permission level.

## Build

```powershell
.\build.ps1
```

The built-in .NET Framework compiler builds `src/*.cs` into `bin/Lifium.exe` and embeds both PNG guides. No app execution or tests are part of the build script.

## Privacy

No telemetry, key logs, background requests or personal information in the source. Only the Trello category opens an external URL, on click. Preferences are stored locally under the Lifium application-data folder. Local preferences and compiled output are ignored by Git.

## License

Source code: [MIT](LICENSE). Supplied guide images retain their original ownership; see [assets/NOTICE.md](assets/NOTICE.md).
