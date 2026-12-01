// Cadence — hands-free SolidWorks. Say "solid <command>" and it fires the shortcut.
// Offline: Windows desktop speech engine (System.Speech / SAPI). No installs.
// Build: build.bat (csc from .NET Framework 4 => C# 5: no $"" strings, no ?.)
//
// commands.txt maps phrases to actions (see the header of that file).
// User copy lives in %APPDATA%\Cadence\commands.txt, seeded from the one next to the exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Cadence")]
[assembly: AssemblyProduct("Cadence")]
[assembly: AssemblyDescription("Voice commands for SolidWorks")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Cadence
{
    static class Program
    {
        public const string Name = "Cadence";

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--make-icon") { Art.WriteIco(args[1]); return 0; }
            if (args.Length >= 1 && args[0] == "--test") { return SelfTest.Run(); }
            bool created;
            using (Mutex m = new Mutex(true, "Cadence_single_instance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("Cadence is already running — look for it in the system tray.", Name);
                    return 0;
                }
                try { W.SetProcessDPIAware(); } catch { }   // crisp on 4K / scaled displays
                Application.EnableVisualStyles();
                Application.Run(new Overlay());
            }
            return 0;
        }

        public static string ExeDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string CommandsPath
        {
            get
            {
                string user = Path.Combine(DataDir, "commands.txt");
                string def = Path.Combine(ExeDir, "commands.txt");
                if (!File.Exists(user) && File.Exists(def)) File.Copy(def, user);
                return user;
            }
        }

        public static void Log(string s)
        {
            try
            {
                string f = Path.Combine(DataDir, "cadence.log");
                if (File.Exists(f) && new FileInfo(f).Length > 2000000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + Environment.NewLine);
            }
            catch { }
        }
    }

    // ─── Artwork (tray, window and .exe icon) ──────────────────────────────
    static class Art
    {
        public static readonly Color Accent = Color.FromArgb(56, 132, 255);

        public static Bitmap Logo(int size, Color bars)
        {
            Bitmap b = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float r = size * 0.22f;
                using (GraphicsPath p = Rounded(new RectangleF(0, 0, size, size), r))
                using (Brush bg = new SolidBrush(Color.FromArgb(30, 33, 40)))
                    g.FillPath(bg, p);
                // five "sound" bars
                float[] h = { 0.30f, 0.55f, 0.80f, 0.55f, 0.30f };
                float slot = size * 0.72f / 5f, w = slot * 0.62f, x0 = size * 0.14f + (slot - w) / 2f;
                using (Brush br = new SolidBrush(bars))
                    for (int i = 0; i < 5; i++)
                    {
                        float hh = size * h[i];
                        using (GraphicsPath bp = Rounded(new RectangleF(x0 + i * slot, (size - hh) / 2f, w, hh), w / 2f))
                            g.FillPath(br, bp);
                    }
            }
            return b;
        }

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Icon TrayIcon(Color bars)
        {
            int px = SystemInformation.SmallIconSize.Width;   // DPI-aware tray size
            using (Bitmap b = Logo(px, bars)) return Icon.FromHandle(b.GetHicon());
        }

        // Multi-size .ico with PNG entries (Vista+).
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 256 };
            List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
                using (Bitmap b = Logo(s, Accent))
                using (MemoryStream ms = new MemoryStream()) { b.Save(ms, System.Drawing.Imaging.ImageFormat.Png); pngs.Add(ms.ToArray()); }
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) w.Write(p);
            }
        }
    }

    // ─── Self test: TTS each phrase -> recognizer, report misses ──────────
    static class SelfTest
    {
        public static int Run()
        {
            string path = File.Exists(Path.Combine(Program.ExeDir, "commands.txt")) ? Path.Combine(Program.ExeDir, "commands.txt") : Program.CommandsPath;
            Config cfg = Config.Load(path);
            StringBuilder rep = new StringBuilder();
            foreach (string e in cfg.Errors) rep.AppendLine("CONFIG " + e);
            int ok = 0, bad = 0;
            using (SpeechRecognitionEngine eng = new SpeechRecognitionEngine(new CultureInfo("en-US")))
            using (System.Speech.Synthesis.SpeechSynthesizer tts = new System.Speech.Synthesis.SpeechSynthesizer())
            {
                Grammars.Load(eng, cfg);
                List<string> said = new List<string>();
                foreach (string p in cfg.Phrases.Keys) said.Add(cfg.Prefix + " " + p);
                foreach (string p in cfg.Phrases.Keys) if (cfg.Phrases[p].Global) said.Add(p);   // global: no prefix
                said.Add(cfg.Prefix + " value two point five");
                said.Add("extrude cut");                                                          // no prefix: must NOT fire
                foreach (string s in said)
                {
                    MemoryStream ms = new MemoryStream();
                    tts.SetOutputToWaveStream(ms);
                    tts.Speak(s);
                    ms.Position = 0;
                    eng.SetInputToWaveStream(ms);
                    RecognitionResult r = eng.Recognize();
                    string got = r == null ? "(nothing)" : r.Text.ToLowerInvariant();
                    bool good;
                    if (s == "extrude cut") good = r == null || r.Confidence < cfg.Threshold;
                    else
                    {
                        Hit want = Grammars.Resolve(cfg, s), have = r == null ? null : Grammars.Resolve(cfg, got);
                        good = have != null && want != null && have.Action == want.Action && have.Number == want.Number && r.Confidence >= cfg.Threshold;
                    }
                    if (good) ok++; else bad++;
                    rep.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} {1,-40} -> {2,-40} conf {3:0.00}",
                        good ? "ok  " : "MISS", s, got, r == null ? 0 : r.Confidence));
                }
            }
            rep.Insert(0, "ok " + ok + "  miss " + bad + Environment.NewLine);
            File.WriteAllText(Path.Combine(Program.ExeDir, "selftest.txt"), rep.ToString());
            return bad == 0 && cfg.Errors.Count == 0 ? 0 : 1;
        }
    }

    // ─── Win32 ─────────────────────────────────────────────────────────────
    static class W
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public INPUTUNION u; }

        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        public const uint KEYUP = 0x2, EXTENDED = 0x1, WM_COMMAND = 0x111;

        static bool IsExtended(ushort vk)
        {
            switch (vk)
            {
                case 0x21: case 0x22: case 0x23: case 0x24: case 0x25: case 0x26: case 0x27: case 0x28:
                case 0x2D: case 0x2E: case 0x5B: case 0x5C: case 0xA3: case 0xA5: return true;
            }
            return false;
        }

        public static INPUT Key(ushort vk, bool up)
        {
            INPUT i = new INPUT();
            i.type = 1;
            i.u.ki.wVk = vk;
            i.u.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            i.u.ki.dwFlags = (up ? KEYUP : 0) | (IsExtended(vk) ? EXTENDED : 0);
            return i;
        }

        public static void Send(List<INPUT> list)
        {
            if (list.Count == 0) return;
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        public static uint ForegroundPid()
        {
            IntPtr fg = GetForegroundWindow();
            uint pid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out pid);
            return pid;
        }

        // The SolidWorks frame is the visible top-level window titled "SOLIDWORKS…".
        // (Process.MainWindowHandle points at a hidden helper window — WM_COMMAND there does nothing.)
        public static IntPtr FindFrame(uint pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != pid || !IsWindowVisible(h)) return true;
                StringBuilder sb = new StringBuilder(256);
                GetWindowText(h, sb, 256);
                if (sb.ToString().StartsWith("SOLIDWORKS", StringComparison.OrdinalIgnoreCase)) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }

    // ─── Actions / config ──────────────────────────────────────────────────
    class Combo { public List<ushort> Mods = new List<ushort>(); public ushort Key; }

    class Action
    {
        public string Raw;
        public List<Combo> Combos = new List<Combo>();
        public int Cmd = -1;
        public string Builtin;   // hold / release / sleep / wake / reload
        public string Arg;
        public bool Global;      // works in any program, prefix optional
    }

    static class KeyNames
    {
        static readonly Dictionary<string, ushort> Map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        static KeyNames()
        {
            for (char c = 'a'; c <= 'z'; c++) Map[c.ToString()] = (ushort)char.ToUpper(c);
            for (char c = '0'; c <= '9'; c++) Map[c.ToString()] = (ushort)c;
            for (int f = 1; f <= 12; f++) Map["f" + f] = (ushort)(0x6F + f);
            Map["ctrl"] = 0x11; Map["control"] = 0x11; Map["shift"] = 0x10; Map["alt"] = 0x12;
            Map["win"] = 0x5B; Map["super"] = 0x5B; Map["windows"] = 0x5B;
            Map["esc"] = 0x1B; Map["escape"] = 0x1B; Map["enter"] = 0x0D; Map["return"] = 0x0D;
            Map["tab"] = 0x09; Map["space"] = 0x20; Map["delete"] = 0x2E; Map["del"] = 0x2E;
            Map["backspace"] = 0x08; Map["up"] = 0x26; Map["down"] = 0x28; Map["left"] = 0x25; Map["right"] = 0x27;
            Map["home"] = 0x24; Map["end"] = 0x23; Map["pgup"] = 0x21; Map["pgdn"] = 0x22; Map["insert"] = 0x2D;
            Map["period"] = 0xBE; Map["minus"] = 0xBD;
        }
        public static bool TryGet(string s, out ushort vk) { return Map.TryGetValue(s.Trim(), out vk); }
        public static bool IsMod(ushort vk) { return vk == 0x11 || vk == 0x10 || vk == 0x12 || vk == 0x5B; }
        public static string Name(ushort vk) { return vk == 0x11 ? "CTRL" : vk == 0x10 ? "SHIFT" : vk == 0x12 ? "ALT" : "WIN"; }
    }

    class Config
    {
        public string Prefix = "solid";
        public float Threshold = 0.55f;
        public bool Beep = false;
        public bool OnlySolidWorks = true;
        public Dictionary<string, Action> Phrases = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        public List<string> Errors = new List<string>();

        static bool Truthy(string v) { v = v.ToLowerInvariant(); return v == "on" || v == "1" || v == "true" || v == "yes"; }

        public static Config Load(string path)
        {
            Config c = new Config();
            int n = 0;
            foreach (string line0 in File.ReadAllLines(path))
            {
                n++;
                string line = line0.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("!"))
                {
                    string[] kv = line.Substring(1).Split(new char[] { ' ', '=' }, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (kv.Length < 2) continue;
                    string k = kv[0].ToLowerInvariant(), v = kv[1].Trim().TrimStart('=').Trim();
                    if (k == "prefix") c.Prefix = v.ToLowerInvariant();
                    else if (k == "threshold") float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out c.Threshold);
                    else if (k == "beep") c.Beep = Truthy(v);
                    else if (k == "only_solidworks") c.OnlySolidWorks = Truthy(v);
                    else c.Errors.Add("line " + n + ": unknown setting '" + k + "'");
                    continue;
                }
                bool global = false;
                if (line.StartsWith("*")) { global = true; line = line.Substring(1).Trim(); }
                int bar = line.LastIndexOf('|');
                if (bar < 0) { c.Errors.Add("line " + n + ": no '|'"); continue; }
                string err;
                Action a = Parse(line.Substring(bar + 1), out err);
                if (a == null) { c.Errors.Add("line " + n + ": " + err); continue; }
                a.Global = global;
                foreach (string ph in line.Substring(0, bar).Split(','))
                {
                    string p = ph.Trim().ToLowerInvariant();
                    if (p.Length == 0) continue;
                    if (p.StartsWith("type ") || p.StartsWith("value ")) { c.Errors.Add("line " + n + ": 'type'/'value' are reserved for numbers"); continue; }
                    if (c.Phrases.ContainsKey(p)) c.Errors.Add("line " + n + ": '" + p + "' already used");
                    c.Phrases[p] = a;
                }
            }
            return c;
        }

        static Action Parse(string raw, out string err)
        {
            err = null;
            Action a = new Action();
            a.Raw = raw.Trim();
            string s = a.Raw;
            if (s.StartsWith("@"))
            {
                string[] p = s.Substring(1).Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) { err = "empty @"; return null; }
                a.Builtin = p[0].ToLowerInvariant();
                a.Arg = p.Length > 1 ? p[1].Trim() : "";
                switch (a.Builtin)
                {
                    case "sleep": case "wake": case "reload": case "release": return a;
                    case "hold":
                        ushort vk;
                        if (!KeyNames.TryGet(a.Arg, out vk) || !KeyNames.IsMod(vk)) { err = "@hold needs ctrl, shift or alt"; return null; }
                        return a;
                }
                err = "unknown @" + a.Builtin; return null;
            }
            if (s.StartsWith("cmd:", StringComparison.OrdinalIgnoreCase))
            {
                int id;
                if (!int.TryParse(s.Substring(4).Trim(), out id)) { err = "bad cmd id"; return null; }
                a.Cmd = id;
                return a;
            }
            foreach (string part in s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Combo c = new Combo();
                string[] keys = part.Split('+');
                for (int i = 0; i < keys.Length; i++)
                {
                    ushort vk;
                    if (!KeyNames.TryGet(keys[i], out vk)) { err = "unknown key '" + keys[i] + "'"; return null; }
                    if (i < keys.Length - 1) c.Mods.Add(vk); else c.Key = vk;
                }
                a.Combos.Add(c);
            }
            if (a.Combos.Count == 0) { err = "empty action"; return null; }
            return a;
        }
    }

    // ─── Grammar + result resolution (shared by app and self-test) ─────────
    class Hit { public Action Action; public string Number; public bool Enter; public string Phrase; }

    static class Grammars
    {
        public static readonly Dictionary<string, string> Digit = new Dictionary<string, string>();
        static Grammars()
        {
            string[] w = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };
            for (int i = 0; i < 10; i++) Digit[w[i]] = i.ToString();
            Digit["oh"] = "0"; Digit["point"] = "."; Digit["dot"] = "."; Digit["minus"] = "-"; Digit["negative"] = "-";
        }

        public static void Load(SpeechRecognitionEngine eng, Config cfg)
        {
            Choices cmds = new Choices(), glob = new Choices();
            int nCmd = 0, nGlob = 0;
            foreach (KeyValuePair<string, Action> kv in cfg.Phrases)
            {
                if (kv.Value.Global) { glob.Add(kv.Key); nGlob++; } else { cmds.Add(kv.Key); nCmd++; }
            }
            if (nCmd > 0)
            {
                GrammarBuilder gb = new GrammarBuilder(cfg.Prefix); gb.Append(cmds);
                eng.LoadGrammar(new Grammar(gb));
            }
            if (nGlob > 0)
            {
                GrammarBuilder gg = new GrammarBuilder();
                gg.Append(new GrammarBuilder(cfg.Prefix), 0, 1);   // prefix optional
                gg.Append(glob);
                eng.LoadGrammar(new Grammar(gg));
            }
            GrammarBuilder nb = new GrammarBuilder(cfg.Prefix);
            nb.Append(new Choices("type", "value"));
            nb.Append(new GrammarBuilder(new Choices(new List<string>(Digit.Keys).ToArray())), 1, 12);
            eng.LoadGrammar(new Grammar(nb));
        }

        public static Hit Resolve(Config cfg, string text)
        {
            text = text.ToLowerInvariant().Trim();
            string rest = text.StartsWith(cfg.Prefix + " ") ? text.Substring(cfg.Prefix.Length + 1) : text;
            bool hadPrefix = rest != text;
            Hit h = new Hit(); h.Phrase = rest;
            if (hadPrefix && (rest.StartsWith("type ") || rest.StartsWith("value ")))
            {
                StringBuilder sb = new StringBuilder();
                string[] w = rest.Split(' ');
                for (int i = 1; i < w.Length; i++) { string d; if (Digit.TryGetValue(w[i], out d)) sb.Append(d); }
                h.Number = sb.ToString(); h.Enter = rest.StartsWith("value ");
                return h;
            }
            Action a;
            if (!cfg.Phrases.TryGetValue(rest, out a)) return null;
            if (!hadPrefix && !a.Global) return null;
            h.Action = a;
            return h;
        }
    }

    // ─── Overlay window + tray ─────────────────────────────────────────────
    class Overlay : Form
    {
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        SpeechRecognitionEngine eng;
        Config cfg;
        bool on = true, micOk = false, overlayVisible = true;
        string status = "starting…", last = "";
        Color flash = Color.Empty;
        DateTime flashUntil = DateTime.MinValue;
        ushort heldMod = 0;
        Point dragStart; bool dragging, dragMoved;
        System.Windows.Forms.Timer tick;
        ContextMenuStrip menu;
        NotifyIcon tray;
        Icon iconOn, iconOff;
        ToolStripMenuItem miOnOff, miOverlay, miStartup;
        float scale = 1f;
        int S(float v) { return (int)Math.Round(v * scale); }

        public Overlay()
        {
            Text = Program.Name;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            using (Graphics sg = Graphics.FromHwnd(IntPtr.Zero)) scale = sg.DpiX / 96f;
            Size = new Size(S(240), S(58));
            BackColor = Color.FromArgb(28, 30, 34);
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            LoadState();

            iconOn = Art.TrayIcon(Art.Accent);
            iconOff = Art.TrayIcon(Color.FromArgb(120, 120, 120));

            menu = new ContextMenuStrip();
            miOnOff = new ToolStripMenuItem("Listening", null, delegate { Toggle(); });
            miOverlay = new ToolStripMenuItem("Show overlay", null, delegate { SetOverlay(!overlayVisible); });
            miStartup = new ToolStripMenuItem("Start with Windows", null, delegate { SetStartup(!StartupEnabled()); });
            menu.Items.Add(miOnOff);
            menu.Items.Add(miOverlay);
            menu.Items.Add("-");
            menu.Items.Add("Edit commands…", null, delegate { Process.Start("notepad.exe", "\"" + Program.CommandsPath + "\""); });
            menu.Items.Add("Reload commands", null, delegate { Reload(); });
            menu.Items.Add("Restore default commands", null, delegate { RestoreDefaults(); });
            menu.Items.Add("Open log", null, delegate { Process.Start("notepad.exe", "\"" + Path.Combine(Program.DataDir, "cadence.log") + "\""); });
            menu.Items.Add("Speech / microphone settings…", null, delegate { try { Process.Start("ms-settings:sound"); } catch { } });
            menu.Items.Add("-");
            menu.Items.Add(miStartup);
            menu.Items.Add("Exit Cadence", null, delegate { Close(); });
            menu.Opening += delegate { SyncMenu(); };

            tray = new NotifyIcon();
            tray.Icon = iconOn;
            tray.Text = Program.Name;
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Toggle(); };
            tray.MouseDoubleClick += delegate { SetOverlay(true); };

            tick = new System.Windows.Forms.Timer();
            tick.Interval = 100;
            tick.Tick += delegate { if (flash != Color.Empty && DateTime.Now > flashUntil) { flash = Color.Empty; Invalidate(); } };
            tick.Start();

            Load += delegate { Reload(); if (!overlayVisible) BeginInvoke((MethodInvoker)delegate { Hide(); }); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST; return p; }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        // ── speech ──
        void Reload()
        {
            try { cfg = Config.Load(Program.CommandsPath); }
            catch (Exception ex) { status = "commands.txt: " + ex.Message; micOk = false; Invalidate(); return; }
            foreach (string e in cfg.Errors) Program.Log("config " + e);
            try
            {
                if (eng != null) { eng.RecognizeAsyncCancel(); eng.Dispose(); eng = null; }
                eng = new SpeechRecognitionEngine(new CultureInfo("en-US"));
                Grammars.Load(eng, cfg);
                eng.EndSilenceTimeout = TimeSpan.FromMilliseconds(150);
                eng.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(350);
                eng.SpeechRecognized += delegate (object s, SpeechRecognizedEventArgs e)
                {
                    RecognitionResult r = e.Result;   // worker thread -> UI thread
                    BeginInvoke((MethodInvoker)delegate { OnHeard(r); });
                };
                eng.SetInputToDefaultAudioDevice();
                eng.RecognizeAsync(RecognizeMode.Multiple);
                micOk = true;
                status = cfg.Phrases.Count + " commands loaded" + (cfg.Errors.Count > 0 ? "  (" + cfg.Errors.Count + " errors — see log)" : "");
                Program.Log("loaded " + cfg.Phrases.Count + " phrases, prefix '" + cfg.Prefix + "'");
            }
            catch (Exception ex)
            {
                micOk = false;
                status = "no microphone / speech error";
                Program.Log("speech init failed: " + ex);
            }
            UpdateTray();
            Invalidate();
        }

        void OnHeard(RecognitionResult r)
        {
            string text = r.Text.ToLowerInvariant();
            Hit h = Grammars.Resolve(cfg, text);
            if (h == null) return;
            float conf = r.Confidence;
            string tag = string.Format(CultureInfo.InvariantCulture, "{0:0.00} '{1}'", conf, text);
            if (conf < cfg.Threshold) { Program.Log("low  " + tag); last = "? " + h.Phrase; Flash(Color.FromArgb(90, 80, 30)); return; }

            bool isWake = h.Action != null && h.Action.Builtin == "wake";
            if (!on && !isWake) { Program.Log("off  " + tag); return; }

            bool control = h.Action != null && h.Action.Builtin != null && h.Action.Builtin != "hold";
            bool global = h.Action != null && h.Action.Global;
            if (cfg.OnlySolidWorks && !control && !global && !SolidWorksInFront())
            {
                last = h.Phrase + "  (SolidWorks not in front)"; Flash(Color.FromArgb(90, 80, 30));
                Program.Log("skip " + tag + " SW not foreground"); return;
            }

            Program.Log("ok   " + tag);
            try
            {
                if (h.Number != null) { TypeText(h.Number, h.Enter); last = (h.Enter ? "value " : "type ") + h.Number; }
                else { Run(h.Action); last = h.Phrase; }
                Flash(Color.FromArgb(30, 110, 60));
                if (cfg.Beep) System.Media.SystemSounds.Asterisk.Play();
            }
            catch (Exception ex) { last = "error: " + ex.Message; Program.Log("run failed: " + ex); Flash(Color.FromArgb(130, 40, 40)); }
        }

        void Run(Action a)
        {
            if (a.Builtin != null)
            {
                switch (a.Builtin)
                {
                    case "sleep": SetOn(false); break;
                    case "wake": SetOn(true); break;
                    case "reload": BeginInvoke((MethodInvoker)delegate { Reload(); }); break;
                    case "release": ReleaseHeld(); break;
                    case "hold":
                        ushort vk; KeyNames.TryGet(a.Arg, out vk);
                        ReleaseHeld();
                        W.Send(new List<W.INPUT> { W.Key(vk, false) });
                        heldMod = vk;
                        break;
                }
                Invalidate();
                return;
            }
            if (a.Cmd >= 0)
            {
                IntPtr frame = SolidWorksFrame();
                if (frame == IntPtr.Zero) throw new Exception("SolidWorks window not found");
                W.PostMessage(frame, W.WM_COMMAND, (IntPtr)a.Cmd, IntPtr.Zero);
                return;
            }
            List<W.INPUT> list = new List<W.INPUT>();
            if (heldMod != 0) list.Add(W.Key(heldMod, true));   // a held ctrl would change the shortcut
            foreach (Combo c in a.Combos)
            {
                foreach (ushort m in c.Mods) list.Add(W.Key(m, false));
                list.Add(W.Key(c.Key, false));
                list.Add(W.Key(c.Key, true));
                for (int i = c.Mods.Count - 1; i >= 0; i--) list.Add(W.Key(c.Mods[i], true));
            }
            if (heldMod != 0) list.Add(W.Key(heldMod, false));
            W.Send(list);
        }

        void TypeText(string s, bool enter)
        {
            List<W.INPUT> list = new List<W.INPUT>();
            if (heldMod != 0) list.Add(W.Key(heldMod, true));
            foreach (char ch in s)
            {
                ushort vk = ch == '.' ? (ushort)0xBE : ch == '-' ? (ushort)0xBD : (ushort)ch;
                list.Add(W.Key(vk, false)); list.Add(W.Key(vk, true));
            }
            if (enter) { list.Add(W.Key(0x0D, false)); list.Add(W.Key(0x0D, true)); }
            if (heldMod != 0) list.Add(W.Key(heldMod, false));
            W.Send(list);
        }

        void ReleaseHeld()
        {
            if (heldMod != 0) { W.Send(new List<W.INPUT> { W.Key(heldMod, true) }); heldMod = 0; Invalidate(); }
        }

        static bool IsSolidWorks(uint pid)
        {
            if (pid == 0) return false;
            try { return Process.GetProcessById((int)pid).ProcessName.Equals("SLDWORKS", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
        static bool SolidWorksInFront() { return IsSolidWorks(W.ForegroundPid()); }

        static IntPtr SolidWorksFrame()
        {
            uint fg = W.ForegroundPid();
            if (IsSolidWorks(fg)) { IntPtr f = W.FindFrame(fg); if (f != IntPtr.Zero) return f; }
            foreach (Process p in Process.GetProcessesByName("SLDWORKS"))
            {
                IntPtr f = W.FindFrame((uint)p.Id);
                if (f != IntPtr.Zero) return f;
            }
            return IntPtr.Zero;
        }

        // ── state ──
        void SetOn(bool v) { on = v; if (!on) ReleaseHeld(); Program.Log(on ? "ON" : "OFF"); UpdateTray(); Invalidate(); }
        void Toggle() { SetOn(!on); }

        void SetOverlay(bool v)
        {
            overlayVisible = v;
            if (v) Show(); else Hide();
            SaveState();
        }

        void UpdateTray()
        {
            if (tray == null) return;
            tray.Icon = on && micOk ? iconOn : iconOff;
            string t = Program.Name + " — " + (!micOk ? "no microphone" : on ? "listening" : "off");
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        void SyncMenu()
        {
            miOnOff.Checked = on;
            miOverlay.Checked = overlayVisible;
            miStartup.Checked = StartupEnabled();
        }

        bool StartupEnabled()
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(Program.Name) != null;
        }
        void SetStartup(bool v)
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (v) k.SetValue(Program.Name, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(Program.Name, false);
            }
        }

        void RestoreDefaults()
        {
            string def = Path.Combine(Program.ExeDir, "commands.txt"), user = Path.Combine(Program.DataDir, "commands.txt");
            if (!File.Exists(def)) { MessageBox.Show("No default commands.txt next to Cadence.exe.", Program.Name); return; }
            if (MessageBox.Show("Replace your commands with the defaults?\nYour current file is kept as commands.bak.txt.", Program.Name, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            if (File.Exists(user)) File.Copy(user, Path.Combine(Program.DataDir, "commands.bak.txt"), true);
            File.Copy(def, user, true);
            Reload();
        }

        void Flash(Color c) { flash = c; flashUntil = DateTime.Now.AddMilliseconds(350); Invalidate(); }

        // ── painting / mouse ──
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(flash != Color.Empty ? flash : BackColor);
            Color dot = !micOk ? Color.FromArgb(200, 60, 60) : on ? Color.FromArgb(60, 200, 110) : Color.FromArgb(120, 120, 120);
            using (Brush b = new SolidBrush(dot)) g.FillEllipse(b, S(10), S(10), S(16), S(16));
            using (Font big = new Font("Segoe UI Semibold", 10.5f))
            using (Brush fg = new SolidBrush(Color.FromArgb(235, 235, 235)))
            using (Brush dim = new SolidBrush(Color.FromArgb(150, 155, 165)))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                string title = (on ? "Cadence · ON" : "Cadence · OFF");
                if (heldMod != 0) title += "  [" + KeyNames.Name(heldMod) + " held]";
                g.DrawString(title, big, fg, S(32), S(7));
                g.DrawString(last.Length > 0 ? last : status, Font, dim, new RectangleF(S(32), S(31), Width - S(38), S(20)), sf);
            }
            using (Pen p = new Pen(Color.FromArgb(70, 75, 85))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { dragging = true; dragMoved = false; dragStart = e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            if (Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) > S(4)) dragMoved = true;
            if (dragMoved) Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && dragging)
            {
                dragging = false;
                if (!dragMoved) Toggle(); else SaveState();
            }
            else if (e.Button == MouseButtons.Right) menu.Show(this, e.Location);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            ReleaseHeld();
            SaveState();
            try { if (eng != null) { eng.RecognizeAsyncCancel(); eng.Dispose(); } } catch { }
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosing(e);
        }

        // ── persistence: "x,y,overlay" ──
        string StateFile { get { return Path.Combine(Program.DataDir, "window.txt"); } }
        void LoadState()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - S(20), wa.Top + S(80));
            try
            {
                string[] p = File.ReadAllText(StateFile).Split(',');
                Point pt = new Point(int.Parse(p[0]), int.Parse(p[1]));
                foreach (Screen s in Screen.AllScreens) if (s.WorkingArea.Contains(pt.X + 20, pt.Y + 20)) { Location = pt; break; }
                if (p.Length > 2) overlayVisible = p[2].Trim() != "0";
            }
            catch { }
        }
        void SaveState() { try { File.WriteAllText(StateFile, Location.X + "," + Location.Y + "," + (overlayVisible ? 1 : 0)); } catch { } }
    }
}
