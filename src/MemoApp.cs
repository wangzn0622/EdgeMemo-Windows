using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("贴边便笺")]
[assembly: AssemblyDescription("支持标签筛选、搜索快捷键、自动备份和独立配色的 Windows 桌面便笺")]
[assembly: AssemblyVersion("8.0.0.0")]

namespace EdgeMemo
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool ownsInstance;
            using (var openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\EdgeMemo.Open"))
            using (var instance = new Mutex(true, @"Local\EdgeMemo.Instance", out ownsInstance))
            {
                if (!ownsInstance)
                {
                    openRequest.Set();
                    return;
                }

                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    string directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrEmpty(directory))
                        throw new IOException();

                    using (var app = new MemoApp(new MemoStorage(Path.Combine(directory, "EdgeMemo"))))
                    {
                        var wait = ThreadPool.RegisterWaitForSingleObject(openRequest, delegate { app.RequestOpen(); },
                            null, Timeout.Infinite, false);
                        try { Application.Run(app); }
                        finally { wait.Unregister(null); }
                    }
                }
                catch (IOException) { ShowLoadError(); }
                catch (UnauthorizedAccessException) { ShowLoadError(); }
                catch (SerializationException) { ShowLoadError(); }
                finally { instance.ReleaseMutex(); }
            }
        }

        private static void ShowLoadError()
        {
            MessageBox.Show("无法读取或初始化本机便笺。请检查应用数据文件夹和其中的便笺文件。",
                "贴边便笺", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal sealed class MemoApp : ApplicationContext
    {
        private readonly MemoStorage storage;
        private MemoDocument document;
        private readonly Dictionary<MemoData, MemoWindow> windows = new Dictionary<MemoData, MemoWindow>();
        private readonly HotkeyDispatcher dispatcher;
        private readonly Timer heartbeat;
        private readonly Timer saveTimer;
        private readonly Timer backupTimer;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip trayMenu;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private SettingsWindow settings;
        private LibraryWindow library;
        private HistoryWindow history;
        private Form emptyDirectory;
        private bool firstDirectoryPending = true;
        private string directoryTag;
        private MemoData lastOpened;
        private bool dirty;
        private bool showingSaveStatus;
        private bool closing;
        private bool saveError;
        internal string BackupStatus { get; private set; }
        internal readonly Icon Icon;
        internal readonly Bitmap NoteArtwork;
        internal readonly DesktopLayout Layout = new DesktopLayout();
        internal readonly WindowsStartup Startup = new WindowsStartup(Application.ExecutablePath);

        internal MemoApp(MemoStorage storage, HotkeyDispatcher hotkeys = null)
        {
            AppContext.SetSwitch("Switch.System.Windows.Forms.DoNotLoadLatestRichEditControl", false);
            this.storage = storage;
            dispatcher = hotkeys ?? new HotkeyDispatcher();
            document = storage.OpenWorkspace();
            MemoTheme.Change(Options.ThemeColor);
            if (document.RecentNote.HasValue && document.RecentNote.Value >= 0 && document.RecentNote.Value < document.Notes.Count)
                lastOpened = document.Notes[document.RecentNote.Value];
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            NoteArtwork = Icon.ToBitmap();
            var handle = dispatcher.Handle;
            saveTimer = new Timer { Interval = 250 };
            saveTimer.Tick += delegate { Flush(); };
            heartbeat = new Timer { Interval = 34 };
            heartbeat.Tick += OnTick;
            backupTimer = new Timer { Interval = 300000 };
            backupTimer.Tick += delegate { RunBackup(false); };
            BackupStatus = "尚未备份。";

            foreach (MemoData note in document.Notes)
                AddWindow(note, false);

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("展开便笺", null, delegate { OpenFromTray(); });
            trayMenu.Items.Add("便笺目录", null, delegate { OpenDirectory(); });
            trayMenu.Items.Add("新建便笺", null, delegate { CreateNote(); });
            trayMenu.Items.Add("搜索便笺…", null, delegate { ShowLibrary(false); });
            trayMenu.Items.Add("最近删除…", null, delegate { ShowLibrary(true); });
            trayMenu.Items.Add("设置…", null, delegate { ShowSettings(lastOpened); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出便笺", null, delegate { Quit(); });
            tray = new NotifyIcon { Icon = Icon, Text = "贴边便笺", ContextMenuStrip = trayMenu, Visible = true };
            tray.MouseClick += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                    OpenFromTray();
            };
            dispatcher.ShortcutPressed += delegate(ShortcutAction action)
            {
                if (closing)
                    return;
                if (action == ShortcutAction.NewNote)
                    CreateNote();
                else if (action == ShortcutAction.OpenRecent)
                    OpenLast();
                else
                    ShowLibrary(false);
            };
            BindShortcuts();
            SystemEvents.SessionEnding += OnSessionEnding;
            heartbeat.Start();
            UpdateBackupSchedule();
        }

        internal MemoOptions Options { get { return document.Options; } }
        internal IEnumerable<MemoData> Notes { get { return document.Notes; } }
        internal IEnumerable<MemoData> DirectoryNotes
        {
            get
            {
                return Options.ManualDirectoryOrder ? (IEnumerable<MemoData>)document.Notes :
                    document.Notes.OrderByDescending(note => note.LastEdited ??
                        (note.History.Count == 0 ? DateTime.MinValue : note.History[0].CapturedAt));
            }
        }
        internal IEnumerable<DeletedMemo> Deleted { get { return document.Deleted; } }
        internal IEnumerable<MemoData> FilteredDirectoryNotes { get { return DirectoryNotes.Where(MatchesDirectoryTag); } }
        internal IEnumerable<string> DirectoryTags
        {
            get
            {
                return document.Notes.SelectMany(note => note.Tags).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase);
            }
        }
        internal string DirectoryTag { get { return directoryTag; } }
        internal long Now { get { return clock.ElapsedMilliseconds; } }

        internal void RequestOpen()
        {
            try { dispatcher.BeginInvoke(new Action(OpenFromTray)); }
            catch (InvalidOperationException) { }
        }

        internal MemoData CreateNote()
        {
            var note = new MemoData { LastEdited = DateTime.UtcNow };
            document.Notes.Add(note);
            AddWindow(note, true);
            Changed();
            RefreshLists(note);
            OpenNote(note);
            return note;
        }

        internal void OpenNote(MemoData note)
        {
            MemoWindow window;
            if (note != null && windows.TryGetValue(note, out window))
                window.OpenManually();
        }

        internal bool TakeFirstDirectory()
        {
            bool first = firstDirectoryPending;
            firstDirectoryPending = false;
            return first;
        }

        internal void PreparePanel(MemoWindow target, bool openDirectory)
        {
            foreach (MemoWindow window in windows.Values)
            {
                if (window != target && (openDirectory || window.DirectoryMode))
                    window.CollapseForNavigation();
            }
        }

        internal void SetDirectoryOrder(bool manual)
        {
            if (Options.ManualDirectoryOrder == manual)
                return;
            Options.ManualDirectoryOrder = manual;
            Changed();
            foreach (MemoWindow window in windows.Values)
                window.RefreshDirectory();
        }

        internal void MoveDirectoryNote(MemoData item, MemoData target, bool after)
        {
            if (item == target)
                return;
            List<MemoData> ordered = DirectoryNotes.ToList();
            List<MemoData> visible = ordered.Where(MatchesDirectoryTag).ToList();
            int oldIndex = visible.IndexOf(item), targetIndex = visible.IndexOf(target);
            if (oldIndex < 0 || targetIndex < 0)
                return;
            int destination = targetIndex + (after ? 1 : 0);
            if (destination > oldIndex)
                destination--;
            if (destination == oldIndex)
                return;

            visible.RemoveAt(oldIndex);
            visible.Insert(destination, item);
            int next = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (MatchesDirectoryTag(ordered[i]))
                    ordered[i] = visible[next++];
            }
            document.Notes = ordered;
            Options.ManualDirectoryOrder = true;
            Changed();
            foreach (MemoWindow window in windows.Values)
                window.RefreshDirectory();
        }

        internal void SetDirectoryTag(string tag)
        {
            if (string.Equals(directoryTag, tag, StringComparison.OrdinalIgnoreCase))
                return;
            directoryTag = tag;
            RefreshLists(null);
        }

        private bool MatchesDirectoryTag(MemoData note)
        {
            if (directoryTag == null)
                return true;
            return directoryTag.Length == 0 ? note.Tags.Count == 0 :
                note.Tags.Contains(directoryTag, StringComparer.OrdinalIgnoreCase);
        }

        internal void EditNoteProperties(MemoData note, Form owner)
        {
            if (note == null || !windows.ContainsKey(note))
                return;
            using (var dialog = new MemoPropertiesWindow(this, note))
                dialog.ShowDialog(owner);
        }

        internal void SetNoteProperties(MemoData note, IEnumerable<string> tags, int? color)
        {
            MemoWindow window;
            if (note == null || !windows.TryGetValue(note, out window))
                return;
            List<string> normalized = MemoData.NormalizeTags(tags);
            if (normalized.SequenceEqual(note.Tags) && color == note.Color)
                return;
            note.Tags = normalized;
            note.Color = color;
            window.ApplyNotePalette();
            Changed();
            RefreshLists(note);
        }

        internal void OpenMatch(MemoData note, int offset, MemoTask task = null)
        {
            MemoWindow window;
            if (windows.TryGetValue(note, out window))
                window.OpenManually(offset, task);
        }

        internal void MoveTab(MemoData note)
        {
            MemoWindow window;
            if (note != null && windows.TryGetValue(note, out window))
                window.PrepareTabMove();
        }

        internal void MarkOpened(MemoData note)
        {
            if (lastOpened == note)
                return;
            lastOpened = note;
            QueueSave(false);
        }

        internal ShortcutBinding Shortcut(ShortcutAction action)
        {
            if (action == ShortcutAction.NewNote)
                return Options.NewNoteShortcut;
            return action == ShortcutAction.OpenRecent ? Options.OpenRecentShortcut : Options.SearchShortcut;
        }

        internal bool ShortcutActive(ShortcutAction action) { return dispatcher.IsRegistered(action); }

        internal string TrySetShortcut(ShortcutAction action, ShortcutBinding binding)
        {
            if (binding != null && !binding.IsValid)
                return "请选择一个修饰键或使用 F1–F11。";
            foreach (ShortcutAction other in Enum.GetValues(typeof(ShortcutAction)))
            {
                if (other != action && binding != null && binding.Matches(Shortcut(other)))
                    return "这个组合已用于另一项便笺操作。";
            }
            int result = dispatcher.Bind(action, binding);
            if (result == HotkeyDispatcher.AlreadyRegistered)
                return "这个组合已被 Windows 或其他软件占用。";
            if (result == HotkeyDispatcher.AccessDenied)
                return "Windows 拒绝注册全局快捷键。";
            if (result != 0)
                return "Windows 无法注册这个组合，请尝试其他组合。";

            if (action == ShortcutAction.NewNote)
                Options.NewNoteShortcut = binding;
            else if (action == ShortcutAction.OpenRecent)
                Options.OpenRecentShortcut = binding;
            else
                Options.SearchShortcut = binding;
            Changed();
            return null;
        }

        private void BindShortcuts()
        {
            foreach (ShortcutAction action in Enum.GetValues(typeof(ShortcutAction)))
                dispatcher.Bind(action, Shortcut(action));
        }

        internal void DeleteNote(MemoData note)
        {
            MemoWindow window;
            if (note == null || !windows.TryGetValue(note, out window))
                return;

            windows.Remove(note);
            document.Notes.Remove(note);
            document.Deleted.Insert(0, new DeletedMemo { Note = note, DeletedAt = DateTime.UtcNow });
            if (lastOpened == note)
                lastOpened = null;
            window.ClosePermanently();
            Changed();
            Flush();
            RefreshLists(null);
        }

        internal void RestoreNote(DeletedMemo entry)
        {
            if (entry == null || !document.Deleted.Remove(entry))
                return;

            MemoData note = entry.Note;
            document.Notes.Add(note);
            AddWindow(note, true);
            Changed();
            Flush();
            RefreshLists(note);
            OpenNote(note);
        }

        internal int ImportNotes(string path)
        {
            List<MemoData> incoming = MemoStorage.Import(path);
            foreach (MemoData note in incoming)
            {
                document.Notes.Add(note);
                AddWindow(note, true);
            }
            if (incoming.Count != 0)
            {
                Changed();
                Flush();
                RefreshLists(incoming[0]);
            }
            return incoming.Count;
        }

        internal void ExportNotes(string path)
        {
            storage.Export(path, document.Notes);
        }

        internal bool ConfigureBackup(string folder, int days, bool enabled, bool runScheduled = true)
        {
            bool changed = !string.Equals(Options.Backup.Folder, folder, StringComparison.OrdinalIgnoreCase);
            Options.Backup = new MemoBackupOptions { Folder = folder, RetentionDays = days, Enabled = enabled };
            Options.Backup.Normalize();
            if (changed)
                BackupStatus = "尚未备份。";
            Changed();
            return UpdateBackupSchedule(runScheduled);
        }

        internal bool RunBackup(bool force)
        {
            try
            {
                EnsureBackupIdentity();
                if (!Flush())
                {
                    BackupStatus = "本机便笺未能保存，请稍后重试备份。";
                    return false;
                }
                BackupStatus = MemoBackup.Run(document, DateTime.UtcNow, force);
                return true;
            }
            catch (PathTooLongException)
            {
                BackupStatus = "备份路径太长，请选择路径较短的文件夹。";
                return false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (SerializationException) { }
            BackupStatus = "备份失败。请检查文件夹路径、访问权限和可用空间。";
            return false;
        }

        private void EnsureBackupIdentity()
        {
            Guid id;
            if (Guid.TryParseExact(document.BackupId, "N", out id))
                return;
            document.BackupId = Guid.NewGuid().ToString("N");
            Changed();
        }

        private bool UpdateBackupSchedule(bool runNow = true)
        {
            backupTimer.Enabled = Options.Backup.Enabled;
            return !runNow || !Options.Backup.Enabled || RunBackup(false);
        }

        internal string RestoreBackup(string path)
        {
            MemoDocument restored = MemoStorage.ReadBackup(path);
            EnsureBackupIdentity();
            CaptureRecentNote();
            string safetyCopy = storage.SaveBeforeRestore(document, DateTime.UtcNow);
            restored.BackupId = document.BackupId;
            restored.BackupCreated = null;
            restored.Options.Backup = Options.Backup;
            storage.Save(restored);

            heartbeat.Stop();
            saveTimer.Stop();
            dirty = saveError = showingSaveStatus = false;
            if (settings != null) settings.Close();
            if (library != null) library.Close();
            if (history != null) history.Close();
            if (emptyDirectory != null) emptyDirectory.Close();
            foreach (MemoWindow window in windows.Values)
                window.ClosePermanently();
            windows.Clear();
            foreach (ShortcutAction action in Enum.GetValues(typeof(ShortcutAction)))
                dispatcher.Bind(action, null);

            document = restored;
            lastOpened = document.RecentNote.HasValue && document.RecentNote.Value >= 0 &&
                document.RecentNote.Value < document.Notes.Count ? document.Notes[document.RecentNote.Value] : null;
            directoryTag = null;
            firstDirectoryPending = true;
            MemoTheme.Change(Options.ThemeColor);
            foreach (MemoData note in document.Notes)
                AddWindow(note, false);
            BindShortcuts();
            heartbeat.Start();
            return safetyCopy;
        }

        internal void ShowSettings(MemoData note)
        {
            if (settings == null || settings.IsDisposed)
                settings = new SettingsWindow(this);
            settings.RefreshNotes(note);
            settings.RefreshIntegrations();
            settings.Show();
            settings.Activate();
        }

        internal void ShowLibrary(bool showDeleted)
        {
            if (library == null || library.IsDisposed)
                library = new LibraryWindow(this);
            library.Show();
            library.OpenPage(showDeleted);
        }

        internal void ShowHistory(MemoData note)
        {
            if (note == null || !windows.ContainsKey(note))
                return;
            if (history == null || history.IsDisposed)
                history = new HistoryWindow(this);
            history.ShowVersions(note);
        }

        internal void RestoreRevision(MemoData note, MemoRevision version)
        {
            MemoWindow window;
            if (note != null && version != null && windows.TryGetValue(note, out window))
                window.RestoreRevision(version);
        }

        internal void NoteEdited(MemoData note)
        {
            note.LastEdited = DateTime.UtcNow;
            Changed();
            RefreshLists(null);
        }

        internal void ApplyOptions()
        {
            foreach (MemoWindow window in windows.Values)
                window.ApplyOptions();
            Changed();
        }

        internal void SetThemeColor(int? argb)
        {
            if (Options.ThemeColor == argb)
                return;
            Options.ThemeColor = argb;
            MemoTheme.Change(argb, Application.OpenForms.Cast<Form>().ToArray());
            Changed();
        }

        internal void Changed()
        {
            QueueSave(true);
        }

        private void QueueSave(bool showStatus)
        {
            if (!dirty)
            {
                dirty = true;
                saveTimer.Interval = 250;
                saveTimer.Start();
            }
            if (showStatus && !showingSaveStatus)
            {
                showingSaveStatus = true;
                if (!saveError)
                    ShowSaveState("正在保存…", MemoTheme.Muted);
            }
        }

        internal bool Flush()
        {
            if (!dirty)
                return true;
            try
            {
                CaptureRecentNote();
                storage.Save(document);
                dirty = false;
                if (showingSaveStatus || saveError)
                    ShowSaveState("已保存到本机", MemoTheme.Saved);
                saveError = false;
                showingSaveStatus = false;
                saveTimer.Stop();
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }

            if (!saveError)
            {
                ShowSaveState("保存失败，正在重试", MemoTheme.Error);
                saveError = true;
            }
            saveTimer.Interval = 2000;
            saveTimer.Start();
            return false;
        }

        private void CaptureRecentNote()
        {
            int recentIndex = document.Notes.IndexOf(lastOpened);
            document.RecentNote = recentIndex < 0 ? (int?)null : recentIndex;
        }

        internal void Quit()
        {
            if (closing)
                return;
            if (!Flush() && MessageBox.Show("最新修改未能保存。仍要退出吗？", "贴边便笺", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            closing = true;
            heartbeat.Stop();
            backupTimer.Stop();
            if (settings != null)
                settings.Close();
            if (library != null)
                library.Close();
            if (history != null)
                history.Close();
            if (emptyDirectory != null)
                emptyDirectory.Close();
            foreach (MemoWindow window in windows.Values)
                window.ClosePermanently();
            tray.Visible = false;
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.SessionEnding -= OnSessionEnding;
                heartbeat.Dispose();
                saveTimer.Dispose();
                backupTimer.Dispose();
                tray.Dispose();
                trayMenu.Dispose();
                dispatcher.Dispose();
                NoteArtwork.Dispose();
                Icon.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs args)
        {
            if (dispatcher.IsDisposed)
                return;
            try
            {
                if (dispatcher.InvokeRequired)
                    dispatcher.Invoke(new Func<bool>(Flush));
                else
                    Flush();
            }
            catch (InvalidOperationException) { }
        }

        private void AddWindow(MemoData note, bool avoidOverlap)
        {
            var occupied = new List<Rectangle>();
            foreach (MemoData placed in windows.Keys)
                occupied.Add(Layout.Bounds(placed, false));
            bool hasTab = note.Tab != null;
            if (hasTab && avoidOverlap)
            {
                Rectangle target = Layout.Bounds(note, false);
                hasTab = !occupied.Exists(delegate(Rectangle other) { return other.IntersectsWith(target); });
            }
            if (!hasTab)
                note.Tab = new MemoPosition(Layout.FindTabSlot(occupied));
            if (note.Panel == null)
                note.Panel = new MemoPosition(Layout.PanelNearTab(note));

            var window = new MemoWindow(this, note);
            windows.Add(note, window);
            if (showingSaveStatus || saveError)
                window.SetSaveState(saveError ? "保存失败，正在重试" : "正在保存…", saveError ? MemoTheme.Error : MemoTheme.Muted);
            window.Show();
        }

        private void OnTick(object sender, EventArgs args)
        {
            Point mouse = Cursor.Position;
            bool mousePressed = Control.MouseButtons != MouseButtons.None;
            long now = Now;
            bool moving = false;
            foreach (MemoWindow window in windows.Values)
                moving |= window.UpdateInteraction(mouse, mousePressed, now, trayMenu.Visible);
            int interval = moving ? 15 : 34;
            if (heartbeat.Interval != interval)
                heartbeat.Interval = interval;
        }

        private void OpenFromTray()
        {
            if (firstDirectoryPending || document.Notes.Count == 0)
                OpenDirectory();
            else
                OpenLast();
        }

        private void OpenDirectory()
        {
            if (closing)
                return;
            TakeFirstDirectory();
            MemoData anchor = lastOpened ?? (document.Notes.Count == 0 ? null : document.Notes[0]);
            if (anchor != null)
            {
                windows[anchor].ShowDirectory();
                return;
            }

            if (emptyDirectory == null || emptyDirectory.IsDisposed)
            {
                emptyDirectory = new Form
                {
                    Text = "便笺目录", Icon = Icon, BackColor = MemoTheme.Paper, TopMost = true,
                    StartPosition = FormStartPosition.CenterScreen, AutoScaleMode = AutoScaleMode.None,
                    FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
                    ClientSize = new Size(Layout.Px(358), Layout.Px(232)),
                    Padding = new Padding(Layout.Px(16))
                };
                var content = new MemoDirectory(this, OpenNote, delegate
                {
                    emptyDirectory.Close();
                    CreateNote();
                }) { Dock = DockStyle.Fill };
                emptyDirectory.Controls.Add(content);
                content.LoadNotes();
            }
            emptyDirectory.Show();
            emptyDirectory.Activate();
        }

        private void OpenLast()
        {
            if (closing)
                return;
            if (lastOpened != null)
                OpenNote(lastOpened);
            else if (document.Notes.Count != 0)
                OpenNote(document.Notes[0]);
            else
                OpenDirectory();
        }

        private void RefreshLists(MemoData selection)
        {
            if (!string.IsNullOrEmpty(directoryTag) && !DirectoryTags.Contains(directoryTag, StringComparer.OrdinalIgnoreCase))
                directoryTag = null;
            if (emptyDirectory != null && !emptyDirectory.IsDisposed && document.Notes.Count != 0)
                emptyDirectory.Close();
            if (settings != null && !settings.IsDisposed && settings.Visible)
                settings.RefreshNotes(selection);
            if (library != null && !library.IsDisposed && library.Visible)
                library.RefreshContent();
            foreach (MemoWindow window in windows.Values)
                window.RefreshDirectory();
            if (history != null && !history.IsDisposed && history.Visible)
            {
                if (windows.ContainsKey(history.Note))
                    history.RefreshVersions();
                else
                    history.Close();
            }
        }

        private void ShowSaveState(string message, Color color)
        {
            foreach (MemoWindow window in windows.Values)
                window.SetSaveState(message, color);
        }
    }

    internal sealed class DesktopLayout
    {
        private readonly float scale;

        internal DesktopLayout()
        {
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
                scale = graphics.DpiX / 96f;
        }

        internal int Px(int value) { return (int)Math.Round(value * scale); }

        internal Rectangle Bounds(MemoData note, bool open)
        {
            MemoPosition position = open ? note.Panel : note.Tab;
            Size preferred = new Size(Px(open ? 358 : 26), Px(open ? 328 : 44));
            Point origin = position.ToPoint();
            return Constrain(origin, preferred, Screen.FromPoint(origin).WorkingArea);
        }

        internal Point FindTabSlot(List<Rectangle> occupied)
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int width = Px(26), height = Px(44), gap = Px(8), inset = Px(4);
            int rows = Math.Max(1, (area.Height - inset * 2) / (height + gap));
            int columns = Math.Max(1, (area.Width - inset * 2) / (width + gap));
            int startRow = rows / 3;
            Point first = new Point(area.Right - width - inset, area.Top + inset + startRow * (height + gap));
            for (int column = 0; column < columns; column++)
            {
                int x = first.X - column * (width + gap);
                for (int offset = 0; offset < rows; offset++)
                {
                    int row = (startRow + offset) % rows;
                    var spot = new Point(x, area.Top + inset + row * (height + gap));
                    var candidate = new Rectangle(spot, new Size(width, height));
                    if (!occupied.Exists(delegate(Rectangle other) { return other.IntersectsWith(candidate); }))
                        return Constrain(spot, candidate.Size, area).Location;
                }
            }
            return Constrain(first, new Size(width, height), area).Location;
        }

        internal Point PanelNearTab(MemoData note)
        {
            Rectangle tab = Bounds(note, false);
            Rectangle area = Screen.FromPoint(tab.Location).WorkingArea;
            var size = new Size(Px(358), Px(328));
            int x = tab.Left < area.Left + area.Width / 2 ? tab.Right + Px(6) : tab.Left - Px(6) - size.Width;
            return Constrain(new Point(x, tab.Top), size, area).Location;
        }

        internal static Rectangle Constrain(Point origin, Size desired, Rectangle area)
        {
            int width = Math.Min(desired.Width, area.Width);
            int height = Math.Min(desired.Height, area.Height);
            return new Rectangle(
                Math.Min(area.Right - width, Math.Max(area.Left, origin.X)),
                Math.Min(area.Bottom - height, Math.Max(area.Top, origin.Y)), width, height);
        }
    }

}
