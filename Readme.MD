# Multi-Keyboard Macro & Remap Engine

## Overview

Windows aggregates every connected keyboard — USB, Bluetooth, or otherwise — into a single unified input stream. There is no built-in way to tell which physical device produced a given keypress. This utility solves that by combining two Windows subsystems: the Raw Input API identifies which device each key came from, and a low-level keyboard hook intercepts and optionally replaces those keystrokes before they reach any application.

The result is a per-device remap engine: keys on specific keyboards can be silently remapped to different keys, sequences of characters, or Unicode symbols, while every other keyboard behaves normally. Multiple keyboards can each carry their own independent set of rules simultaneously. The tool runs as a system tray application — unobtrusive by default, with a visual config editor for setup and a built-in log viewer for diagnostics.

---

## Prerequisites

- Windows 10 or later (64-bit)
- .NET 10 SDK (`dotnet --version` to confirm)
- Project targets `net10.0-windows` with `UseWindowsForms` enabled (required for the WinForms message loop and `NativeWindow` message pump)

---

## Quick Start

### 1. Build and run

```
dotnet build -c Release
```

Then run the compiled executable directly:

```
"Ed Macros.exe"
```

The application starts silently with no console window. A grey circle appears in the system tray — this means the engine is loaded but not yet active.

> **Note:** Running via `dotnet run` will show a console window alongside the tray icon, because `dotnet run` always spawns a console host. For normal use, run the compiled `.exe` directly.

### 2. Find your keyboard's device ID

Right-click the tray icon → **Logging** → **Concise**, then right-click again → **Start**.

Press a few keys on the keyboard you want to remap. The log will record entries like:

```
[2026-07-02 17:40:36.822] VID_XXXX&PID_XXXX | Key pressed: "Up"
[2026-07-02 17:40:38.471] VID_XXXX&PID_XXXX | Key pressed: "Down"
[2026-07-02 17:40:40.100] VID_XXXX&PID_XXXX | Key pressed: "Shift+D6"
```

Right-click the tray icon → **View Log** to read the output. The `VID_XXXX&PID_XXXX` portion is the stable hardware identifier for that keyboard.

The log also shows the exact key name or `Shift+`-prefixed key name to use as the input in your remap rules.

### 3. Configure remaps

Right-click the tray icon → **Edit Config** to open the visual remap editor. See the [Config Editor](#config-editor) section below.

### 4. Start remapping

Right-click the tray icon → **Start**. The icon turns green (active) or purple (active with logging on).

### 5. Quit

Right-click the tray icon → **Exit**. The hook is unregistered immediately and all keyboards return to normal behaviour.

---

## System Tray Interface

The tray icon colour indicates the current state:

| Icon | State |
|---|---|
| Grey | Stopped — hook is not installed, no remapping active |
| Green | Running — hook is active, remapping silently |
| Purple | Running with logging — every keypress is being written to the log file |

**Right-click menu:**

| Item | Action |
|---|---|
| Start | Install the hook and begin remapping |
| Stop | Uninstall the hook; keyboards revert to normal |
| Logging → Off / Concise / Verbose | Switch logging mode (see [Logging Modes](#logging-modes)) |
| Edit Config… | Open the visual remap editor (hook is paused while open) |
| View Log… | Open the built-in log viewer |
| Clear Log | Truncate `keyboard_activity.log` to zero bytes |
| Exit | Stop the hook and close the application |

**Double-click** the tray icon to open the log viewer directly.

---

## Config Editor

Right-click the tray icon → **Edit Config** to open the visual editor. The hook is automatically paused while the editor is open and resumed when it closes, so keystrokes flow normally without triggering any remaps during configuration.

### Capturing a key

Click inside the capture box at the top of the editor, then press the key you want to remap:

- If the key is already mapped, its existing row is highlighted and the Mapped Output cell is opened for editing.
- If the key is not yet mapped, a new row is inserted at the top with the Mapped Output cell ready to type in.

**For shifted characters** (e.g. `^`, `@`, `!`): hold Shift while pressing the key. The capture box shows `Shift+D6` (or whichever key), and the rule will only fire when that key is pressed with Shift held. An unshifted rule for the same key (`D6`) can coexist independently.

### Mapped Output syntax

Type the desired output directly into the Mapped Output column. When you click ✓, the editor translates it automatically:

| What you type | What gets stored | What gets injected |
|---|---|---|
| `Hello` | `H + e + l + l + o` | Characters H, e, l, l, o in sequence |
| `Hi there` | `H + i + 0x20 + t + h + e + r + e` | Characters with a space between words |
| `é` | `é` | Unicode character é directly |
| `0x25` | `0x25` | Left arrow key (VK code) |
| `H + i + 0x20 + W` | `H + i + 0x20 + W` | Already a sequence — left as-is |

**Note:** `+` is the sequence delimiter. To inject a literal space, use `0x20`. A bare space around `+` is stripped as delimiter whitespace.

**Note on modifier combos:** Each token in a sequence is injected as a complete keydown + keyup pair. This means `0x11 + t` sends Ctrl-up before T-down, which is **not** Ctrl+T. Simultaneous held-modifier combos are not supported in the output sequence syntax.

### The remap table

Each row in the table represents one rule:

| Column | Description |
|---|---|
| Keyboard | The VID+PID identifier of the device this rule applies to |
| Key Input | The key name (e.g. `Up`, `D6`, `Shift+D6`, `F1`) or hex VK code (e.g. `0x26`) |
| Mapped Output | The token sequence to inject when this key is pressed |
| ✓ | Save this row to `config.jsonc` immediately |
| ✕ | Delete this rule from `config.jsonc` immediately |

**Manually editing a key name:** right-click any cell in the Key Input column and choose **Manually Edit**. This unlocks that cell for direct typing — useful for entering a key name or VK code that the capture box cannot easily reach. Click ✓ to save once done.

---

## Config File Format

`config.jsonc` is written and maintained by the visual editor, but can also be edited by hand. The format is a flat JSON array — one object per remap rule:

```json
{
  "Remaps": [
    { "Keyboard": "VID_XXXX&PID_XXXX", "Input": "0x28",      "Output": "0x20"                    },
    { "Keyboard": "VID_XXXX&PID_XXXX", "Input": "0x26",      "Output": "0x25"                    },
    { "Keyboard": "VID_XXXX&PID_XXXX", "Input": "Shift+D6",  "Output": "^"                       },
    { "Keyboard": "VID_XXXX&PID_XXXX", "Input": "F1",        "Output": "H + e + l + l + o"       },
    { "Keyboard": "VID_XXXX&PID_XXXX", "Input": "F2",        "Output": "H + i + 0x20 + t + h + e + r + e" }
  ]
}
```

### Keyboard identifier

The `Keyboard` value is matched using a **substring** check against the full device path. This is deliberate: Bluetooth keyboards generate a new session instance ID every time they reconnect, but the `VID_XXXX&PID_XXXX` portion is always stable. Using just the VID+PID means the config survives reconnects without editing.

For USB keyboards where two devices share the same VID+PID, paste the full device path to disambiguate.

### Input key format

The `Input` field is matched in this order:

1. `Shift+` prefix + key name (e.g. `Shift+D6`) — only fires when Shift is held
2. The .NET `Keys` enum name (e.g. `Up`, `F1`, `OemPeriod`) — case-insensitive
3. Lowercase enum name (e.g. `up`, `f1`)
4. Hex virtual key code (e.g. `0x26`)

A `Shift+`-prefixed rule and a plain rule for the same key can coexist — the prefixed rule takes priority when Shift is held; the plain rule fires otherwise.

A full list of Windows virtual key codes is at:
https://learn.microsoft.com/en-us/windows/win32/inputdev/virtual-key-codes

### Backward compatibility

The old single-keyboard config format (a `TargetKeyboardId` string + flat `Remaps` object) is still loaded correctly. It will be automatically converted to the new array format the first time you save a rule via the editor.

---

## Technical Architecture

The tool is a C# .NET WinForms application communicating with the Windows kernel through Platform Invoke (P/Invoke). It uses two independent Windows subsystems in combination, because neither alone is sufficient.

### Why two APIs are needed

The low-level keyboard hook (`WH_KEYBOARD_LL`) can intercept and block keystrokes, but the `KBDLLHOOKSTRUCT` it delivers contains no information about which physical device produced the key. All keyboards look identical to the hook.

The Raw Input API (`WM_INPUT`) does expose the originating device handle, from which a full device path string can be retrieved. However, Raw Input only notifies — it cannot block or reroute keystrokes.

The solution is to run both in parallel. Raw Input continuously updates a `_lastActiveDeviceName` variable as each key arrives. The LL hook fires a few milliseconds later for the same key and reads that variable to decide whether to pass through or replace the keystroke.

```
Physical key pressed
        │
        ├──► Raw Input (WM_INPUT)
        │        Reads device path → updates _lastActiveDeviceName
        │
        └──► WH_KEYBOARD_LL hook callback
                 Reads _lastActiveDeviceName
                 Iterates _remapsByKeyboard — any keyboard ID match?
                 YES: check shift state, look up rule, inject replacement, return 1 (block)
                 NO:  CallNextHookEx (pass through)
```

### Raw Input API

**Registration (`RegisterRawInputDevices`):** A zero-size hidden window (`RawInputReceiverWindow`, subclassed from `NativeWindow`) is created as the message target. The device is registered with `usUsagePage = 0x01` (Generic Desktop) and `usUsage = 0x06` (Keyboard). The `RIDEV_INPUTSINK` flag is critical — it ensures `WM_INPUT` messages are delivered even when the application window does not have focus.

**Reading device identity (`GetRawInputData` + `GetRawInputDeviceInfo`):** When `WM_INPUT` arrives in the window's `WndProc`, the raw input buffer is read via `GetRawInputData` to get the `RAWINPUTHEADER`, which contains an `hDevice` handle. That handle is passed to `GetRawInputDeviceInfo` with `RIDI_DEVICENAME` to retrieve the full device path string (e.g., `\\?\HID#...`).

### Low-Level Keyboard Hook

**Installation (`SetWindowsHookEx` with `WH_KEYBOARD_LL`):** Hooks the global keyboard stream using `GetModuleHandle` of the calling process's main module. Thread ID is 0, making it a global hook that fires for input on any thread.

**Callback contract:** The OS calls the hook callback synchronously on the thread that installed it, injecting a message into its queue. The callback **must return quickly** — Windows applies a timeout (default 300ms, configurable via `LowLevelHooksTimeout` in the registry) after which the hook is silently bypassed.

**Blocking a keystroke:** Returning `(IntPtr)1` from the callback swallows the keystroke. It never reaches any application. This is the correct method; calling `CallNextHookEx` always lets the key through.

**Re-entrancy guard (`LLKHF_INJECTED`):** When `SendInput` injects a synthetic keystroke, it re-enters the hook. Without a guard, the hook would process its own output — harmless in most configurations but a latent infinite-loop risk if a remapped output key is also a mapped input. The `flags` field of `KBDLLHOOKSTRUCT` has bit 4 (`LLKHF_INJECTED = 0x10`) set on all synthesised input. The hook checks this flag first and returns immediately for any injected keystroke.

### Shift modifier matching

Inside the hook callback, `GetKeyState(VK_SHIFT)` is called to read the hardware shift state at the exact moment the hook fires (this is a direct hardware register read, not a message-queue event, so it is reliable regardless of timing). If Shift is held, the callback first attempts to look up a `Shift+`-prefixed rule before falling back to the plain key rule. This allows both forms to coexist for the same physical key.

### Multi-keyboard remap table

Remap rules are stored as `Dictionary<string, Dictionary<string, string>> _remapsByKeyboard` — a two-level map of keyboard ID → (input key → output sequence). On each hook callback, the active device name is substring-matched against every key in the outer dictionary. The first match's inner dictionary is used for rule lookup.

### Input Injection (`SendInput`)

`SendInput` injects synthetic input events into the OS input queue. Each event is described by an `INPUT` struct containing a `KEYBDINPUT` union member.

**Two injection modes are used:**

For hex VK codes (`0xNN` tokens), the VK code is placed directly in `wVk` with `dwFlags = 0` for keydown and `KEYEVENTF_KEYUP` for keyup.

For character/string tokens, the Unicode code point of each character is placed in `wScan` with `dwFlags = KEYEVENTF_UNICODE`. This injects the character directly as a Unicode event, bypassing keyboard layout translation entirely, which is what makes accented characters and arbitrary Unicode work reliably.

**Why VK codes and not scan codes:** An earlier version used `MapVirtualKey` to convert VK codes to hardware scan codes, then injected with `KEYEVENTF_SCANCODE`. This silently failed for all arrow keys and other "extended keys" (Insert, Delete, Home, End, Page Up/Down, Numlock, etc.). Extended keys share scan codes with the numpad and require the `KEYEVENTF_EXTENDEDKEY` flag to distinguish them — without it, `0x4B` (Left arrow's scan code) is interpreted as Numpad 4. Using `wVk` directly avoids the issue entirely.

### Critical P/Invoke struct layout: INPUT on 64-bit Windows

This is the most subtle and consequential correctness requirement in the codebase.

The native Windows `INPUT` struct is a `DWORD type` followed by a union of `MOUSEINPUT`, `KEYBDINPUT`, and `HARDWAREINPUT`. On 64-bit Windows, `MOUSEINPUT` is the largest union member at **32 bytes** (it contains a `ULONG_PTR dwExtraInfo` field which is 8 bytes on 64-bit). The full `INPUT` struct is therefore **40 bytes** (4-byte type + 4-byte padding + 32-byte union).

A naive C# translation that only declares `KEYBDINPUT` inside the union struct produces a union of 24 bytes and a total `INPUT` of 32 bytes. `SendInput`'s third parameter (`cbSize`) is a validity check — the function compares it against `sizeof(INPUT)` internally and returns 0 (without setting any error) if they do not match. The injection silently does nothing.

The fix is to add `Size = 32` to the `StructLayout` attribute of the union struct, padding it to match `MOUSEINPUT`:

```csharp
[StructLayout(LayoutKind.Explicit, Size = 32)]  // Must match MOUSEINPUT on 64-bit
struct INPUTUNION
{
    [FieldOffset(0)] public KEYBDINPUT ki;
}
```

With this, `Marshal.SizeOf(typeof(INPUT))` correctly returns 40, and `SendInput` accepts the struct.

### Message pump

The application uses `Application.Run()` — a proper WinForms message loop — rather than a manual `DoEvents` polling loop. This is required for both the Raw Input `WndProc` callbacks and the LL hook callback delivery, and it also powers the system tray icon and all modal dialogs.

### Memory & performance design

The hook callback is called synchronously on the message-pump thread for every keypress on every connected keyboard, regardless of whether the engine is running or the key is remapped. This makes the hot path the most performance-critical code in the application. The design goal is **zero heap allocations per keypress** once the application has warmed up.

**Pre-allocated Raw Input buffer.** `WndProc` reads each `WM_INPUT` message by calling `GetRawInputData` into a buffer. An earlier version called `Marshal.AllocHGlobal` + `Marshal.FreeHGlobal` for every message — a native heap alloc/free on every keypress, even when the engine was stopped. The buffer is now a single `static IntPtr _rawInputBuf` allocated once at startup (256 bytes — the RAWINPUT keyboard struct is 40 bytes on 64-bit Windows, so this is always sufficient). `Marshal.ReAllocHGlobal` only runs if a message is unexpectedly larger than the current buffer, which never occurs for keyboard events in practice.

**Device name cache.** The first time `WndProc` sees a given `hDevice` handle it calls `GetRawInputDeviceInfo` and allocates a `StringBuilder` to retrieve the full device path string. Both the raw name and the normalised clean name (`.Trim().ToLower().Replace()`) are computed at that point and stored together as a `(string rawName, string cleanName)` tuple in `Dictionary<IntPtr, (string, string)> _deviceNameCache`. Every subsequent `WM_INPUT` from the same device is a single dictionary lookup that assigns two already-computed references — zero allocations, zero string operations. An earlier version cached only the raw name and recomputed the clean name unconditionally on every message, which allocated two new strings (`.ToLower()` and `.Replace()` each allocate because device paths contain uppercase `HID`/`VID`/`PID` characters and start with `\\`). Since `WM_INPUT` fires for both keydown and keyup, that was four allocations per keystroke — the root cause of the 0.5 MB growth observed during use with the engine stopped.

**Pre-compiled rule list.** Rule matching in the hook callback previously called `.Trim().ToLower().Replace()` on each configured keyboard ID on every keypress to normalise it for comparison. These string operations are now done once in `LoadConfiguration`, producing a `List<(string cleanId, string originalId, Dictionary<string, string> rules)> _compiledRules`. The hook callback iterates this list with a `Contains()` check against `_lastCleanActiveDeviceName` (kept in sync by the device name cache above), performing zero string allocations per keypress.

**Timestamp allocation guard.** `HookCallback` previously allocated a `DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")` string unconditionally on every keypress, even when `_logMode == LogMode.None`, where the resulting string is never used. The allocation is now guarded: `ts` is only evaluated when `_logMode != LogMode.None`.

**Redundant case-insensitive lookup removed.** `HookCallback` previously computed `string charStr = keyName.ToLower()` on every keypress and used it in a `TryGetValue(charStr, ...)` call against the remap dictionary. That dictionary is constructed with `StringComparer.OrdinalIgnoreCase`, so `TryGetValue(keyName, ...)` already finds the same entry without case conversion — the `ToLower()` allocation and the extra lookup were both no-ops. `charStr` is now only computed inside the `_logMode == LogMode.Verbose` block where it appears in log output.

**No `Thread.Sleep` in the hook callback.** An earlier version of the callback called `Thread.Sleep(5)` to give Raw Input time to deliver its `WM_INPUT` message before the hook tried to read `_lastActiveDeviceName`. Sleeping inside the hook callback blocks the message-pump thread, preventing `WM_INPUT` from being delivered at all until the sleep expires — making the sleep self-defeating and unnecessary. More critically, any objects allocated before the sleep were kept alive across a GC safepoint, forcing them from Gen 0 into Gen 1/Gen 2. Even small per-keypress allocations promoted to Gen 2 accumulate continuously. The sleep has been removed; the dual-API race condition it was compensating for is an accepted known limitation (see [Known Limitations](#known-limitations)).

**UI object disposal.** `LogForm` instances are shown modeless (`.Show()`, not `.ShowDialog()`), so they are not automatically disposed when closed. A `FormClosed` handler calls `Dispose()` immediately to release the `RichTextBox` and any file handles. `ContextMenuStrip` instances created on demand in the config editor's right-click handler are similarly disposed via a `Closed` handler rather than being left for a future GC cycle.

---

## Logging Modes

Logging is controlled via the tray menu (Logging → Off / Concise / Verbose) or by passing a flag when launching the executable. All output is appended to `keyboard_activity.log` in the project root.

| Mode | How to enable | Behaviour |
|---|---|---|
| Off *(default)* | Tray → Logging → Off | Silent — no file activity |
| Concise | Tray → Logging → Concise, or `"Ed Macros.exe" --concise` | One line per keypress from every connected keyboard |
| Verbose | Tray → Logging → Verbose, or `"Ed Macros.exe" --verbose` | Full trace: device path, VK code, hardware ID comparison, shift state, rule lookup result, and remap-firing confirmation |

**Concise format:**
```
[2026-07-02 17:40:36.822] VID_XXXX&PID_XXXX | Key pressed: "Up"
[2026-07-02 17:40:40.100] VID_XXXX&PID_XXXX | Key pressed: "Shift+D6"
```

Concise mode logs all connected keyboards, not just configured ones — useful when setting up new rules, as you can see the exact key name or `Shift+`-prefixed form to enter in the editor.

The short device ID is extracted from the full path using the regex `VID&[0-9a-fA-F]+_PID&[0-9a-fA-F]+`. If no match is found (e.g. on the very first keypress before Raw Input has resolved the device), it shows `Unknown`.

**A balloon notification is shown whenever logging is enabled while the hook is active.** This is an intentional anti-covert-use measure — the app should not be able to silently log keystrokes without the user being aware.

---

## Known Limitations

**First keypress after launch or Bluetooth reconnect may be missed.** The Raw Input `WM_INPUT` message and the LL hook callback fire close together but not simultaneously. On the very first keypress in a session, the hook may fire before Raw Input has delivered its message and updated `_lastActiveDeviceName`. This produces a single missed remap and is self-correcting from the second keypress onwards.

**Simultaneous modifier combos are not supported in output sequences.** The `+` delimiter in remap sequences means "inject these one after another." Each token is a complete keydown + keyup pair. There is no syntax to hold a modifier key down while pressing another — `0x11 + t` sends Ctrl-up before T-down, which is not Ctrl+T.

**Input modifier support is Shift-only.** The `Shift+key` input format detects whether Shift is physically held at the moment the hook fires. Ctrl and Alt modifier combinations in the input key are not currently supported.

**Must not be run as a Windows service.** `WH_KEYBOARD_LL` requires a running message pump on the installing thread. A Windows service without a UI message loop cannot host this hook correctly.

---

## File Reference

| File | Purpose |
|---|---|
| `Program.cs` | All application logic — single-file implementation |
| `config.jsonc` | Remap rules in JSON array format; written by the editor, readable by hand |
| `keyboard_activity.log` | Log output; only written when Concise or Verbose logging is active |
| `Ed Macros.csproj` | .NET 10 project file; targets `net10.0-windows`, `OutputType = WinExe`, requires `UseWindowsForms` |
