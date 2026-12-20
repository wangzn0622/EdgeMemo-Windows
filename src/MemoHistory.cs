using System;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class HistoryWindow : Form
    {
        private sealed class VersionRow
        {
            internal readonly MemoRevision Version;
            internal VersionRow(MemoRevision version) { Version = version; }

            public override string ToString()
            {
                int completed = Version.Tasks.FindAll(task => task.Done).Count;
                return Version.CapturedAt.ToLocalTime().ToString("MM-dd HH:mm:ss") +
                    string.Format("  ·  {0}/{1} 完成", completed, Version.Tasks.Count);
            }
        }

        private readonly MemoApp app;
        private readonly Font normal = new Font("Microsoft YaHei UI", 9f);
        private readonly Font body = new Font("Microsoft YaHei UI", 10f);
        private readonly Font strong = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        private readonly Font crossedOut = new Font("Microsoft YaHei UI", 10f, FontStyle.Strikeout);
        private readonly Label title;
        private readonly Label date;
        private readonly Label status;
        private readonly ListBox versions;
        private readonly RichTextBox preview;
        private readonly Button restore;
        private bool refreshing;
        private MemoRevision previewed;
        internal MemoData Note { get; private set; }

        internal HistoryWindow(MemoApp app)
        {
            this.app = app;
            Text = "便笺历史版本";
            Icon = app.Icon;
            Font = normal;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            var preferred = new Size(Px(620), Px(420));
            Size available = Screen.PrimaryScreen.WorkingArea.Size - (SizeFromClientSize(preferred) - preferred);
            ClientSize = new Size(Math.Min(preferred.Width, available.Width), Math.Min(preferred.Height, available.Height));
            MinimumSize = new Size(Math.Min(Px(410), Width), Math.Min(Px(265), Height));

            title = new Label { TextAlign = ContentAlignment.MiddleLeft, Font = strong, AutoEllipsis = true };
            date = new Label { TextAlign = ContentAlignment.MiddleLeft, ForeColor = MemoTheme.Muted };
            status = new Label { TextAlign = ContentAlignment.MiddleLeft, ForeColor = MemoTheme.Muted, AutoEllipsis = true };
            versions = new ListBox { AccessibleName = "历史版本列表", IntegralHeight = false,
                BackColor = MemoTheme.Surface, ForeColor = MemoTheme.Ink, BorderStyle = BorderStyle.FixedSingle };
            versions.SelectedIndexChanged += delegate { if (!refreshing) ShowSelection(); };
            preview = new RichTextBox { AccessibleName = "历史版本预览", ReadOnly = true, DetectUrls = false,
                Font = body, BackColor = MemoTheme.Surface, ForeColor = MemoTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle, ScrollBars = RichTextBoxScrollBars.Vertical };
            restore = new Button { Text = "恢复此版本", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = MemoTheme.Header, ForeColor = MemoTheme.Ink, Enabled = false };
            restore.FlatAppearance.BorderColor = MemoTheme.Rule;
            restore.Click += delegate
            {
                var row = versions.SelectedItem as VersionRow;
                if (row != null)
                    app.RestoreRevision(Note, row.Version);
            };
            Controls.AddRange(new Control[] { title, date, versions, preview, status, restore });
            Resize += delegate { PositionControls(); };
            PositionControls();
        }

        internal void ShowVersions(MemoData note)
        {
            Note = note;
            RefreshVersions();
            Show();
            Activate();
            versions.Focus();
        }

        internal void RefreshVersions()
        {
            title.Text = Note.Label;
            var selected = versions.SelectedItem as VersionRow;
            refreshing = true;
            versions.BeginUpdate();
            versions.Items.Clear();
            int position = -1;
            foreach (MemoRevision version in Note.History)
            {
                if (selected != null && selected.Version == version)
                    position = versions.Items.Count;
                versions.Items.Add(new VersionRow(version));
            }
            if (position < 0 && versions.Items.Count != 0)
                position = 0;
            versions.SelectedIndex = position;
            versions.EndUpdate();
            refreshing = false;
            ShowSelection();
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
                normal.Dispose();
                body.Dispose();
                strong.Dispose();
                crossedOut.Dispose();
            }
        }

        private void ShowSelection()
        {
            var row = versions.SelectedItem as VersionRow;
            MemoRevision selected = row == null ? null : row.Version;
            if (selected == null)
            {
                previewed = null;
                date.Text = string.Empty;
                preview.Text = "还没有历史版本。修改正文或清单后，就能在这里找到修改前的内容。";
                status.Text = string.Format("每张便笺保留最近 {0} 个历史版本。", MemoData.HistoryLimit);
                restore.Enabled = false;
                return;
            }

            date.Text = selected.CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            restore.Enabled = !selected.Matches(Note);
            status.Text = restore.Enabled ? "恢复时会先保留当前内容。" : "此版本与当前内容相同。";
            if (previewed == selected)
                return;

            previewed = selected;
            preview.Clear();
            preview.SelectionFont = body;
            if (selected.Text.Length != 0)
            {
                preview.AppendText(selected.Text);
                MemoEditor.ApplyBold(preview, selected.Bold);
            }
            if (selected.Tasks.Count != 0)
            {
                if (selected.Text.Length != 0)
                    preview.AppendText("\r\n\r\n");
                preview.SelectionFont = strong;
                preview.AppendText("清单\r\n");
                foreach (MemoTask task in selected.Tasks)
                {
                    preview.SelectionFont = task.Done ? crossedOut : body;
                    preview.AppendText((task.Done ? "☑  " : "☐  ") + task.Text + "\r\n");
                }
            }
            if (preview.TextLength == 0)
                preview.AppendText("空白版本");
            preview.Select(0, 0);
            preview.ScrollToCaret();
        }

        private void PositionControls()
        {
            int width = ClientSize.Width, height = ClientSize.Height;
            int left = Math.Min(Px(204), Math.Max(Px(135), width / 3));
            int right = Px(30) + left;
            int sideHeight = Math.Max(0, height - Px(110));
            title.Bounds = new Rectangle(Px(16), Px(12), left, Px(32));
            date.Bounds = new Rectangle(right, Px(12), Math.Max(0, width - right - Px(16)), Px(32));
            versions.Bounds = new Rectangle(Px(16), Px(50), left, sideHeight);
            preview.Bounds = new Rectangle(right, Px(50), Math.Max(0, width - right - Px(16)), sideHeight);
            status.Bounds = new Rectangle(Px(16), height - Px(45), Math.Max(0, width - Px(144)), Px(30));
            restore.Bounds = new Rectangle(width - Px(120), height - Px(45), Px(104), Px(30));
        }

        private int Px(int value) { return app.Layout.Px(value); }
    }
}
