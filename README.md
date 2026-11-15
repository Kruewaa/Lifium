# LIFIUM

A minimal Windows automation utility with a monochrome dark interface: a keyboard macro, a mouse auto clicker and a modular combo runner. English by default, with a Turkish translation.

The window is frameless and monochrome: deep black, soft white light orbs behind translucent glass panels, thin gradient edge highlights and one high-contrast Start button. No accent colours, no emoji, no stock icons.

[Download the Windows app](https://github.com/Kruewaa/Gakuranawakening/raw/refs/heads/main/downloads/Lifium.exe)

## Use

Open `Lifium.exe`. The executable keeps its original filename so existing installations can be updated in place. Requires Windows 10/11 and .NET Framework 4.8; no installation or third-party packages.

The interface has three tabs: **Keyboard**, **Auto Clicker** and **Combo**. The **TR / EN** switch in the top-right corner of the header changes the whole interface between Turkish and English; English is the default.

### Keyboard

**Keys** starts with a single key slot. Press **+ Add key** to add another, up to 20. Every row has its own interval in milliseconds, and the same key may appear more than once with different intervals: the copy icon next to the × duplicates a row.

- **I wanna use different type of times on each key's** (on by default) makes every key repeat on its own timer, all at the same time. For example, with A at 1 ms and B at 2 ms the output is `ABABAB…`, about 200 A presses and 100 B presses in 200 ms.
- Turning the toggle off hides the per-row boxes and shows one **Shared interval** that every key uses together.

**Text** holds words instead of keys. Write a word in each row and set the milliseconds under it; **+ Add word** adds a row, up to 20. Each word is typed and then waits its own interval.

- **write my word after the other one is complete** runs the words one after another instead of together. It is disabled while only one word exists, and each later word's time must be greater than the previous one's.
- **Repeat** sends the words again when the run finishes.

### Auto Clicker

Choose left or right click and type an interval in milliseconds.

### Combo

A combo is a list of steps, each one a **Key**, a **Click** or a **Text** action. **+ Add step** appends a step, and the ▲ / ▼ buttons reorder them. The same key, click or word can be added more than once, which is how you build overlapping patterns.

Every step keeps its own interval and repeats independently while the combo runs, so nothing waits for the step before it. With A at 10 ms and B at 20 ms the result is ten A presses and five B presses every 100 ms, e.g. `5B10A`. A Text step writes its whole word in one go and then waits its interval, so no millisecond gap appears between letters. The steps scroll in a thin glass list; the copy icon duplicates a step and the × removes one.

There is one shared configurable toggle shortcut, initially **P**. Click its button to change it; Escape cancels assignment. No keyboard action or mouse button is preselected. Use the same shortcut or Stop to end a run. Starting with the on-screen button includes a three-second countdown. Changing tabs, clicking Back or closing the app stops automation. Mouse actions stop when the pointer enters the app.

All modes stop on Alt or Windows, switching the foreground window, moving the pointer to another display, display reconfiguration, session lock or suspend. Starting is blocked while Alt or Windows is held. The target window is captured when the countdown ends, so switch to the intended window before that. Window/display checks run every 100 ms, with an additional check before each normal repeated input.

After an Alt/Windows or foreground-window interruption, the app shows a blurred in-window notice: "U changed ur app press again your shortcut button to continue", with a smaller "click to dismiss" underneath. Clicking the notice or pressing Escape dismisses it without starting any automation. The shared toggle shortcut can resume after modifiers are released and the previous run has released its inputs. The notice never opens a topmost window or brings the app over another program.

Intervals accept positive whole milliseconds. Actual timing depends on Windows and the target application; a 1 ms target does not guarantee 1000 actions per second. Standard Windows SendInput is used. Some games block simulated input; if the target runs as administrator, the app may need the same permission level.

## Look

Every colour, glass alpha, radius, spacing value, motion duration and font lives in `src/Theme.cs`. The backdrop (light orbs plus fine grain) is painted once in `BuildBackdrop` in `src/MainForm.cs`.

If the glass reads too flat on your monitor, raise `GlassFill` (11) and `BorderHigh` (92); if it reads washed out, lower them. The four `Orb(...)` alpha values (28, 16, 15, 10) control how much light sits behind the panels, and `BuildNoise` controls the grain density. The window is frameless with an 18 px rounded region; `ApplyCorners` in `src/MainForm.cs` sets it.

## Build

```powershell
.\build.ps1
```

The built-in .NET Framework compiler builds `src/*.cs` into `bin/Lifium.exe` and embeds the owner-selected multi-size icon and an `asInvoker` manifest. It does not request elevation automatically. No app execution or tests are part of the build script.

To also update the repository download and checksum:

```powershell
.\build.ps1 -PublishDownload
```

## Windows publisher identity and security warnings

The current release is **unsigned**. The Company field in file properties is metadata, not proof of a verified publisher. The icon and normal-user manifest do not remove SmartScreen or Smart App Control reputation warnings, and those warnings alone are not a malware verdict.

When you have a trusted code-signing certificate with its private key installed in your own Windows certificate store, you can sign the final binary and verify its timestamp before publishing:

```powershell
.\build.ps1 -SigningCertificateThumbprint YOUR_CERTIFICATE_THUMBPRINT -PublishDownload
```

Signing fails closed if the selected certificate, trusted signature or timestamp cannot be verified. Keep signing credentials out of Git. No self-signed root is installed and no Windows security setting or antivirus exclusion is changed. Even a valid signature does not guarantee immediate SmartScreen reputation or a clean verdict from every antivirus.

The adjacent `downloads/Lifium.exe.sha256` identifies the published binary; a matching checksum checks file integrity, not malware safety. If Defender identifies an actual threat, retain its exact detection name and submit the file to Microsoft's developer review rather than disabling protection.

Official references: [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation), [Microsoft software-developer file review](https://www.microsoft.com/en-us/wdsi/filesubmission).

## Privacy

No telemetry, key logs, background requests or personal information in the source. Preferences are stored locally as plain text in `%LOCALAPPDATA%\Lifium\settings.txt`; the app makes no network requests at all. Local preferences and compiled output are ignored by Git.

Settings written by older Gakuran builds are not read. The previous file is kept as `%LOCALAPPDATA%\Lifium\settings.backup.txt` and the current format is `Lifium.Settings.5`.

## License

Source code: [MIT](LICENSE).
