using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class MemoDirectory : Panel
    {
        internal MemoTheme.Palette Palette = MemoTheme.Current;

        private sealed class TagChoice
        {
            internal readonly string Text;
            internal readonly string Value;
            internal TagChoice(string text, string value) { Text = text; Value = value; }
            public override string ToString() { return Text; }
        }

        private sealed class Entry
        {
            internal readonly MemoData Note;
            internal readonly string Title;
            internal readonly string Detail;

            internal Entry(MemoData note)
            {
                Note = note;
                Title = note.Label;
                string preview = note.Tasks.Count == 0 ? string.Empty : string.Format("{0} 项待办", note.Tasks.Count);
                using (var lines = new StringReader(note.Text.Trim()))
                {
                    lines.ReadLine();
                    string line;
                    while ((line = lines.ReadLine()) != null)
                    {
                        if (line.Trim().Length == 0)
                            continue;
                        preview = line.Trim();
                        break;
                    }
                }
                string tags = string.Join(" · ", note.Tags);
                Detail = tags.Length == 0 ? preview : tags + (preview.Length == 0 ? string.Empty : "   |   " + preview);
            }

            public override string ToString() { return Title + " " + Detail; }
        }

        private readonly DesktopLayout layout;
        private readonly MemoApp app;
        private readonly ListBox notes;
        private readonly Label empty;
        private readonly Label tagLabel;
        private readonly ComboBox tagFilter;
        private readonly ContextMenuStrip noteMenu;
        private MemoData menuNote;
        private readonly Button create;
        private readonly CheckBox recentFirst;
        private readonly Timer dragScroll;
        private readonly Action<MemoData> open;
        private readonly Font textFont = new Font("Microsoft YaHei UI", 9f);
        private readonly Font titleFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        private MemoData pressedNote;
        private Point downAt, dragPointer;
        private bool dragging, refreshingOrder, refreshingTags;
        private int dropSlot = -1;

        internal MemoDirectory(MemoApp app, Action<MemoData> open, Action createNote)
        {
            this.app = app;
            layout = app.Layout;
            this.open = open;
            Font = textFont;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            AccessibleName = "便笺目录";
            notes = new ListBox
            {
                AccessibleName = "便笺目录列表", IntegralHeight = false, BorderStyle = BorderStyle.None,
                BackColor = MemoTheme.Paper, ForeColor = MemoTheme.Ink,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(44), Cursor = Cursors.Hand
            };
            notes.DrawItem += DrawEntry;
            notes.MouseDown += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    BeginReorder(args.Location);
            };
            notes.MouseMove += delegate(object sender, MouseEventArgs args) { MoveReorder(args.Location); };
            notes.MouseUp += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    CompleteReorder(args.Location);
                else if (args.Button == MouseButtons.Right)
                {
                    int index = notes.IndexFromPoint(args.Location);
                    if (index >= 0 && index < notes.Items.Count)
                    {
                        notes.SelectedIndex = index;
                        menuNote = ((Entry)notes.Items[index]).Note;
                        noteMenu.Show(notes, args.Location);
                    }
                }
            };
            noteMenu = new ContextMenuStrip { Font = textFont };
            noteMenu.Items.Add("标签与配色…", null, delegate { app.EditNoteProperties(menuNote, FindForm()); });
            notes.MouseCaptureChanged += delegate
            {
                if (!notes.Capture && pressedNote != null && notes.IsHandleCreated)
                    notes.BeginInvoke(new Action(delegate
                    {
                        if (!notes.IsDisposed && !notes.Capture && pressedNote != null)
                            EndReorder();
                    }));
            };
            dragScroll = new Timer { Interval = 120 };
            dragScroll.Tick += delegate { ScrollWhileDragging(); };
            notes.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Enter)
                {
                    OpenEntry(Math.Max(0, notes.SelectedIndex));
                    args.SuppressKeyPress = true;
                }
            };
            empty = new Label
            {
                Text = "还没有便笺。", ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleCenter
            };
            tagLabel = new Label { Text = "标签", ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            tagFilter = new ComboBox { AccessibleName = "目录标签筛选", DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = MemoTheme.Surface, ForeColor = MemoTheme.Ink };
            tagFilter.SelectedIndexChanged += delegate
            {
                var choice = tagFilter.SelectedItem as TagChoice;
                if (!refreshingTags && choice != null)
                    app.SetDirectoryTag(choice.Value);
            };
            create = new Button
            {
                Text = "＋ 新建便笺", BackColor = MemoTheme.Header, ForeColor = MemoTheme.Ink,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            create.FlatAppearance.BorderColor = MemoTheme.Rule;
            create.Click += delegate { createNote(); };
            recentFirst = new CheckBox { Text = "最近编辑优先", ForeColor = MemoTheme.Muted };
            recentFirst.CheckedChanged += delegate
            {
                if (!refreshingOrder)
                    app.SetDirectoryOrder(!recentFirst.Checked);
            };
            Controls.AddRange(new Control[] { notes, empty, tagLabel, tagFilter, create, recentFirst });
            notes.Visible = false;
            recentFirst.Visible = false;
            tagLabel.Visible = tagFilter.Visible = false;
            Resize += delegate { PositionControls(); };
            PositionControls();
        }

        internal void LoadNotes()
        {
            if (pressedNote != null)
                return;
            RefreshTagFilter();
            var selected = notes.SelectedItem as Entry;
            int oldTop = Math.Max(0, notes.TopIndex);
            int index = -1;
            notes.BeginUpdate();
            notes.Items.Clear();
            foreach (MemoData note in app.FilteredDirectoryNotes)
            {
                if (selected != null && selected.Note == note)
                    index = notes.Items.Count;
                notes.Items.Add(new Entry(note));
            }
            if (index < 0 && notes.Items.Count > 0)
                index = 0;
            notes.SelectedIndex = index;
            if (index >= oldTop)
                notes.TopIndex = Math.Min(oldTop, notes.Items.Count - 1);
            notes.EndUpdate();
            bool hasNotes = notes.Items.Count > 0;
            notes.Visible = hasNotes;
            empty.Visible = !hasNotes;
            empty.Text = app.DirectoryTag == null ? "还没有便笺。" : "这个标签下没有便笺。";
            recentFirst.Visible = hasNotes;
            refreshingOrder = true;
            recentFirst.Checked = !app.Options.ManualDirectoryOrder;
            refreshingOrder = false;
        }

        private void RefreshTagFilter()
        {
            refreshingTags = true;
            tagFilter.BeginUpdate();
            tagFilter.Items.Clear();
            tagFilter.Items.Add(new TagChoice("全部标签", null));
            tagFilter.Items.Add(new TagChoice("未加标签", string.Empty));
            foreach (string tag in app.DirectoryTags)
                tagFilter.Items.Add(new TagChoice(tag, tag));
            int index = 0;
            for (int i = 1; i < tagFilter.Items.Count; i++)
            {
                if (string.Equals(((TagChoice)tagFilter.Items[i]).Value, app.DirectoryTag, StringComparison.OrdinalIgnoreCase))
                    index = i;
            }
            tagFilter.SelectedIndex = index;
            tagFilter.EndUpdate();
            tagLabel.Visible = tagFilter.Visible = app.Notes.Any();
            refreshingTags = false;
        }

        internal void FocusEntries()
        {
            if (notes.Items.Count != 0)
                notes.Focus();
            else
                create.Focus();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible && pressedNote != null)
                EndReorder();
            base.OnVisibleChanged(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                dragScroll.Dispose();
                noteMenu.Dispose();
                textFont.Dispose();
                titleFont.Dispose();
            }
        }

        private void DrawEntry(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= notes.Items.Count)
                return;

            var entry = (Entry)notes.Items[args.Index];
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? Palette.Header : Palette.Paper))
                args.Graphics.FillRectangle(fill, args.Bounds);
            using (var line = new Pen(Palette.Rule))
                args.Graphics.DrawLine(line, args.Bounds.Left, args.Bounds.Bottom - 1, args.Bounds.Right, args.Bounds.Bottom - 1);

            bool hasDetail = entry.Detail.Length != 0;
            int indent = entry.Note.Color.HasValue ? Px(23) : Px(9);
            if (entry.Note.Color.HasValue)
            {
                using (var dot = new SolidBrush(MemoTheme.AccentFor(entry.Note.Color)))
                    args.Graphics.FillEllipse(dot, args.Bounds.Left + Px(9), args.Bounds.Top + Px(9), Px(8), Px(8));
            }
            var titleBounds = new Rectangle(args.Bounds.Left + indent, args.Bounds.Top + (hasDetail ? Px(3) : 0),
                Math.Max(0, args.Bounds.Width - indent - Px(9)), hasDetail ? Px(19) : args.Bounds.Height);
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(args.Graphics, entry.Title, titleFont, titleBounds, MemoTheme.Ink, flags);
            if (hasDetail)
            {
                titleBounds.Offset(0, Px(19));
                TextRenderer.DrawText(args.Graphics, entry.Detail, textFont, titleBounds, MemoTheme.Muted, flags);
            }
            if (dragging && (args.Index == dropSlot || (dropSlot == notes.Items.Count && args.Index == dropSlot - 1)))
            {
                int y = args.Index == dropSlot ? args.Bounds.Top + 1 : args.Bounds.Bottom - 2;
                using (var marker = new Pen(MemoTheme.Muted, Px(2)))
                    args.Graphics.DrawLine(marker, args.Bounds.Left, y, args.Bounds.Right, y);
            }
            args.DrawFocusRectangle();
        }

        private void BeginReorder(Point point)
        {
            int index = notes.IndexFromPoint(point);
            if (index < 0 || index >= notes.Items.Count)
                return;
            pressedNote = ((Entry)notes.Items[index]).Note;
            downAt = point;
            notes.Capture = true;
        }

        private void MoveReorder(Point point)
        {
            if (pressedNote == null)
                return;
            if (!dragging)
            {
                Size slop = SystemInformation.DragSize;
                var threshold = new Rectangle(downAt.X - slop.Width / 2, downAt.Y - slop.Height / 2, slop.Width, slop.Height);
                if (threshold.Contains(point))
                    return;
                dragging = true;
                notes.Cursor = Cursors.SizeNS;
                dragScroll.Start();
            }
            dragPointer = point;
            UpdateDropSlot(point);
        }

        private void UpdateDropSlot(Point point)
        {
            int slot = -1;
            if (notes.ClientRectangle.Contains(point))
            {
                int index = notes.IndexFromPoint(point);
                if (index < 0)
                    slot = notes.Items.Count;
                else
                {
                    Rectangle row = notes.GetItemRectangle(index);
                    slot = index + (point.Y >= row.Top + row.Height / 2 ? 1 : 0);
                }
            }
            if (dropSlot != slot)
            {
                dropSlot = slot;
                notes.Invalidate();
            }
        }

        private void ScrollWhileDragging()
        {
            if (!dragging || !notes.ClientRectangle.Contains(dragPointer))
                return;
            int top = notes.TopIndex;
            if (dragPointer.Y < Px(12) && top > 0)
                notes.TopIndex--;
            else if (dragPointer.Y >= notes.ClientSize.Height - Px(12) && top < notes.Items.Count - 1)
            {
                int bottom = notes.IndexFromPoint(new Point(notes.ClientSize.Width / 2, notes.ClientSize.Height - 1));
                if (bottom >= 0 && bottom < notes.Items.Count - 1)
                    notes.TopIndex++;
            }
            UpdateDropSlot(dragPointer);
        }

        private void CompleteReorder(Point point)
        {
            if (pressedNote == null)
                return;

            MemoData item = pressedNote;
            bool moved = dragging;
            if (moved)
                UpdateDropSlot(point);
            int slot = dropSlot;
            int index = notes.IndexFromPoint(point);
            EndReorder();
            if (moved)
            {
                if (slot >= 0 && notes.Items.Count != 0)
                {
                    int target = Math.Min(slot, notes.Items.Count - 1);
                    app.MoveDirectoryNote(item, ((Entry)notes.Items[target]).Note, slot == notes.Items.Count);
                }
                LoadNotes();
            }
            else if (index >= 0 && index < notes.Items.Count && ((Entry)notes.Items[index]).Note == item)
                OpenEntry(index);
        }

        private void EndReorder()
        {
            pressedNote = null;
            dragging = false;
            dropSlot = -1;
            notes.Capture = false;
            notes.Cursor = Cursors.Hand;
            dragScroll.Stop();
            notes.Invalidate();
        }

        private void OpenEntry(int index)
        {
            if (index >= 0 && index < notes.Items.Count)
                open(((Entry)notes.Items[index]).Note);
        }

        private void PositionControls()
        {
            int contentHeight = Math.Max(0, ClientSize.Height - Px(37));
            tagLabel.Bounds = new Rectangle(0, 0, Px(40), Px(25));
            tagFilter.Bounds = new Rectangle(Px(45), 0, Math.Max(0, ClientSize.Width - Px(45)), Px(25));
            notes.Bounds = new Rectangle(0, Px(32), ClientSize.Width, Math.Max(0, contentHeight - Px(32)));
            empty.Bounds = notes.Bounds;
            create.Bounds = new Rectangle(Math.Max(0, ClientSize.Width - Px(103)), contentHeight + Px(6), Px(103), Px(29));
            recentFirst.Bounds = new Rectangle(0, contentHeight + Px(6), Math.Min(Px(135), ClientSize.Width), Px(29));
        }

        private int Px(int size) { return layout.Px(size); }
    }
}
