// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Lifium
{
    internal sealed class MainForm : Form
    {
        private const string AwakeningUrl = "https://trello.com/c/d71UNOzJ/262-awakenings";
        private readonly InputEngine engine = new InputEngine();
        private readonly PresetRunner presets;
        private KeySpec first, second;
        private Binding mouse;
        private KeySpec toggleKey = KeySpec.FromVk(0x50);
        private readonly PageHost tabs = new PageHost();
        private readonly ContextPauseOverlay contextPause = new ContextPauseOverlay();
        private bool contextNoticeVisible;
        private Icon applicationIcon;
        private readonly Panel keyboardPage = new Panel { Text="Keyboard" }, mousePage = new Panel { Text="Auto Clicker" }, gakuranPage = new Panel { Text="Gakuran" }, guidePage = new Panel { Text="Guide" };
        private readonly Panel presetList = new Panel(), presetDetail = new Panel();
        private readonly Label presetTitle = new Label(), presetDescription = new Label(), presetSequence = new Label();
        private PresetKind? selectedPreset, activePreset;
        private bool presetBusy;
        private bool guideViewerOpen;
        private string presetPhase, presetFailure;
        private readonly Button firstButton = new DarkButton(), secondButton = new DarkButton(), clearFirst = new DarkButton(), clearSecond = new DarkButton();
        private readonly Button toggleKeyButton = new DarkButton(), startButton = new DarkButton();
        private readonly RadioButton hold = new RadioButton(), repeat = new RadioButton();
        private readonly MillisecondBox keyboardInterval = new MillisecondBox(), mouseInterval = new MillisecondBox();
        private readonly ComboBox mouseChoice = new ComboBox();
        private readonly Label status = new Label();
        private readonly System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer(), countdown = new System.Windows.Forms.Timer(), guard = new System.Windows.Forms.Timer();
        private readonly HashSet<int> physicalDown = new HashSet<int>(), swallowed = new HashSet<int>();
        private Native.HookProc hookProc;
        private IntPtr hook;
        private bool running, pending, closing, syncing, ready;
        private int capture, seconds, lastMode;
        private Binding activeFirst, activeSecond;
        private bool activeRepeat, activeMouse;
        private int activeInterval;
        private Bitmap guideImage, awakeningImage;
        private IntPtr targetWindow;
        private string targetDisplay;
        private readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lifium", "settings.txt");
        private static readonly Color Accent = Color.FromArgb(43,43,48), Muted = Color.FromArgb(148,148,158);

        internal MainForm()
        {
            SuspendLayout();
            Text = "GAKURAN AUTO AWAKENING TRAINING APP";
            ClientSize = new Size(680, 612);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(18, 18, 20);
            ForeColor = Color.White;
            AutoScaleMode = AutoScaleMode.None;
            using (Stream iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lifium.AppIcon"))
            {
                if (iconStream != null)
                {
                    using (var loadedIcon = new Icon(iconStream)) applicationIcon = (Icon)loadedIcon.Clone();
                    Icon = applicationIcon;
                }
            }

            LabelAt(this, "GAKURAN", 28, 21, 624, 38).Font = new Font("Segoe UI", 20, FontStyle.Bold);
            LabelAt(this, "AUTO AWAKENING TRAINING APP", 30, 67, 624, 22).Font = new Font("Segoe UI", 9);
            tabs.SetBounds(28, 115, 624, 334);
            tabs.TabPages.AddRange(new[] { keyboardPage, mousePage, gakuranPage, guidePage });
            tabs.Initialize();
            Controls.Add(tabs);
            BuildKeyboardPage();
            BuildMousePage();
            BuildGakuranPage();
            BuildGuidePage();
            presets = new PresetRunner(
                delegate(string phase) { Post(delegate { if (presetBusy && running) { presetPhase = phase; RefreshView(); } }); },
                delegate(Exception error) { Post(delegate { presetFailure = "Preset stopped: " + error.Message; Stop(); Notice(presetFailure); }); },
                delegate { Post(delegate { guard.Stop(); presetBusy = false; activePreset = null; running = false; pending = false; if (ready) { RefreshView(); if (presetFailure != null) Notice(presetFailure); } }); });
            tabs.SelectedIndexChanged += delegate {
                if (!ready || syncing) return;
                capture = 0;
                if (tabs.SelectedTab != guidePage) lastMode = tabs.SelectedIndex;
                Stop(); Save();
            };

            LabelAt(this, "TOGGLE SHORTCUT", 30, 471, 300, 22);
            SetupButton(this, toggleKeyButton, 30, 504, 300, 44, Color.White, Color.FromArgb(37, 43, 58));
            toggleKeyButton.Click += delegate { BeginCapture(3); };
            SetupButton(this, startButton, 352, 504, 300, 44, Accent, Color.White);
            ((DarkButton)startButton).Primary = true;
            startButton.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            startButton.Click += delegate { Toggle(true); };
            status.SetBounds(30, 571, 622, 28); status.Font = new Font("Segoe UI", 10, FontStyle.Bold); Controls.Add(status);

            pulse.Tick += Pulse;
            countdown.Interval = 1000;
            countdown.Tick += delegate { --seconds; if (seconds <= 0) { countdown.Stop(); pending = false; StartPrepared(); } else RefreshView(); };
            guard.Interval = 100;
            guard.Tick += delegate { if (running) CheckRunContext(); };
            LoadSettings();
            ready = true;
            ApplyTheme(this);
            RefreshView();
            Controls.Add(contextPause);
            contextPause.DismissRequested += delegate { DismissContextNotice(); };
            Activated += delegate { if (contextNoticeVisible) contextPause.Select(); };
            Deactivate += delegate { if (capture != 0) { capture = 0; RefreshView(); } };
            SystemEvents.SessionSwitch += SessionSwitch;
            SystemEvents.PowerModeChanged += PowerModeChanged;
            SystemEvents.DisplaySettingsChanging += DisplaySettingsChanging;
            // Scale the completed hierarchy once, rather than scaling an empty
            // form and adding unscaled controls afterwards.
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(true);
        }

        private void BuildKeyboardPage()
        {
            LabelAt(keyboardPage, "First key", 24, 24, 250, 24);
            LabelAt(keyboardPage, "Second key (optional)", 330, 24, 270, 24);
            SetupButton(keyboardPage, firstButton, 24, 62, 224, 48, Color.White, Color.FromArgb(37, 43, 58));
            SetupButton(keyboardPage, secondButton, 330, 62, 224, 48, Color.White, Color.FromArgb(37, 43, 58));
            SetupButton(keyboardPage, clearFirst, 258, 62, 40, 48, Color.White, Muted);
            SetupButton(keyboardPage, clearSecond, 564, 62, 40, 48, Color.White, Muted);
            clearFirst.Text = clearSecond.Text = "×";
            clearFirst.AccessibleName = "Clear first key"; clearSecond.AccessibleName = "Clear second key";
            firstButton.Click += delegate { BeginCapture(1); };
            secondButton.Click += delegate { BeginCapture(2); };
            clearFirst.Click += delegate { capture = 0; Stop(); first = null; Save(); RefreshView(); };
            clearSecond.Click += delegate { capture = 0; Stop(); second = null; Save(); RefreshView(); };
            hold.Text = "Hold"; hold.SetBounds(24, 145, 250, 28); hold.Checked = true;
            repeat.Text = "Repeat"; repeat.SetBounds(330, 145, 260, 28);
            foreach (var mode in new[] { hold, repeat }) {
                mode.Appearance=Appearance.Button; mode.FlatStyle=FlatStyle.Flat; mode.UseVisualStyleBackColor=false;
                mode.Height=42; mode.TextAlign=ContentAlignment.MiddleCenter;
                mode.FlatAppearance.BorderColor=Color.FromArgb(54,54,62);
                mode.FlatAppearance.CheckedBackColor=Color.FromArgb(48,48,56);
                mode.FlatAppearance.MouseOverBackColor=Color.FromArgb(44,44,50);
            }
            keyboardPage.Controls.Add(hold); keyboardPage.Controls.Add(repeat);
            hold.CheckedChanged += delegate { if (ready && !syncing) { Stop(); Save(); } };
            LabelAt(keyboardPage, "Repeat interval", 24, 217, 250, 28);
            SetupInterval(keyboardPage, keyboardInterval, 330, 212);
        }

        private void BuildMousePage()
        {
            LabelAt(mousePage, "Mouse button", 24, 24, 576, 24);
            mouseChoice.DropDownStyle = ComboBoxStyle.DropDownList;
            mouseChoice.FlatStyle=FlatStyle.Flat; mouseChoice.DrawMode=DrawMode.OwnerDrawFixed; mouseChoice.ItemHeight=26;
            mouseChoice.DrawItem += delegate(object sender, DrawItemEventArgs e) {
                if(e.Index<0) return;
                using(var brush=new SolidBrush((e.State & DrawItemState.Selected)!=0 ? Color.FromArgb(48,48,55) : Color.FromArgb(28,28,32))) e.Graphics.FillRectangle(brush,e.Bounds);
                TextRenderer.DrawText(e.Graphics,mouseChoice.Items[e.Index].ToString(),Font,Rectangle.Inflate(e.Bounds,-9,0),Color.FromArgb(224,224,230),TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
            };
            mouseChoice.Items.AddRange(new[] { "Choose a mouse button...", "Left click", "Right click" });
            mouseChoice.SetBounds(24, 62, 576, 34); mouseChoice.SelectedIndex = 0;
            mousePage.Controls.Add(mouseChoice);
            mouseChoice.SelectedIndexChanged += delegate {
                if (!ready || syncing) return;
                int selected = mouseChoice.SelectedIndex;
                capture = 0; Stop();
                mouse = selected == 1 ? new Binding(BindingKind.LeftMouse) : selected == 2 ? new Binding(BindingKind.RightMouse) : null;
                Save(); RefreshView();
            };
            LabelAt(mousePage, "Click interval", 24, 161, 250, 28);
            SetupInterval(mousePage, mouseInterval, 330, 156);
        }

        private void BuildGuidePage()
        {
            guideImage = LoadImage("Lifium.GuideHourlyCaps");
            awakeningImage = LoadImage("Lifium.AwakeningGuide");
            AddGuideCard("Hourly caps per player/npc's", 20, delegate { ShowGuide(guideImage, "Hourly caps per player/npc's"); });
            AddGuideCard("Awakening guide", 104, delegate { ShowGuide(awakeningImage, "Awakening guide"); });
            AddGuideCard("Trello for awakening", 188, OpenGuideLink);
        }
        private static Bitmap LoadImage(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            { if (stream == null) return null; using (Image image = Image.FromStream(stream)) return new Bitmap(image); }
        }
        private void AddGuideCard(string title, int y, Action open)
        {
            var button = new DarkButton(); SetupButton(guidePage, button, 24, y, 576, 64, Color.Black, Color.White);
            button.Text = title + "   >"; button.TextAlign = ContentAlignment.MiddleLeft; button.Padding = new Padding(18,0,0,0);
            button.Click += delegate { open(); };
        }
        private void ShowGuide(Bitmap image, string title)
        {
            if (image == null) return;
            capture = 0; Stop();
            using (var viewer = new Form())
            {
                viewer.Text = title; viewer.BackColor = Color.Black; viewer.ForeColor = Color.White;
                viewer.StartPosition = FormStartPosition.CenterParent;
                var area = Screen.FromControl(this).WorkingArea;
                viewer.ClientSize = new Size(Math.Min(image.Width + 24, area.Width - 60), Math.Min(image.Height + 24, area.Height - 90));
                var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Black };
                scroll.Controls.Add(new PictureBox { Image = image, SizeMode = PictureBoxSizeMode.AutoSize, Location = new Point(0,0) });
                viewer.Controls.Add(scroll); guideViewerOpen = true;
                int dark=1;
                try { if(DwmSetWindowAttribute(viewer.Handle,20,ref dark,4)!=0) DwmSetWindowAttribute(viewer.Handle,19,ref dark,4); } catch { }
                try { viewer.ShowDialog(this); } finally { guideViewerOpen = false; }
            }
        }

        private void BuildGakuranPage()
        {
            presetList.Dock = presetDetail.Dock = DockStyle.Fill;
            gakuranPage.Controls.Add(presetList); gakuranPage.Controls.Add(presetDetail);
            var taijutsu = new DarkButton(); var combo = new DarkButton();
            SetupButton(presetList, taijutsu, 24, 24, 276, 196, Color.White, Color.FromArgb(37, 43, 58));
            SetupButton(presetList, combo, 324, 24, 276, 196, Color.White, Color.FromArgb(37, 43, 58));
            var runCard=(DarkButton)taijutsu; runCard.Card=true; runCard.CardNumber="01"; runCard.CardTitle="TAIJUTSU RUN"; runCard.CardNote="20s run / 10s rest";
            var comboCard=(DarkButton)combo; comboCard.Card=true; comboCard.CardNumber="02"; comboCard.CardTitle="M1 COMBO"; comboCard.CardNote="Left click / 1 ms target";
            taijutsu.AccessibleName="TAIJUTSU RUN"; combo.AccessibleName="M1 COMBO";
            taijutsu.Click += delegate { OpenPreset(PresetKind.TaijutsuRun); };
            combo.Click += delegate { OpenPreset(PresetKind.M1Combo); };
            var back = new DarkButton();
            SetupButton(presetDetail, back, 24, 20, 96, 36, Color.White, Muted); back.Text = "< Back";
            back.Click += delegate { capture = 0; Stop(); selectedPreset = null; Save(); RefreshView(); };
            presetTitle.SetBounds(24, 91, 576, 36); presetTitle.Font = new Font("Segoe UI", 14, FontStyle.Bold);
            presetDescription.SetBounds(20, 103, 518, 27); presetDescription.ForeColor = Muted;
            presetSequence.SetBounds(24, 153, 576, 92); presetSequence.ForeColor = Muted;
            presetDetail.Controls.Add(presetTitle); presetDetail.Controls.Add(presetSequence);
            presetDetail.Visible = false;
        }

        private void OpenPreset(PresetKind kind)
        {
            capture = 0; Stop(); selectedPreset = kind; Save(); RefreshView();
        }

        private void TogglePreset(PresetKind kind)
        {
            if (running || pending || presetBusy) { Stop(); return; }
            if (guideViewerOpen) { Notice("Close the enlarged guide before starting a preset."); return; }
            syncing = true;
            try { tabs.SelectedTab = gakuranPage; }
            finally { syncing = false; }
            selectedPreset = kind; lastMode = 2; Save(); RefreshView(); Toggle(false);
        }

        private void OpenGuideLink()
        {
            capture = 0; Stop();
            try { Process.Start(new ProcessStartInfo(AwakeningUrl) { UseShellExecute = true }); }
            catch { MessageBox.Show("The browser could not be opened.\n\n" + AwakeningUrl, "Lifium", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        }

        private void SetupInterval(Control parent, MillisecondBox control, int x, int y)
        {
            control.SetBounds(x, y, 194, 36); control.Font = new Font("Segoe UI", 12); control.Value = 100;
            control.AccessibleName = "Interval in milliseconds"; parent.Controls.Add(control);
            LabelAt(parent, "ms", x + 210, y + 5, 60, 28).ForeColor = Muted;
            control.ValueChanged += delegate { if (ready && !syncing) { Stop(); Save(); } };
        }
        private static Label LabelAt(Control parent, string text, int x, int y, int w, int h)
        {
            var label = new Label { Text = text }; label.SetBounds(x, y, w, h); parent.Controls.Add(label); return label;
        }
        private static void SetupButton(Control parent, Button button, int x, int y, int w, int h, Color background, Color foreground)
        {
            button.SetBounds(x, y, w, h); button.BackColor = Color.FromArgb(28,28,32); button.ForeColor = Color.FromArgb(235,235,238);
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(53,53,59);
            button.Cursor = Cursors.Hand; parent.Controls.Add(button);
        }
        private int PressDuration { get { return Math.Min(30, Math.Max(1, activeInterval / 2)); } }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref dark, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref dark, 4); } catch { }
        }
        private bool MouseOverLifium()
        {
            if (!activeMouse || !Visible || WindowState == FormWindowState.Minimized) return false;
            var cursor = Cursor.Position;
            var window = Native.WindowFromPoint(new Native.Point { x = cursor.X, y = cursor.Y });
            IntPtr root = Native.GetAncestor(window, 2);
            return root == Handle || Native.GetAncestor(root, 3) == Handle;
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            hookProc = KeyboardHook;
            hook = Native.SetWindowsHookEx(13, hookProc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { MessageBox.Show("The global keyboard shortcut could not be installed. Please reopen Lifium.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error); Close(); }
        }
        private IntPtr KeyboardHook(int code, IntPtr message, IntPtr data)
        {
            if (code < 0 || closing) return Native.CallNextHookEx(hook, code, message, data);
            try
            {
                var key = (Native.HookData)Marshal.PtrToStructure(data, typeof(Native.HookData));
                if ((key.flags & 16) != 0 && key.extra.ToUInt64() == Native.Marker) return Native.CallNextHookEx(hook, code, message, data);
                bool down = message.ToInt64() == 0x100 || message.ToInt64() == 0x104;
                bool up = message.ToInt64() == 0x101 || message.ToInt64() == 0x105;
                if (!down && !up) return Native.CallNextHookEx(hook, code, message, data);
                if (down && (running || pending || presetBusy) && (key.vk == 0x12 || key.vk == 0xa4 || key.vk == 0xa5 || key.vk == 0x5b || key.vk == 0x5c))
                {
                    presets.Stop();
                    // Remember the interruption even if the worker finishes
                    // releasing its inputs before this UI callback executes.
                    Post(delegate { StopForContextChange(true); });
                }
                int identity = (int)key.scan | ((key.flags & 1) != 0 ? 256 : 0);
                bool fresh = down && physicalDown.Add(identity);
                if (up) { physicalDown.Remove(identity); if (swallowed.Remove(identity)) return (IntPtr)1; }
                if (capture != 0)
                {
                    if (up) return Native.CallNextHookEx(hook, code, message, data);
                    swallowed.Add(identity);
                    if (fresh)
                    {
                        int slot = capture;
                        if (key.vk == 0x1b) { capture = 0; Post(RefreshView); }
                        else if (!KeySpec.Supported((int)key.vk, key.scan)) Post(delegate { Notice("This key is not supported. Choose another key."); });
                        else
                        {
                            var selected = new KeySpec((int)key.vk, (ushort)key.scan, (key.flags & 1) != 0);
                            string error = AssignmentError(slot, selected);
                            if (error != null) Post(delegate { Notice(error); });
                            else { capture = 0; Post(delegate { Assign(slot, selected); }); }
                        }
                    }
                    return (IntPtr)1;
                }
                if (identity == toggleKey.Identity)
                {
                    if (fresh) Post(delegate { Toggle(false); });
                    return (IntPtr)1;
                }
            }
            catch { Post(Stop); }
            return Native.CallNextHookEx(hook, code, message, data);
        }
        private void Post(Action action)
        {
            if (closing || !IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((Action)delegate { if (!closing) action(); }); } catch (InvalidOperationException) { }
        }
        private string AssignmentError(int slot, KeySpec key)
        {
            if (slot == 1 || slot == 2) return key.Same(toggleKey) ? "That key is the toggle shortcut." : null;
            if (key.Modifier) return "Choose a single key.";
            if (key.Same(first) || key.Same(second)) return "That key is used by a keyboard action.";
            return null;
        }
        private void Assign(int slot, KeySpec key)
        {
            if (slot == 1) first = key; else if (slot == 2) second = key; else toggleKey = key;
            Save(); RefreshView();
        }
        private void BeginCapture(int slot) { Stop(); capture = slot; RefreshView(); }
        private bool PrepareRun()
        {
            if (AltOrWindowsHeld()) { Notice("Release Alt and Windows keys before starting."); return false; }
            if (presetBusy || presets.IsRunning) { Notice("Stopping the previous preset..."); return false; }
            if (guideViewerOpen) { Notice("Close the enlarged guide before starting."); return false; }
            if (tabs.SelectedTab == guidePage) { Notice("Choose a tool or a Gakuran preset to start."); return false; }
            if (tabs.SelectedTab == keyboardPage && repeat.Checked && !keyboardInterval.IsValid || tabs.SelectedTab == mousePage && !mouseInterval.IsValid) { Notice("Enter a whole interval from 1 to 2147483647 ms."); return false; }
            activePreset = null;
            if (tabs.SelectedTab == gakuranPage)
            {
                if (!selectedPreset.HasValue) { Notice("Choose TAIJUTSU RUN or M1 COMBO."); return false; }
                activePreset = selectedPreset;
                activeMouse = selectedPreset.Value == PresetKind.M1Combo;
                if (AltOrWindowsHeld()) { Notice("Release Alt and Windows keys before starting."); return false; }
                return true;
            }
            activeMouse = tabs.SelectedTab == mousePage;
            if (activeMouse)
            {
                if (mouse == null) { Notice("Choose a mouse button first."); return false; }
                activeFirst = mouse; activeSecond = null; activeRepeat = true; activeInterval = (int)mouseInterval.Value;
            }
            else
            {
                if (first == null) { Notice("Assign a first keyboard key to begin."); return false; }
                activeFirst = new Binding(first); activeSecond = second == null ? null : new Binding(second);
                activeRepeat = repeat.Checked; activeInterval = (int)keyboardInterval.Value;
            }
            return true;
        }
        private void Toggle(bool fromButton)
        {
            if (contextNoticeVisible)
            {
                if (fromButton) return;
                if (presetBusy || presets.IsRunning) { Notice("Stopping the previous preset..."); return; }
                if (AltOrWindowsHeld()) return;
                DismissContextNotice();
            }
            if (running || pending || presetBusy) { Stop(); return; }
            capture = 0;
            if (!PrepareRun()) return;
            if (fromButton) { pending = true; seconds = 3; countdown.Start(); RefreshView(); }
            else StartPrepared();
        }
        private void StartPrepared()
        {
            if (AltOrWindowsHeld()) { Stop(); Notice("Stopped: Alt or Windows key is pressed."); return; }
            if (MouseOverLifium()) { Stop(); Notice("Move the pointer outside Lifium, then start."); return; }
            targetWindow = Native.GetForegroundWindow();
            targetDisplay = Screen.FromPoint(Cursor.Position).DeviceName;
            if (targetWindow == IntPtr.Zero) { Stop(); Notice("Choose a target window first."); return; }
            try
            {
                if (activePreset.HasValue)
                {
                    presetBusy = true; running = true; presetPhase = "Starting..."; presetFailure = null;
                    try { presets.Start(activePreset.Value, delegate {
                        if (Native.GetForegroundWindow() != targetWindow)
                        {
                            Post(delegate { StopForContextChange(true); });
                            return false;
                        }
                        return Screen.FromPoint(Cursor.Position).DeviceName == targetDisplay;
                    }); }
                    catch { presetBusy = false; running = false; activePreset = null; throw; }
                    guard.Start();
                    RefreshView(); return;
                }
                engine.Down(activeFirst, activeSecond); running = true;
                if (activeRepeat) { pulse.Interval = PressDuration; pulse.Start(); }
                guard.Start();
                RefreshView();
            }
            catch (Exception ex) { Fail(ex); }
        }
        private static bool AltOrWindowsHeld()
        {
            return (Native.GetAsyncKeyState(0x12) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5b) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x5c) & 0x8000) != 0;
        }
        private bool CheckRunContext()
        {
            if (AltOrWindowsHeld() || Native.GetForegroundWindow() != targetWindow)
            {
                StopForContextChange(false); return false;
            }
            if (Screen.FromPoint(Cursor.Position).DeviceName != targetDisplay || MouseOverLifium())
            {
                Stop(); Notice("Stopped: Alt/Windows or window/display changed."); return false;
            }
            return true;
        }
        private void Pulse(object sender, EventArgs e)
        {
            if (!running || !activeRepeat) return;
            if (!CheckRunContext()) return;
            try
            {
                if (engine.HasHeld) { engine.Up(); pulse.Interval = Math.Max(1, activeInterval - PressDuration); }
                else { engine.Down(activeFirst, activeSecond); pulse.Interval = PressDuration; }
            }
            catch (Exception ex) { Fail(ex); }
        }
        internal void ReleaseInputs() { if (presets != null) presets.Stop(); engine.ReleaseBestEffort(); }
        internal void Stop()
        {
            running = false; pending = false;
            pulse.Stop(); countdown.Stop(); guard.Stop();
            ReleaseInputs();
            if (!closing && ready) RefreshView();
        }
        private void StopForContextChange(bool interrupted)
        {
            bool show = interrupted || running || pending || presetBusy;
            capture = 0; Stop();
            if (!show || closing || contextNoticeVisible) return;
            contextNoticeVisible = true;
            contextPause.Present(this);
            if (ContainsFocus) contextPause.Select();
        }
        private void DismissContextNotice()
        {
            contextNoticeVisible = false;
            contextPause.Dismiss();
            if (!closing && ready) RefreshView();
        }
        private void Fail(Exception ex)
        {
            Stop(); Notice("Input could not be sent.");
            MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        private void Notice(string text) { status.Text = text; status.ForeColor = Color.FromArgb(190, 190, 190); }
        private void RefreshView()
        {
            syncing = true;
            try { mouseChoice.SelectedIndex = mouse == null ? 0 : mouse.Kind == BindingKind.LeftMouse ? 1 : 2; }
            finally { syncing = false; }
            firstButton.Text = capture == 1 ? "Press a key..." : first == null ? "Assign key" : first.Name;
            secondButton.Text = capture == 2 ? "Press a key..." : second == null ? "Assign key" : second.Name;
            toggleKeyButton.Text = capture == 3 ? "Press a key..." : toggleKey.Name;
            bool busy = running || pending || presetBusy;
            firstButton.Enabled = secondButton.Enabled = hold.Enabled = repeat.Enabled = mouseChoice.Enabled = toggleKeyButton.Enabled = !busy;
            clearFirst.Enabled = !busy && first != null; clearSecond.Enabled = !busy && second != null;
            keyboardInterval.Enabled = !busy && repeat.Checked; mouseInterval.Enabled = !busy;
            presetDetail.Visible = selectedPreset.HasValue; presetList.Visible = !selectedPreset.HasValue;
            if (selectedPreset.HasValue)
            {
                bool taijutsu = selectedPreset.Value == PresetKind.TaijutsuRun;
                presetTitle.Text = taijutsu ? "TAIJUTSU RUN" : "M1 COMBO";
                presetDescription.Text = taijutsu ? "taijutsu quest setted run" : "Continuous left click";
                presetSequence.Text = taijutsu ? "W + Left Shift\n20 seconds running / 10 seconds resting\nAlt or Windows stops the routine" : "Left mouse button  ·  1 ms target interval\nAlt / Windows stops automatically";
            }
            bool stopping = presetBusy && !running;
            startButton.Enabled = !stopping && tabs.SelectedTab != guidePage && (tabs.SelectedTab != gakuranPage || selectedPreset.HasValue);
            startButton.Text = stopping ? "Stopping..." : busy ? "Stop" : "Start";
            startButton.BackColor = Accent; startButton.Invalidate();
            status.Text = capture != 0 ? "Press a key. Escape cancels." : stopping ? "Stopping the preset..." : pending ? "Starting in " + seconds + " seconds..." : running && activePreset.HasValue ? presetPhase : running ? "Running  ·  " + activeFirst.Name + (activeSecond == null ? "" : " + " + activeSecond.Name) : tabs.SelectedTab == guidePage ? "Guide  ·  Image and awakening reference" : "Ready";
            status.ForeColor = running ? Color.White : Muted;
        }
        private static string Encode(KeySpec key) { return key == null ? "none" : key.Encode(); }
        private static KeySpec DecodeOptional(string value) { return value == "none" ? null : KeySpec.Decode(value); }
        private void Save()
        {
            if (!ready) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(configPath));
                File.WriteAllLines(configPath, new[] { "Gakuran.Settings.4", Encode(first), Encode(second), repeat.Checked ? "repeat" : "hold", keyboardInterval.Value.ToString(CultureInfo.InvariantCulture), mouse == null ? "none" : mouse.Encode(), mouseInterval.Value.ToString(CultureInfo.InvariantCulture), toggleKey.Encode(), lastMode.ToString(CultureInfo.InvariantCulture), !selectedPreset.HasValue ? "none" : selectedPreset.Value == PresetKind.TaijutsuRun ? "taijutsu" : "m1" });
            } catch { }
        }
        private void LoadSettings()
        {
            try {
                if (!File.Exists(configPath)) return;
                var v = File.ReadAllLines(configPath);
                bool current = v.Length == 10 && v[0] == "Gakuran.Settings.4";
                bool previous = v.Length >= 10 && (v[0] == "Lifium.Settings.2" || v[0] == "Lifium.Settings.3");
                if (!current && !previous) return;
                var a = DecodeOptional(v[1]); var b = DecodeOptional(v[2]); var t = KeySpec.Decode(v[7]); var m = Binding.Decode(v[5]);
                if (t.Modifier || t.Vk == 0x1b || t.Same(a) || t.Same(b) || m != null && !m.IsMouse) return;
                decimal k = decimal.Parse(v[4], CultureInfo.InvariantCulture), c = decimal.Parse(v[6], CultureInfo.InvariantCulture);
                if (k < 1 || c < 1 || k > int.MaxValue || c > int.MaxValue) return;
                first=a; second=b; toggleKey=t; mouse=m; keyboardInterval.Value=k; mouseInterval.Value=c; repeat.Checked=v[3]=="repeat";
                lastMode=current ? Math.Max(0,Math.Min(2,int.Parse(v[8]))) : v[9]=="gakuran" ? 2 : v[9]=="mouse" ? 1 : 0;
                string p=current ? v[9] : v.Length==13 ? v[12] : "none";
                selectedPreset=p=="taijutsu" ? PresetKind.TaijutsuRun : p=="m1" ? PresetKind.M1Combo : (PresetKind?)null;
                tabs.SelectedIndex=lastMode;
            } catch { }
        }
        private void ApplyTheme(Control parent)
        {
            foreach (Control control in parent.Controls) {
                if (control is DarkButton) { control.ForeColor=Color.FromArgb(235,235,238); }
                else if (control is TextBox || control is ComboBox) { control.BackColor=Color.FromArgb(31,31,35); control.ForeColor=Color.FromArgb(226,226,232); }
                else if (control is Label) { control.BackColor=Color.Transparent; control.ForeColor=Color.FromArgb(169,169,180); }
                else if (control is RadioButton) { control.BackColor=Color.FromArgb(28,28,32); control.ForeColor=Color.FromArgb(218,218,224); }
                else if (!(control is PageHost)) { control.BackColor=Color.FromArgb(24,24,27); control.ForeColor=Color.FromArgb(226,226,232); }
                ApplyTheme(control);
            }
        }
        private void SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionLogoff || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect)
                Post(delegate { capture = 0; physicalDown.Clear(); swallowed.Clear(); Stop(); });
        }
        private void PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) Post(delegate { capture = 0; physicalDown.Clear(); swallowed.Clear(); Stop(); });
        }
        private void DisplaySettingsChanging(object sender, EventArgs e) { Post(delegate { capture = 0; Stop(); }); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            capture = 0; Save(); closing = true; Stop();
            if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            SystemEvents.SessionSwitch -= SessionSwitch; SystemEvents.PowerModeChanged -= PowerModeChanged;
            SystemEvents.DisplaySettingsChanging -= DisplaySettingsChanging;
            pulse.Dispose(); countdown.Dispose(); guard.Dispose();
            if (presets != null) presets.Dispose();
            if (guideImage != null) guideImage.Dispose();
            if (awakeningImage != null) awakeningImage.Dispose();
            contextPause.Dispose();
            if (applicationIcon != null) applicationIcon.Dispose();
            base.OnFormClosing(e);
        }
    }
}
