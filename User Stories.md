# User Stories — Multi-Keyboard Macro & Remap Engine

---

## Setup & First Run

**US-01** — As a user, I want to build the project with a single command and run the compiled executable, so that the application appears in my system tray without any installation steps.

**US-02** — As a user, I want the application to run without showing a console window, so that it sits unobtrusively in the system tray while I work.

**US-03** — As a user, I want the application to load my existing config automatically on launch, so that my remaps are available immediately without any manual setup.

---

## System Tray Control

**US-04** — As a user, I want a tray icon that changes colour based on the engine state (grey = stopped, green = running, purple = running with logging), so that I can tell at a glance whether remapping is active.

**US-05** — As a user, I want to start the remap engine from the tray menu, so that I can enable remapping without restarting the application.

**US-06** — As a user, I want to stop the remap engine from the tray menu, so that I can temporarily disable remapping and restore all keyboards to normal behaviour.

**US-07** — As a user, I want to exit the application cleanly from the tray menu, so that the hook is unregistered immediately and no remapping lingers.

**US-08** — As a user, I want to double-click the tray icon to open the log viewer, so that I can inspect recent activity quickly without navigating the menu.

---

## Finding Keyboard Device IDs

**US-09** — As a user, I want to enable concise logging from the tray menu and then press keys on my keyboard, so that I can see the stable VID+PID hardware identifier for each connected device in the log.

**US-10** — As a user, I want the log to show the exact key name (including `Shift+`-prefixed names for shifted characters) that I need to enter as an input rule, so that I don't have to guess the correct identifier.

**US-11** — As a user, I want to open the log in a built-in viewer from the tray menu, so that I can read device IDs and key names without opening a separate application.

**US-12** — As a user, I want to refresh the log viewer while it is open, so that I can see new entries without closing and reopening the window.

**US-13** — As a user, I want to clear the log from within the app, so that I can start fresh and reduce noise when setting up new rules.

---

## Visual Config Editor — Capturing Keys

**US-14** — As a user, I want to open a visual remap editor from the tray menu, so that I can add and edit rules without manually writing JSON.

**US-15** — As a user, I want the remap engine to be paused automatically while the editor is open, so that my keystrokes are captured for configuration and not accidentally remapped.

**US-16** — As a user, I want to click in a capture box and press a key, so that the editor automatically identifies which keyboard the key came from and populates the Keyboard column without me having to type the device ID.

**US-17** — As a user, I want to hold Shift while pressing a key in the capture box, so that I can create a rule that fires only when that key is pressed with Shift held (e.g. `^` on Shift+6 rather than just `6`).

**US-18** — As a user, I want the capture box to display the captured key identity (e.g. `[VID&000004E8_PID&7021]  Shift+D6`), so that I can confirm the correct key and keyboard were detected before saving.

---

## Visual Config Editor — The Remap Table

**US-19** — As a user, I want pressing a key that already has a rule to highlight and scroll to that rule's row, so that I can quickly find and update an existing mapping.

**US-20** — As a user, I want pressing a key that has no rule to insert a new row at the top of the table with the cursor ready in the Mapped Output column, so that I can type the desired output without any extra clicks.

**US-21** — As a user, I want to type plain text in the Mapped Output column (e.g. `Hello`) and have it translated automatically to the correct token sequence on save (e.g. `H + e + l + l + o`), so that I don't need to learn the sequence format just to type a word.

**US-22** — As a user, I want to type a hex VK code (e.g. `0x25`) in the Mapped Output column and have it stored as-is on save, so that I can map to special keys without the value being misinterpreted.

**US-23** — As a user, I want to type an existing token sequence (e.g. `H + i + 0x20 + W`) in the Mapped Output column and have it stored unchanged, so that I have full manual control when I need it.

**US-24** — As a user, I want to type a Unicode or accented character (e.g. `é`) in the Mapped Output column and have it injected correctly when the rule fires, so that I can type characters that are not on my physical keyboard layout.

**US-25** — As a user, I want a Save button (✓) on each row that writes that rule to `config.jsonc` immediately, so that I can save individual changes without affecting other rows or waiting until I close the editor.

**US-26** — As a user, I want a Delete button (✕) on each row that removes that rule from `config.jsonc` immediately, so that I can clean up rules one at a time.

**US-27** — As a user, I want the editor to prevent duplicate rules (same keyboard + same input key), so that I never accidentally end up with two conflicting entries in the config.

---

## Manual Key Entry

**US-28** — As a user, I want to right-click a cell in the Key Input column and choose "Manually Edit", so that I can type a key name or VK code directly for cases the capture box cannot reach.

**US-29** — As a user, I want the Key Input cell to return to read-only after I finish manually editing it, so that I cannot accidentally change it by typing in the wrong place later.

---

## Remap Rules & Behaviour

**US-30** — As a user, I want to remap a key to a different key (e.g. Down arrow → Space), so that I can reassign any key on a specific keyboard to any other key.

**US-31** — As a user, I want to remap a key to a word or phrase typed character by character (e.g. F1 → `Hello`), so that I can trigger text macros with a single keypress.

**US-32** — As a user, I want to remap a key to a phrase containing spaces (e.g. F2 → `Hi there`), so that I can inject multi-word text from a single key.

**US-33** — As a user, I want a `Shift+key` input rule to fire only when Shift is physically held, so that I can assign a different output to the shifted and unshifted versions of the same key independently.

**US-34** — As a user, I want a plain key rule (e.g. `D6`) to remain unaffected by whether a `Shift+D6` rule also exists, so that I can configure both the shifted and unshifted versions of a key without conflict.

**US-35** — As a user, I want keys from unconfigured keyboards to always pass through unchanged, so that only the specific keyboard I target is affected.

---

## Multi-Keyboard Support

**US-36** — As a user, I want to configure rules for multiple keyboards simultaneously, so that different devices can each have their own independent remap set active at the same time.

**US-37** — As a user, I want Bluetooth keyboard remaps to survive disconnects and reconnects, so that I don't need to reconfigure after every pairing session.

---

## Logging

**US-38** — As a user, I want a concise logging mode that writes one line per keypress (timestamp, device ID, key name), so that I can identify key names and device IDs for new rules in real time.

**US-39** — As a user, I want a verbose logging mode that writes a full trace (device path, VK code, device match result, shift state, rule lookup result, and remap-firing confirmation), so that I can diagnose why a rule is or is not firing.

**US-40** — As a user, I want to switch logging mode from the tray menu without stopping the engine, so that I can toggle diagnostics on and off during a live session.

**US-41** — As a user, I want a balloon notification when logging is enabled while the engine is running, so that I am always aware that keystrokes are being recorded.

**US-42** — As a user, I want logging to be off by default, so that the application runs silently with no file I/O unless I explicitly turn it on.

---

## Non-Functional Requirements — Memory & Performance

**US-43** — As a user, I want the application's memory footprint to remain stable during prolonged use, so that it doesn't grow continuously and require me to periodically restart the app.

**US-44** — As a user, I want the remap engine's hot path (the hook callback and Raw Input WndProc) to perform zero heap allocations per keypress once the application has warmed up, so that the garbage collector is never triggered by normal typing activity.

**US-45** — As a user, I want the Raw Input buffer to be pre-allocated at startup and reused for every keypress, so that no native heap alloc/free occurs per message even when the remap engine is stopped.

**US-46** — As a user, I want both the raw and normalised forms of the keyboard device name to be computed and cached together the first time a device is seen, so that neither `GetRawInputDeviceInfo` calls, `StringBuilder` allocations, nor string-normalisation operations (`Trim`, `ToLower`, `Replace`) are repeated on subsequent keypresses from the same device.

**US-47** — As a user, I want remap rule matching to use a pre-compiled, pre-normalised list that is built when the config is loaded, so that no string operations (Trim, ToLower, Replace) are performed per keypress in the callback.

**US-48** — As a user, I want the hook callback to never call `Thread.Sleep`, so that the message-pump thread is never blocked mid-callback, preventing per-keypress allocations from being promoted to long-lived GC generations.

**US-49** — As a user, I want all modeless windows and dynamically created UI controls (such as the log viewer and right-click menus) to be explicitly disposed when closed, so that their unmanaged resources are released immediately rather than waiting for a GC cycle.

**US-50** — As a user, I want the hook callback to skip the timestamp string allocation entirely when logging is off, so that `DateTime.Now.ToString(...)` is never called for a string that will never be read.

**US-51** — As a user, I want the remap dictionary to be queried with the original key name rather than a redundant `ToLower()` copy of it, so that no unnecessary string allocation or duplicate lookup occurs given the dictionary is already case-insensitive.

---

## Config File

**US-52** — As a user, I want the config file to be created automatically with an empty template if it does not exist, so that the application works out of the box without any manual file setup.

**US-53** — As a user, I want the config to be reloaded automatically when the editor closes and when I click Start, so that rule changes always take effect without restarting the application.

**US-54** — As a user, I want the old single-keyboard config format (`TargetKeyboardId` + flat `Remaps` object) to continue loading correctly, so that existing configs are not broken by upgrading to the current version.
