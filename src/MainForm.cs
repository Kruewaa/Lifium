// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Lifium
{
    internal sealed class MainForm : Form, IBackdropHost
    {
        private const int MaxSlots = 20;

        private sealed class KeySlot { internal KeySpec Key; internal decimal Interval; }
        private sealed class WordSlot { internal string Text; internal decimal Delay; }
        private sealed class StepSlot { internal int Kind; internal KeySpec Key; internal bool Right; internal string Text; internal decimal Interval; }

        private sealed class KeyRow
        {
            internal KeySlot Slot; internal int Position; internal GlassRow Host;
            internal Label Index; internal DarkButton KeyButton; internal MsPill Ms;
            internal DarkButton Copy, Remove;
        }
        private sealed class WordRow
        {
            internal WordSlot Slot; internal int Position; internal GlassRow Host;
            internal Label Index; internal GlassField Input; internal MsPill Ms;
            internal DarkButton Copy, Remove;
        }
        private sealed class StepRow
        {
            internal StepSlot Slot; internal int Position; internal GlassRow Host;
            internal Label Index; internal DarkButton KindButton, KeyButton, ClickButton;
            internal GlassField Input; internal MsPill Ms;
            internal DarkButton Up, Down, Copy, Remove;
        }

        private readonly List<KeySlot> keys = new List<KeySlot>();
        private readonly List<WordSlot> words = new List<WordSlot>();
        private readonly List<StepSlot> steps = new List<StepSlot>();
        private readonly List<KeyRow> keyRows = new List<KeyRow>();
        private readonly List<WordRow> wordRows = new List<WordRow>();
        private readonly List<StepRow> stepRows = new List<StepRow>();

        private readonly Runner runner;
        private readonly ContextPauseOverlay contextPause = new ContextPauseOverlay();

        // ── Glass chrome ───────────────────────────────────────────────────
        private readonly GlassCard header = new GlassCard(), content = new GlassCard(), footer = new GlassCard();
        private readonly TextLine logo = new TextLine(), subtitle = new TextLine(), footerCaption = new TextLine();
        private readonly Segmented tabs = new Segmented(), subTabs = new Segmented(), langTabs = new Segmented();
        private readonly GlassList keysList = new GlassList(), textList = new GlassList(), stepsList = new GlassList();
        private readonly DarkButton perKeyToggle = new DarkButton(), chainToggle = new DarkButton();
        private readonly DarkButton textRepeat = new DarkButton();
        private readonly DarkButton addKey = new DarkButton(), addWord = new DarkButton(), addStep = new DarkButton();
        private readonly DarkButton toggleKeyButton = new DarkButton(), startButton = new DarkButton();
        private readonly DarkButton mouseButton = new DarkButton();
        private readonly DarkButton minimize = new DarkButton(), close = new DarkButton();
        private readonly MsPill sharedInterval = new MsPill(), mouseInterval = new MsPill();
        private readonly StatusLine status = new StatusLine();
        private Label sharedLabel, mouseButtonLabel, mouseIntervalLabel, mouseHint, comboCaption;

        private Bitmap backdrop;
        private static Bitmap noise;

        private readonly System.Windows.Forms.Timer countdown = new System.Windows.Forms.Timer(), guard = new System.Windows.Forms.Timer();
        private readonly HashSet<int> physicalDown = new HashSet<int>(), swallowed = new HashSet<int>();
        private Native.HookProc hookProc;
        private IntPtr hook;
        private Icon applicationIcon;

        private KeySpec toggleKey = KeySpec.FromVk(0x50);
        private Binding mouse;
        private bool perKeyTiming = true, chainWords = true, textRepeatOn;
        private int keyboardMode;
        private bool languageTurkish;
        private List<MacroAction> actions = new List<MacroAction>();
        private bool concurrent, repeat, activeMouse;
        private bool running, pending, closing, syncing, ready, building, contextNoticeVisible;
        private int capture, seconds;
        private string phaseText, runError;
        private IntPtr targetWindow;
        private string targetDisplay;
        private readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lifium", "settings.txt");

        internal MainForm()
        {
            using (var screen = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = screen.DpiX / 96f;

            SuspendLayout();
            Text = "LIFIUM";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = true;
            DoubleBuffered = true;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
            BackColor = Theme.Base;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(760), Theme.S(748));
            using (Stream iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lifium.AppIcon"))
            {
                if (iconStream != null)
                {
                    using (var loadedIcon = new Icon(iconStream)) applicationIcon = (Icon)loadedIcon.Clone();
                    Icon = applicationIcon;
                }
            }

            BuildChrome();
            BuildContent();
            BuildFooter();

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
                Stop(); Save(); RefreshView();
            };

            LoadSettings();
            ready = true;
            RebuildRows();
            ApplyTexts();
            RefreshView();
            BuildBackdrop();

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
            ResumeLayout(true);
        }

        // ── Layout ─────────────────────────────────────────────────────────

        private void BuildChrome()
        {
            Controls.Add(header);
            Controls.Add(tabs);
            Controls.Add(content);
            Controls.Add(footer);

            int pad = Theme.Pad;
            header.SetBounds(pad, Theme.S(16), ClientSize.Width - pad * 2, Theme.S(112));
            tabs.SetBounds(pad, header.Bottom + Theme.S(16), header.Width, Theme.S(48));
            content.SetBounds(pad, tabs.Bottom + Theme.S(16), header.Width, Theme.S(380));
            footer.SetBounds(pad, content.Bottom + Theme.S(12), header.Width, Theme.S(132));

            logo.Text = "LIFIUM";
            logo.Font = Theme.Display;
            logo.Tracking = Theme.S(4);
            logo.ForeColor = Theme.Ink;
            logo.SetBounds(Theme.S(20), Theme.S(18), Theme.S(360), Theme.S(40));
            header.Controls.Add(logo);

            subtitle.Font = Theme.Micro;
            subtitle.Tracking = Theme.S(2);
            subtitle.ForeColor = Theme.InkDim;
            subtitle.SetBounds(Theme.S(22), Theme.S(64), Theme.S(430), Theme.S(20));
            header.Controls.Add(subtitle);

            langTabs.Compact = true;
            langTabs.SetLabels("TR", "EN");
            langTabs.SetBounds(header.Width - Theme.S(20) - Theme.S(104), Theme.S(62), Theme.S(104), Theme.S(30));
            langTabs.SelectedIndexChanged += delegate { SetLanguage(langTabs.SelectedIndex == 0); };
            header.Controls.Add(langTabs);

            minimize.Kind = ButtonKind.Ghost;
            minimize.Glyph = Glyph.Minus;
            minimize.Compact = true;
            minimize.AccessibleName = "Minimize";
            minimize.SetBounds(header.Width - Theme.S(20) - Theme.S(64), Theme.S(20), Theme.S(28), Theme.S(28));
            minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
            header.Controls.Add(minimize);

            close.Kind = ButtonKind.Ghost;
            close.Glyph = Glyph.Close;
            close.Compact = true;
            close.AccessibleName = "Close";
            close.SetBounds(header.Width - Theme.S(20) - Theme.S(28), Theme.S(20), Theme.S(28), Theme.S(28));
            close.Click += delegate { Close(); };
            header.Controls.Add(close);

            header.MouseDown += DragWindow;
            logo.MouseDown += DragWindow;
            subtitle.MouseDown += DragWindow;

            tabs.SetLabels("Keyboard", "Auto Clicker", "Combo");
        }

        private void BuildContent()
        {
            int inner = Theme.CardPad;
            int width = content.Width - inner * 2;
            int small = Theme.S(34);

            subTabs.SetLabels("Keys", "Text");
            subTabs.SetBounds(inner, inner, Theme.S(176), small);
            subTabs.SelectedIndexChanged += delegate
            {
                if (!ready || syncing) return;
                SetKeyboardMode(subTabs.SelectedIndex);
            };
            content.Controls.Add(subTabs);

            textRepeat.Kind = ButtonKind.Glass;
            textRepeat.ShowCheck = true;
            textRepeat.SetBounds(inner + width - Theme.S(112), inner, Theme.S(112), small);
            textRepeat.Click += delegate { if (Busy) return; textRepeatOn = !textRepeatOn; Save(); RefreshView(); };
            content.Controls.Add(textRepeat);

            perKeyToggle.Kind = ButtonKind.Glass;
            perKeyToggle.ShowCheck = true;
            perKeyToggle.SetBounds(inner, Theme.S(62), Theme.S(430), Theme.S(40));
            perKeyToggle.Click += delegate { if (Busy) return; perKeyTiming = !perKeyTiming; Save(); RefreshView(); };
            content.Controls.Add(perKeyToggle);

            sharedLabel = MicroLabel(content, "", inner + Theme.S(430) + Theme.S(16), Theme.S(62), Theme.S(110), Theme.S(40));
            sharedInterval.SetBounds(sharedLabel.Right + Theme.S(8), Theme.S(64), Theme.S(104), Theme.S(36));
            sharedInterval.ValueChanged += delegate { if (ready && !building) Save(); };
            content.Controls.Add(sharedInterval);

            chainToggle.Kind = ButtonKind.Glass;
            chainToggle.ShowCheck = true;
            chainToggle.SetBounds(inner, Theme.S(62), Theme.S(560), Theme.S(40));
            chainToggle.Click += delegate { if (Busy) return; chainWords = !chainWords; Save(); RefreshView(); };
            content.Controls.Add(chainToggle);

            keysList.SetBounds(inner, Theme.S(112), width, Theme.S(252));
            content.Controls.Add(keysList);
            textList.SetBounds(inner, Theme.S(112), width, Theme.S(252));
            content.Controls.Add(textList);
            stepsList.SetBounds(inner, Theme.S(46), width, Theme.S(318));
            content.Controls.Add(stepsList);

            addKey.Kind = ButtonKind.Dashed;
            addKey.Click += delegate { AddKey(); };
            keysList.Content.Controls.Add(addKey);

            addWord.Kind = ButtonKind.Dashed;
            addWord.Click += delegate { AddWord(); };
            textList.Content.Controls.Add(addWord);

            addStep.Kind = ButtonKind.Dashed;
            addStep.Click += delegate { AddStep(); };
            stepsList.Content.Controls.Add(addStep);

            comboCaption = MicroLabel(content, "", inner, Theme.S(16), width, Theme.S(20));

            mouseButtonLabel = MicroLabel(content, "", inner, Theme.S(92), width, Theme.S(18));
            mouseButton.Kind = ButtonKind.Glass;
            mouseButton.SetBounds(inner, Theme.S(116), width, Theme.S(56));
            mouseButton.Click += delegate { CycleMouse(); };
            content.Controls.Add(mouseButton);

            mouseIntervalLabel = MicroLabel(content, "", inner, Theme.S(196), width, Theme.S(18));
            mouseInterval.SetBounds(inner, Theme.S(220), Theme.S(128), Theme.S(40));
            mouseInterval.ValueChanged += delegate { if (ready && !building) Save(); };
            content.Controls.Add(mouseInterval);

            mouseHint = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.InkDim,
                Font = Theme.Body,
                TextAlign = ContentAlignment.MiddleLeft
            };
            mouseHint.SetBounds(inner, Theme.S(280), width, Theme.S(24));
            content.Controls.Add(mouseHint);
        }

        private void BuildFooter()
        {
            footerCaption.Font = Theme.Micro;
            footerCaption.Tracking = Theme.S(2);
            footerCaption.ForeColor = Theme.InkDim;
            footerCaption.SetBounds(Theme.S(16), Theme.S(12), Theme.S(400), Theme.S(18));
            footer.Controls.Add(footerCaption);

            toggleKeyButton.Kind = ButtonKind.Glass;
            toggleKeyButton.SetBounds(Theme.S(16), Theme.S(34), Theme.S(320), Theme.S(48));
            toggleKeyButton.Click += delegate { BeginCapture(1); };
            footer.Controls.Add(toggleKeyButton);

            startButton.Kind = ButtonKind.Primary;
            startButton.Font = Theme.BodyStrong;
            int startX = Theme.S(16) + Theme.S(320) + Theme.S(24);
            startButton.SetBounds(startX, Theme.S(34), footer.Width - Theme.S(16) - startX, Theme.S(48));
            startButton.Click += delegate { Toggle(true); };
            footer.Controls.Add(startButton);

            status.SetBounds(Theme.S(16), Theme.S(92), footer.Width - Theme.S(32), Theme.S(26));
            footer.Controls.Add(status);
        }

        private static Label MicroLabel(Control parent, string text, int x, int y, int width, int height)
        {
            var label = new Label
            {
                Text = text,
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.InkMuted,
                Font = Theme.Micro,
                TextAlign = ContentAlignment.MiddleLeft
            };
            label.SetBounds(x, y, width, height);
            parent.Controls.Add(label);
            return label;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        }

        // ── Backdrop ───────────────────────────────────────────────────────

        Bitmap IBackdropHost.BackdropImage { get { return backdrop; } }

        private void BuildBackdrop()
        {
            int width = Math.Max(1, ClientSize.Width);
            int height = Math.Max(1, ClientSize.Height);
            if (backdrop != null && backdrop.Width == width && backdrop.Height == height) return;
            if (backdrop != null) backdrop.Dispose();

            var bitmap = new Bitmap(width, height);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new LinearGradientBrush(
                    new Rectangle(0, 0, width, height + 1),
                    Color.FromArgb(10, 10, 12), Color.FromArgb(4, 4, 5), 90f))
                    g.FillRectangle(fill, 0, 0, width, height);

                Orb(g, Theme.S(150), Theme.S(24), Theme.S(300), 28);
                Orb(g, Theme.S(730), Theme.S(340), Theme.S(360), 16);
                Orb(g, Theme.S(40), Theme.S(700), Theme.S(300), 15);
                Orb(g, Theme.S(560), Theme.S(770), Theme.S(240), 10);

                if (noise == null) noise = BuildNoise();
                using (var grain = new TextureBrush(noise))
                    g.FillRectangle(grain, 0, 0, width, height);
            }
            backdrop = bitmap;
            Invalidate(true);
        }

        private static void Orb(Graphics g, int cx, int cy, int radius, int alpha)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - radius, cy - radius, radius * 2, radius * 2);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterColor = Color.FromArgb(alpha, 255, 255, 255);
                    brush.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                    brush.FocusScales = new PointF(0.08f, 0.08f);
                    g.FillPath(brush, path);
                }
            }
        }

        private static Bitmap BuildNoise()
        {
            var tile = new Bitmap(128, 128);
            var random = new Random(7);
            using (var g = Graphics.FromImage(tile))
            {
                g.Clear(Color.Transparent);
                for (int i = 0; i < 1100; i++)
                {
                    int x = random.Next(128), y = random.Next(128), alpha = random.Next(3, 9);
                    using (var brush = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                        g.FillRectangle(brush, x, y, 1, 1);
                }
            }
            return tile;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (backdrop != null) e.Graphics.DrawImageUnscaled(backdrop, 0, 0);
            else e.Graphics.Clear(Theme.Base);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (var path = Draw.Round(rect, Theme.S(18)))
            using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255), 1f))
                e.Graphics.DrawPath(pen, path);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        private void ApplyCorners()
        {
            if (!IsHandleCreated) return;
            int preference = 2;
            try { DwmSetWindowAttribute(Handle, 33, ref preference, 4); } catch { }
            try
            {
                using (var path = Draw.Round(ClientRectangle, Theme.S(18)))
                    Region = new Region(path);
            }
            catch (ArgumentException) { }
        }

        // ── Rows ───────────────────────────────────────────────────────────

        private static Label RowIndex(GlassRow row, int height)
        {
            var label = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.InkDim,
                Font = Theme.MonoSmall,
                TextAlign = ContentAlignment.MiddleCenter
            };
            label.SetBounds(Theme.S(10), 0, Theme.S(24), height);
            row.Controls.Add(label);
            return label;
        }

        private static DarkButton RowRemove(GlassRow row, int x, int y, int size, string name)
        {
            var button = new DarkButton { Kind = ButtonKind.Ghost, Glyph = Glyph.Close, Compact = true, Dim = 0.35f };
            button.AccessibleName = name;
            button.SetBounds(x, y, size, size);
            row.Controls.Add(button);
            return button;
        }

        private static DarkButton RowCopy(GlassRow row, int x, int y, int size, string name)
        {
            var button = new DarkButton { Kind = ButtonKind.Ghost, Glyph = Glyph.Copy, Compact = true, Dim = 0.3f };
            button.AccessibleName = name;
            button.SetBounds(x, y, size, size);
            row.Controls.Add(button);
            return button;
        }

        private static void WireRow(GlassRow row, DarkButton remove, DarkButton copy)
        {
            row.Watch(row);
            row.HoverChanged += delegate
            {
                remove.Dim = row.Hovered ? 1f : 0.35f;
                if (copy != null) copy.Dim = row.Hovered ? 0.85f : 0.3f;
            };
        }

        private void BuildKeyRows()
        {
            int width = keysList.RowWidth;
            int height = Theme.RowHeight;
            int step = height + Theme.RowGap;
            int removeX = width - Theme.S(40);
            int copyX = removeX - Theme.S(30);
            int msX = copyX - Theme.S(8) - Theme.S(96);
            int fieldWidth = msX - Theme.S(8) - Theme.S(44);

            for (int i = 0; i < keys.Count; i++)
            {
                KeySlot slot = keys[i];
                int position = i;
                var row = new GlassRow();
                row.SetBounds(0, i * step, width, height);
                keysList.Content.Controls.Add(row);

                var item = new KeyRow { Slot = slot, Position = position, Host = row };
                keyRows.Add(item);

                item.Index = RowIndex(row, height);
                item.KeyButton = new DarkButton { Kind = ButtonKind.Glass };
                item.KeyButton.SetBounds(Theme.S(44), Theme.S(4), fieldWidth, Theme.S(40));
                item.KeyButton.Click += delegate { BeginCapture(1000 + position); };
                row.Controls.Add(item.KeyButton);

                item.Ms = new MsPill();
                item.Ms.SetBounds(msX, Theme.S(6), Theme.S(96), Theme.S(36));
                item.Ms.Value = slot.Interval;
                item.Ms.ValueChanged += delegate { slot.Interval = item.Ms.Value; Save(); };
                row.Controls.Add(item.Ms);

                item.Copy = RowCopy(row, copyX, Theme.S(10), Theme.S(28), "Duplicate key");
                item.Copy.Click += delegate { DuplicateKey(slot); };

                item.Remove = RowRemove(row, removeX, Theme.S(8), Theme.S(32), "Remove key");
                item.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    keys.Remove(slot);
                    if (keys.Count == 0) keys.Add(new KeySlot { Interval = sharedInterval.Value });
                    Save(); Post(delegate { RebuildAndRefresh(keysList, -1); });
                };
                WireRow(row, item.Remove, item.Copy);
            }

            addKey.SetBounds(0, keys.Count * step, width, Theme.S(44));
            addKey.Enabled = keys.Count < MaxSlots;
            addKey.BringToFront();
        }

        private void BuildWordRows()
        {
            int width = textList.RowWidth;
            int height = Theme.RowHeight;
            int step = height + Theme.RowGap;
            int removeX = width - Theme.S(40);
            int copyX = removeX - Theme.S(30);
            int msX = copyX - Theme.S(8) - Theme.S(96);
            int fieldWidth = msX - Theme.S(8) - Theme.S(44);

            for (int i = 0; i < words.Count; i++)
            {
                WordSlot slot = words[i];
                int position = i;
                var row = new GlassRow();
                row.SetBounds(0, i * step, width, height);
                textList.Content.Controls.Add(row);

                var item = new WordRow { Slot = slot, Position = position, Host = row };
                wordRows.Add(item);

                item.Index = RowIndex(row, height);
                item.Input = new GlassField();
                item.Input.SetBounds(Theme.S(44), Theme.S(4), fieldWidth, Theme.S(40));
                item.Input.Cue = L.T("Write your word", "Kelimeni yaz");
                item.Input.Text = slot.Text ?? "";
                item.Input.TextChanged += delegate { slot.Text = item.Input.Text; Save(); };
                row.Controls.Add(item.Input);

                item.Ms = new MsPill();
                item.Ms.SetBounds(msX, Theme.S(6), Theme.S(96), Theme.S(36));
                item.Ms.Value = slot.Delay;
                item.Ms.ValueChanged += delegate { slot.Delay = item.Ms.Value; Save(); };
                row.Controls.Add(item.Ms);

                item.Copy = RowCopy(row, copyX, Theme.S(10), Theme.S(28), "Duplicate word");
                item.Copy.Click += delegate { DuplicateWord(slot); };

                item.Remove = RowRemove(row, removeX, Theme.S(8), Theme.S(32), "Remove word");
                item.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    words.Remove(slot);
                    if (words.Count == 0) words.Add(new WordSlot { Text = "", Delay = 100 });
                    Save(); Post(delegate { RebuildAndRefresh(textList, -1); });
                };
                WireRow(row, item.Remove, item.Copy);
            }

            addWord.SetBounds(0, words.Count * step, width, Theme.S(44));
            addWord.Enabled = words.Count < MaxSlots;
            addWord.BringToFront();
        }

        private void BuildStepRows()
        {
            int width = stepsList.RowWidth;
            int height = Theme.RowHeight;
            int step = height + Theme.RowGap;
            int removeX = width - Theme.S(40);
            int copyX = removeX - Theme.S(30);
            int arrowX = copyX - Theme.S(8) - Theme.S(26);
            int msX = arrowX - Theme.S(8) - Theme.S(92);
            int fieldWidth = msX - Theme.S(8) - Theme.S(112);

            for (int i = 0; i < steps.Count; i++)
            {
                StepSlot slot = steps[i];
                int position = i;
                var row = new GlassRow();
                row.SetBounds(0, i * step, width, height);
                stepsList.Content.Controls.Add(row);

                var item = new StepRow { Slot = slot, Position = position, Host = row };
                stepRows.Add(item);

                item.Index = RowIndex(row, height);

                item.KindButton = new DarkButton { Kind = ButtonKind.Glass, Compact = true };
                item.KindButton.AccessibleName = "Step type";
                item.KindButton.SetBounds(Theme.S(40), Theme.S(4), Theme.S(64), Theme.S(40));
                item.KindButton.Click += delegate
                {
                    if (Busy) return;
                    slot.Kind = (slot.Kind + 1) % 3;
                    Save(); RefreshStepRow(item);
                };
                row.Controls.Add(item.KindButton);

                item.KeyButton = new DarkButton { Kind = ButtonKind.Glass };
                item.KeyButton.SetBounds(Theme.S(112), Theme.S(4), fieldWidth, Theme.S(40));
                item.KeyButton.Click += delegate { BeginCapture(2000 + position); };
                row.Controls.Add(item.KeyButton);

                item.ClickButton = new DarkButton { Kind = ButtonKind.Glass };
                item.ClickButton.SetBounds(Theme.S(112), Theme.S(4), fieldWidth, Theme.S(40));
                item.ClickButton.Click += delegate
                {
                    if (Busy) return;
                    slot.Right = !slot.Right;
                    Save(); RefreshStepRow(item);
                };
                row.Controls.Add(item.ClickButton);

                item.Input = new GlassField();
                item.Input.SetBounds(Theme.S(112), Theme.S(4), fieldWidth, Theme.S(40));
                item.Input.Cue = L.T("Write your word", "Kelimeni yaz");
                item.Input.Text = slot.Text ?? "";
                item.Input.TextChanged += delegate { slot.Text = item.Input.Text; Save(); };
                row.Controls.Add(item.Input);

                item.Ms = new MsPill();
                item.Ms.SetBounds(msX, Theme.S(6), Theme.S(92), Theme.S(36));
                item.Ms.Value = slot.Interval;
                item.Ms.ValueChanged += delegate { slot.Interval = item.Ms.Value; Save(); };
                row.Controls.Add(item.Ms);

                item.Up = new DarkButton { Kind = ButtonKind.Ghost, Glyph = Glyph.Up, Compact = true, Dim = 0.6f };
                item.Up.AccessibleName = "Move up";
                item.Up.SetBounds(arrowX, Theme.S(4), Theme.S(26), Theme.S(20));
                item.Up.Click += delegate { MoveStep(position, -1); };
                row.Controls.Add(item.Up);

                item.Down = new DarkButton { Kind = ButtonKind.Ghost, Glyph = Glyph.Down, Compact = true, Dim = 0.6f };
                item.Down.AccessibleName = "Move down";
                item.Down.SetBounds(arrowX, Theme.S(24), Theme.S(26), Theme.S(20));
                item.Down.Click += delegate { MoveStep(position, 1); };
                row.Controls.Add(item.Down);

                item.Copy = RowCopy(row, copyX, Theme.S(10), Theme.S(28), "Duplicate step");
                item.Copy.Click += delegate { DuplicateStep(slot); };

                item.Remove = RowRemove(row, removeX, Theme.S(8), Theme.S(32), "Remove step");
                item.Remove.Click += delegate
                {
                    if (Busy) return;
                    capture = 0;
                    steps.Remove(slot);
                    if (steps.Count == 0) steps.Add(new StepSlot { Kind = 0, Interval = 100 });
                    Save(); Post(delegate { RebuildAndRefresh(stepsList, -1); });
                };

                WireRow(row, item.Remove, item.Copy);
                RefreshStepRow(item);
            }

            addStep.SetBounds(0, steps.Count * step, width, Theme.S(44));
            addStep.Enabled = steps.Count < MaxSlots;
            addStep.BringToFront();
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
            keysList.Sync();
            textList.Sync();
            stepsList.Sync();
        }

        private Control RowHost(GlassList list, int index)
        {
            if (index < 0) return null;
            if (list == keysList) return index < keyRows.Count ? keyRows[index].Host : null;
            if (list == textList) return index < wordRows.Count ? wordRows[index].Host : null;
            if (list == stepsList) return index < stepRows.Count ? stepRows[index].Host : null;
            return null;
        }

        private void RebuildAndRefresh(GlassList list, int animateIndex)
        {
            RebuildRows();
            RefreshView();
            Control target = RowHost(list, animateIndex);
            if (target == null) return;
            list.ScrollToEnd();
            list.AnimateIn(target, target.Top);
        }

        // Used when a row is duplicated in place: reveal it without jumping to
        // the end of the list.
        private void RebuildAndReveal(GlassList list, int index)
        {
            RebuildRows();
            RefreshView();
            Control target = RowHost(list, index);
            if (target == null) return;
            list.ScrollIntoView(target);
            list.AnimateIn(target, target.Top);
        }

        private void AddKey()
        {
            if (Busy || keys.Count >= MaxSlots) return;
            decimal interval = keys.Count == 0 ? sharedInterval.Value : keys[keys.Count - 1].Interval;
            keys.Add(new KeySlot { Interval = interval });
            int index = keys.Count - 1;
            Save(); Post(delegate { RebuildAndRefresh(keysList, index); });
        }

        private void AddWord()
        {
            if (Busy || words.Count >= MaxSlots) return;
            decimal delay = words.Count == 0 ? 100 : words[words.Count - 1].Delay + 100;
            words.Add(new WordSlot { Text = "", Delay = delay });
            if (words.Count > 1) chainWords = true;
            int index = words.Count - 1;
            Save(); Post(delegate { RebuildAndRefresh(textList, index); });
        }

        private void AddStep()
        {
            if (Busy || steps.Count >= MaxSlots) return;
            steps.Add(new StepSlot { Kind = 0, Interval = 100 });
            int index = steps.Count - 1;
            Save(); Post(delegate { RebuildAndRefresh(stepsList, index); });
        }

        // Duplicating a row reuses exactly the same key, word or step, so the
        // same action can run several times with different intervals.
        private void DuplicateKey(KeySlot slot)
        {
            if (Busy || keys.Count >= MaxSlots) return;
            int index = keys.IndexOf(slot);
            if (index < 0) return;
            keys.Insert(index + 1, new KeySlot { Key = slot.Key, Interval = slot.Interval });
            Save(); Post(delegate { RebuildAndReveal(keysList, index + 1); });
        }

        private void DuplicateWord(WordSlot slot)
        {
            if (Busy || words.Count >= MaxSlots) return;
            int index = words.IndexOf(slot);
            if (index < 0) return;
            words.Insert(index + 1, new WordSlot { Text = slot.Text, Delay = slot.Delay });
            Save(); Post(delegate { RebuildAndReveal(textList, index + 1); });
        }

        private void DuplicateStep(StepSlot slot)
        {
            if (Busy || steps.Count >= MaxSlots) return;
            int index = steps.IndexOf(slot);
            if (index < 0) return;
            steps.Insert(index + 1, new StepSlot
            {
                Kind = slot.Kind,
                Key = slot.Key,
                Right = slot.Right,
                Text = slot.Text,
                Interval = slot.Interval
            });
            Save(); Post(delegate { RebuildAndReveal(stepsList, index + 1); });
        }

        private void MoveStep(int index, int delta)
        {
            if (Busy) return;
            int target = index + delta;
            if (target < 0 || target >= steps.Count) return;
            StepSlot slot = steps[index];
            steps.RemoveAt(index);
            steps.Insert(target, slot);
            Save(); Post(delegate { RebuildAndRefresh(stepsList, -1); });
        }

        private void SetKeyboardMode(int mode)
        {
            if (Busy) return;
            keyboardMode = mode; Save(); RefreshView();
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

        // ── Texts and state ────────────────────────────────────────────────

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
            tabs.SetLabels(L.T("Keyboard", "Klavye"), L.T("Auto Clicker", "Oto Tıklayıcı"), L.T("Combo", "Combo"));
            subTabs.SetLabels(L.T("Keys", "Tuşlar"), L.T("Text", "Metin"));
            langTabs.SetLabels("TR", "EN");

            perKeyToggle.Text = L.T("I wanna use different type of times on each key's", "Her tuş için farklı süre kullanmak istiyorum");
            chainToggle.Text = L.T("write my word after the other one is complete", "kelimemi diğeri tamamlandıktan sonra yaz");
            textRepeat.Text = L.T("Repeat", "Tekrarla");
            addKey.Text = L.T("+ Add key", "+ Tuş ekle");
            addWord.Text = L.T("+ Add word", "+ Kelime ekle");
            addStep.Text = L.T("+ Add step", "+ Adım ekle");

            sharedLabel.Text = L.T("Shared interval", "Ortak aralık").ToUpperInvariant();
            mouseButtonLabel.Text = L.T("Mouse button", "Fare tuşu").ToUpperInvariant();
            mouseIntervalLabel.Text = L.T("Click interval", "Tıklama aralığı").ToUpperInvariant();
            comboCaption.Text = L.T("Every step runs on its own timer", "Her adım kendi süresiyle çalışır").ToUpperInvariant();
            mouseHint.Text = L.T("Keep the pointer outside LIFIUM while it runs.", "Çalışırken imleci LIFIUM'un dışında tut.");
            footerCaption.Text = L.T("Toggle shortcut", "Kısayol tuşu").ToUpperInvariant();

            langTabs.SelectedIndex = languageTurkish ? 0 : 1;
        }

        private void RefreshView()
        {
            if (!ready) return;
            bool busy = Busy;
            syncing = true;
            try
            {
                subTabs.SelectedIndex = keyboardMode;
                langTabs.SelectedIndex = languageTurkish ? 0 : 1;

                perKeyToggle.Selected = perKeyTiming;
                chainToggle.Selected = chainWords && words.Count > 1;
                chainToggle.Enabled = !busy && words.Count > 1;
                textRepeat.Selected = textRepeatOn;

                int index = mouse == null ? 0 : mouse.Kind == BindingKind.LeftMouse ? 1 : 2;
                mouseButton.Text = index == 0 ? L.T("Choose a mouse button...", "Bir fare tuşu seç...")
                    : index == 1 ? L.T("Left click", "Sol tık") : L.T("Right click", "Sağ tık");
                mouseButton.Selected = index != 0;
                mouseButton.Enabled = !busy;

                perKeyToggle.Enabled = !busy;
                sharedInterval.Enabled = !busy;
                toggleKeyButton.Enabled = !busy;
                mouseInterval.Enabled = !busy;
                addKey.Enabled = !busy && keys.Count < MaxSlots;
                addWord.Enabled = !busy && words.Count < MaxSlots;
                addStep.Enabled = !busy && steps.Count < MaxSlots;
                langTabs.Enabled = !busy;
                textRepeat.Enabled = !busy;

                bool keysPage = tabs.SelectedIndex == 0 && keyboardMode == 0;
                bool textPage = tabs.SelectedIndex == 0 && keyboardMode == 1;
                bool mousePage = tabs.SelectedIndex == 1;
                bool comboPage = tabs.SelectedIndex == 2;

                subTabs.Visible = tabs.SelectedIndex == 0;
                keysList.Visible = keysPage;
                perKeyToggle.Visible = keysPage;
                sharedLabel.Visible = keysPage && !perKeyTiming;
                sharedInterval.Visible = keysPage && !perKeyTiming;

                textList.Visible = textPage;
                chainToggle.Visible = textPage;
                textRepeat.Visible = textPage;

                mouseButtonLabel.Visible = mousePage;
                mouseButton.Visible = mousePage;
                mouseIntervalLabel.Visible = mousePage;
                mouseInterval.Visible = mousePage;
                mouseHint.Visible = mousePage;

                comboCaption.Visible = comboPage;
                stepsList.Visible = comboPage;
            }
            finally { syncing = false; }

            toggleKeyButton.Text = capture == 1 ? L.T("Press a key...", "Bir tuşa bas...") : toggleKey.Name;
            toggleKeyButton.Selected = capture == 1;

            foreach (KeyRow row in keyRows) RefreshKeyRow(row);
            foreach (WordRow row in wordRows) RefreshWordRow(row);
            foreach (StepRow row in stepRows) RefreshStepRow(row);

            bool stopping = !running && runner.IsRunning;
            startButton.Text = stopping ? L.T("Stopping...", "Durduruluyor...") : busy ? L.T("Stop", "Durdur") : L.T("Start", "Başlat");
            startButton.Pulse = busy;
            status.Text = capture != 0 ? L.T("Press a key. Escape cancels.", "Bir tuşa bas. Escape iptal eder.")
                : stopping ? L.T("Stopping the run...", "Çalışma durduruluyor...")
                : pending ? string.Format(L.T("Starting in {0} seconds...", "{0} saniye içinde başlıyor..."), L.Number(seconds))
                : running ? (phaseText == null ? L.T("Running", "Çalışıyor") : L.T("Running · ", "Çalışıyor · ") + phaseText)
                : L.T("Ready", "Hazır");
            status.Active = running;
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
            row.Ms.Enabled = !Busy;
            row.Copy.Enabled = !Busy && keys.Count < MaxSlots;
            row.Remove.Enabled = !Busy;
        }

        private void RefreshWordRow(WordRow row)
        {
            row.Index.Text = (row.Position + 1).ToString("00", CultureInfo.InvariantCulture);
            row.Input.Enabled = !Busy;
            row.Ms.Enabled = !Busy;
            row.Copy.Enabled = !Busy && words.Count < MaxSlots;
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
            row.Copy.Enabled = !Busy && steps.Count < MaxSlots;
            row.Remove.Enabled = !Busy;
            row.Up.Enabled = !Busy && row.Position > 0;
            row.Down.Enabled = !Busy && row.Position < steps.Count - 1;
        }

        private bool Busy { get { return running || pending || runner.IsRunning; } }

        // ── Run preparation ────────────────────────────────────────────────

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
            if (tabs.SelectedIndex == 0)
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
            else if (tabs.SelectedIndex == 1)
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
                // Every step keeps its own timer and repeats independently, so
                // 10 ms A and 20 ms B produce ten A presses and five B presses
                // per 100 ms instead of a fixed A, B, A, B sequence.
                actions = list;
                concurrent = true;
                repeat = true;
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

        private void Notice(string text) { status.Text = text; status.Active = false; }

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
            // Slots may reuse the same key: every slot runs on its own timer, so
            // duplicates with different intervals are a valid setup.
            if (slot < 1000)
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
            ApplyCorners();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!IsHandleCreated || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            ApplyCorners();
            BuildBackdrop();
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

        // ── Persistence ────────────────────────────────────────────────────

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
            perKeyTiming = true; chainWords = true; textRepeatOn = false;
            keyboardMode = 0; languageTurkish = false;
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
                bool turkish = false, perKey = true, chain = true, textRepeatValue = false;
                int keyboard = 0;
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
                keyboardMode = keyboard;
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
            if (backdrop != null) { backdrop.Dispose(); backdrop = null; }
            if (applicationIcon != null) applicationIcon.Dispose();
            base.OnFormClosing(e);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
