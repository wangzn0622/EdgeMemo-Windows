using System;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class MemoPropertiesWindow : Form
    {
        private readonly MemoApp app;
        private readonly MemoData note;
        private readonly TextBox tags;
        private readonly Panel swatch;
        private int? color;

        internal MemoPropertiesWindow(MemoApp app, MemoData note)
        {
            this.app = app;
            this.note = note;
            color = note.Color;
            Text = "标签与配色";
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
            ClientSize = new Size(Px(402), Px(226));

            Place(new Label { Text = "标签（用逗号分隔）", TextAlign = ContentAlignment.MiddleLeft }, 18, 13, 250, 24);
            tags = new TextBox { AccessibleName = "便笺标签", Text = string.Join("，", note.Tags) };
            Place(tags, 18, 42, 366, 25);
            var existing = new ComboBox { AccessibleName = "已有标签", DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string tag in app.DirectoryTags)
                existing.Items.Add(tag);
            Place(existing, 18, 80, 245, 27);
            var append = AddButton("添加已有标签", 273, 78, 111, delegate
            {
                if (existing.SelectedItem == null)
                    return;
                string tag = (string)existing.SelectedItem;
                tags.Text = tags.Text.Trim().Length == 0 ? tag : tags.Text.TrimEnd() + "，" + tag;
            });
            append.Enabled = false;
            existing.SelectedIndexChanged += delegate { append.Enabled = existing.SelectedIndex >= 0; };
            Place(new Label { Text = "便笺颜色", TextAlign = ContentAlignment.MiddleLeft }, 18, 126, 90, 28);
            swatch = new Panel { BackColor = MemoTheme.AccentFor(color), BorderStyle = BorderStyle.FixedSingle };
            Place(swatch, 114, 132, 26, 18);
            AddButton("选择颜色…", 153, 126, 100, PickColor);
            AddButton("跟随全局", 263, 126, 121, delegate { SetColor(null); });

            AcceptButton = AddButton("保存", 218, 177, 79, delegate
            {
                app.SetNoteProperties(note, tags.Text.Split(new[] { ',', '，', ';', '；', '\r', '\n' }), color);
                DialogResult = DialogResult.OK;
            });
            Button cancel = AddButton("取消", 305, 177, 79, delegate { DialogResult = DialogResult.Cancel; });
            CancelButton = cancel;
            ActiveControl = tags;
        }

        private void PickColor()
        {
            using (var dialog = new ColorDialog { Color = MemoTheme.AccentFor(color), FullOpen = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    SetColor(dialog.Color.ToArgb());
            }
        }

        private void SetColor(int? value)
        {
            color = value;
            swatch.BackColor = MemoTheme.AccentFor(value);
        }

        private Button AddButton(string text, int x, int y, int width, Action click)
        {
            var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = MemoTheme.Button, ForeColor = MemoTheme.Ink };
            button.FlatAppearance.BorderColor = MemoTheme.Rule;
            button.Click += delegate { click(); };
            Place(button, x, y, width, 28);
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
