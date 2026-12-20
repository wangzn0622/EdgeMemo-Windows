using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo8
    {
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Color Personal = Color.FromArgb(99, 151, 210);
        private static readonly Color Global = Color.FromArgb(105, 174, 123);
        private static readonly ShortcutBinding Search = new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.F8);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var storage = new MemoStorage(args[1]);
                var dispatcher = new HotkeyDispatcher((window, id, modifiers, key) => 0, (window, id) => 0);
                if (args[0] == "exercise")
                    Exercise(storage, dispatcher, args[1]);
                else
                    Reopen(storage, dispatcher, args[1]);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Exercise(MemoStorage storage, HotkeyDispatcher dispatcher, string folder)
        {
            var initial = new MemoDocument { Options = new MemoOptions(), Deleted = new List<DeletedMemo>() };
            initial.Options.Animate = false;
            initial.Notes.Add(new MemoData { Text = "个人便笺" });
            initial.Notes.Add(new MemoData { Text = "工作计划" });
            initial.Notes.Add(new MemoData { Text = "会议纪要" });
            initial.Deleted.Add(new DeletedMemo { Note = new MemoData { Text = "已经归档的便笺" }, DeletedAt = DateTime.UtcNow });
            storage.Save(initial);
            string backupFolder = Path.Combine(folder, "automatic-backups");
            using (var app = new MemoApp(storage, dispatcher))
            {
                Read<Timer>(app, "heartbeat").Stop();
                MemoData a = app.Notes.ElementAt(0), b = app.Notes.ElementAt(1), c = app.Notes.ElementAt(2);
                app.SetNoteProperties(a, new[] { "生活" }, Personal.ToArgb());
                app.SetNoteProperties(b, new[] { "工作", "work", "WORK", "  跟进 " }, null);
                app.SetNoteProperties(c, new[] { " WORK " }, null);
                Require(b.Tags.SequenceEqual(new[] { "工作", "work", "跟进" }) &&
                    app.DirectoryTags.Count(tag => string.Equals(tag, "work", StringComparison.OrdinalIgnoreCase)) == 1,
                    "Tags were not normalized or de-duplicated.");
                var windows = Read<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoWindow anchor = windows[a], common = windows[b];
                var aHeader = Read<Panel>(anchor, "header");
                var bHeader = Read<Panel>(common, "header");
                Color individual = aHeader.BackColor;
                app.SetThemeColor(Global.ToArgb());
                Require(aHeader.BackColor == individual && bHeader.BackColor == MemoTheme.Header &&
                    individual != MemoTheme.Header && a.Color == Personal.ToArgb(), "The custom color changed with the global theme.");
                app.SetNoteProperties(a, a.Tags, null);
                Require(aHeader.BackColor == bHeader.BackColor, "Resetting the individual color did not restore the global palette.");
                app.SetNoteProperties(a, a.Tags, Personal.ToArgb());

                anchor.ShowDirectory();
                var listing = Read<MemoDirectory>(anchor, "directory");
                var filter = Read<ComboBox>(listing, "tagFilter");
                filter.SelectedIndex = filter.Items.Cast<object>().Select((value, index) => new { value, index })
                    .First(item => string.Equals(item.value.ToString(), "work", StringComparison.OrdinalIgnoreCase)).index;
                Require(Read<ListBox>(listing, "notes").Items.Count == 2 && app.FilteredDirectoryNotes.SequenceEqual(new[] { b, c }),
                    "Choosing a directory tag did not filter to both matching notes.");
                app.MoveDirectoryNote(c, b, false);
                Require(app.Notes.SequenceEqual(new[] { a, c, b }) && app.FilteredDirectoryNotes.SequenceEqual(new[] { c, b }),
                    "Reordering while filtered moved an unrelated note.");
                Capture(anchor, Path.Combine(folder, "filtered-directory.png"));

                Require(app.Shortcut(ShortcutAction.Search).Matches(new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.F)),
                    "The search shortcut did not receive its default.");
                Require(app.TrySetShortcut(ShortcutAction.Search, app.Shortcut(ShortcutAction.NewNote)) != null &&
                    app.TrySetShortcut(ShortcutAction.Search, Search) == null, "Search did not reject duplicates or accept its own binding.");
                SendShortcut(dispatcher);
                var library = Read<LibraryWindow>(app, "library");
                Require(library != null && library.Visible, "The search shortcut message did not open search.");

                if (!app.ConfigureBackup(backupFolder, 7, true))
                {
                    MemoBackup.Run(storage.OpenWorkspace(), DateTime.UtcNow, false);
                    throw new InvalidOperationException("Configuring a usable directory failed: " + app.BackupStatus);
                }
                string snapshot = Directory.GetFiles(backupFolder, "*.json").Single();
                Require(app.RunBackup(false) && Directory.GetFiles(backupFolder, "*.json").Length == 1, "Scheduled backups ran twice in a day.");
                var old = storage.OpenWorkspace();
                var other = storage.OpenWorkspace();
                other.BackupId = Guid.NewGuid().ToString("N");
                MemoBackup.Run(old, DateTime.UtcNow.AddDays(-9), true);
                MemoBackup.Run(old, DateTime.UtcNow.AddDays(-2), true);
                MemoBackup.Run(other, DateTime.UtcNow.AddDays(-10), true);
                File.WriteAllText(Path.Combine(backupFolder, "unrelated.json"), "{}");
                Require(app.RunBackup(true), "Manual backup failed.");
                var after = Directory.GetFiles(backupFolder, "*.json");
                Require(after.Length == 5 && after.Contains(snapshot) &&
                    after.Any(path => Path.GetFileName(path).StartsWith("EdgeMemo-" + other.BackupId.Substring(0, 12) + "-")) &&
                    after.Contains(Path.Combine(backupFolder, "unrelated.json")), "Retention did not remove only old snapshots for this workspace.");
                using (var dialog = new BackupSettingsWindow(app))
                {
                    dialog.Show();
                    Application.DoEvents();
                    Capture(dialog, Path.Combine(folder, "backup-settings.png"));
                }

                app.SetThemeColor(Color.Salmon.ToArgb());
                app.SetNoteProperties(a, new[] { "恢复前" }, null);
                string recovery = app.RestoreBackup(snapshot);
                MemoDocument safety = MemoStorage.ReadBackup(recovery);
                Require(safety.Notes.First().Tags.Contains("恢复前") && safety.Options.ThemeColor == Color.Salmon.ToArgb(),
                    "Restoring did not create a safety copy of the previous workspace.");
                Require(app.Options.ThemeColor == Global.ToArgb() && app.Options.Backup.Folder == backupFolder &&
                    app.Options.Backup.RetentionDays == 7 && app.Deleted.Single().Note.Text == "已经归档的便笺" &&
                    app.Notes.First().Color == Personal.ToArgb() && app.Notes.First().Tags.Contains("生活"),
                    "Full backup restoration lost color, tags, deleted notes, or backup preferences.");
                app.Quit();
            }
            Console.WriteLine("Tag editing and filtering, note colors, search dispatch, backup retention and whole-workspace restoration verified.");
        }

        private static void Reopen(MemoStorage storage, HotkeyDispatcher dispatcher, string folder)
        {
            string backups = Path.Combine(folder, "automatic-backups");
            int before = Directory.GetFiles(backups, "*.json").Length;
            using (var app = new MemoApp(storage, dispatcher))
            {
                Read<Timer>(app, "heartbeat").Stop();
                Require(app.Options.Backup.Enabled && app.Options.Backup.Folder == backups && app.Options.Backup.RetentionDays == 7 &&
                    app.Shortcut(ShortcutAction.Search).Matches(Search) && app.ShortcutActive(ShortcutAction.Search), "New settings did not survive restart.");
                Require(Directory.GetFiles(backups, "*.json").Length == before, "Restart duplicated today's scheduled backup.");
                Require(app.Notes.First().Tags.Contains("生活") && app.Notes.First().Color == Personal.ToArgb() &&
                    app.Deleted.Count() == 1 && app.DirectoryNotes.ElementAt(1).Text == "会议纪要",
                    "Restored note appearance, tags, or directory sequence was not persisted.");
                SendShortcut(dispatcher);
                Require(Read<LibraryWindow>(app, "library").Visible, "The saved shortcut did not dispatch after a fresh start.");
                app.Quit();
            }
            Console.WriteLine("All four features and the restored workspace survived a fresh process.");
        }

        private static void SendShortcut(HotkeyDispatcher dispatcher)
        {
            var registrations = (IDictionary)typeof(HotkeyDispatcher).GetField("registered", Private).GetValue(dispatcher);
            object registration = registrations[ShortcutAction.Search];
            int id = (int)registration.GetType().GetField("Id", Private).GetValue(registration);
            Require(PostMessage(dispatcher.Handle, 0x0312, (IntPtr)id, IntPtr.Zero), "Could not dispatch a Windows hotkey message.");
            Application.DoEvents();
        }

        private static void Capture(Form form, string path)
        {
            using (var image = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(path);
            }
        }

        private static T Read<T>(object target, string name) { return (T)target.GetType().GetField(name, Private).GetValue(target); }
        private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    }
}
