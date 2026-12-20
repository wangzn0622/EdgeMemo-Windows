using System;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class ShortcutWindow : Form
    {
        private readonly MemoApp app;
        private readonly ShortcutAction action;
        private readonly CheckBox control;
        private readonly CheckBox alt;
        private readonly CheckBox shift;
        private readonly CheckBox windows;
        private readonly ComboBox key;
        private readonly Label error;
        private readonly Font uiFont = new Font("Microsoft YaHei UI", 9f);

        internal ShortcutWindow(MemoApp app, ShortcutAction action, string label)
        {
            this.app = app;
            this.action = action;
            ShortcutBinding current = app.Shortcut(action);
            Text = label + "的快捷键";
            Icon = app.Icon;
            Font = uiFont;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(app.Layout.Px(380), app.Layout.Px(188));
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;

            control = AddModifier("Ctrl", 20, current, HotkeyModifiers.Control);
            alt = AddModifier("Alt", 97, current, HotkeyModifiers.Alt);
            shift = AddModifier("Shift", 174, current, HotkeyModifiers.Shift);
            windows = AddModifier("Win", 251, current, HotkeyModifiers.Windows);
            Place(new Label { Text = "主键", TextAlign = ContentAlignment.MiddleLeft }, 21, 58, 45, 27);
            key = new ComboBox
            {
                AccessibleName = "快捷键的主键", DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true
            };
            key.Format += delegate(object sender, ListControlConvertEventArgs args)
            {
                if (args.ListItem is Keys)
                    args.Value = ShortcutBinding.KeyLabel((Keys)args.ListItem);
            };
            foreach (Keys choice in ShortcutBinding.SupportedKeys)
                key.Items.Add(choice);
            Keys defaultKey = action == ShortcutAction.NewNote ? Keys.N : action == ShortcutAction.OpenRecent ? Keys.M : Keys.F;
            key.SelectedItem = current == null ? defaultKey : (Keys)current.Key;
            Place(key, 76, 58, 283, 27);
            error = new Label
            {
                Text = "字母、数字和方向键需搭配修饰键。",
                ForeColor = MemoTheme.Muted, TextAlign = ContentAlignment.MiddleLeft
            };
            Place(error, 20, 92, 340, 43);
            var save = new Button { Text = "保存", BackColor = MemoTheme.Header };
            save.Click += delegate { SaveBinding(); };
            Place(save, 195, 141, 79, 30);
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
            Place(cancel, 281, 141, 79, 30);
            AcceptButton = save;
            CancelButton = cancel;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
                uiFont.Dispose();
        }

        private CheckBox AddModifier(string label, int x, ShortcutBinding current, HotkeyModifiers flag)
        {
            var check = new CheckBox { Text = label, Checked = current != null && (current.Modifiers & flag) != 0 };
            Place(check, x, 19, 70, 26);
            return check;
        }

        private void SaveBinding()
        {
            HotkeyModifiers flags = 0;
            if (control.Checked) flags |= HotkeyModifiers.Control;
            if (alt.Checked) flags |= HotkeyModifiers.Alt;
            if (shift.Checked) flags |= HotkeyModifiers.Shift;
            if (windows.Checked) flags |= HotkeyModifiers.Windows;
            string problem = app.TrySetShortcut(action, new ShortcutBinding(flags, (Keys)key.SelectedItem));
            if (problem == null)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                error.Text = problem;
                error.ForeColor = MemoTheme.Error;
            }
        }

        private void Place(Control control, int x, int y, int width, int height)
        {
            DesktopLayout layout = app.Layout;
            control.Bounds = new Rectangle(layout.Px(x), layout.Px(y), layout.Px(width), layout.Px(height));
            Controls.Add(control);
        }
    }
}
