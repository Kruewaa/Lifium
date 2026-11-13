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
        private const int MaxSlots = 20;
        private const int RowHeight = 56;
        private const int StepRowHeight = 58;

        private sealed class KeySlot { internal KeySpec Key; internal decimal Interval; }
        private sealed class WordSlot { internal string Text; internal decimal Delay; }
        private sealed class StepSlot { internal int Kind; internal KeySpec Key; internal bool Right; internal string Text; internal decimal Interval; }

        private sealed class KeyRow
        {
            internal KeySlot Slot; internal int Position; internal Panel Host;
            internal Label Index; internal DarkButton KeyButton; internal MillisecondBox Ms; internal Label MsLabel; internal DarkButton Remove;
        }
        private sealed class WordRow
        {
            internal WordSlot Slot; internal int Position; internal Panel Host;
            internal Label Index; internal TextBox Input; internal MillisecondBox Ms; internal Label MsLabel; internal DarkButton Remove;
        }
        private sealed class StepRow
        {
            internal StepSlot Slot; internal int Position; internal Panel Host;
            internal Label Index; internal DarkButton KindButton, KeyButton, ClickButton;
            internal TextBox Input; internal MillisecondBox Ms; internal Label MsLabel;
            internal DarkButton Up, Down, Remove;
        }

        private readonly List<KeySlot> keys = new List<KeySlot>();
        private readonly List<WordSlot> words = new List<WordSlot>();
        private readonly List<StepSlot> steps = new List<StepSlot>();
        private readonly List<KeyRow> keyRows = new List<KeyRow>();
        private readonly List<WordRow> wordRows = new List<WordRow>();
        private readonly List<StepRow> stepRows = new List<StepRow>();

        private readonly Runner runner;
        private readonly PageHost tabs = new PageHost();
        private readonly ContextPauseOverlay contextPause = new ContextPauseOverlay();
        private readonly Panel keyboardPage = new Panel(), mousePage = new Panel(), comboPage = new Panel();
        private Panel keysHost, textHost, stepsHost;
        private readonly DarkButton keysMode = new DarkButton(), textMode = new DarkButton();
        private readonly DarkButton perKeyToggle = new DarkButton(), chainToggle = new DarkButton();
        private readonly DarkButton textRepeatButton = new DarkButton(), comboRepeatButton = new DarkButton();
        private readonly DarkButton comboOrderButton = new DarkButton(), comboParallelButton = new DarkButton();
        private readonly DarkButton addKeyButton = new DarkButton(), addWordButton = new DarkButton(), addStepButton = new DarkButton();
        private readonly DarkButton toggleKeyButton = new DarkButton(), startButton = new DarkButton();
        private readonly DarkButton languageTr = new DarkButton(), languageEn = new DarkButton();
        private readonly MillisecondBox sharedInterval = new MillisecondBox(), mouseInterval = new MillisecondBox();
        private readonly DarkButton mouseButton = new DarkButton();
        private readonly Label status = new Label();
        private Label titleLabel, subtitle, sharedIntervalLabel, sharedIntervalMs, mouseButtonLabel, mouseIntervalLabel, toggleLabel;

        private readonly System.Windows.Forms.Timer countdown = new System.Windows.Forms.Timer(), guard = new System.Windows.Forms.Timer();
        private readonly HashSet<int> physicalDown = new HashSet<int>(), swallowed = new HashSet<int>();
        private Native.HookProc hookProc;
        private IntPtr hook;
        private Icon applicationIcon;

        private KeySpec toggleKey = KeySpec.FromVk(0x50);
        private Binding mouse;
        private bool perKeyTiming = true, chainWords = true, textRepeatOn, comboRepeatOn = true;
        private int keyboardMode, comboMode;
        private bool languageTurkish;
        private List<MacroAction> actions = new List<MacroAction>();
        private bool concurrent, repeat, activeMouse;
        private bool running, pending, closing, syncing, ready, building, contextNoticeVisible;
        private int capture, seconds;
        private string phaseText, runError;
        private IntPtr targetWindow;
        private string targetDisplay;
        private readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lifium", "settings.txt");
        private static readonly Color Accent = Color.FromArgb(43, 43, 48), Muted = Color.FromArgb(148, 148, 158);

        internal MainForm()
        {
            SuspendLayout();
            Text = "LIFIUM";
            ClientSize = new Size(720, 636);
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

            BuildHeader();
            tabs.SetBounds(28, 92, 664, 392);
            tabs.TabPages.AddRange(new[] { keyboardPage, mousePage, comboPage });
            tabs.Initialize();
            Controls.Add(tabs);
            BuildKeyboardPage();
            BuildMousePage();
            BuildComboPage();
            runner = new Runner(
                delegate(string text) { Post(delegate { if (running) { phaseText = text; RefreshView(); } }); },
                delegate(Exception error) { Post(delegate { runError = error.Message; }); },
                delegate
                {
                    Post(delegate
                    {
                        if (closing) return;
                        running = false; pending = false; phaseText = null;
                        guard.Stop(); RefreshView();
                        if (runError != null) { Notice(runError); runError = null; }
                    });
                });
            tabs.SelectedIndexChanged += delegate
            {
                if (!ready || syncing) return;
                capture = 0;
                Stop(); Save();
            };
            BuildFooter();

            LoadSettings();
            ready = true;
            RebuildRows();
            ApplyTheme(this);
            titleLabel.ForeColor = Color.White;
            subtitle.ForeColor = Muted;
            ApplyTexts();
            RefreshView();

            countdown.Interval = 1000;
            countdown.Tick += delegate { --seconds; if (seconds <= 0) { countdown.Stop(); pending = false; StartPrepared(); } else RefreshView(); };
            guard.Interval = 100;
            guard.Tick += delegate { if (running) CheckRunContext(); };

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

        private void BuildHeader()
        {
            SetupButton(this, languageTr, 28, 16, 58, 28);
            SetupButton(this, languageEn, 90, 16, 58, 28);
            languageTr.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            languageEn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            languageTr.Text = "TR"; languageEn.Text = "EN";
            languageTr.AccessibleName = "Türkçe"; languageEn.AccessibleName = "English";
            languageTr.Click += delegate { SetLanguage(true); };
            languageEn.Click += delegate { SetLanguage(false); };

            titleLabel = LabelAt(this, "LIFIUM", 164, 4, 480, 46);
            titleLabel.Font = new Font("Segoe UI", 22, FontStyle.Bold);
            subtitle = LabelAt(this, "", 166, 50, 540, 22);
            subtitle.Font = new Font("Segoe UI", 9);
        }

        private void BuildFooter()
        {
            toggleLabel = LabelAt(this, "", 30, 496, 300, 20);
            SetupButton(this, toggleKeyButton, 30, 520, 300, 44);
            toggleKeyButton.Click += delegate { BeginCapture(1); };
            SetupButton(this, startButton, 352, 520, 340, 44);
            ((DarkButton)startButton).Primary = true;
            startButton.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            startButton.Click += delegate { Toggle(true); };
            status.SetBounds(30, 574, 660, 48);
            status.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            status.AutoEllipsis = false;
            Controls.Add(status);
        }

        private Panel ScrollHost(Control parent)
        {
            var host = new Panel { AutoScroll = true, BackColor = Color.FromArgb(24, 24, 27) };
            host.SetBounds(0, 64, 664, 270);
            host.HandleCreated += delegate { try { SetWindowTheme(host.Handle, "DarkMode_Explorer", null); } catch { } };
            parent.Controls.Add(host);
            return host;
        }

        private void BuildKeyboardPage()
        {
            keyboardPage.BackColor = Color.FromArgb(24, 24, 27);
            SetupButton(keyboardPage, keysMode, 24, 16, 150, 38);
            SetupButton(keyboardPage, textMode, 180, 16, 150, 38);
            keysMode.Font = new Font("Segoe UI", 9.5f);
            textMode.Font = new Font("Segoe UI", 9.5f);
            keysMode.Click += delegate { SetKeyboardMode(0); };
            textMode.Click += delegate { SetKeyboardMode(1); };

            keysHost = ScrollHost(keyboardPage);
            SetupButton(keysHost, perKeyToggle, 24, 0, 500, 40);
            perKeyToggle.Font = new Font("Segoe UI", 9f);
            perKeyToggle.Click += delegate { if (Busy) return; perKeyTiming = !perKeyTiming; Save(); RefreshView(); };
            sharedIntervalLabel = LabelAt(keysHost, "", 24, 52, 260, 28);
            sharedIntervalMs = SetupInterval(keysHost, sharedInterval, 300, 46, 140);
            sharedInterval.ValueChanged += delegate { if (ready && !building) Save(); };
            SetupButton(keysHost, addKeyButton, 24, 96, 554, 44);
            addKeyButton.Click += delegate { AddKey(); };

            textHost = ScrollHost(keyboardPage);
            textHost.Visible = false;
            SetupButton(textHost, chainToggle, 24, 0, 430, 40);
            chainToggle.Font = new Font("Segoe UI", 9f);
            chainToggle.Click += delegate { if (Busy) return; chainWords = !chainWords; Save(); RefreshView(); };
            SetupButton(textHost, textRepeatButton, 466, 0, 140, 40);
            textRepeatButton.Font = new Font("Segoe UI", 9f);
            textRepeatButton.Click += delegate { if (Busy) return; textRepeatOn = !textRepeatOn; Save(); RefreshView(); };
            SetupButton(textHost, addWordButton, 24, 52, 554, 44);
            addWordButton.Click += delegate { AddWord(); };
        }

        private void BuildMousePage()
        {
            mousePage.BackColor = Color.FromArgb(24, 24, 27);
            mouseButtonLabel = LabelAt(mousePage, "", 24, 24, 576, 24);
            SetupButton(mousePage, mouseButton, 24, 62, 576, 44);
            mouseButton.Font = new Font("Segoe UI", 10);
            mouseButton.Click += delegate { CycleMouse(); };
            mouseIntervalLabel = LabelAt(mousePage, "", 24, 161, 250, 28);
            SetupInterval(mousePage, mouseInterval, 330, 156, 194);
            mouseInterval.ValueChanged += delegate { if (ready && !building) Save(); };
        }

        private void CycleMouse()
        {
            if (Busy) return;
            capture = 0; Stop();
            if (mouse == null) mouse = new Binding(BindingKind.LeftMouse);
            else if (mouse.Kind == BindingKind.LeftMouse) mouse = new Binding(BindingKind.RightMouse);
            else mouse = null;
            Save(); RefreshView();
        }

        private void BuildComboPage()
        {
            comboPage.BackColor = Color.FromArgb(24, 24, 27);
            SetupButton(comboPage, comboOrderButton, 24, 16, 160, 38);
            SetupButton(comboPage, comboParallelButton, 190, 16, 200, 38);
            SetupButton(comboPage, comboRepeatButton, 410, 16, 150, 38);
            comboOrderButton.Font = new Font("Segoe UI", 9f);
            comboParallelButton.Font = new Font("Segoe UI", 9f);
            comboRepeatButton.Font = new Font("Segoe UI", 9f);
            comboOrderButton.Click += delegate { SetComboMode(0); };
            comboParallelButton.Click += delegate { SetComboMode(1); };
            comboRepeatButton.Click += delegate { if (Busy) return; comboRepeatOn = !comboRepeatOn; Save(); RefreshView(); };
            stepsHost = ScrollHost(comboPage);
            SetupButton(stepsHost, addStepButton, 24, 0, 554, 44);
            addStepButton.Click += delegate { AddStep(); };
        }

        private void SetKeyboardMode(int mode)
        {
            if (Busy) return;
            keyboardMode = mode; Save(); RefreshView();
        }

        private void SetComboMode(int mode)
        {
            if (Busy) return;
            comboMode = mode; Save(); RefreshView();
        }

        private void AddKey()
        {
            if (Busy || keys.Count >= MaxSlots) return;
            decimal interval = keys.Count == 0 ? sharedInterval.Value : keys[keys.Count - 1].Interval;
            keys.Add(new KeySlot { Interval = interval });
            Save(); Post(RebuildAndRefresh);
        }

        private void AddWord()
        {
            if (Busy || words.Count >= MaxSlots) return;
            decimal delay = words.Count == 0 ? 100 : words[words.Count - 1].Delay + 100;
            words.Add(new WordSlot { Text = "", Delay = delay });
            if (words.Count > 1) chainWords = true;
            Save(); Post(RebuildAndRefresh);
        }

        private void AddStep()
        {
            if (Busy || steps.Count >= MaxSlots) return;
            steps.Add(new StepSlot { Kind = 0, Interval = 100 });
            Save(); Post(RebuildAndRefresh);
        }

        private void RebuildAndRefresh()
        {
            RebuildRows();
            RefreshView();
        }

        private void MoveStep(int index, int delta)
        {
            if (Busy) return;
            int target = index + delta;
            if (target < 0 || target >= steps.Count) return;
            StepSlot slot = steps[index];
            steps.RemoveAt(index);
            steps.Insert(target, slot);
            Save(); Post(RebuildAndRefresh);
        }

        private void RebuildRows()
        {
            building = true;
            try
            {
                foreach (KeyRow row in keyRows) row.Host.Dispose();
                keyRows.Clear();
                foreach (WordRow row in wordRows) row.Host.Dispose();
                wordRows.Clear();
                foreach (StepRow row in stepRows) row.Host.Dispose();
                stepRows.Clear();
                BuildKeyRows();
                BuildWordRows();
                BuildStepRows();
            }
            finally { building = false; }
        }

        private void BuildKeyRows()
        {
            for (int i = 0; i < keys.Count; i++)
            {
                KeySlot slot = keys[i];
                int position = i;
                var row = new KeyRow { Slot = slot, Position = position };
                var host = new Panel { BackColor = Color.FromArgb(24, 24, 27) };
                host.SetBounds(24, 96 + i * RowHeight, 600, 48);
                keysHost.Controls.Add(host);
                row.Host = host;
                row.Index = LabelAt(host, "", 0, 12, 32, 24);
                row.KeyButton = new DarkButton();
                SetupButton(host, row.KeyButton, 36, 0, 300, 44);
                row.KeyButton.Click += delegate { BeginCapture(1000 + position); };
                row.Ms = new MillisecondBox();
                row.MsLabel = SetupInterval(host, row.Ms, 348, 4, 120);
                row.Ms.Value = slot.Interval;
                row.Ms.ValueChanged += delegate { slot.Interval = row.Ms.Value; Save(); };
                row.Remove = new DarkButton();
                SetupButton(host, row.Remove, 512, 0, 44, 44);
                row.Remove.Text = "×";
                row.Remove.AccessibleName = "Remove key";
                row.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    keys.Remove(slot);
                    if (keys.Count == 0) keys.Add(new KeySlot { Interval = sharedInterval.Value });
                    Save(); Post(RebuildAndRefresh);
                };
                keyRows.Add(row);
            }
            addKeyButton.SetBounds(24, 96 + keys.Count * RowHeight, 554, 44);
            addKeyButton.Enabled = keys.Count < MaxSlots;
            addKeyButton.BringToFront();
        }

        private void BuildWordRows()
        {
            for (int i = 0; i < words.Count; i++)
            {
                WordSlot slot = words[i];
                int position = i;
                var row = new WordRow { Slot = slot, Position = position };
                var host = new Panel { BackColor = Color.FromArgb(24, 24, 27) };
                host.SetBounds(24, 52 + i * RowHeight, 600, 48);
                textHost.Controls.Add(host);
                row.Host = host;
                row.Index = LabelAt(host, "", 0, 12, 32, 24);
                row.Input = new TextBox { MaxLength = 200, BorderStyle = BorderStyle.FixedSingle };
                row.Input.SetBounds(36, 4, 320, 36);
                row.Input.Font = new Font("Segoe UI", 10);
                row.Input.BackColor = Color.FromArgb(31, 31, 35);
                row.Input.ForeColor = Color.FromArgb(226, 226, 232);
                host.Controls.Add(row.Input);
                SetCue(row.Input, L.T("Write your word", "Kelimeni yaz"));
                row.Input.Text = slot.Text ?? "";
                row.Input.TextChanged += delegate { slot.Text = row.Input.Text; Save(); };
                row.Ms = new MillisecondBox();
                row.MsLabel = SetupInterval(host, row.Ms, 368, 4, 100);
                row.Ms.Value = slot.Delay;
                row.Ms.ValueChanged += delegate { slot.Delay = row.Ms.Value; Save(); };
                row.Remove = new DarkButton();
                SetupButton(host, row.Remove, 512, 0, 44, 44);
                row.Remove.Text = "×";
                row.Remove.AccessibleName = "Remove word";
                row.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    words.Remove(slot);
                    if (words.Count == 0) words.Add(new WordSlot { Text = "", Delay = 100 });
                    Save(); Post(RebuildAndRefresh);
                };
                wordRows.Add(row);
            }
            addWordButton.SetBounds(24, 52 + words.Count * RowHeight, 554, 44);
            addWordButton.Enabled = words.Count < MaxSlots;
            addWordButton.BringToFront();
        }

        private void BuildStepRows()
        {
            for (int i = 0; i < steps.Count; i++)
            {
                StepSlot slot = steps[i];
                int position = i;
                var row = new StepRow { Slot = slot, Position = position };
                var host = new Panel { BackColor = Color.FromArgb(24, 24, 27) };
                host.SetBounds(24, i * StepRowHeight, 600, 52);
                stepsHost.Controls.Add(host);
                row.Host = host;
                row.Index = LabelAt(host, "", 0, 15, 28, 24);

                row.KindButton = new DarkButton();
                SetupButton(host, row.KindButton, 32, 4, 110, 36);
                row.KindButton.Font = new Font("Segoe UI", 9);
                row.KindButton.AccessibleName = "Step type";
                row.KindButton.Click += delegate
                {
                    if (Busy) return;
                    slot.Kind = (slot.Kind + 1) % 3;
                    Save(); RefreshStepRow(row);
                };

                row.KeyButton = new DarkButton();
                SetupButton(host, row.KeyButton, 150, 0, 240, 44);
                row.KeyButton.Click += delegate { BeginCapture(2000 + position); };

                row.ClickButton = new DarkButton();
                SetupButton(host, row.ClickButton, 150, 4, 150, 36);
                row.ClickButton.Font = new Font("Segoe UI", 9);
                row.ClickButton.Click += delegate
                {
                    if (Busy) return;
                    slot.Right = !slot.Right;
                    Save(); RefreshStepRow(row);
                };

                row.Input = new TextBox { MaxLength = 200, BorderStyle = BorderStyle.FixedSingle };
                row.Input.SetBounds(150, 4, 240, 36);
                row.Input.Font = new Font("Segoe UI", 10);
                row.Input.BackColor = Color.FromArgb(31, 31, 35);
                row.Input.ForeColor = Color.FromArgb(226, 226, 232);
                host.Controls.Add(row.Input);
                SetCue(row.Input, L.T("Write your word", "Kelimeni yaz"));
                row.Input.Text = slot.Text ?? "";
                row.Input.TextChanged += delegate { slot.Text = row.Input.Text; Save(); };

                row.Ms = new MillisecondBox();
                row.MsLabel = SetupInterval(host, row.Ms, 392, 4, 80);
                row.Ms.Value = slot.Interval;
                row.Ms.ValueChanged += delegate { slot.Interval = row.Ms.Value; Save(); };

                row.Up = new DarkButton();
                SetupButton(host, row.Up, 520, 4, 28, 18);
                row.Up.Compact = true;
                row.Up.Font = new Font("Segoe UI", 7, FontStyle.Bold);
                row.Up.Text = "▲"; row.Up.AccessibleName = "Move up";
                row.Up.Click += delegate { MoveStep(position, -1); };
                row.Down = new DarkButton();
                SetupButton(host, row.Down, 520, 26, 28, 18);
                row.Down.Compact = true;
                row.Down.Font = new Font("Segoe UI", 7, FontStyle.Bold);
                row.Down.Text = "▼"; row.Down.AccessibleName = "Move down";
                row.Down.Click += delegate { MoveStep(position, 1); };
                row.Remove = new DarkButton();
                SetupButton(host, row.Remove, 554, 0, 40, 44);
                row.Remove.Text = "×"; row.Remove.AccessibleName = "Remove step";
                row.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    steps.Remove(slot);
                    if (steps.Count == 0) steps.Add(new StepSlot { Kind = 0, Interval = 100 });
                    Save(); Post(RebuildAndRefresh);
                };
                stepRows.Add(row);
                RefreshStepRow(row);
            }
            addStepButton.SetBounds(24, steps.Count * StepRowHeight, 554, 44);
            addStepButton.Enabled = steps.Count < MaxSlots;
            addStepButton.BringToFront();
        }

        private void SetLanguage(bool turkish)
        {
            if (Busy || languageTurkish == turkish) return;
            languageTurkish = turkish;
            L.Turkish = turkish;
            contextPause.SetLanguage(turkish);
            Save();
            RebuildRows();
            ApplyTexts();
            RefreshView();
        }

        private void ApplyTexts()
        {
            Text = "LIFIUM";
            subtitle.Text = L.T("KEYBOARD · AUTO CLICKER · COMBO", "KLAVYE · OTOMATİK TIKLAYICI · COMBO");
            keyboardPage.Text = L.T("Keyboard", "Klavye");
            mousePage.Text = L.T("Auto Clicker", "Oto Tıklayıcı");
            comboPage.Text = L.T("Combo", "Combo");
            tabs.UpdateTexts();

            languageTr.Selected = languageTurkish;
            languageEn.Selected = !languageTurkish;

            keysMode.Text = L.T("Keys", "Tuşlar");
            textMode.Text = L.T("Text", "Metin");
            perKeyToggle.Text = L.T("I wanna use different type of times on each key's", "Her tuş için farklı süre kullanmak istiyorum");
            sharedIntervalLabel.Text = L.T("Shared interval", "Ortak aralık");
            chainToggle.Text = L.T("write my word after the other one is complete", "kelimemi diğeri tamamlandıktan sonra yaz");
            textRepeatButton.Text = L.T("Repeat", "Tekrarla");
            comboOrderButton.Text = L.T("In order", "Sırayla");
            comboParallelButton.Text = L.T("At the same time", "Aynı anda");
            comboRepeatButton.Text = L.T("Repeat", "Tekrarla");
            addKeyButton.Text = L.T("+ Add key", "+ Tuş ekle");
            addWordButton.Text = L.T("+ Add word", "+ Kelime ekle");
            addStepButton.Text = L.T("+ Add step", "+ Adım ekle");
            mouseButtonLabel.Text = L.T("Mouse button", "Fare tuşu");
            mouseIntervalLabel.Text = L.T("Click interval", "Tıklama aralığı");
            toggleLabel.Text = L.T("TOGGLE SHORTCUT", "KISAYOL TUŞU");
        }

        private void RefreshView()
        {
            if (!ready) return;
            bool busy = Busy;
            syncing = true;
            try
            {
                keysMode.Selected = keyboardMode == 0;
                textMode.Selected = keyboardMode == 1;
                keysHost.Visible = keyboardMode == 0;
                textHost.Visible = keyboardMode == 1;
                perKeyToggle.Selected = perKeyTiming;
                sharedIntervalLabel.Visible = !perKeyTiming;
                sharedInterval.Visible = !perKeyTiming;
                sharedIntervalMs.Visible = !perKeyTiming;
                chainToggle.Selected = chainWords && words.Count > 1;
                chainToggle.Enabled = !busy && words.Count > 1;
                textRepeatButton.Selected = textRepeatOn;
                comboOrderButton.Selected = comboMode == 0;
                comboParallelButton.Selected = comboMode == 1;
                comboRepeatButton.Selected = comboRepeatOn;
                comboRepeatButton.Enabled = !busy && comboMode == 0;
                int index = mouse == null ? 0 : mouse.Kind == BindingKind.LeftMouse ? 1 : 2;
                mouseButton.Text = index == 0 ? L.T("Choose a mouse button...", "Bir fare tuşu seç...")
                    : index == 1 ? L.T("Left click", "Sol tık") : L.T("Right click", "Sağ tık");
                mouseButton.Selected = index != 0;
                mouseButton.Enabled = !busy;

                keysMode.Enabled = !busy;
                textMode.Enabled = !busy;
                perKeyToggle.Enabled = !busy;
                sharedInterval.Enabled = !busy;
                toggleKeyButton.Enabled = !busy;
                mouseInterval.Enabled = !busy;
                addKeyButton.Enabled = !busy && keys.Count < MaxSlots;
                addWordButton.Enabled = !busy && words.Count < MaxSlots;
                addStepButton.Enabled = !busy && steps.Count < MaxSlots;
                languageTr.Enabled = !busy;
                languageEn.Enabled = !busy;
                comboOrderButton.Enabled = !busy;
                comboParallelButton.Enabled = !busy;
            }
            finally { syncing = false; }

            toggleKeyButton.Text = capture == 1 ? L.T("Press a key...", "Bir tuşa bas...") : toggleKey.Name;
            toggleKeyButton.Selected = capture == 1;

            foreach (KeyRow row in keyRows) RefreshKeyRow(row);
            foreach (WordRow row in wordRows) RefreshWordRow(row);
            foreach (StepRow row in stepRows) RefreshStepRow(row);

            bool stopping = !running && runner.IsRunning;
            startButton.Text = stopping ? L.T("Stopping...", "Durduruluyor...") : busy ? L.T("Stop", "Durdur") : L.T("Start", "Başlat");
            status.Text = capture != 0 ? L.T("Press a key. Escape cancels.", "Bir tuşa bas. Escape iptal eder.")
                : stopping ? L.T("Stopping the run...", "Çalışma durduruluyor...")
                : pending ? string.Format(L.T("Starting in {0} seconds...", "{0} saniye içinde başlıyor..."), L.Number(seconds))
                : running ? (phaseText == null ? L.T("Running", "Çalışıyor") : L.T("Running · ", "Çalışıyor · ") + phaseText)
                : L.T("Ready", "Hazır");
            status.ForeColor = running ? Color.White : Muted;
        }

        private void RefreshKeyRow(KeyRow row)
        {
            int slot = 1000 + row.Position;
            row.Index.Text = (row.Position + 1).ToString("00", CultureInfo.InvariantCulture);
            row.KeyButton.Text = capture == slot ? L.T("Press a key...", "Bir tuşa bas...")
                : row.Slot.Key == null ? L.T("Assign key", "Tuş ata") : row.Slot.Key.Name;
            row.KeyButton.Selected = capture == slot;
            row.KeyButton.Enabled = !Busy;
            row.Ms.Visible = perKeyTiming;
            row.MsLabel.Visible = perKeyTiming;
            row.Ms.Enabled = !Busy;
            row.Remove.Enabled = !Busy;
        }

        private void RefreshWordRow(WordRow row)
        {
            row.Index.Text = (row.Position + 1).ToString("00", CultureInfo.InvariantCulture);
            row.Input.Enabled = !Busy;
            row.Ms.Enabled = !Busy;
            row.Remove.Enabled = !Busy;
        }

        private void RefreshStepRow(StepRow row)
        {
            bool isKey = row.Slot.Kind == 0, isClick = row.Slot.Kind == 1, isText = row.Slot.Kind == 2;
            row.KindButton.Text = isKey ? L.T("Key", "Tuş") : isClick ? L.T("Click", "Tık") : L.T("Text", "Metin");
            row.KeyButton.Visible = isKey;
            row.ClickButton.Visible = isClick;
            row.Input.Visible = isText;
            row.Index.Text = (row.Position + 1).ToString("00", CultureInfo.InvariantCulture);
            if (isKey)
            {
                int slot = 2000 + row.Position;
                row.KeyButton.Text = capture == slot ? L.T("Press a key...", "Bir tuşa bas...")
                    : row.Slot.Key == null ? L.T("Assign key", "Tuş ata") : row.Slot.Key.Name;
                row.KeyButton.Selected = capture == slot;
            }
            if (isClick) row.ClickButton.Text = row.Slot.Right ? L.T("Right click", "Sağ tık") : L.T("Left click", "Sol tık");
            row.KindButton.Enabled = !Busy;
            row.KeyButton.Enabled = !Busy;
            row.ClickButton.Enabled = !Busy;
            row.Input.Enabled = !Busy;
            row.Ms.Enabled = !Busy;
            row.Remove.Enabled = !Busy;
            row.Up.Enabled = !Busy && row.Position > 0;
            row.Down.Enabled = !Busy && row.Position < steps.Count - 1;
        }

        private bool Busy { get { return running || pending || runner.IsRunning; } }

        private void Toggle(bool fromButton)
        {
            if (contextNoticeVisible)
            {
                if (fromButton) return;
                if (runner.IsRunning) { Notice(L.T("Stopping the previous run...", "Önceki çalışma durduruluyor...")); return; }
                if (AltOrWindowsHeld()) return;
                DismissContextNotice();
            }
            if (Busy) { Stop(); return; }
            capture = 0;
            if (!PrepareRun()) return;
            if (fromButton) { pending = true; seconds = 3; countdown.Start(); RefreshView(); }
            else StartPrepared();
        }

        private bool PrepareRun()
        {
            if (AltOrWindowsHeld()) { Notice(L.T("Release Alt and Windows keys before starting.", "Başlatmadan önce Alt ve Windows tuşlarını bırak.")); return false; }
            if (runner.IsRunning) { Notice(L.T("Stopping the previous run...", "Önceki çalışma durduruluyor...")); return false; }
            if (tabs.SelectedTab == keyboardPage)
            {
                if (keyboardMode == 0)
                {
                    var list = new List<MacroAction>();
                    foreach (KeySlot slot in keys)
                    {
                        if (slot.Key == null) continue;
                        list.Add(new PressAction(new Binding(slot.Key), Interval(slot.Interval)));
                    }
                    if (list.Count == 0) { Notice(L.T("Add at least one key.", "En az bir tuş ekle.")); return false; }
                    actions = list; concurrent = true; repeat = true;
                }
                else
                {
                    var list = new List<MacroAction>();
                    int count = chainWords && words.Count > 1 ? words.Count : 1;
                    decimal previous = 0;
                    for (int i = 0; i < count; i++)
                    {
                        WordSlot slot = words[i];
                        if (string.IsNullOrEmpty(slot.Text)) { Notice(L.T("Write a word in every slot.", "Her alana bir kelime yaz.")); return false; }
                        if (i > 0 && slot.Delay <= previous)
                        {
                            Notice(L.T("Each word's time must be greater than the previous one.", "Her kelimenin süresi bir öncekinden büyük olmalı."));
                            return false;
                        }
                        previous = slot.Delay;
                        list.Add(new TextAction(slot.Text, Interval(slot.Delay)));
                    }
                    actions = list; concurrent = false; repeat = textRepeatOn;
                }
            }
            else if (tabs.SelectedTab == mousePage)
            {
                if (mouse == null) { Notice(L.T("Choose a mouse button first.", "Önce bir fare tuşu seç.")); return false; }
                actions = new List<MacroAction> { new PressAction(mouse, Interval(mouseInterval.Value)) };
                concurrent = true; repeat = true;
            }
            else
            {
                var list = new List<MacroAction>();
                foreach (StepSlot slot in steps)
                {
                    if (slot.Kind == 0)
                    {
                        if (slot.Key == null) { Notice(L.T("Assign a key to every Key step.", "Her Tuş adımına bir tuş ata.")); return false; }
                        list.Add(new PressAction(new Binding(slot.Key), Interval(slot.Interval)));
                    }
                    else if (slot.Kind == 1)
                    {
                        list.Add(new PressAction(new Binding(slot.Right ? BindingKind.RightMouse : BindingKind.LeftMouse), Interval(slot.Interval)));
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(slot.Text)) { Notice(L.T("Write a word in every Text step.", "Her Metin adımına bir kelime yaz.")); return false; }
                        list.Add(new TextAction(slot.Text, Interval(slot.Interval)));
                    }
                }
                if (list.Count == 0) { Notice(L.T("Add at least one step.", "En az bir adım ekle.")); return false; }
                actions = list;
                concurrent = comboMode == 1;
                repeat = comboMode == 1 ? true : comboRepeatOn;
            }
            activeMouse = false;
            foreach (MacroAction action in actions)
            {
                var press = action as PressAction;
                if (press != null && press.Binding.IsMouse) activeMouse = true;
            }
            return true;
        }

        private static int Interval(decimal value)
        {
            if (value < 1) return 1;
            if (value > int.MaxValue) return int.MaxValue;
            return (int)value;
        }

        private void StartPrepared()
        {
            if (AltOrWindowsHeld()) { Stop(); Notice(L.T("Stopped: Alt or Windows key is pressed.", "Durduruldu: Alt veya Windows tuşuna basıldı.")); return; }
            if (activeMouse && MouseOverLifium()) { Stop(); Notice(L.T("Move the pointer outside Lifium, then start.", "İmleci Lifium'un dışına taşı ve başlat.")); return; }
            targetWindow = Native.GetForegroundWindow();
            targetDisplay = Screen.FromPoint(Cursor.Position).DeviceName;
            if (targetWindow == IntPtr.Zero) { Stop(); Notice(L.T("Choose a target window first.", "Önce hedef pencereyi seç.")); return; }
            try
            {
                running = true; phaseText = null; runError = null;
                runner.Start(actions, concurrent, repeat, delegate
                {
                    if (Native.GetForegroundWindow() != targetWindow)
                    {
                        Post(delegate { StopForContextChange(true); });
                        return false;
                    }
                    return Screen.FromPoint(Cursor.Position).DeviceName == targetDisplay;
                });
                guard.Start();
                RefreshView();
            }
            catch (Exception ex) { running = false; Fail(ex); }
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
                Stop(); Notice(L.T("Stopped: Alt/Windows or window/display changed.", "Durduruldu: Alt/Windows veya pencere/ekran değişti."));
                return false;
            }
            return true;
        }

        private bool MouseOverLifium()
        {
            if (!activeMouse || !Visible || WindowState == FormWindowState.Minimized) return false;
            var cursor = Cursor.Position;
            var window = Native.WindowFromPoint(new Native.Point { x = cursor.X, y = cursor.Y });
            IntPtr root = Native.GetAncestor(window, 2);
            return root == Handle || Native.GetAncestor(root, 3) == Handle;
        }

        internal void ReleaseInputs() { if (runner != null) runner.Stop(); }

        internal void Stop()
        {
            running = false; pending = false;
            countdown.Stop(); guard.Stop();
            ReleaseInputs();
            if (!closing && ready) RefreshView();
        }

        private void StopForContextChange(bool interrupted)
        {
            bool show = interrupted || running || pending || (runner != null && runner.IsRunning);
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
            Stop(); Notice(L.T("Input could not be sent.", "Girdi gönderilemedi."));
            MessageBox.Show(ex.Message, "Lifium", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Notice(string text) { status.Text = text; status.ForeColor = Color.FromArgb(190, 190, 190); }

        private void BeginCapture(int slot) { if (Busy) return; Stop(); capture = slot; RefreshView(); }

        private void Assign(int slot, KeySpec key)
        {
            if (slot == 1) toggleKey = key;
            else if (slot >= 1000 && slot < 2000) { int index = slot - 1000; if (index < keys.Count) keys[index].Key = key; }
            else { int index = slot - 2000; if (index < steps.Count) steps[index].Key = key; }
            Save(); RefreshView();
        }

        private string AssignmentError(int slot, KeySpec key)
        {
            if (slot == 1)
            {
                if (key.Modifier) return L.T("Choose a single key.", "Tek bir tuş seç.");
                if (key.Vk == 0x12 || key.Vk == 0x5b || key.Vk == 0x5c) return L.T("Alt and Windows keys stop the app.", "Alt ve Windows tuşları uygulamayı durdurur.");
            }
            if (key.Same(toggleKey)) return L.T("That key is the toggle shortcut.", "Bu tuş kısayol tuşu.");
            if (slot >= 1000 && slot < 2000)
            {
                for (int i = 0; i < keys.Count; i++)
                    if (i != slot - 1000 && key.Same(keys[i].Key)) return L.T("That key is already used by another key.", "Bu tuş başka bir tuşta kullanılıyor.");
            }
            else if (slot >= 2000)
            {
                for (int i = 0; i < steps.Count; i++)
                    if (i != slot - 2000 && steps[i].Kind == 0 && key.Same(steps[i].Key)) return L.T("That key is already used by another step.", "Bu tuş başka bir adımda kullanılıyor.");
            }
            else
            {
                for (int i = 0; i < keys.Count; i++)
                    if (key.Same(keys[i].Key)) return L.T("That key is used by a keyboard slot.", "Bu tuş bir klavye alanında kullanılıyor.");
                for (int i = 0; i < steps.Count; i++)
                    if (steps[i].Kind == 0 && key.Same(steps[i].Key)) return L.T("That key is used by a combo step.", "Bu tuş bir combo adımında kullanılıyor.");
            }
            return null;
        }

        private void Post(Action action)
        {
            if (closing || !IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((Action)delegate { if (!closing) action(); }); } catch (InvalidOperationException) { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref dark, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref dark, 4); } catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            hookProc = KeyboardHook;
            hook = Native.SetWindowsHookEx(13, hookProc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
            {
                MessageBox.Show(L.T("The global keyboard shortcut could not be installed. Please reopen Lifium.", "Genel klavye kısayolu kurulamadı. Lifium'u yeniden aç."), Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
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
                if (down && Busy && (key.vk == 0x12 || key.vk == 0xa4 || key.vk == 0xa5 || key.vk == 0x5b || key.vk == 0x5c))
                {
                    runner.Stop();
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
                        else if (!KeySpec.Supported((int)key.vk, key.scan)) Post(delegate { Notice(L.T("This key is not supported. Choose another key.", "Bu tuş desteklenmiyor. Başka bir tuş seç.")); });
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

        private static Label LabelAt(Control parent, string text, int x, int y, int w, int h)
        {
            var label = new Label { Text = text, BackColor = Color.Transparent, ForeColor = Muted };
            label.SetBounds(x, y, w, h);
            parent.Controls.Add(label);
            return label;
        }

        private static void SetupButton(Control parent, Button button, int x, int y, int w, int h)
        {
            button.SetBounds(x, y, w, h);
            button.BackColor = Color.FromArgb(28, 28, 32);
            button.ForeColor = Color.FromArgb(235, 235, 238);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(53, 53, 59);
            button.Cursor = Cursors.Hand;
            parent.Controls.Add(button);
        }

        private static Label SetupInterval(Control parent, MillisecondBox control, int x, int y, int width)
        {
            control.SetBounds(x, y, width, 36);
            control.Font = new Font("Segoe UI", 11);
            control.AccessibleName = "Interval in milliseconds";
            control.MaxLength = 10;
            parent.Controls.Add(control);
            return LabelAt(parent, "ms", x + width + 8, y + 6, 34, 24);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string appName, string idList);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static void SetCue(TextBox box, string text)
        {
            try { SendMessage(box.Handle, 0x1501, (IntPtr)1, text); } catch { }
        }

        private void ApplyTheme(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is DarkButton) { control.ForeColor = Color.FromArgb(235, 235, 238); }
                else if (control is TextBox || control is ComboBox) { control.BackColor = Color.FromArgb(31, 31, 35); control.ForeColor = Color.FromArgb(226, 226, 232); }
                else if (control is Label) { control.BackColor = Color.Transparent; control.ForeColor = Color.FromArgb(169, 169, 180); }
                else if (!(control is PageHost)) { control.BackColor = Color.FromArgb(24, 24, 27); control.ForeColor = Color.FromArgb(226, 226, 232); }
                ApplyTheme(control);
            }
        }

        private static decimal ParseNumber(string value, decimal fallback)
        {
            decimal parsed;
            if (!decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) || parsed < 1 || parsed > int.MaxValue) return fallback;
            return parsed;
        }

        private static string EncodeStep(StepSlot slot)
        {
            string head;
            if (slot.Kind == 0) head = "key:" + (slot.Key == null ? "none" : slot.Key.Encode());
            else if (slot.Kind == 1) head = "click:" + (slot.Right ? "right" : "left");
            else head = "text:" + (slot.Text ?? "");
            return head + "|" + slot.Interval.ToString(CultureInfo.InvariantCulture);
        }

        private static StepSlot DecodeStep(string value)
        {
            int bar = value.LastIndexOf('|');
            if (bar < 0) return null;
            var slot = new StepSlot { Interval = ParseNumber(value.Substring(bar + 1), 100) };
            string head = value.Substring(0, bar);
            if (head.StartsWith("key:", StringComparison.Ordinal))
            {
                slot.Kind = 0;
                string encoded = head.Substring(4);
                slot.Key = encoded == "none" ? null : KeySpec.Decode(encoded);
            }
            else if (head.StartsWith("click:", StringComparison.Ordinal))
            {
                slot.Kind = 1;
                slot.Right = head.Substring(6) == "right";
            }
            else if (head.StartsWith("text:", StringComparison.Ordinal))
            {
                slot.Kind = 2;
                slot.Text = head.Substring(5);
            }
            else return null;
            return slot;
        }

        private void Save()
        {
            if (!ready || building) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(configPath));
                var lines = new List<string>();
                lines.Add("Lifium.Settings.5");
                lines.Add("lang=" + (languageTurkish ? "tr" : "en"));
                lines.Add("toggle=" + toggleKey.Encode());
                lines.Add("keyboardmode=" + keyboardMode.ToString(CultureInfo.InvariantCulture));
                lines.Add("perkey=" + (perKeyTiming ? "1" : "0"));
                lines.Add("keyinterval=" + sharedInterval.Value.ToString(CultureInfo.InvariantCulture));
                foreach (KeySlot slot in keys)
                    lines.Add("key=" + (slot.Key == null ? "none" : slot.Key.Encode()) + "|" + slot.Interval.ToString(CultureInfo.InvariantCulture));
                lines.Add("mouse=" + (mouse == null ? "none" : mouse.Encode()));
                lines.Add("mouseinterval=" + mouseInterval.Value.ToString(CultureInfo.InvariantCulture));
                lines.Add("chain=" + (chainWords ? "1" : "0"));
                lines.Add("textrepeat=" + (textRepeatOn ? "1" : "0"));
                foreach (WordSlot slot in words) lines.Add("word=" + (slot.Text ?? "") + "|" + slot.Delay.ToString(CultureInfo.InvariantCulture));
                lines.Add("combomode=" + comboMode.ToString(CultureInfo.InvariantCulture));
                lines.Add("combrepeat=" + (comboRepeatOn ? "1" : "0"));
                foreach (StepSlot slot in steps) lines.Add("step=" + EncodeStep(slot));
                File.WriteAllLines(configPath, lines.ToArray());
            }
            catch { }
        }

        private void ResetDefaults()
        {
            keys.Clear(); keys.Add(new KeySlot { Interval = 100 });
            words.Clear(); words.Add(new WordSlot { Text = "", Delay = 100 });
            steps.Clear(); steps.Add(new StepSlot { Kind = 0, Interval = 100 });
            sharedInterval.Value = 100;
            mouseInterval.Value = 100;
            toggleKey = KeySpec.FromVk(0x50);
            mouse = null;
            perKeyTiming = true; chainWords = true; textRepeatOn = false; comboRepeatOn = true;
            keyboardMode = 0; comboMode = 0; languageTurkish = false;
            L.Turkish = false;
        }

        private void LoadSettings()
        {
            building = true;
            try
            {
                ResetDefaults();
                if (!File.Exists(configPath)) return;
                string[] lines = File.ReadAllLines(configPath);
                if (lines.Length == 0 || lines[0] != "Lifium.Settings.5") return;

                var keySlots = new List<KeySlot>();
                var wordSlots = new List<WordSlot>();
                var stepSlots = new List<StepSlot>();
                bool turkish = false, perKey = true, chain = true, textRepeatValue = false, comboRepeatValue = true;
                int keyboard = 0, combo = 0;
                KeySpec toggle = toggleKey;
                string mouseValue = "none";
                decimal mouseMs = 100, sharedMs = 100;

                foreach (string line in lines)
                {
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    string name = line.Substring(0, split);
                    string value = line.Substring(split + 1);
                    switch (name)
                    {
                        case "lang": turkish = value == "tr"; break;
                        case "toggle": toggle = KeySpec.Decode(value); break;
                        case "keyboardmode": keyboard = value == "1" ? 1 : 0; break;
                        case "perkey": perKey = value == "1"; break;
                        case "keyinterval": sharedMs = ParseNumber(value, 100); break;
                        case "mouse": mouseValue = value; break;
                        case "mouseinterval": mouseMs = ParseNumber(value, 100); break;
                        case "chain": chain = value == "1"; break;
                        case "textrepeat": textRepeatValue = value == "1"; break;
                        case "combomode": combo = value == "1" ? 1 : 0; break;
                        case "combrepeat": comboRepeatValue = value == "1"; break;
                        case "key":
                        {
                            int bar = value.LastIndexOf('|');
                            if (bar <= 0 || keySlots.Count >= MaxSlots) break;
                            string encoded = value.Substring(0, bar);
                            keySlots.Add(new KeySlot { Key = encoded == "none" ? null : KeySpec.Decode(encoded), Interval = ParseNumber(value.Substring(bar + 1), 100) });
                            break;
                        }
                        case "word":
                        {
                            int bar = value.LastIndexOf('|');
                            if (bar < 0 || wordSlots.Count >= MaxSlots) break;
                            wordSlots.Add(new WordSlot { Text = value.Substring(0, bar), Delay = ParseNumber(value.Substring(bar + 1), 100) });
                            break;
                        }
                        case "step":
                        {
                            StepSlot slot = DecodeStep(value);
                            if (slot != null && stepSlots.Count < MaxSlots) stepSlots.Add(slot);
                            break;
                        }
                    }
                }

                if (toggle.Modifier || toggle.Vk == 0x12 || toggle.Vk == 0x5b || toggle.Vk == 0x5c) toggle = KeySpec.FromVk(0x50);
                toggleKey = toggle;
                languageTurkish = turkish;
                perKeyTiming = perKey;
                chainWords = chain;
                textRepeatOn = textRepeatValue;
                comboRepeatOn = comboRepeatValue;
                keyboardMode = keyboard;
                comboMode = combo;
                sharedInterval.Value = sharedMs;
                mouseInterval.Value = mouseMs;
                mouse = mouseValue == "left" ? new Binding(BindingKind.LeftMouse) : mouseValue == "right" ? new Binding(BindingKind.RightMouse) : null;

                keys.Clear();
                if (keySlots.Count == 0) keys.Add(new KeySlot { Interval = sharedMs }); else keys.AddRange(keySlots);
                words.Clear();
                if (wordSlots.Count == 0) words.Add(new WordSlot { Text = "", Delay = 100 }); else words.AddRange(wordSlots);
                steps.Clear();
                if (stepSlots.Count == 0) steps.Add(new StepSlot { Kind = 0, Interval = 100 }); else steps.AddRange(stepSlots);
            }
            catch { ResetDefaults(); }
            finally
            {
                building = false;
                L.Turkish = languageTurkish;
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
            SystemEvents.SessionSwitch -= SessionSwitch;
            SystemEvents.PowerModeChanged -= PowerModeChanged;
            SystemEvents.DisplaySettingsChanging -= DisplaySettingsChanging;
            countdown.Dispose(); guard.Dispose();
            if (runner != null) runner.Dispose();
            contextPause.Dispose();
            if (applicationIcon != null) applicationIcon.Dispose();
            base.OnFormClosing(e);
        }
    }
}
