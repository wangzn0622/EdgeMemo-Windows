using System;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Security;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class SettingsWindow : Form
    {
        private sealed class ListEntry
        {
            internal readonly MemoData Note;
            internal ListEntry(MemoData note) { Note = note; }
            public override string ToString() { return Note.Label; }
        }

        private readonly MemoApp app;
        private readonly ListBox notes;
        private readonly Button open;
        private readonly Button move;
        private readonly Button delete;
        private readonly Button versions;
        private readonly Button noteProperties;
        private readonly CheckBox animate;
        private readonly NumericUpDown delay;
        private readonly TrackBar visibility;
        private readonly Label percentage;
        private readonly Panel themeSwatch;
        private readonly CheckBox startWithWindows;
        private readonly Label startupStatus;
        private readonly Label newShortcut;
        private readonly Label recentShortcut;
        private readonly Label searchShortcut;
        private readonly Button clearNewShortcut;
        private readonly Button clearRecentShortcut;
        private readonly Button clearSearchShortcut;
        private readonly Label feedback;
        private bool refreshingStartup;
        private readonly Font normal = new Font("Microsoft YaHei UI", 9f);
        private readonly Font heading = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);

        internal SettingsWindow(MemoApp app)
        {
            this.app = app;
            Text = "贴边便笺设置";
            Icon = app.Icon;
            Font = normal;
            BackColor = MemoTheme.Paper;
            ForeColor = MemoTheme.Ink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            var preferred = new Size(Px(522), Px(738));
            Size frame = SizeFromClientSize(preferred) - preferred;
            Size available = Screen.PrimaryScreen.WorkingArea.Size - frame;
            ClientSize = new Size(Math.Min(preferred.Width, available.Width), Math.Min(preferred.Height, available.Height));
            if (ClientSize != preferred)
            {
                AutoScroll = true;
                AutoScrollMinSize = preferred;
            }

            AddLabel("便笺", 22, 19, 178, 28, heading);
            AddButton("搜索…", 222, 18, 73, 30, delegate { app.ShowLibrary(false); });
            AddButton("最近删除…", 303, 18, 87, 30, delegate { app.ShowLibrary(true); });
            Button create = AddButton("新建便笺", 398, 18, 102, 30, delegate { app.CreateNote(); });
            create.BackColor = MemoTheme.Header;
            notes = new ListBox
            {
                AccessibleName = "便笺列表", BackColor = MemoTheme.Surface, ForeColor = MemoTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false
            };
            Place(notes, 22, 54, 478, 98);
            open = AddButton("展开", 22, 160, 67, 28, delegate
            {
                app.OpenNote(Selection);
            });
            move = AddButton("移动收起标签", 97, 160, 111, 28, delegate
            {
                app.MoveTab(Selection);
                feedback.Text = "拖动变亮的标签即可调整收起位置。";
            });
            delete = AddButton("删除", 216, 160, 64, 28, DeleteSelected);
            versions = AddButton("历史版本…", 288, 160, 99, 28, delegate { app.ShowHistory(Selection); });
            noteProperties = AddButton("标签与配色…", 395, 160, 105, 28, delegate { app.EditNoteProperties(Selection, this); });
            notes.DoubleClick += delegate { app.OpenNote(Selection); };
            notes.SelectedIndexChanged += delegate { UpdateButtons(); };
            AddLabel("展开后拖动标题栏，可单独调整展开位置。", 23, 193, 470, 24, normal).ForeColor = MemoTheme.Muted;
            AddRule(223);

            AddLabel("外观与交互", 22, 232, 270, 25, heading);
            animate = new CheckBox
            {
                Text = "使用展开和收起动画", Checked = app.Options.Animate,
                BackColor = MemoTheme.Paper, ForeColor = MemoTheme.Ink
            };
            Place(animate, 22, 262, 223, 27);
            AddLabel("主题颜色", 245, 262, 73, 27, normal);
            themeSwatch = new Panel { BackColor = MemoTheme.Accent, BorderStyle = BorderStyle.FixedSingle };
            Place(themeSwatch, 321, 268, 22, 16);
            AddButton("选择颜色…", 350, 263, 86, 27, ChooseThemeColor);
            AddButton("默认", 443, 263, 57, 27, delegate { SetThemeColor(null); });
            AddLabel("移开后收起", 23, 295, 89, 27, normal);
            delay = new NumericUpDown
            {
                AccessibleName = "鼠标移开后的收起延时（秒）",
                Minimum = 0.25m, Maximum = 1.80m, DecimalPlaces = 2, Increment = 0.10m,
                Value = app.Options.CollapseDelay / 1000m, TextAlign = HorizontalAlignment.Center
            };
            Place(delay, 118, 296, 75, 27);
            AddLabel("秒", 199, 295, 31, 27, normal);
            AddLabel("标签可见度", 245, 295, 81, 27, normal);
            visibility = new TrackBar
            {
                AccessibleName = "收起标签可见度", Minimum = 45, Maximum = 100, Value = app.Options.TabOpacity,
                TickStyle = TickStyle.None, AutoSize = false, LargeChange = 10, SmallChange = 5, BackColor = MemoTheme.Paper
            };
            Place(visibility, 330, 298, 121, 28);
            percentage = AddLabel(app.Options.TabOpacity + "%", 451, 295, 49, 27, normal);
            percentage.TextAlign = ContentAlignment.MiddleRight;
            animate.CheckedChanged += delegate { app.Options.Animate = animate.Checked; app.ApplyOptions(); };
            delay.ValueChanged += delegate { app.Options.CollapseDelay = (int)(delay.Value * 1000); app.ApplyOptions(); };
            visibility.ValueChanged += delegate
            {
                app.Options.TabOpacity = visibility.Value;
                percentage.Text = visibility.Value + "%";
                app.ApplyOptions();
            };
            AddRule(337);

            AddLabel("顶部功能栏", 22, 346, 260, 25, heading);
            AddToolbarOption("历史版本", MemoToolbar.History, 22, 374);
            AddToolbarOption("搜索便笺", MemoToolbar.Search, 182, 374);
            AddToolbarOption("固定展开", MemoToolbar.Pin, 342, 374);
            AddToolbarOption("新建便笺", MemoToolbar.Create, 22, 401);
            AddToolbarOption("设置", MemoToolbar.Settings, 182, 401);
            AddToolbarOption("收起便笺", MemoToolbar.Collapse, 342, 401);
            AddRule(432);

            AddLabel("启动与快捷键", 22, 441, 260, 25, heading);
            startWithWindows = new CheckBox
            {
                Text = "登录 Windows 时自动启动", BackColor = MemoTheme.Paper, ForeColor = MemoTheme.Ink
            };
            Place(startWithWindows, 22, 471, 226, 27);
            startupStatus = AddLabel(string.Empty, 250, 471, 250, 27, normal);
            startupStatus.ForeColor = MemoTheme.Muted;
            startWithWindows.CheckedChanged += delegate { ToggleStartup(); };
            AddLabel("新建便笺", 23, 506, 107, 28, normal);
            newShortcut = AddLabel(string.Empty, 135, 506, 220, 28, normal);
            newShortcut.AutoEllipsis = true;
            AddButton("修改…", 360, 506, 66, 28, delegate { EditShortcut(ShortcutAction.NewNote, "新建便笺"); });
            clearNewShortcut = AddButton("清除", 434, 506, 66, 28, delegate { ClearShortcut(ShortcutAction.NewNote); });
            AddLabel("打开最近一张", 23, 542, 107, 28, normal);
            recentShortcut = AddLabel(string.Empty, 135, 542, 220, 28, normal);
            recentShortcut.AutoEllipsis = true;
            AddButton("修改…", 360, 542, 66, 28, delegate { EditShortcut(ShortcutAction.OpenRecent, "打开最近一张"); });
            clearRecentShortcut = AddButton("清除", 434, 542, 66, 28, delegate { ClearShortcut(ShortcutAction.OpenRecent); });
            AddLabel("搜索便笺", 23, 578, 107, 28, normal);
            searchShortcut = AddLabel(string.Empty, 135, 578, 220, 28, normal);
            searchShortcut.AutoEllipsis = true;
            AddButton("修改…", 360, 578, 66, 28, delegate { EditShortcut(ShortcutAction.Search, "搜索便笺"); });
            clearSearchShortcut = AddButton("清除", 434, 578, 66, 28, delegate { ClearShortcut(ShortcutAction.Search); });
            AddRule(615);

            AddLabel("备份与导入导出", 22, 624, 260, 25, heading);
            AddButton("导入便笺…", 22, 657, 104, 31, ImportNotes);
            AddButton("导出全部…", 134, 657, 104, 31, ExportNotes);
            AddButton("自动备份…", 246, 657, 104, 31, delegate
            {
                using (var dialog = new BackupSettingsWindow(app))
                    dialog.ShowDialog(this);
            });
            AddButton("恢复备份…", 358, 657, 104, 31, RestoreBackup);
            feedback = AddLabel("导入会追加便笺，恢复备份会替换当前便笺库。", 22, 697, 478, 24, normal);
            feedback.ForeColor = MemoTheme.Muted;
            UpdateButtons();
        }

        internal void RefreshIntegrations()
        {
            refreshingStartup = true;
            try
            {
                string registration = app.Startup.RegisteredTarget();
                startWithWindows.Enabled = true;
                startWithWindows.Checked = registration != null;
                startupStatus.Text = startWithWindows.Checked && !app.Startup.MatchesCurrentExecutable(registration)
                    ? "程序位置已更改，请关闭后重新开启。" : string.Empty;
            }
            catch (IOException) { StartupUnavailable(); }
            catch (UnauthorizedAccessException) { StartupUnavailable(); }
            catch (SecurityException) { StartupUnavailable(); }
            finally { refreshingStartup = false; }
            RefreshShortcuts();
        }

        internal void RefreshNotes(MemoData select)
        {
            MemoData selection = select ?? Selection;
            int oldTop = Math.Max(0, notes.TopIndex);
            notes.BeginUpdate();
            notes.Items.Clear();
            int selectedIndex = -1;
            foreach (MemoData note in app.Notes)
            {
                if (note == selection)
                    selectedIndex = notes.Items.Count;
                notes.Items.Add(new ListEntry(note));
            }
            if (selectedIndex < 0 && notes.Items.Count != 0)
                selectedIndex = 0;
            notes.SelectedIndex = selectedIndex;
            if (notes.Items.Count > 0 && oldTop <= selectedIndex)
                notes.TopIndex = Math.Min(oldTop, notes.Items.Count - 1);
            notes.EndUpdate();
            UpdateButtons();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                normal.Dispose();
                heading.Dispose();
            }
        }

        private MemoData Selection
        {
            get
            {
                var entry = notes.SelectedItem as ListEntry;
                return entry == null ? null : entry.Note;
            }
        }

        private int Px(int value) { return app.Layout.Px(value); }

        private void Place(Control control, int x, int y, int width, int height)
        {
            control.Bounds = new Rectangle(Px(x), Px(y), Px(width), Px(height));
            Controls.Add(control);
        }

        private Label AddLabel(string text, int x, int y, int width, int height, Font font)
        {
            var label = new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, Font = font };
            Place(label, x, y, width, height);
            return label;
        }

        private Button AddButton(string text, int x, int y, int width, int height, Action action)
        {
            var button = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, BackColor = MemoTheme.Button,
                ForeColor = MemoTheme.Ink, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = MemoTheme.Rule;
            button.FlatAppearance.MouseOverBackColor = MemoTheme.ButtonHover;
            button.Click += delegate { action(); };
            Place(button, x, y, width, height);
            return button;
        }

        private void AddRule(int y)
        {
            Place(new Panel { BackColor = MemoTheme.Rule }, 22, y, 478, 1);
        }

        private void ChooseThemeColor()
        {
            using (var dialog = new ColorDialog { Color = MemoTheme.Accent, FullOpen = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    SetThemeColor(dialog.Color.ToArgb());
            }
        }

        private void SetThemeColor(int? argb)
        {
            app.SetThemeColor(argb);
            themeSwatch.BackColor = MemoTheme.Accent;
        }

        private void AddToolbarOption(string label, MemoToolbar flag, int x, int y)
        {
            var option = new CheckBox
            {
                Text = label, Tag = flag, Checked = (app.Options.Toolbar & flag) != 0,
                BackColor = MemoTheme.Paper, ForeColor = MemoTheme.Ink
            };
            option.CheckedChanged += delegate
            {
                if (option.Checked)
                    app.Options.Toolbar |= flag;
                else
                    app.Options.Toolbar &= ~flag;
                app.ApplyOptions();
            };
            Place(option, x, y, 151, 26);
        }

        private void StartupUnavailable()
        {
            startWithWindows.Enabled = false;
            startupStatus.Text = "无法读取 Windows 的自启设置。";
        }

        private void ToggleStartup()
        {
            if (refreshingStartup)
                return;

            string failure = "无法修改 Windows 的自启设置。";
            try
            {
                app.Startup.SetEnabled(startWithWindows.Checked);
                RefreshIntegrations();
                return;
            }
            catch (PathTooLongException) { failure = "程序路径太长。请移到较短的路径后重新开启自启。"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            RefreshIntegrations();
            MessageBox.Show(this, failure, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void RefreshShortcuts()
        {
            ShowShortcut(ShortcutAction.NewNote, newShortcut, clearNewShortcut);
            ShowShortcut(ShortcutAction.OpenRecent, recentShortcut, clearRecentShortcut);
            ShowShortcut(ShortcutAction.Search, searchShortcut, clearSearchShortcut);
        }

        private void ShowShortcut(ShortcutAction action, Label display, Button clear)
        {
            ShortcutBinding binding = app.Shortcut(action);
            bool unavailable = binding != null && !app.ShortcutActive(action);
            display.Text = binding == null ? "未设置" : binding + (unavailable ? "（未注册）" : string.Empty);
            display.ForeColor = unavailable ? MemoTheme.Error : MemoTheme.Muted;
            clear.Enabled = binding != null;
        }

        private void EditShortcut(ShortcutAction action, string label)
        {
            using (var dialog = new ShortcutWindow(app, action, label))
                dialog.ShowDialog(this);
            RefreshShortcuts();
        }

        private void ClearShortcut(ShortcutAction action)
        {
            string problem = app.TrySetShortcut(action, null);
            if (problem != null)
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshShortcuts();
        }

        private void UpdateButtons()
        {
            bool hasSelection = Selection != null;
            open.Enabled = hasSelection;
            move.Enabled = hasSelection;
            delete.Enabled = hasSelection;
            versions.Enabled = hasSelection;
            noteProperties.Enabled = hasSelection;
        }

        private void DeleteSelected()
        {
            MemoData note = Selection;
            if (note == null)
                return;
            string prompt = "将这张便笺移到最近删除？\r\n\r\n" + note.Label;
            if (MessageBox.Show(this, prompt, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                app.DeleteNote(note);
        }

        private void ImportNotes()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "导入便笺",
                Filter = "便笺备份或文本 (*.json;*.txt)|*.json;*.txt|便笺备份 (*.json)|*.json|纯文本 (*.txt)|*.txt",
                CheckFileExists = true, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                try
                {
                    int count = app.ImportNotes(dialog.FileName);
                    feedback.Text = count == 0 ? "这个备份中没有便笺。" : string.Format("已导入 {0} 张便笺。", count) +
                        (app.Flush() ? string.Empty : "正在重试保存。");
                }
                catch (IOException) { ShowFileError("无法读取所选文件。"); }
                catch (UnauthorizedAccessException) { ShowFileError("无法访问所选文件。"); }
                catch (SerializationException) { ShowFileError("这个文件不是可读取的便笺备份。"); }
            }
        }

        private void ExportNotes()
        {
            using (var dialog = new SaveFileDialog
            {
                Title = "导出全部便笺和历史版本", Filter = "便笺备份 (*.json)|*.json", DefaultExt = "json", AddExtension = true,
                FileName = "便笺备份-" + DateTime.Now.ToString("yyyy-MM-dd"), RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                try
                {
                    app.ExportNotes(dialog.FileName);
                    feedback.Text = "已导出便笺、清单、位置和历史版本。";
                }
                catch (IOException) { ShowFileError("无法写入所选文件。请选择其他导出位置。"); }
                catch (UnauthorizedAccessException) { ShowFileError("无法访问所选位置。请选择其他导出位置。"); }
                catch (SerializationException) { ShowFileError("无法生成便笺备份。"); }
            }
        }

        private void RestoreBackup()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "选择整库备份", Filter = "便笺整库备份 (*.json)|*.json",
                InitialDirectory = Directory.Exists(app.Options.Backup.Folder) ? app.Options.Backup.Folder : string.Empty,
                CheckFileExists = true, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                if (MessageBox.Show(this, "恢复会替换当前的便笺、最近删除和应用设置。恢复前会先保存一份当前便笺库。继续吗？",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                try
                {
                    string recovery = app.RestoreBackup(dialog.FileName);
                    MessageBox.Show("备份已恢复。恢复前的便笺库已另存到：\r\n" + recovery, "贴边便笺",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (IOException) { ShowFileError("无法读取备份或写入本机数据。"); }
                catch (UnauthorizedAccessException) { ShowFileError("无法访问备份或本机数据。"); }
                catch (SerializationException) { ShowFileError("这个文件不是可读取的整库备份。"); }
                catch (SecurityException) { ShowFileError("没有访问备份或本机数据的权限。"); }
            }
        }

        private void ShowFileError(string error)
        {
            MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
