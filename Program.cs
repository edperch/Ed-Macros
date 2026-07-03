using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KeyboardMacroEngine
{
    // ── Entry point & application logic ──────────────────────────────────────────
    static class Program
    {
        // ── Win32 constants ───────────────────────────────────────────────────────
        private const int WH_KEYBOARD_LL  = 13;
        private const int WM_KEYDOWN      = 0x0100;
        private const int WM_SYSKEYDOWN   = 0x0104;
        private const int RIDEV_INPUTSINK = 0x00000100;
        private const int RID_INPUT       = 0x10000003;
        private const int RIDI_DEVICENAME = 0x20000007;
        private const int WM_INPUT        = 0x00FF;

        private const uint INPUT_KEYBOARD    = 1;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_KEYUP   = 0x0002;
        private const uint LLKHF_INJECTED    = 0x00000010;
        private const int  VK_SHIFT          = 0x10;

        // ── Win32 structs ─────────────────────────────────────────────────────────
        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint   dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint   dwType;
            public uint   dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWKEYBOARD
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint   Message;
            public uint   ExtraInformation;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct RawInputDataUnion { [FieldOffset(0)] public RAWKEYBOARD keyboard; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUT
        {
            public RAWINPUTHEADER    header;
            public RawInputDataUnion data;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint   vkCode;
            public uint   scanCode;
            public uint   flags;
            public uint   time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint   dwFlags;
            public uint   time;
            public IntPtr dwExtraInfo;
        }

        // Size = 32 to match MOUSEINPUT (the largest union member) on 64-bit Windows.
        // Without this, Marshal.SizeOf(INPUT) = 32 instead of 40 and SendInput
        // silently returns 0 — it validates cbSize against sizeof(INPUT) internally.
        [StructLayout(LayoutKind.Explicit, Size = 32)]
        private struct INPUTUNION { [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint       type;
            public INPUTUNION u;
        }

        // ── P/Invokes ─────────────────────────────────────────────────────────────
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        // Returns the current state of a virtual key; high-order bit set = key is down
        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        // ── Enums & application state ─────────────────────────────────────────────
        private enum LogMode { None, Concise, Verbose }

        private static LowLevelKeyboardProc _hookProc;
        private static IntPtr               _hookID              = IntPtr.Zero;
        private static LogMode              _logMode             = LogMode.None;
        private static bool                 _hookActive          = false;

        // Exposed internally so ConfigEditorForm can read the last Raw Input device
        internal static string _lastActiveDeviceName = "Unknown Physical Interface";

        // Multi-keyboard remap table: keyboard-id → (input-key → output-sequence)
        internal static Dictionary<string, Dictionary<string, string>> _remapsByKeyboard =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        // Compiled lookup list rebuilt by LoadConfiguration.
        // Each entry holds the pre-cleaned keyboard ID (no allocs at match time),
        // the original ID (for logging), and the rules dictionary.
        private static List<(string cleanId, string originalId, Dictionary<string, string> rules)>
            _compiledRules = new List<(string, string, Dictionary<string, string>)>();

        // Raw Input device-name cache — hDevice handle → (rawName, cleanName).
        // Both forms are computed exactly once on first sight and reused thereafter.
        // cleanName is the pre-normalised form used for hot-path Contains() matching
        // in the hook callback; storing it here avoids Trim/ToLower/Replace allocs
        // on every WM_INPUT message.
        private static readonly Dictionary<IntPtr, (string rawName, string cleanName)> _deviceNameCache =
            new Dictionary<IntPtr, (string, string)>();

        // Reusable unmanaged buffer for GetRawInputData — avoids AllocHGlobal/FreeHGlobal
        // on every keypress. RAWINPUT for keyboard is always 40 bytes on 64-bit Windows;
        // 256 bytes gives comfortable headroom and is grown (with ReAlloc) only if needed.
        private static IntPtr _rawInputBuf     = Marshal.AllocHGlobal(256);
        private static int    _rawInputBufSize = 256;

        // Pre-cleaned version of _lastActiveDeviceName, kept in sync by WndProc.
        // Lets the hook callback do Contains() matching without Trim/ToLower/Replace.
        private static string _lastCleanActiveDeviceName = "";

        // ── Tray UI controls ──────────────────────────────────────────────────────
        private static NotifyIcon        _trayIcon;
        private static ToolStripMenuItem _startItem;
        private static ToolStripMenuItem _stopItem;
        private static ToolStripMenuItem _logOffItem;
        private static ToolStripMenuItem _logConciseItem;
        private static ToolStripMenuItem _logVerboseItem;

        private static Icon _iconGrey;
        private static Icon _iconGreen;
        private static Icon _iconPurple;

        // ── File paths ────────────────────────────────────────────────────────────
        private static string GetProjectRootFolder()
        {
            string path = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(path))
            {
                if (Directory.Exists(Path.Combine(path, "obj")) ||
                    File.Exists(Path.Combine(path, "Ed Macros.csproj")))
                    return path;
                path = Path.GetDirectoryName(path);
            }
            return AppContext.BaseDirectory;
        }

        private static readonly string _logFile    = Path.Combine(GetProjectRootFolder(), "keyboard_activity.log");
        internal static readonly string _configFile = Path.Combine(GetProjectRootFolder(), "config.jsonc");

        // ── Device ID helper (exposed internally for ConfigEditorForm) ────────────
        internal static string GetShortDeviceIdInternal(string fullDeviceName)
        {
            if (string.IsNullOrEmpty(fullDeviceName) ||
                fullDeviceName.Equals("Unknown Physical Interface", StringComparison.OrdinalIgnoreCase))
                return "Unknown";
            var m = Regex.Match(fullDeviceName, @"VID&[0-9a-fA-F]+_PID&[0-9a-fA-F]+", RegexOptions.IgnoreCase);
            return m.Success ? m.Value.ToUpper() : fullDeviceName;
        }

        private static string GetShortDeviceId(string fullDeviceName) =>
            GetShortDeviceIdInternal(fullDeviceName);

        // ── Raw input receiver (hidden message window) ────────────────────────────
        private class RawInputReceiverWindow : NativeWindow
        {
            public RawInputReceiverWindow()
            {
                CreateHandle(new CreateParams { X = 0, Y = 0, Width = 0, Height = 0,
                    Style = 0, ExStyle = 0, Parent = IntPtr.Zero });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_INPUT)
                {
                    uint size = 0;
                    GetRawInputData(m.LParam, RID_INPUT, IntPtr.Zero, ref size,
                        (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER)));
                    // Grow the pre-allocated buffer only when a message is unexpectedly
                    // larger than anything seen before (should never happen for keyboards).
                    if ((int)size > _rawInputBufSize)
                    {
                        _rawInputBuf     = Marshal.ReAllocHGlobal(_rawInputBuf, (IntPtr)size);
                        _rawInputBufSize = (int)size;
                    }
                    IntPtr buf = _rawInputBuf;
                    try
                    {
                        if (GetRawInputData(m.LParam, RID_INPUT, buf, ref size,
                                (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER))) == size)
                        {
                            RAWINPUT raw = Marshal.PtrToStructure<RAWINPUT>(buf);
                            if (raw.header.dwType == 1)
                            {
                                // Look up the device name from cache first; only call into
                                // the driver (and allocate a StringBuilder) on first sight.
                                // Both the raw name and the pre-cleaned name are cached so that
                                // subsequent WM_INPUT messages incur zero string allocations.
                                if (!_deviceNameCache.TryGetValue(raw.header.hDevice, out var cachedEntry))
                                {
                                    uint nameSize = 0;
                                    GetRawInputDeviceInfo(raw.header.hDevice, RIDI_DEVICENAME, null, ref nameSize);
                                    string rawName;
                                    if (nameSize > 0)
                                    {
                                        var sb = new StringBuilder((int)nameSize);
                                        GetRawInputDeviceInfo(raw.header.hDevice, RIDI_DEVICENAME, sb, ref nameSize);
                                        rawName = sb.ToString();
                                    }
                                    else
                                    {
                                        rawName = "Unknown Physical Interface";
                                    }
                                    cachedEntry = (rawName, rawName.Trim().ToLower().Replace("\\\\", "\\"));
                                    _deviceNameCache[raw.header.hDevice] = cachedEntry;
                                }
                                _lastActiveDeviceName      = cachedEntry.rawName;
                                _lastCleanActiveDeviceName = cachedEntry.cleanName;
                            }
                        }
                    }
                    finally { /* buf is _rawInputBuf — do not free; it is reused */ }
                }
                base.WndProc(ref m);
            }
        }

        private static RawInputReceiverWindow _rawReceiver;

        // ── Entry point ───────────────────────────────────────────────────────────
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _iconGrey   = CreateTrayIcon(Color.FromArgb(140, 140, 140));
            _iconGreen  = CreateTrayIcon(Color.FromArgb(50,  190,  50));
            _iconPurple = CreateTrayIcon(Color.FromArgb(145,  50, 210));

            _startItem      = new ToolStripMenuItem("Start", null, OnStart);
            _stopItem       = new ToolStripMenuItem("Stop",  null, OnStop) { Enabled = false };
            _logOffItem     = new ToolStripMenuItem("Off",     null, OnLogOff)     { Checked = true };
            _logConciseItem = new ToolStripMenuItem("Concise", null, OnLogConcise);
            _logVerboseItem = new ToolStripMenuItem("Verbose", null, OnLogVerbose);

            var loggingMenu = new ToolStripMenuItem("Logging");
            loggingMenu.DropDownItems.AddRange(new ToolStripItem[]
                { _logOffItem, _logConciseItem, _logVerboseItem });

            var menu = new ContextMenuStrip();
            menu.Items.AddRange(new ToolStripItem[]
            {
                _startItem,
                _stopItem,
                new ToolStripSeparator(),
                loggingMenu,
                new ToolStripSeparator(),
                new ToolStripMenuItem("Edit Config...", null, OnEditConfig),
                new ToolStripMenuItem("View Log...",    null, OnViewLog),
                new ToolStripMenuItem("Clear Log",      null, OnClearLog),
                new ToolStripSeparator(),
                new ToolStripMenuItem("Exit",           null, OnExit),
            });

            _trayIcon = new NotifyIcon
            {
                Icon             = _iconGrey,
                Text             = "Keyboard Macro Engine — Stopped",
                ContextMenuStrip = menu,
                Visible          = true,
            };
            _trayIcon.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) OnViewLog(s, e);
            };

            // Register Raw Input on a hidden window so we get device identity
            _rawReceiver = new RawInputReceiverWindow();
            var rid = new RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x01;  // Generic Desktop
            rid[0].usUsage     = 0x06;  // Keyboard
            rid[0].dwFlags     = RIDEV_INPUTSINK;
            rid[0].hwndTarget  = _rawReceiver.Handle;
            RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));

            LoadConfiguration();

            Application.Run();  // Proper WinForms message loop

            StopHook();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _rawReceiver.DestroyHandle();
        }

        // ── Hook management ───────────────────────────────────────────────────────
        private static void StartHook()
        {
            if (_hookActive) return;
            _hookProc = HookCallback;
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
            using (var mod  = proc.MainModule)
                _hookID = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc,
                    GetModuleHandle(mod.ModuleName), 0);
            _hookActive = true;
            UpdateTrayState();
        }

        private static void StopHook()
        {
            if (!_hookActive) return;
            if (_hookID != IntPtr.Zero) { UnhookWindowsHookEx(_hookID); _hookID = IntPtr.Zero; }
            _hookActive = false;
            UpdateTrayState();
        }

        private static void UpdateTrayState()
        {
            if (!_hookActive)
            {
                _trayIcon.Icon = _iconGrey;
                _trayIcon.Text = "Keyboard Macro Engine — Stopped";
            }
            else if (_logMode == LogMode.None)
            {
                _trayIcon.Icon = _iconGreen;
                _trayIcon.Text = "Keyboard Macro Engine — Running";
            }
            else
            {
                _trayIcon.Icon = _iconPurple;
                _trayIcon.Text = $"Keyboard Macro Engine — Logging ({_logMode})";
            }

            _startItem.Enabled = !_hookActive;
            _stopItem.Enabled  =  _hookActive;
        }

        // ── Menu handlers ─────────────────────────────────────────────────────────
        private static void OnStart(object s, EventArgs e)
        {
            LoadConfiguration();
            StartHook();
        }

        private static void OnStop(object s, EventArgs e) => StopHook();

        private static void SetLogMode(LogMode mode)
        {
            _logMode = mode;
            _logOffItem.Checked     = mode == LogMode.None;
            _logConciseItem.Checked = mode == LogMode.Concise;
            _logVerboseItem.Checked = mode == LogMode.Verbose;
            UpdateTrayState();

            // Visible notification whenever logging is turned on — anti-covert-use measure
            if (_hookActive && mode != LogMode.None)
                _trayIcon.ShowBalloonTip(3000, "Logging Active",
                    $"{mode} logging is now enabled.\nOutput: keyboard_activity.log",
                    ToolTipIcon.Warning);
        }

        private static void OnLogOff    (object s, EventArgs e) => SetLogMode(LogMode.None);
        private static void OnLogConcise(object s, EventArgs e) => SetLogMode(LogMode.Concise);
        private static void OnLogVerbose(object s, EventArgs e) => SetLogMode(LogMode.Verbose);

        private static void OnEditConfig(object s, EventArgs e)
        {
            // Pause the hook while the editor is open to prevent re-entrancy
            bool wasActive = _hookActive;
            if (wasActive) StopHook();

            using (var form = new ConfigEditorForm())
                form.ShowDialog();

            // Reload config in case user made changes, then resume if needed
            LoadConfiguration();
            if (wasActive) StartHook();
        }

        private static void OnViewLog(object s, EventArgs e)
        {
            var form = new LogForm(_logFile);
            form.FormClosed += (fs, fe) => form.Dispose();
            form.Show();
        }

        private static void OnClearLog(object s, EventArgs e)
        {
            try
            {
                File.WriteAllText(_logFile, string.Empty);
                _trayIcon.ShowBalloonTip(1500, "Log Cleared",
                    "keyboard_activity.log has been cleared.", ToolTipIcon.Info);
            }
            catch { }
        }

        private static void OnExit(object s, EventArgs e) { StopHook(); Application.Exit(); }

        // ── Tray icon factory ─────────────────────────────────────────────────────
        private static Icon CreateTrayIcon(Color color)
        {
            var bmp = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var fill   = new SolidBrush(color))
                    g.FillEllipse(fill, 1, 1, 13, 13);
                using (var border = new Pen(Color.FromArgb(70, 0, 0, 0), 1f))
                    g.DrawEllipse(border, 1, 1, 13, 13);
            }
            IntPtr hIcon = bmp.GetHicon();
            Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
            bmp.Dispose();
            return icon;
        }

        // ── Configuration ─────────────────────────────────────────────────────────
        private static void LoadConfiguration()
        {
            try
            {
                if (!File.Exists(_configFile))
                    File.WriteAllText(_configFile, GetConfigTemplate());

                string raw   = File.ReadAllText(_configFile);
                string clean = Regex.Replace(raw, @"\/\/.*", "");

                var newMap = new Dictionary<string, Dictionary<string, string>>(
                    StringComparer.OrdinalIgnoreCase);

                using (var doc = JsonDocument.Parse(clean,
                    new JsonDocumentOptions { AllowTrailingCommas = true }))
                {
                    var root       = doc.RootElement;
                    var remapsProp = root.GetProperty("Remaps");

                    if (remapsProp.ValueKind == JsonValueKind.Array)
                    {
                        // ── New format: array of { Keyboard, Input, Output } ──────
                        foreach (var item in remapsProp.EnumerateArray())
                        {
                            string kb   = item.GetProperty("Keyboard").GetString() ?? "";
                            string inp  = item.GetProperty("Input").GetString() ?? "";
                            string outp = item.GetProperty("Output").GetString() ?? "";
                            if (string.IsNullOrEmpty(kb) || string.IsNullOrEmpty(inp)) continue;
                            if (!newMap.ContainsKey(kb))
                                newMap[kb] = new Dictionary<string, string>(
                                    StringComparer.OrdinalIgnoreCase);
                            newMap[kb][inp] = outp;
                        }
                    }
                    else if (remapsProp.ValueKind == JsonValueKind.Object)
                    {
                        // ── Old format: TargetKeyboardId + flat Remaps object ─────
                        // Loaded for backward compatibility; will be migrated to new
                        // format on the first save via the editor.
                        string targetKb = root.TryGetProperty("TargetKeyboardId", out var tkProp)
                            ? (tkProp.GetString() ?? "") : "";
                        if (!string.IsNullOrEmpty(targetKb))
                        {
                            newMap[targetKb] = new Dictionary<string, string>(
                                StringComparer.OrdinalIgnoreCase);
                            foreach (var prop in remapsProp.EnumerateObject())
                                newMap[targetKb][prop.Name] = prop.Value.GetString() ?? "";
                        }
                    }
                }

                _remapsByKeyboard = newMap;

                // Rebuild the compiled lookup list so the hook callback can match
                // without any per-keypress string allocations.
                _compiledRules.Clear();
                foreach (var kvp in _remapsByKeyboard)
                    _compiledRules.Add((
                        kvp.Key.Trim().ToLower().Replace("\\\\", "\\"),
                        kvp.Key,
                        kvp.Value));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to load config:\n\n{ex.Message}",
                    "Keyboard Macro Engine — Config Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // Writes _remapsByKeyboard to config.jsonc in the new array format.
        // Called directly by ConfigEditorForm on every save/delete action.
        internal static void SaveRemapsToFile()
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"Remaps\": [");
            bool first = true;
            foreach (var kvKb in _remapsByKeyboard)
            {
                foreach (var kvRemap in kvKb.Value)
                {
                    if (!first) sb.AppendLine(",");
                    first = false;
                    sb.Append(
                        $"    {{ \"Keyboard\": \"{EscapeJson(kvKb.Key)}\", " +
                        $"\"Input\": \"{EscapeJson(kvRemap.Key)}\", " +
                        $"\"Output\": \"{EscapeJson(kvRemap.Value)}\" }}");
                }
            }
            if (!first) sb.AppendLine();
            sb.AppendLine("  ]");
            sb.Append("}");
            File.WriteAllText(_configFile, sb.ToString());
        }

        private static string EscapeJson(string s) =>
            s?.Replace("\\", "\\\\").Replace("\"", "\\\"") ?? "";

        private static string GetConfigTemplate() => "{\n  \"Remaps\": []\n}";

        // ── Hook callback ─────────────────────────────────────────────────────────
        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

                // Skip keystrokes injected by SendInput to prevent re-entrancy loops
                if ((hookStruct.flags & LLKHF_INJECTED) != 0)
                    return CallNextHookEx(_hookID, nCode, wParam, lParam);

                var    key       = (Keys)hookStruct.vkCode;
                string keyName   = key.ToString();
                string hexStr    = $"0x{hookStruct.vkCode:X2}";
                // Check shift state; GetKeyState reads hardware state directly,
                // not the message queue, so the timing doesn't matter here.
                bool   shiftHeld = (GetKeyState(VK_SHIFT) & 0x8000) != 0;

                // Timestamp is only needed for logging — skip the allocation entirely
                // in the common case where logging is off.
                string ts = _logMode != LogMode.None
                    ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
                    : null;

                // Concise log: one line per keypress from every connected keyboard
                if (_logMode == LogMode.Concise)
                    try { File.AppendAllText(_logFile,
                        $"[{ts}] {GetShortDeviceId(_lastActiveDeviceName)} | Key pressed: \"{(shiftHeld ? $"Shift+{keyName}" : keyName)}\"\n");
                    } catch { }

                // Match against pre-cleaned IDs — no string allocations in the hot path
                Dictionary<string, string> matchedRules    = null;
                string                     matchedKeyboard = null;
                foreach (var (cleanId, originalId, rules) in _compiledRules)
                {
                    if (!string.IsNullOrEmpty(cleanId) && _lastCleanActiveDeviceName.Contains(cleanId))
                    {
                        matchedRules    = rules;
                        matchedKeyboard = originalId;
                        break;
                    }
                }

                bool deviceMatches = matchedRules != null;

                // Verbose log: full trace
                if (_logMode == LogMode.Verbose)
                {
                    try
                    {
                        // charStr (lower-case key name) is only needed for the verbose trace;
                        // rule lookup uses OrdinalIgnoreCase dictionaries so ToLower is not needed there.
                        string charStr = keyName.ToLower();
                        File.AppendAllText(_logFile,
                            $"[{ts}] DEVICE: {_lastActiveDeviceName} | VK: {hexStr} ({keyName})\n");
                        var sbLog = new StringBuilder();
                        sbLog.AppendLine($"[{ts}] ---- HARDWARE COMPARISON TRACE ----");
                        sbLog.AppendLine($"\t-> Active HwID: \"{_lastCleanActiveDeviceName}\"");
                        sbLog.AppendLine($"\t-> Configured keyboards: {_remapsByKeyboard.Count}");
                        sbLog.AppendLine(
                            $"\t-> MATCH RESULT: {deviceMatches.ToString().ToUpper()}" +
                            (matchedKeyboard != null ? $" (matched: {matchedKeyboard})" : ""));
                        if (deviceMatches)
                        {
                            string shiftScan = shiftHeld ? $"Shift+{keyName}" : null;
                            sbLog.AppendLine(
                                "\t-> Scanning rules for: " +
                                (shiftScan != null ? $"'{shiftScan}', 'Shift+{hexStr}', " : "") +
                                $"'{keyName}', '{charStr}', '{hexStr}'");
                            bool found = (shiftScan != null && (
                                              matchedRules.ContainsKey(shiftScan) ||
                                              matchedRules.ContainsKey($"Shift+{hexStr}")))
                                      || matchedRules.ContainsKey(keyName)
                                      || matchedRules.ContainsKey(charStr)
                                      || matchedRules.ContainsKey(hexStr);
                            sbLog.AppendLine($"\t-> RULE MAP FOUND: {found.ToString().ToUpper()}");
                        }
                        sbLog.AppendLine("-------------------------------------------");
                        File.AppendAllText(_logFile, sbLog.ToString());
                    }
                    catch { }
                }

                if (deviceMatches)
                {
                    string seq   = null;
                    bool   found = false;

                    // If Shift is held, try Shift-prefixed rules first.
                    // This lets "Shift+D6" and "D6" coexist as independent remaps:
                    // pressing ^ fires the Shift rule; pressing 6 fires the plain rule.
                    if (shiftHeld)
                        found = matchedRules.TryGetValue($"Shift+{keyName}", out seq) ||
                                matchedRules.TryGetValue($"Shift+{hexStr}",  out seq);

                    // Fall back to unmodified key lookup (also the only path when Shift is up).
                    // Note: matchedRules uses OrdinalIgnoreCase, so a separate ToLower'd
                    // lookup of the same key name is redundant and has been removed.
                    if (!found)
                        found = matchedRules.TryGetValue(keyName, out seq) ||
                                matchedRules.TryGetValue(hexStr,   out seq);

                    if (found)
                    {
                        if (_logMode == LogMode.Verbose)
                            try { File.AppendAllText(_logFile,
                                $"[{ts}] INPUT: \"{(shiftHeld ? $"Shift+{keyName}" : keyName)}\" : OUTPUT: \"{seq}\"\n");
                            } catch { }

                        ExecuteMacroSequence(seq);
                        return (IntPtr)1; // Swallow the original keystroke
                    }
                }
            }
            return CallNextHookEx(_hookID, nCode, wParam, lParam);
        }

        // ── Key injection ─────────────────────────────────────────────────────────
        private static void ExecuteMacroSequence(string sequence)
        {
            var tokens = sequence.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            var inputs = new List<INPUT>();

            foreach (var token in tokens)
            {
                string t = token.Trim();
                if (t.Length == 0) continue;

                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        uint vk = Convert.ToUInt32(t, 16);
                        INPUT down = new INPUT { type = INPUT_KEYBOARD };
                        down.u.ki.wVk = (ushort)vk; down.u.ki.dwFlags = 0;
                        inputs.Add(down);
                        INPUT up = new INPUT { type = INPUT_KEYBOARD };
                        up.u.ki.wVk = (ushort)vk; up.u.ki.dwFlags = KEYEVENTF_KEYUP;
                        inputs.Add(up);
                        continue;
                    }
                    catch { }
                }

                foreach (char c in t)
                {
                    INPUT down = new INPUT { type = INPUT_KEYBOARD };
                    down.u.ki.wScan = c; down.u.ki.dwFlags = KEYEVENTF_UNICODE;
                    inputs.Add(down);
                    INPUT up = new INPUT { type = INPUT_KEYBOARD };
                    up.u.ki.wScan = c; up.u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
                    inputs.Add(up);
                }
            }

            if (inputs.Count > 0)
            {
                uint sent = SendInput((uint)inputs.Count, inputs.ToArray(),
                    Marshal.SizeOf(typeof(INPUT)));
                if (sent == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    try { File.AppendAllText(_logFile,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] SendInput FAILED — Win32 error: {err}\n");
                    } catch { }
                }
            }
        }
    }

    // ── Config editor form ────────────────────────────────────────────────────────
    // Replaces the old raw-JSON ConfigForm with a user-friendly DataGridView editor.
    // The hook is paused by OnEditConfig before this form is shown, so keystrokes
    // flow normally to the capture box without triggering any remaps.
    class ConfigEditorForm : Form
    {
        private DataGridView _grid;
        private TextBox      _captureBox;

        public ConfigEditorForm()
        {
            Text          = "Edit Remaps — Keyboard Macro Engine";
            Size          = new Size(780, 540);
            MinimumSize   = new Size(520, 380);
            StartPosition = FormStartPosition.CenterScreen;
            Font          = new Font("Segoe UI", 9f);

            // ── Top panel: instruction label + capture box ────────────────────────
            var topTLP = new TableLayoutPanel
            {
                Dock        = DockStyle.Top,
                Height      = 82,
                RowCount    = 2,
                ColumnCount = 1,
                Padding     = new Padding(10, 8, 10, 6),
            };
            topTLP.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            topTLP.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            topTLP.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            var hint = new Label
            {
                Text      = "Click in the box below and press a key to capture it. " +
                            "Type the desired output, then click ✓ to save.",
                Dock      = DockStyle.Fill,
                AutoSize  = false,
                TextAlign = ContentAlignment.MiddleLeft,
            };

            _captureBox = new TextBox
            {
                Dock            = DockStyle.Fill,
                ReadOnly        = true,
                BackColor       = SystemColors.Window,
                Font            = new Font("Segoe UI", 10f),
                PlaceholderText = "Click here and press a key to capture...",
            };
            _captureBox.KeyDown  += CaptureBox_KeyDown;
            _captureBox.KeyPress += (s, e) => { e.Handled = true; }; // prevent system sounds

            topTLP.Controls.Add(hint,        0, 0);
            topTLP.Controls.Add(_captureBox, 0, 1);

            // ── DataGridView ──────────────────────────────────────────────────────
            _grid = new DataGridView
            {
                Dock                  = DockStyle.Fill,
                AllowUserToAddRows    = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible     = false,
                SelectionMode         = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect           = false,
                AutoSizeColumnsMode   = DataGridViewAutoSizeColumnsMode.Fill,
                EditMode              = DataGridViewEditMode.EditOnKeystroke,
                Font                  = new Font("Segoe UI", 9f),
                BorderStyle           = BorderStyle.None,
                BackgroundColor       = SystemColors.Window,
            };

            var colKeyboard = new DataGridViewTextBoxColumn
            {
                Name = "Keyboard", HeaderText = "Keyboard",
                ReadOnly = true, FillWeight = 28,
            };
            var colInput = new DataGridViewTextBoxColumn
            {
                Name = "Input", HeaderText = "Key Input",
                ReadOnly = true, FillWeight = 20,
            };
            var colOutput = new DataGridViewTextBoxColumn
            {
                Name = "Output", HeaderText = "Mapped Output",
                ReadOnly = false, FillWeight = 38,
            };
            var colSave = new DataGridViewButtonColumn
            {
                Name = "Save", HeaderText = "",
                Text = "✓", UseColumnTextForButtonValue = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 38,
            };
            var colDelete = new DataGridViewButtonColumn
            {
                Name = "Delete", HeaderText = "",
                Text = "✕", UseColumnTextForButtonValue = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 38,
            };

            _grid.Columns.AddRange(new DataGridViewColumn[]
                { colKeyboard, colInput, colOutput, colSave, colDelete });
            _grid.CellContentClick += Grid_CellContentClick;
            _grid.CellMouseDown   += Grid_CellMouseDown;
            _grid.CellEndEdit     += Grid_CellEndEdit;

            PopulateGrid();

            // ── Bottom bar ────────────────────────────────────────────────────────
            var closeBtn = new Button { Text = "Close", Width = 88, Height = 28 };
            closeBtn.Click += (s, e) => Close();

            var bar = new FlowLayoutPanel
            {
                Dock          = DockStyle.Bottom,
                Height        = 44,
                FlowDirection = FlowDirection.RightToLeft,
                Padding       = new Padding(6, 6, 6, 6),
            };
            bar.Controls.Add(closeBtn);

            // Docking order: Fill added first, then Bottom, then Top
            Controls.AddRange(new Control[] { _grid, bar, topTLP });
            CancelButton = closeBtn;
        }

        // Populates the grid from the current in-memory remap table
        private void PopulateGrid()
        {
            _grid.Rows.Clear();
            foreach (var kvKb in Program._remapsByKeyboard)
                foreach (var kvRemap in kvKb.Value)
                    _grid.Rows.Add(kvKb.Key, kvRemap.Key, kvRemap.Value);
        }

        // Called when the user presses a key while the capture box has focus.
        // Identifies the device via Raw Input (_lastActiveDeviceName), then either
        // highlights the existing row for that keyboard+key or inserts a new one.
        private void CaptureBox_KeyDown(object sender, KeyEventArgs e)
        {
            e.SuppressKeyPress = true; // prevent typing into the box
            e.Handled          = true;

            // Skip modifier-only keypresses so that Shift+key (e.g. ^ = Shift+6)
            // captures the base key (D6) rather than Shift itself.
            switch (e.KeyCode)
            {
                case Keys.ShiftKey:   case Keys.LShiftKey:   case Keys.RShiftKey:
                case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey:
                case Keys.Menu:       case Keys.LMenu:       case Keys.RMenu:
                case Keys.LWin:       case Keys.RWin:
                    return;
            }

            // Small pause so Raw Input has time to update _lastActiveDeviceName
            System.Threading.Thread.Sleep(5);

            string keyName    = e.KeyCode.ToString();
            bool   shiftHeld  = (Control.ModifierKeys & Keys.Shift) != 0;
            string captureKey = shiftHeld ? $"Shift+{keyName}" : keyName;
            string keyboard   = Program.GetShortDeviceIdInternal(Program._lastActiveDeviceName);

            _captureBox.Text = $"[{keyboard}]  {captureKey}";

            // Search for an existing row matching this keyboard + key
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                var    row    = _grid.Rows[i];
                string rowKb  = row.Cells["Keyboard"].Value?.ToString() ?? "";
                string rowKey = row.Cells["Input"].Value?.ToString()    ?? "";

                if (string.Equals(rowKb,  keyboard,   StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(rowKey, captureKey, StringComparison.OrdinalIgnoreCase))
                {
                    // Highlight the existing row and open the Output cell for editing
                    _grid.ClearSelection();
                    row.Selected = true;
                    _grid.FirstDisplayedScrollingRowIndex = i;
                    _grid.CurrentCell = row.Cells["Output"];
                    _grid.BeginEdit(true);
                    return;
                }
            }

            // Not found — insert a new row at the top with an empty Output
            _grid.Rows.Insert(0, keyboard, captureKey, "");
            _grid.ClearSelection();
            _grid.Rows[0].Selected = true;
            _grid.CurrentCell      = _grid.Rows[0].Cells["Output"];
            _grid.BeginEdit(true);
        }

        // Handles clicks on the ✓ (Save) and ✕ (Delete) button columns
        // Right-click on the Key Input column → show a "Manually Edit" context menu
        // that makes that cell temporarily editable, for cases where the capture box
        // can't easily reach the key (e.g. shifted symbols like ^ or @).
        private void Grid_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_grid.Columns[e.ColumnIndex].Name != "Input") return;

            // Select the row so the user sees which entry the menu applies to
            _grid.ClearSelection();
            _grid.Rows[e.RowIndex].Selected = true;
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells["Input"];

            int targetRow = e.RowIndex;
            var editItem  = new ToolStripMenuItem("Manually Edit");
            editItem.Click += (s, ev) =>
            {
                if (targetRow >= _grid.Rows.Count) return;
                _grid.Rows[targetRow].Cells["Input"].ReadOnly = false;
                _grid.CurrentCell = _grid.Rows[targetRow].Cells["Input"];
                _grid.BeginEdit(true);
            };

            var menu = new ContextMenuStrip();
            menu.Closed += (ms, me) => menu.Dispose();
            menu.Items.Add(editItem);
            menu.Show(Cursor.Position);
        }

        // Reset the Input cell back to read-only once the user finishes editing it
        private void Grid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "Input")
                _grid.Rows[e.RowIndex].Cells["Input"].ReadOnly = true;
        }

        private void Grid_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            int saveIdx   = _grid.Columns["Save"].Index;
            int deleteIdx = _grid.Columns["Delete"].Index;

            if (e.ColumnIndex == saveIdx)
            {
                _grid.EndEdit(); // commit any in-progress cell edit

                var    row      = _grid.Rows[e.RowIndex];
                string keyboard = row.Cells["Keyboard"].Value?.ToString() ?? "";
                string input    = row.Cells["Input"].Value?.ToString()    ?? "";
                string output   = row.Cells["Output"].Value?.ToString()   ?? "";

                if (string.IsNullOrWhiteSpace(keyboard) || string.IsNullOrWhiteSpace(input))
                    return;

                // Translate plain text → token sequence, leave 0x codes and sequences as-is
                string translated             = TranslateOutput(output);
                row.Cells["Output"].Value     = translated;

                if (!Program._remapsByKeyboard.ContainsKey(keyboard))
                    Program._remapsByKeyboard[keyboard] =
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Program._remapsByKeyboard[keyboard][input] = translated;

                try
                {
                    Program.SaveRemapsToFile();
                    _grid.ClearSelection();
                    row.Selected = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Save failed:\n{ex.Message}", "Error",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            else if (e.ColumnIndex == deleteIdx)
            {
                _grid.EndEdit();

                var    row      = _grid.Rows[e.RowIndex];
                string keyboard = row.Cells["Keyboard"].Value?.ToString() ?? "";
                string input    = row.Cells["Input"].Value?.ToString()    ?? "";

                if (Program._remapsByKeyboard.TryGetValue(keyboard, out var dict))
                {
                    dict.Remove(input);
                    if (dict.Count == 0)
                        Program._remapsByKeyboard.Remove(keyboard);
                }

                try { Program.SaveRemapsToFile(); } catch { }
                _grid.Rows.RemoveAt(e.RowIndex);
            }
        }

        // Translates a user-typed output string into the token sequence format:
        //   "Hello"  →  "H + e + l + l + o"
        //   "Hi you" →  "H + i + 0x20 + y + o + u"
        //   "0x25"   →  "0x25"         (already a VK hex code — left as-is)
        //   "H + i"  →  "H + i"        (already a sequence — left as-is)
        private static string TranslateOutput(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string trimmed = text.Trim();

            // Already a token sequence (contains " + ") — leave as-is
            if (trimmed.Contains(" + ")) return trimmed;

            // Already a bare hex VK code — leave as-is
            if (Regex.IsMatch(trimmed, @"^0x[0-9a-fA-F]+$", RegexOptions.IgnoreCase))
                return trimmed;

            // Plain text: expand character by character
            var tokens = new List<string>();
            foreach (char c in trimmed)
                tokens.Add(c == ' ' ? "0x20" : c.ToString());

            return string.Join(" + ", tokens);
        }
    }

    // ── Log viewer form ───────────────────────────────────────────────────────────
    class LogForm : Form
    {
        private readonly string      _path;
        private readonly RichTextBox _viewer;

        public LogForm(string path)
        {
            _path = path;
            Text          = "Activity Log — Keyboard Macro Engine";
            Size          = new Size(920, 560);
            MinimumSize   = new Size(520, 320);
            StartPosition = FormStartPosition.CenterScreen;
            Font          = new Font("Segoe UI", 9f);

            _viewer = new RichTextBox
            {
                Dock       = DockStyle.Fill,
                Font       = new Font("Consolas", 9f),
                ReadOnly   = true,
                WordWrap   = false,
                ScrollBars = RichTextBoxScrollBars.Both,
                BackColor  = Color.FromArgb(28, 28, 28),
                ForeColor  = Color.FromArgb(220, 220, 220),
            };

            var refreshBtn = new Button { Text = "Refresh", Width = 88, Height = 28 };
            var clearBtn   = new Button { Text = "Clear",   Width = 88, Height = 28 };
            var closeBtn   = new Button { Text = "Close",   Width = 88, Height = 28 };

            refreshBtn.Click += (s, e) => LoadLog();
            clearBtn.Click   += (s, e) => { try { File.WriteAllText(_path, string.Empty); } catch { } LoadLog(); };
            closeBtn.Click   += (s, e) => Close();

            var bar = new FlowLayoutPanel
            {
                Dock          = DockStyle.Bottom,
                Height        = 44,
                FlowDirection = FlowDirection.RightToLeft,
                Padding       = new Padding(6, 6, 6, 6),
            };
            bar.Controls.AddRange(new Control[] { closeBtn, clearBtn, refreshBtn });

            Controls.AddRange(new Control[] { _viewer, bar });
            CancelButton = closeBtn;

            LoadLog();
        }

        private void LoadLog()
        {
            try
            {
                string content = File.ReadAllText(_path);
                _viewer.Text = string.IsNullOrWhiteSpace(content) ? "(Log is empty)" : content;
            }
            catch
            {
                _viewer.Text = "(Log file not found — start with --concise or --verbose to begin logging)";
            }

            _viewer.SelectionStart = _viewer.Text.Length;
            _viewer.ScrollToCaret();
        }
    }
}
