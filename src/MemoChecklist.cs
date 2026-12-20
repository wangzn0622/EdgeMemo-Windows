using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class ChecklistView : Panel
    {
        internal MemoTheme.Palette Palette = MemoTheme.Current;
        private readonly DesktopLayout layout;
        private readonly MemoData note;
        private readonly Action<Action, object> edit;
        private readonly FlowLayoutPanel rows;
        private readonly Panel composer;
        private readonly TextBox input;
        private readonly Button add;
        private readonly Font normal = new Font("Microsoft YaHei UI", 10f);
        private readonly Font crossedOut = new Font("Microsoft YaHei UI", 10f, FontStyle.Strikeout);
        private readonly ToolTip hints = new ToolTip();
        private readonly Dictionary<MemoTask, TextBox> taskInputs = new Dictionary<MemoTask, TextBox>();

        internal ChecklistView(DesktopLayout layout, MemoData note, Action<Action, object> edit)
        {
            this.layout = layout;
            this.note = note;
            this.edit = edit;
            AccessibleName = "便笺清单";
            Font = normal;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;

            rows = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false
            };
            rows.ClientSizeChanged += delegate { FitRows(); };
            composer = new Panel { Dock = DockStyle.Bottom, Height = Px(34), BackColor = MemoTheme.Paper };
            input = new TextBox { AccessibleName = "新待办", Font = normal, ForeColor = MemoTheme.Ink };
            hints.SetToolTip(input, "输入待办内容，按 Enter 添加");
            input.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Enter)
                {
                    AddTask();
                    args.SuppressKeyPress = true;
                }
            };
            add = new Button
            {
                Text = "添加待办", Font = normal, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = MemoTheme.Header, ForeColor = MemoTheme.Ink
            };
            add.FlatAppearance.BorderColor = MemoTheme.Rule;
            add.Click += delegate { AddTask(); };
            composer.Controls.AddRange(new Control[] { input, add });
            composer.Resize += delegate { LayoutComposer(); };
            Controls.AddRange(new Control[] { rows, composer });
            LayoutComposer();
            Reload();
        }

        internal void Reload()
        {
            rows.SuspendLayout();
            while (rows.Controls.Count != 0)
                rows.Controls[rows.Controls.Count - 1].Dispose();
            taskInputs.Clear();

            foreach (MemoTask task in note.Tasks)
                rows.Controls.Add(CreateRow(task));
            if (taskInputs.Count == 0)
                rows.Controls.Add(new Label { Text = "还没有待办", ForeColor = MemoTheme.Muted,
                    Height = Px(28), TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty });
            FitRows();
            rows.ResumeLayout();
        }

        internal void FocusInput(MemoTask match = null, int offset = 0)
        {
            TextBox entry;
            if (match != null && taskInputs.TryGetValue(match, out entry))
            {
                rows.ScrollControlIntoView(entry.Parent);
                entry.Focus();
                entry.Select(Math.Max(0, Math.Min(offset, entry.TextLength)), 0);
            }
            else
                input.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                hints.Dispose();
            base.Dispose(disposing);
            if (disposing)
            {
                normal.Dispose();
                crossedOut.Dispose();
            }
        }

        private Panel CreateRow(MemoTask task)
        {
            var row = new Panel { Height = Px(31), Margin = Padding.Empty, BackColor = Palette.Paper };
            row.Paint += delegate(object sender, PaintEventArgs args)
            {
                using (var pen = new Pen(Palette.Rule))
                    args.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
            };
            var check = new CheckBox { Checked = task.Done, CheckAlign = ContentAlignment.MiddleCenter };
            var entry = new TextBox { Text = task.Text, BorderStyle = BorderStyle.None, AutoSize = false,
                BackColor = Palette.Paper, AccessibleName = "待办内容" };
            ApplyTaskStyle(task, check, entry);
            taskInputs.Add(task, entry);
            check.CheckedChanged += delegate
            {
                edit(delegate { task.Done = check.Checked; }, null);
                ApplyTaskStyle(task, check, entry);
            };
            entry.TextChanged += delegate
            {
                if (task.Text != entry.Text)
                    edit(delegate { task.Text = entry.Text; }, task);
                check.AccessibleName = "标记待办完成 " + task.Text;
            };
            var remove = new Button
            {
                Text = "×", AccessibleName = "移除此待办", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = Palette.Paper, ForeColor = MemoTheme.Muted
            };
            remove.FlatAppearance.BorderSize = 0;
            hints.SetToolTip(remove, "移除此待办");
            remove.Click += delegate
            {
                edit(delegate { note.Tasks.Remove(task); }, null);
                Reload();
                FocusInput();
            };
            row.Controls.AddRange(new Control[] { check, entry, remove });
            row.Resize += delegate { LayoutRow(row, check, entry, remove); };
            LayoutRow(row, check, entry, remove);
            return row;
        }

        private void ApplyTaskStyle(MemoTask task, CheckBox check, TextBox entry)
        {
            entry.Font = task.Done ? crossedOut : normal;
            entry.ForeColor = task.Done ? MemoTheme.Muted : MemoTheme.Ink;
            check.AccessibleName = "标记待办完成 " + task.Text;
        }

        private void AddTask()
        {
            string text = input.Text.Trim();
            if (text.Length == 0)
            {
                input.Focus();
                return;
            }

            var task = new MemoTask { Text = text };
            edit(delegate { note.Tasks.Add(task); }, null);
            input.Clear();
            Reload();
            TextBox entry = taskInputs[task];
            rows.ScrollControlIntoView(entry.Parent);
            input.Focus();
        }

        private void FitRows()
        {
            int width = Math.Max(0, rows.ClientSize.Width - Px(2));
            foreach (Control item in rows.Controls)
                item.Width = width;
        }

        private void LayoutRow(Panel row, CheckBox check, TextBox entry, Button remove)
        {
            check.Bounds = new Rectangle(0, Px(3), Px(23), Px(25));
            entry.Bounds = new Rectangle(Px(30), Px(7), Math.Max(0, row.Width - Px(61)), Px(23));
            remove.Bounds = new Rectangle(Math.Max(0, row.Width - Px(26)), 0, Px(26), Px(28));
        }

        private void LayoutComposer()
        {
            int width = composer.ClientSize.Width;
            input.Bounds = new Rectangle(0, Px(5), Math.Max(0, width - Px(86)), Px(26));
            add.Bounds = new Rectangle(Math.Max(0, width - Px(78)), Px(4), Px(78), Px(27));
        }

        private int Px(int value) { return layout.Px(value); }
    }
}
