using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class MemoWindow : Form
    {
        private const double CardRevealThreshold = 0.48;

        private enum Phase { Tab, Opening, Panel, Closing }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
        }

        private readonly MemoApp app;
        private readonly MemoData note;
        private readonly Panel card;
        private readonly Panel header;
        private readonly Label title;
        private readonly Button directoryButton;
        private readonly MemoDirectory directory;
        private readonly Button history;
        private readonly Button search;
        private readonly CheckBox pin;
        private readonly Button create;
        private readonly Button settings;
        private readonly Button collapse;
        private readonly Button textView;
        private readonly Button tasksView;
        private readonly MemoEditor editor;
        private readonly ChecklistView checklist;
        private readonly Panel footer;
        private readonly Label status;
        private readonly ContextMenuStrip menu;
        private readonly ToolTip tooltip;
        private readonly Font uiFont = new Font("Microsoft YaHei UI", 9f);
        private readonly Font headerFont = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Microsoft YaHei UI", 11f);
        private Phase phase;
        private Rectangle startFrame, endFrame;
        private long motionStart;
        private int duration;
        private double reveal, startReveal;
        private long? hoveredAt, awaySince;
        private long graceUntil;
        private bool holdForEntry, focusOnOpen, skipHover, moveMode, closing;
        private bool directoryVisible;
        private int? matchOffset;
        private MemoTask matchedTask;
        private object editGroup;
        private long lastEdit;
        private bool updatingEditor;
        private Control dragControl;
        private Point dragStart, dragLocation;
        private bool moved;
        private Size expandedSize;
        private Size outlineSize;
        private int outlineRadius;
        private Color statusDot = MemoTheme.Saved;
        private MemoTheme.Palette palette = MemoTheme.Current;

        internal MemoWindow(MemoApp app, MemoData note)
        {
            this.app = app;
            this.note = note;
            Text = "贴边便笺";
            Icon = app.Icon;
            Font = uiFont;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = MemoTheme.Tab;
            AccessibleName = "便笺，悬停展开";

            menu = new ContextMenuStrip { Font = uiFont };
            menu.Items.Add("展开便笺", null, delegate { OpenFromTab(true); });
            menu.Items.Add("便笺目录", null, delegate { ShowDirectory(); });
            menu.Items.Add("标签与配色…", null, delegate { app.EditNoteProperties(note, this); });
            menu.Items.Add("移动收起标签", null, delegate { PrepareTabMove(); });
            menu.Items.Add("新建便笺", null, delegate { app.CreateNote(); });
            menu.Items.Add("搜索便笺…", null, delegate { app.ShowLibrary(false); });
            menu.Items.Add("历史版本…", null, delegate { OpenHistory(); });
            menu.Items.Add("设置…", null, delegate { app.ShowSettings(note); });
            ContextMenuStrip = menu;
            tooltip = new ToolTip { InitialDelay = 520 };
            tooltip.SetToolTip(this, "悬停展开。按住 Shift 可拖动标签");
            WireDrag(this);

            card = new Panel { BackColor = MemoTheme.Paper, Visible = false };
            header = new Panel { BackColor = MemoTheme.Header };
            header.Paint += delegate(object sender, PaintEventArgs args)
            {
                if (directoryVisible)
                    DrawNoteGlyph(args.Graphics, Px(15), Px(14), Px(22), 1);
            };
            title = new Label
            {
                Text = "便笺目录", TextAlign = ContentAlignment.MiddleLeft,
                Font = headerFont, ForeColor = MemoTheme.Ink
            };
            WireDrag(header);
            WireDrag(title);
            tooltip.SetToolTip(title, "拖动标题栏，调整展开位置");
            directoryButton = HeaderButton("返回便笺目录", DrawDirectoryArrow, ShowDirectory);
            directoryButton.Text = "目录";
            directoryButton.TextAlign = ContentAlignment.MiddleRight;
            directoryButton.Padding = new Padding(0, 0, Px(9), 0);
            directoryButton.TabStop = true;
            history = HeaderButton("历史版本", DrawHistory, OpenHistory);
            search = HeaderButton("搜索便笺", DrawSearch, delegate { app.ShowLibrary(false); });
            pin = new CheckBox { Appearance = Appearance.Button, AutoCheck = false };
            StyleHeaderButton(pin, "固定展开", DrawPin, delegate
            {
                if (phase == Phase.Panel)
                    SetPinned(!pin.Checked);
            });
            pin.FlatAppearance.CheckedBackColor = MemoTheme.PinActive;
            pin.TabStop = true;
            create = HeaderButton("新建便笺", DrawPlus, delegate { app.CreateNote(); });
            settings = HeaderButton("设置", DrawSettings, delegate { app.ShowSettings(note); });
            collapse = HeaderButton("收起便笺（Esc）", DrawMinus, delegate { FoldManually(); });
            header.Controls.AddRange(new Control[] { title, directoryButton, history, search, pin, create, settings, collapse });

            textView = ViewButton("正文", false);
            tasksView = ViewButton("清单", true);
            editor = new MemoEditor
            {
                AccessibleName = "便笺内容", Multiline = true, BorderStyle = BorderStyle.None,
                BackColor = MemoTheme.Paper, ForeColor = MemoTheme.Ink, Font = bodyFont,
                ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = false, MaxLength = int.MaxValue, TabIndex = 0
            };
            LoadEditor();
            editor.TextChanged += delegate { EditorChanged(editor); };
            editor.BoldChanged += delegate { EditorChanged(null); };
            checklist = new ChecklistView(app.Layout, note, EditContent);
            directory = new MemoDirectory(app, app.OpenNote, delegate { app.CreateNote(); });
            footer = new Panel { BackColor = MemoTheme.Paper };
            footer.Paint += PaintFooter;
            status = new Label { ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleLeft, Text = "内容保存在本机" };
            footer.Controls.Add(status);
            card.Controls.AddRange(new Control[] { header, textView, tasksView, editor, checklist, directory, footer });
            UpdateView();
            Controls.Add(card);
            ApplyNotePalette();
            DrawFrame(app.Layout.Bounds(note, false), 0);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs args)
        {
            base.OnShown(args);
            if (!IsMoving)
                DrawFrame(app.Layout.Bounds(note, phase == Phase.Panel), reveal);
        }

        internal void OpenManually(int? offset = null, MemoTask task = null)
        {
            SetDirectoryMode(false);
            app.MarkOpened(note);
            if (offset.HasValue)
                SetView(task != null, false);
            matchOffset = offset;
            matchedTask = task;
            OpenExpanded(true);
        }

        internal void ShowDirectory()
        {
            app.TakeFirstDirectory();
            SetDirectoryMode(true);
            matchOffset = null;
            matchedTask = null;
            OpenExpanded(true);
        }

        internal bool DirectoryMode { get { return directoryVisible; } }

        internal void CollapseForNavigation()
        {
            if (phase != Phase.Tab)
            {
                FoldManually();
                if (phase == Phase.Closing)
                    FinishMotion(app.Now, Cursor.Position);
            }
            if (directoryVisible)
                SetDirectoryMode(false);
        }

        internal void RefreshDirectory()
        {
            if (directoryVisible)
                directory.LoadNotes();
        }

        private void OpenFromTab(bool focus)
        {
            if (app.TakeFirstDirectory())
                SetDirectoryMode(true);
            OpenExpanded(focus);
        }

        private void OpenExpanded(bool focus)
        {
            app.PreparePanel(this, directoryVisible);
            moveMode = false;
            tooltip.Hide(this);
            focusOnOpen = focus;
            StartMotion(true);
            if (focus && phase == Phase.Panel)
                FocusContent();
        }

        private void SetDirectoryMode(bool show)
        {
            if (directoryVisible == show)
                return;
            directoryVisible = show;
            editGroup = null;
            RefreshDirectory();
            UpdateView();
            LayoutToolbar();
            header.Invalidate();
        }

        internal void RestoreRevision(MemoRevision version)
        {
            if (!note.RestoreRevision(version))
                return;

            editGroup = null;
            LoadEditor();
            checklist.Reload();
            app.NoteEdited(note);
            app.Flush();
            OpenManually();
        }

        internal void PrepareTabMove()
        {
            moveMode = true;
            focusOnOpen = false;
            skipHover = true;
            if (phase == Phase.Tab)
            {
                DrawFrame(Bounds, 0);
                ShowMoveHint();
            }
            else
                StartMotion(false);
        }

        internal void ApplyOptions()
        {
            LayoutToolbar();
            if (!app.Options.Animate && IsMoving)
                FinishMotion(app.Now, Cursor.Position);
            else if (!IsMoving)
                DrawFrame(Bounds, reveal);
        }

        internal void ApplyNotePalette()
        {
            if (note.Color.HasValue && palette.CustomColor == note.Color ||
                !note.Color.HasValue && palette == MemoTheme.Current)
                return;
            MemoTheme.Palette previous = palette;
            palette = MemoTheme.ForNote(note.Color);
            MemoTheme.Recolor(this, previous, palette);
        }

        internal bool UpdateInteraction(Point pointer, bool mousePressed, long now, bool trayOpen)
        {
            if (IsMoving)
            {
                double elapsed = Math.Min(1, (now - motionStart) / (double)duration);
                if (elapsed >= 1)
                    FinishMotion(now, pointer);
                else
                {
                    double time = elapsed < 0.5 ? 4 * elapsed * elapsed * elapsed :
                        1 - Math.Pow(-2 * elapsed + 2, 3) / 2;
                    var frame = new Rectangle(
                        Interpolate(startFrame.X, endFrame.X, time), Interpolate(startFrame.Y, endFrame.Y, time),
                        Interpolate(startFrame.Width, endFrame.Width, time), Interpolate(startFrame.Height, endFrame.Height, time));
                    double target = phase == Phase.Opening ? 1 : 0;
                    DrawFrame(frame, startReveal + (target - startReveal) * time);
                }
                return IsMoving;
            }

            if (dragControl != null || trayOpen || menu.Visible)
                return false;

            bool inside = Bounds.Contains(pointer);
            if (phase == Phase.Panel)
            {
                if (inside)
                {
                    holdForEntry = false;
                    graceUntil = 0;
                }
                else if (app.Layout.Bounds(note, false).Contains(pointer))
                {
                    graceUntil = now + 750;
                }
                if (pin.Checked || inside || holdForEntry || mousePressed || now < graceUntil)
                    awaySince = null;
                else if (!awaySince.HasValue)
                    awaySince = now;
                else if (now - awaySince.Value >= app.Options.CollapseDelay)
                    StartMotion(false);
            }
            else
            {
                bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
                Cursor = moveMode || shift ? Cursors.SizeAll : Cursors.Hand;
                if (!inside)
                    skipHover = false;
                if (!inside || skipHover || mousePressed || moveMode || shift)
                    hoveredAt = null;
                else if (!hoveredAt.HasValue)
                    hoveredAt = now;
                else if (now - hoveredAt.Value >= 145)
                    OpenFromTab(false);
            }
            return IsMoving;
        }

        internal void SetSaveState(string message, Color color)
        {
            status.Text = message;
            statusDot = color;
            footer.Invalidate();
        }

        internal void ClosePermanently()
        {
            closing = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs args)
        {
            if (args.CloseReason == CloseReason.WindowsShutDown || args.CloseReason == CloseReason.TaskManagerClosing)
                app.Flush();
            else if (!closing && args.CloseReason == CloseReason.UserClosing)
            {
                FoldManually();
                args.Cancel = true;
            }
            base.OnFormClosing(args);
        }

        protected override void OnDeactivate(EventArgs args)
        {
            holdForEntry = false;
            base.OnDeactivate(args);
        }

        protected override void OnActivated(EventArgs args)
        {
            base.OnActivated(args);
            if (phase == Phase.Panel && !directoryVisible)
                app.MarkOpened(note);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape && (phase != Phase.Tab || moveMode))
            {
                moveMode = false;
                FoldManually();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg == 0x0024 && message.LParam != IntPtr.Zero)
            {
                var limits = (MinMaxInfo)Marshal.PtrToStructure(message.LParam, typeof(MinMaxInfo));
                limits.MinTrackSize = new Point(1, 1);
                Marshal.StructureToPtr(limits, message.LParam, false);
            }
            if ((message.Msg == 0x007E || message.Msg == 0x001A) && card != null && !IsMoving && !Disposing && dragControl == null)
                DrawFrame(app.Layout.Bounds(note, phase == Phase.Panel), reveal);
        }

        protected override void OnPaintBackground(PaintEventArgs args)
        {
            if (reveal <= 0)
                args.Graphics.Clear(palette.Tab);
            else
            {
                args.Graphics.Clear(palette.Paper);
                using (var brush = new SolidBrush(Blend(palette.Tab, palette.Header, reveal)))
                    args.Graphics.FillRectangle(brush, 0, 0, Width, Math.Min(Height, Px(49)));
            }
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            if (phase == Phase.Tab && moveMode)
            {
                using (var pen = new Pen(MemoTheme.Ink, Px(1)))
                {
                    int cx = ClientSize.Width / 2, cy = ClientSize.Height / 2, radius = Px(5);
                    args.Graphics.DrawLine(pen, cx - radius, cy, cx + radius, cy);
                    args.Graphics.DrawLine(pen, cx, cy - radius, cx, cy + radius);
                    args.Graphics.DrawRectangle(pen, cx - radius - 1, cy - radius - 1, radius * 2 + 2, radius * 2 + 2);
                }
                return;
            }
            if (!directoryVisible && reveal > 0)
                return;
            double iconReveal = Math.Min(1, reveal / CardRevealThreshold);
            int iconSize = Interpolate(Px(16), Px(22), iconReveal);
            int x = Interpolate(Px(5), Px(15), iconReveal);
            DrawNoteGlyph(args.Graphics, x, Px(14), iconSize, iconReveal);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (tooltip != null) tooltip.Dispose();
                if (menu != null) menu.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                uiFont.Dispose();
                headerFont.Dispose();
                bodyFont.Dispose();
            }
        }

        private bool IsMoving { get { return phase == Phase.Opening || phase == Phase.Closing; } }

        private int Px(int value) { return app.Layout.Px(value); }

        private void FoldManually()
        {
            focusOnOpen = false;
            skipHover = true;
            StartMotion(false);
        }

        private void StartMotion(bool open)
        {
            if (open ? phase == Phase.Panel || phase == Phase.Opening :
                phase == Phase.Tab || phase == Phase.Closing)
                return;

            hoveredAt = null;
            awaySince = null;
            if (open)
            {
                moveMode = false;
                if (!directoryVisible)
                    app.MarkOpened(note);
            }
            else
            {
                SetPinned(false);
                matchOffset = null;
                matchedTask = null;
                editGroup = null;
                ActiveControl = null;
                app.Flush();
            }
            startFrame = Bounds;
            endFrame = app.Layout.Bounds(note, open);
            expandedSize = open ? endFrame.Size : app.Layout.Bounds(note, true).Size;
            startReveal = reveal;
            motionStart = app.Now;
            duration = open ? 230 : 205;
            phase = open ? Phase.Opening : Phase.Closing;
            if (!app.Options.Animate)
                FinishMotion(motionStart, Cursor.Position);
        }

        private void FinishMotion(long now, Point pointer)
        {
            bool opened = phase == Phase.Opening;
            phase = opened ? Phase.Panel : Phase.Tab;
            DrawFrame(endFrame, opened ? 1 : 0);
            if (opened)
            {
                graceUntil = now + (Bounds.Contains(pointer) ? 0 : 950);
                if (focusOnOpen)
                    FocusContent();
            }
            else
            {
                holdForEntry = false;
                if (moveMode)
                    ShowMoveHint();
            }
        }

        private void ShowMoveHint()
        {
            tooltip.Show("拖动标签到新位置，或单击展开。", this, -Px(188), Px(18), 3000);
        }

        private void FocusContent()
        {
            focusOnOpen = false;
            holdForEntry = !Bounds.Contains(Cursor.Position);
            if (directoryVisible)
            {
                Activate();
                directory.FocusEntries();
                return;
            }
            if (note.ShowChecklist)
            {
                Activate();
                checklist.FocusInput(matchedTask, matchOffset.GetValueOrDefault());
                matchedTask = null;
                matchOffset = null;
                return;
            }

            bool hadFocus = editor.Focused;
            int previousStart = editor.SelectionStart;
            int previousLength = editor.SelectionLength;
            Activate();
            editor.Focus();
            if (matchOffset.HasValue)
            {
                int index = MemoEditor.EditIndex(note.Text, Math.Min(matchOffset.Value, note.Text.Length));
                editor.Select(Math.Min(index, editor.TextLength), 0);
                editor.ScrollToCaret();
                matchOffset = null;
            }
            else if (!hadFocus && previousLength == 0 && editor.SelectionLength == editor.TextLength)
                editor.Select(previousStart == 0 ? editor.TextLength : previousStart, 0);
        }

        private void OpenHistory()
        {
            editGroup = null;
            app.ShowHistory(note);
        }

        private void EditContent(Action change, object group)
        {
            long now = app.Now;
            if (group == null || group != editGroup || now - lastEdit >= 1500)
                note.CaptureRevision();
            change();
            editGroup = group;
            lastEdit = now;
            app.NoteEdited(note);
        }

        private void LoadEditor()
        {
            updatingEditor = true;
            try
            {
                editor.Clear();
                editor.Text = note.Text;
                editor.ResetBold();
                MemoEditor.ApplyBold(editor, note.Bold);
                editor.ClearUndo();
            }
            finally { updatingEditor = false; }
        }

        private void EditorChanged(object group)
        {
            if (updatingEditor)
                return;
            string text = MemoStorage.NormalizeText(editor.Text);
            List<BoldRange> bold = editor.ReadBold();
            if (text == note.Text && BoldRange.Same(bold, note.Bold))
                return;
            EditContent(delegate { note.Text = text; note.Bold = bold; }, text == note.Text ? null : group);
        }

        private void SetView(bool showChecklist, bool focus)
        {
            if (note.ShowChecklist != showChecklist)
            {
                note.ShowChecklist = showChecklist;
                editGroup = null;
                UpdateView();
                app.Changed();
            }
            if (focus)
                FocusContent();
        }

        private void UpdateView()
        {
            directory.Visible = directoryVisible;
            title.Visible = directoryVisible;
            directoryButton.Visible = !directoryVisible;
            textView.Visible = tasksView.Visible = !directoryVisible;
            editor.Visible = !directoryVisible && !note.ShowChecklist;
            checklist.Visible = !directoryVisible && note.ShowChecklist;
            textView.BackColor = note.ShowChecklist ? palette.Paper : palette.Header;
            tasksView.BackColor = note.ShowChecklist ? palette.Header : palette.Paper;
            textView.AccessibleDescription = note.ShowChecklist ? string.Empty : "当前视图";
            tasksView.AccessibleDescription = note.ShowChecklist ? "当前视图" : string.Empty;
        }

        private Button ViewButton(string label, bool showChecklist)
        {
            var button = new Button
            {
                Text = label, ForeColor = MemoTheme.Ink, FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = MemoTheme.Header;
            button.Click += delegate { SetView(showChecklist, true); };
            return button;
        }

        private void DrawFrame(Rectangle bounds, double amount)
        {
            reveal = amount;
            if (Bounds != bounds)
                Bounds = bounds;
            double tabOpacity = moveMode ? Math.Max(0.90, app.Options.TabOpacity / 100.0) : app.Options.TabOpacity / 100.0;
            double opacity = tabOpacity + (1 - tabOpacity) * amount;
            if (Math.Abs(Opacity - opacity) > 0.004)
                Opacity = opacity;

            bool contentVisible = amount >= CardRevealThreshold;
            if (contentVisible)
            {
                Size cardSize = amount == 1 ? ClientSize : expandedSize;
                if (card.Size != cardSize)
                    LayoutCard(cardSize);
            }
            card.Visible = contentVisible;
            if (phase != Phase.Tab)
                Cursor = Cursors.Default;
            SetOutline();
            Invalidate();
        }

        private void SetOutline()
        {
            int radius = Math.Min(Px(9), Math.Min(ClientSize.Width, ClientSize.Height) / 2);
            if (radius < 1 || (outlineSize == ClientSize && outlineRadius == radius))
                return;
            outlineSize = ClientSize;
            outlineRadius = radius;
            int arc = radius * 2;
            using (var path = new GraphicsPath())
            {
                path.AddArc(0, 0, arc, arc, 180, 90);
                path.AddArc(Width - arc, 0, arc, arc, 270, 90);
                path.AddArc(Width - arc, Height - arc, arc, arc, 0, 90);
                path.AddArc(0, Height - arc, arc, arc, 90, 90);
                path.CloseFigure();
                Region previous = Region;
                Region = new Region(path);
                if (previous != null)
                    previous.Dispose();
            }
        }

        private void LayoutCard(Size size)
        {
            int width = size.Width, height = size.Height;
            card.SuspendLayout();
            card.Bounds = new Rectangle(Point.Empty, size);
            header.Bounds = new Rectangle(0, 0, width, Px(49));
            LayoutToolbar();
            textView.Bounds = new Rectangle(Px(16), Px(56), Px(58), Px(26));
            tasksView.Bounds = new Rectangle(Px(78), Px(56), Px(58), Px(26));
            footer.Bounds = new Rectangle(0, Math.Max(0, height - Px(34)), width, Px(34));
            status.Bounds = new Rectangle(Px(31), 1, Math.Max(0, width - Px(43)), footer.Height - 1);
            editor.Bounds = new Rectangle(Px(16), Px(95), Math.Max(0, width - Px(31)), Math.Max(0, height - Px(138)));
            checklist.Bounds = editor.Bounds;
            directory.Bounds = new Rectangle(Px(16), Px(60), Math.Max(0, width - Px(31)), Math.Max(0, height - Px(101)));
            card.ResumeLayout();
        }

        private void LayoutToolbar()
        {
            int next = header.Width - Px(39);
            next = PositionButton(collapse, MemoToolbar.Collapse, next);
            next = PositionButton(settings, MemoToolbar.Settings, next);
            next = PositionButton(create, MemoToolbar.Create, next, !directoryVisible);
            next = PositionButton(pin, MemoToolbar.Pin, next, !directoryVisible);
            next = PositionButton(search, MemoToolbar.Search, next);
            next = PositionButton(history, MemoToolbar.History, next, !directoryVisible);
            int available = Math.Max(0, next - Px(14));
            title.Bounds = new Rectangle(Px(43), 0, available, header.Height);
            directoryButton.Bounds = new Rectangle(Px(13), Px(8), Math.Min(Px(66), available), Px(33));
        }

        private int PositionButton(Control button, MemoToolbar option, int x, bool applies = true)
        {
            bool visible = applies && (app.Options.Toolbar & option) != 0;
            button.Visible = visible;
            if (!visible)
                return x;
            button.Bounds = new Rectangle(Math.Max(0, x), Px(7), Px(34), Px(34));
            return x - Px(36);
        }

        private void WireDrag(Control control)
        {
            control.MouseDown += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    BeginDrag(control, Cursor.Position);
            };
            control.MouseMove += delegate
            {
                if (dragControl == control)
                    ContinueDrag(Cursor.Position);
            };
            control.MouseUp += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left && dragControl == control)
                    EndDrag(true);
            };
            control.MouseCaptureChanged += delegate
            {
                if (dragControl == control && !control.Capture)
                    EndDrag(false);
            };
        }

        private void BeginDrag(Control control, Point pointer)
        {
            if (IsMoving)
                return;
            dragControl = control;
            dragStart = pointer;
            dragLocation = Location;
            moved = false;
            tooltip.Hide(this);
            control.Capture = true;
        }

        private void ContinueDrag(Point pointer)
        {
            int dx = pointer.X - dragStart.X, dy = pointer.Y - dragStart.Y;
            Size threshold = SystemInformation.DragSize;
            if (!moved && Math.Abs(dx) < threshold.Width / 2 && Math.Abs(dy) < threshold.Height / 2)
                return;
            moved = true;
            var destination = new Point(dragLocation.X + dx, dragLocation.Y + dy);
            Location = DesktopLayout.Constrain(destination, Size, Screen.FromPoint(pointer).WorkingArea).Location;
        }

        private void EndDrag(bool released)
        {
            Control control = dragControl;
            dragControl = null;
            control.Capture = false;
            if (moved)
            {
                if (phase == Phase.Tab)
                {
                    note.Tab = new MemoPosition(Location);
                    moveMode = false;
                    skipHover = true;
                    DrawFrame(Bounds, 0);
                }
                else
                {
                    note.Panel = new MemoPosition(Location);
                    awaySince = null;
                }
                app.Changed();
            }
            else if (released && phase == Phase.Tab)
            {
                OpenFromTab(true);
            }
        }

        private Button HeaderButton(string label, Action<Graphics, Pen, int, int> draw, Action action)
        {
            var button = new Button();
            StyleHeaderButton(button, label, draw, action);
            return button;
        }

        private void StyleHeaderButton(ButtonBase button, string label, Action<Graphics, Pen, int, int> draw, Action action)
        {
            button.AccessibleName = label;
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = MemoTheme.Header;
            button.ForeColor = MemoTheme.Ink;
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.TabStop = false;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = MemoTheme.HeaderHover;
            button.Paint += delegate(object sender, PaintEventArgs args)
            {
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(MemoTheme.Ink, Math.Max(1, Px(1))))
                    draw(args.Graphics, pen, button.Width / 2, button.Height / 2);
            };
            button.Click += delegate { action(); };
            tooltip.SetToolTip(button, label);
        }

        private void SetPinned(bool value)
        {
            if (pin.Checked == value)
                return;
            pin.Checked = value;
            string label = value ? "取消固定" : "固定展开";
            pin.AccessibleName = label;
            tooltip.SetToolTip(pin, label);
            awaySince = null;
        }

        private void DrawPin(Graphics graphics, Pen pen, int x, int y)
        {
            GraphicsState original = graphics.Save();
            graphics.TranslateTransform(x, y);
            graphics.RotateTransform(34);
            int top = -Px(7), shoulder = -Px(1), baseLine = Px(3);
            graphics.DrawPolygon(pen, new[]
            {
                new Point(-Px(4), top), new Point(Px(4), top), new Point(Px(2), top + Px(2)),
                new Point(Px(2), shoulder), new Point(Px(5), baseLine), new Point(-Px(5), baseLine),
                new Point(-Px(2), shoulder), new Point(-Px(2), top + Px(2))
            });
            graphics.DrawLine(pen, 0, baseLine, 0, Px(8));
            graphics.Restore(original);
        }

        private void PaintFooter(object sender, PaintEventArgs args)
        {
            using (var pen = new Pen(palette.Rule))
                args.Graphics.DrawLine(pen, Px(16), 0, Math.Max(Px(16), footer.Width - Px(16)), 0);
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(statusDot))
                args.Graphics.FillEllipse(brush, Px(17), Px(14), Px(5), Px(5));
        }

        private void DrawMinus(Graphics graphics, Pen pen, int x, int y)
        {
            graphics.DrawLine(pen, x - Px(6), y, x + Px(6), y);
        }

        private void DrawPlus(Graphics graphics, Pen pen, int x, int y)
        {
            DrawMinus(graphics, pen, x, y);
            graphics.DrawLine(pen, x, y - Px(6), x, y + Px(6));
        }

        private void DrawSearch(Graphics graphics, Pen pen, int x, int y)
        {
            graphics.DrawEllipse(pen, x - Px(7), y - Px(7), Px(11), Px(11));
            graphics.DrawLine(pen, x + Px(2), y + Px(2), x + Px(7), y + Px(7));
        }

        private void DrawDirectoryArrow(Graphics graphics, Pen pen, int x, int y)
        {
            graphics.DrawLines(pen, new[]
            {
                new Point(Px(14), y - Px(4)), new Point(Px(10), y), new Point(Px(14), y + Px(4))
            });
        }

        private void DrawHistory(Graphics graphics, Pen pen, int x, int y)
        {
            graphics.DrawEllipse(pen, x - Px(7), y - Px(7), Px(14), Px(14));
            graphics.DrawLines(pen, new[] { new Point(x, y - Px(4)), new Point(x, y), new Point(x + Px(4), y + Px(2)) });
        }

        private void DrawSettings(Graphics graphics, Pen pen, int x, int y)
        {
            int span = Px(7), dot = Px(2);
            graphics.DrawLine(pen, x - span, y - Px(4), x + span, y - Px(4));
            graphics.DrawLine(pen, x - span, y + Px(4), x + span, y + Px(4));
            using (var brush = new SolidBrush(MemoTheme.Ink))
            {
                graphics.FillEllipse(brush, x - Px(3) - dot, y - Px(4) - dot, dot * 2, dot * 2);
                graphics.FillEllipse(brush, x + Px(3) - dot, y + Px(4) - dot, dot * 2, dot * 2);
            }
        }

        private void DrawNoteGlyph(Graphics graphics, int x, int y, int size, double emphasis)
        {
            Bitmap artwork = app.NoteArtwork;
            var bounds = new Rectangle(x, y, size, size);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (emphasis >= 1)
            {
                graphics.DrawImage(artwork, bounds);
                return;
            }

            float tint = 0.70f * (1 - (float)emphasis);
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix
                {
                    Matrix00 = 1 - tint, Matrix11 = 1 - tint, Matrix22 = 1 - tint,
                    Matrix40 = tint * palette.Tab.R / 255,
                    Matrix41 = tint * palette.Tab.G / 255,
                    Matrix42 = tint * palette.Tab.B / 255
                });
                graphics.DrawImage(artwork, bounds, 0, 0, artwork.Width, artwork.Height,
                    GraphicsUnit.Pixel, attributes);
            }
        }

        private static int Interpolate(int from, int to, double time)
        {
            return from + (int)Math.Round((to - (double)from) * time);
        }

        private static Color Blend(Color from, Color to, double time)
        {
            return Color.FromArgb(Interpolate(from.R, to.R, time), Interpolate(from.G, to.G, time),
                Interpolate(from.B, to.B, time));
        }
    }
}
