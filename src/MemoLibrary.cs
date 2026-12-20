using System;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class LibraryWindow : Form
    {
        private sealed class Row
        {
            internal MemoData Note;
            internal DeletedMemo Deleted;
            internal MemoTask Task;
            internal int Offset;
            internal string Detail;
            internal string Title;

            public override string ToString() { return Title + " " + Detail; }
        }

        private readonly MemoApp app;
        private readonly Font normal = new Font("Microsoft YaHei UI", 9f);
        private readonly Font rowTitle = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        private readonly TabControl tabs;
        private readonly TabPage searchPage;
        private readonly TabPage deletedPage;
        private readonly TextBox query;
        private readonly ListBox results;
        private readonly ListBox deleted;
        private readonly Label searchStatus;
        private readonly Label deletedStatus;
        private readonly Button restore;

        internal LibraryWindow(MemoApp app)
        {
            this.app = app;
            Text = "查找便笺";
            Icon = app.Icon;
            Font = normal;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            Padding = new Padding(Px(12));
            var preferred = new Size(Px(532), Px(435));
            Size available = Screen.PrimaryScreen.WorkingArea.Size - (SizeFromClientSize(preferred) - preferred);
            ClientSize = new Size(Math.Min(preferred.Width, available.Width), Math.Min(preferred.Height, available.Height));
            MinimumSize = new Size(Math.Min(Px(344), Width), Math.Min(Px(270), Height));

            tabs = new TabControl { Dock = DockStyle.Fill };
            searchPage = new TabPage("全文搜索") { BackColor = MemoTheme.Paper };
            deletedPage = new TabPage("最近删除") { BackColor = MemoTheme.Paper };
            tabs.TabPages.AddRange(new[] { searchPage, deletedPage });

            var prompt = new Label { Text = "关键词", TextAlign = ContentAlignment.MiddleLeft };
            prompt.Bounds = new Rectangle(Px(14), Px(17), Px(61), Px(26));
            query = new TextBox { AccessibleName = "搜索关键词", ForeColor = MemoTheme.Ink };
            results = NewList("搜索结果");
            results.Cursor = Cursors.Hand;
            searchStatus = NewStatus();
            searchPage.Controls.AddRange(new Control[] { prompt, query, results, searchStatus });
            searchPage.Resize += delegate { LayoutSearch(); };
            query.TextChanged += delegate { RefreshResults(); };
            query.KeyDown += OnQueryKeyDown;
            results.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Enter)
                {
                    OpenResult(results.SelectedIndex);
                    args.SuppressKeyPress = true;
                }
            };
            results.MouseClick += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    OpenResult(results.IndexFromPoint(args.Location));
            };

            deleted = NewList("已删除的便笺");
            deletedStatus = NewStatus();
            restore = new Button
            {
                Text = "恢复便笺", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = MemoTheme.Header, ForeColor = MemoTheme.Ink, Enabled = false
            };
            restore.FlatAppearance.BorderColor = MemoTheme.Rule;
            restore.Click += delegate { RestoreSelected(); };
            deleted.SelectedIndexChanged += delegate { restore.Enabled = deleted.SelectedItem != null; };
            deleted.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Enter)
                {
                    RestoreSelected();
                    args.SuppressKeyPress = true;
                }
            };
            deletedPage.Controls.AddRange(new Control[] { deleted, restore, deletedStatus });
            deletedPage.Resize += delegate { LayoutDeleted(); };
            tabs.SelectedIndexChanged += delegate { RefreshContent(); };
            Controls.Add(tabs);
            LayoutSearch();
            LayoutDeleted();
        }

        internal void OpenPage(bool showDeleted)
        {
            tabs.SelectedIndex = showDeleted ? 1 : 0;
            RefreshContent();
            Activate();
            if (showDeleted)
                deleted.Focus();
            else
            {
                query.Focus();
                query.SelectAll();
            }
        }

        internal void RefreshContent()
        {
            if (tabs.SelectedIndex == 0)
                RefreshResults();
            else
                RefreshDeleted();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                rowTitle.Dispose();
                normal.Dispose();
            }
        }

        private void RefreshResults()
        {
            string term = query.Text.Trim();
            var previous = results.SelectedItem as Row;
            results.BeginUpdate();
            results.Items.Clear();
            int selected = -1;
            if (term.Length != 0)
            {
                foreach (MemoData note in app.Notes)
                {
                    string content = note.Text;
                    int match = content.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                    MemoTask matchedTask = null;
                    if (match < 0)
                    {
                        foreach (MemoTask task in note.Tasks)
                        {
                            match = task.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                            if (match < 0)
                                continue;
                            matchedTask = task;
                            content = task.Text;
                            break;
                        }
                    }
                    if (match < 0)
                        continue;
                    if (previous != null && previous.Note == note)
                        selected = results.Items.Count;
                    string detail = Snippet(content, Math.Max(0, match - 14));
                    if (matchedTask != null)
                        detail = "清单 · " + detail;
                    results.Items.Add(new Row { Note = note, Title = note.Label, Offset = match,
                        Task = matchedTask, Detail = detail });
                }
            }
            results.SelectedIndex = selected;
            results.EndUpdate();
            searchStatus.Text = term.Length == 0 ? "输入关键词搜索正文和清单。" :
                results.Items.Count == 0 ? "没有找到匹配的便笺。" : string.Format("找到 {0} 张便笺", results.Items.Count);
        }

        private void RefreshDeleted()
        {
            var selected = deleted.SelectedItem as Row;
            int index = -1;
            deleted.BeginUpdate();
            deleted.Items.Clear();
            foreach (DeletedMemo entry in app.Deleted)
            {
                if (selected != null && selected.Deleted == entry)
                    index = deleted.Items.Count;
                deleted.Items.Add(new Row { Deleted = entry, Title = entry.Note.Label, Detail = DeletedDetail(entry) });
            }
            deleted.SelectedIndex = index;
            deleted.EndUpdate();
            restore.Enabled = index >= 0;
            deletedStatus.Text = deleted.Items.Count == 0 ? "没有可恢复的便笺。" :
                string.Format("{0} 张便笺可恢复", deleted.Items.Count);
        }

        private void OnQueryKeyDown(object sender, KeyEventArgs args)
        {
            if (results.Items.Count == 0)
                return;
            if (args.KeyCode == Keys.Enter)
            {
                OpenResult(Math.Max(0, results.SelectedIndex));
                args.SuppressKeyPress = true;
            }
            else if (args.KeyCode == Keys.Down)
            {
                results.SelectedIndex = Math.Max(0, results.SelectedIndex);
                results.Focus();
                args.SuppressKeyPress = true;
            }
        }

        private void OpenResult(int index)
        {
            if (index < 0 || index >= results.Items.Count)
                return;
            var row = (Row)results.Items[index];
            app.OpenMatch(row.Note, row.Offset, row.Task);
        }

        private void RestoreSelected()
        {
            var row = deleted.SelectedItem as Row;
            if (row != null)
                app.RestoreNote(row.Deleted);
        }

        private ListBox NewList(string name)
        {
            var list = new ListBox
            {
                AccessibleName = name, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(57), BackColor = MemoTheme.Surface,
                ForeColor = MemoTheme.Ink
            };
            list.DrawItem += DrawRow;
            return list;
        }

        private Label NewStatus()
        {
            return new Label { ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        }

        private void DrawRow(object sender, DrawItemEventArgs args)
        {
            var list = (ListBox)sender;
            if (args.Index < 0 || args.Index >= list.Items.Count)
                return;

            var row = (Row)list.Items[args.Index];
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var background = new SolidBrush(selected ? MemoTheme.Header : list.BackColor))
                args.Graphics.FillRectangle(background, args.Bounds);
            using (var divider = new Pen(MemoTheme.Rule))
                args.Graphics.DrawLine(divider, args.Bounds.Left, args.Bounds.Bottom - 1, args.Bounds.Right, args.Bounds.Bottom - 1);

            var line = new Rectangle(args.Bounds.Left + Px(12), args.Bounds.Top + Px(7),
                Math.Max(0, args.Bounds.Width - Px(24)), Px(21));
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(args.Graphics, row.Title, rowTitle, line, MemoTheme.Ink, flags);
            line.Offset(0, Px(22));
            TextRenderer.DrawText(args.Graphics, row.Detail, normal, line, MemoTheme.Muted, flags);
            args.DrawFocusRectangle();
        }

        private void LayoutSearch()
        {
            int width = searchPage.ClientSize.Width, height = searchPage.ClientSize.Height;
            query.Bounds = new Rectangle(Px(76), Px(19), Math.Max(0, width - Px(90)), Px(26));
            results.Bounds = new Rectangle(Px(14), Px(57), Math.Max(0, width - Px(28)), Math.Max(0, height - Px(98)));
            searchStatus.Bounds = new Rectangle(Px(14), height - Px(36), Math.Max(0, width - Px(28)), Px(24));
        }

        private void LayoutDeleted()
        {
            int width = deletedPage.ClientSize.Width, height = deletedPage.ClientSize.Height;
            deleted.Bounds = new Rectangle(Px(14), Px(14), Math.Max(0, width - Px(28)), Math.Max(0, height - Px(66)));
            deletedStatus.Bounds = new Rectangle(Px(14), height - Px(42), Math.Max(0, width - Px(144)), Px(30));
            restore.Bounds = new Rectangle(width - Px(116), height - Px(42), Px(102), Px(30));
        }

        private int Px(int value) { return app.Layout.Px(value); }

        private static string DeletedDetail(DeletedMemo entry)
        {
            string time = entry.DeletedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " 删除";
            string text = entry.Note.Text.Trim();
            if (text.Length == 0 && entry.Note.Tasks.Count != 0)
                return time + string.Format(" · {0} 项待办", entry.Note.Tasks.Count);
            int line = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (line < 0 && text.Length <= 34)
                return time;
            string preview = line < 0 ? text : text.Substring(line + 2).TrimStart();
            return time + " · " + Snippet(preview, 0);
        }

        private static string Snippet(string text, int start)
        {
            if (start > 0 && char.IsLowSurrogate(text[start]))
                start--;
            int end = Math.Min(text.Length, start + 120);
            if (end < text.Length && char.IsHighSurrogate(text[end - 1]))
                end--;
            string visible = text.Substring(start, end - start).Replace("\r\n", " ").Replace('\t', ' ').Trim();
            return (start == 0 ? string.Empty : "…") + visible + (end == text.Length ? string.Empty : "…");
        }
    }
}
