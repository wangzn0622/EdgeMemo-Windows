using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class BackupSettingsWindow : Form
    {
        private readonly MemoApp app;
        private readonly TextBox folder;
        private readonly CheckBox enabled;
        private readonly NumericUpDown retention;
        private readonly Label status;

        internal BackupSettingsWindow(MemoApp app)
        {
            this.app = app;
            Text = "自动备份";
            Icon = app.Icon;
            Font = SystemFonts.MessageBoxFont;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = false;
            TopMost = true;
            MaximizeBox = MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(462), Px(241));

            MemoBackupOptions saved = app.Options.Backup;
            enabled = new CheckBox { Text = "每天自动备份", Checked = saved.Enabled };
            Place(enabled, 18, 16, 156, 28);
            Place(new Label { Text = "应用运行期间检查并备份。", ForeColor = MemoTheme.Muted,
                TextAlign = ContentAlignment.MiddleLeft }, 176, 16, 270, 28);
            Place(new Label { Text = "保存位置", TextAlign = ContentAlignment.MiddleLeft }, 18, 54, 90, 24);
            folder = new TextBox { AccessibleName = "备份保存位置", ReadOnly = true,
                Text = saved.Folder ?? string.Empty, BackColor = MemoTheme.Surface };
            Place(folder, 18, 81, 319, 27);
            AddButton("选择文件夹…", 346, 79, 98, ChooseFolder);
            Place(new Label { Text = "保留天数", TextAlign = ContentAlignment.MiddleLeft }, 18, 122, 76, 27);
            retention = new NumericUpDown
            {
                AccessibleName = "备份保留天数", Minimum = 1, Maximum = 3650, Value = saved.RetentionDays,
                TextAlign = HorizontalAlignment.Center
            };
            Place(retention, 98, 124, 77, 28);
            Place(new Label { Text = "天", TextAlign = ContentAlignment.MiddleLeft }, 182, 122, 34, 27);
            status = new Label { Text = app.BackupStatus, ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true };
            Place(status, 18, 158, 426, 26);

            AddButton("立即备份", 18, 195, 100, delegate { Save(true); });
            AcceptButton = AddButton("保存", 270, 195, 82, delegate { Save(false); });
            CancelButton = AddButton("取消", 361, 195, 83, delegate { DialogResult = DialogResult.Cancel; });
        }

        private void Save(bool runBackup)
        {
            if ((runBackup || enabled.Checked) && string.IsNullOrWhiteSpace(folder.Text))
            {
                status.Text = "请先选择备份文件夹。";
                status.ForeColor = MemoTheme.Error;
                return;
            }
            bool configured = app.ConfigureBackup(folder.Text.Length == 0 ? null : folder.Text,
                (int)retention.Value, enabled.Checked, !runBackup);
            if (!runBackup)
            {
                if (configured)
                    DialogResult = DialogResult.OK;
                else
                {
                    status.Text = app.BackupStatus;
                    status.ForeColor = MemoTheme.Error;
                }
                return;
            }
            bool success = app.RunBackup(true);
            status.Text = app.BackupStatus;
            status.ForeColor = success ? MemoTheme.Saved : MemoTheme.Error;
        }

        private void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "选择自动备份的保存位置", ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(folder.Text) ? folder.Text : string.Empty
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    folder.Text = dialog.SelectedPath;
            }
        }

        private Button AddButton(string text, int x, int y, int width, Action click)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = MemoTheme.Button, ForeColor = MemoTheme.Ink };
            button.FlatAppearance.BorderColor = MemoTheme.Rule;
            button.Click += delegate { click(); };
            Place(button, x, y, width, 29);
            return button;
        }

        private void Place(Control control, int x, int y, int width, int height)
        {
            control.Bounds = new Rectangle(Px(x), Px(y), Px(width), Px(height));
            Controls.Add(control);
        }

        private int Px(int size) { return app.Layout.Px(size); }
    }
}
