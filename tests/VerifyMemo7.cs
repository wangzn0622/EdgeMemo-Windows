using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo7
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Body = "正文 A 😀\r\n这里可以加粗\r\n最后一行";
        private const string Inserted = " 新的粗体";
        private static readonly Color Theme = Color.FromArgb(107, 153, 197);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var storage = new MemoStorage(args[1]);
                if (args[0] == "exercise")
                    Exercise(storage, args[1]);
                else
                    Reopen(storage);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Exercise(MemoStorage storage, string folder)
        {
            DateTime time = DateTime.UtcNow.AddDays(-1);
            var initial = new MemoDocument { Options = new MemoOptions() };
            initial.Notes.Add(new MemoData { Text = Body, LastEdited = time.AddMinutes(2) });
            initial.Notes.Add(new MemoData { Text = "正文 B", LastEdited = time.AddMinutes(3) });
            initial.Notes.Add(new MemoData { Text = "正文 C", LastEdited = time.AddMinutes(1) });
            storage.Save(initial);
            using (var app = new MemoApp(storage))
            {
                Read<Timer>(app, "heartbeat").Stop();
                MemoData a = app.Notes.ElementAt(0), b = app.Notes.ElementAt(1), c = app.Notes.ElementAt(2);
                var windows = Read<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoWindow aWindow = windows[a], bWindow = windows[b], cWindow = windows[c];

                aWindow.ShowDirectory();
                FinishAnimation(aWindow);
                var directory = Read<MemoDirectory>(aWindow, "directory");
                var list = Read<ListBox>(directory, "notes");
                var recent = Read<CheckBox>(directory, "recentFirst");
                DateTime? cEdited = c.LastEdited;
                Require(recent.Checked && app.DirectoryNotes.SequenceEqual(new[] { b, a, c }),
                    "The directory did not start in last-edited order.");
                DragToTop(list, 2);
                Require(!recent.Checked && app.Options.ManualDirectoryOrder &&
                    app.DirectoryNotes.SequenceEqual(new[] { c, b, a }) && c.LastEdited == cEdited,
                    "Dragging did not save the displayed order, or changed the note's edit time.");
                recent.Checked = true;
                Require(app.DirectoryNotes.SequenceEqual(new[] { b, a, c }), "Automatic ordering did not recover the timestamp order.");
                recent.Checked = false;
                Require(app.DirectoryNotes.SequenceEqual(new[] { c, b, a }), "Returning to manual order lost the saved sequence.");

                app.OpenNote(b);
                Require(aWindow.Bounds == app.Layout.Bounds(a, false), "Directory and editor were both expanded during navigation.");
                FinishAnimation(bWindow);
                app.OpenNote(c);
                FinishAnimation(cWindow);
                Require(cWindow.Bounds == app.Layout.Bounds(c, true), "The other editor did not open for the handoff check.");
                bWindow.ShowDirectory();
                Require(cWindow.Bounds == app.Layout.Bounds(c, false), "Returning to the directory left an editor expanded.");
                app.OpenNote(a);
                FinishAnimation(aWindow);
                var editor = Read<MemoEditor>(aWindow, "editor");
                int start = MemoEditor.EditIndex(Body, Body.IndexOf("加粗", StringComparison.Ordinal));
                editor.Select(start, 2);
                Command(editor, Keys.Control | Keys.B);
                Require(a.Text == Body && a.Bold != null && a.Bold.Count == 1 && a.Bold[0].Start == start && a.Bold[0].Length == 2,
                    "Ctrl+B did not save the exact Unicode and multiline selection as bold.");
                Require(a.LastEdited > b.LastEdited && app.DirectoryNotes.SequenceEqual(new[] { c, b, a }),
                    "Bold formatting did not update edit time, or changed the manual order.");

                editor.Select(editor.TextLength, 0);
                Command(editor, Keys.Control | Keys.B);
                foreach (char character in Inserted)
                    SendMessage(editor.Handle, 0x0102, (IntPtr)character, (IntPtr)1);
                Require(a.Text == Body + Inserted && a.Bold.Count == 2 &&
                    a.Bold[1].Start == MemoEditor.EditIndex(Body, Body.Length) && a.Bold[1].Length == Inserted.Length,
                    "Typing after Ctrl+B did not preserve the insertion style.");
                editor.Select(start, 2);
                Command(editor, Keys.Control | Keys.B);
                Require(a.Bold.Count == 1 && a.Bold[0].Start > start, "Ctrl+B did not remove bold from an already bold selection.");
                Command(editor, Keys.Control | Keys.Z);
                Require(a.Bold.Count == 2 && a.Bold[0].Start == start, "Undo did not restore and save the bold formatting.");

                app.ShowSettings(a);
                var settings = Read<SettingsWindow>(app, "settings");
                Control header = Read<Panel>(aWindow, "header");
                Color previousHeader = header.BackColor;
                typeof(SettingsWindow).GetMethod("SetThemeColor", Private).Invoke(settings, new object[] { (int?)Theme.ToArgb() });
                Require(app.Options.ThemeColor == Theme.ToArgb() && header.BackColor == MemoTheme.Header &&
                    header.BackColor != previousHeader && header.BackColor.B > header.BackColor.R &&
                    editor.BackColor == MemoTheme.Paper && a.Bold.Count == 2,
                    "The theme did not apply live, or applying it changed the editor's formatting.");
                settings.Close();
                Capture(aWindow, Path.Combine(folder, "theme-editor.png"));
                string backup = Path.Combine(folder, "backup.json");
                app.ExportNotes(backup);
                MemoData exported = MemoStorage.Import(backup).Single(note => note.Text == a.Text);
                Require(BoldRange.Same(exported.Bold, a.Bold) && exported.History.Any(version => version.Bold != null),
                    "Export/import dropped bold marks or their revision history. Live " + Describe(a.Bold) +
                    ", exported " + Describe(exported.Bold) + ", history " + string.Join("; ", exported.History.Select(version => Describe(version.Bold))));

                aWindow.ShowDirectory();
                Require(Read<CheckBox>(Read<MemoDirectory>(aWindow, "directory"), "recentFirst").Checked == false,
                    "The directory did not reopen in manual mode.");
                Capture(aWindow, Path.Combine(folder, "theme-directory.png"));
                app.Quit();
            }
            Console.WriteLine("Timestamp order, drag reorder, exclusive navigation, Ctrl+B, and live theme verified.");
        }

        private static void Reopen(MemoStorage storage)
        {
            using (var app = new MemoApp(storage))
            {
                Read<Timer>(app, "heartbeat").Stop();
                List<MemoData> ordered = app.DirectoryNotes.ToList();
                MemoData a = ordered.Last();
                Require(app.Options.ManualDirectoryOrder && ordered[0].Text == "正文 C" && ordered[1].Text == "正文 B" &&
                    a.Text == Body + Inserted && a.Bold != null && a.Bold.Count == 2 && app.Options.ThemeColor == Theme.ToArgb(),
                    "The manual order, custom theme, or bold text did not survive restart.");
                app.OpenNote(a);
                MemoWindow window = Read<Dictionary<MemoData, MemoWindow>>(app, "windows")[a];
                FinishAnimation(window);
                var editor = Read<MemoEditor>(window, "editor");
                Require(BoldRange.Same(a.Bold, editor.ReadBold()) && Read<Panel>(window, "header").BackColor.B > Read<Panel>(window, "header").BackColor.R,
                    "The reopened editor did not render the saved bold ranges and theme.");
                app.SetDirectoryOrder(false);
                Require(app.DirectoryNotes.First() == a, "Recent ordering did not use the persisted edit timestamp.");
                MemoRevision older = a.History.First(version => version.Bold != null && version.Bold.Count == 1 && version.Text == Body);
                app.RestoreRevision(a, older);
                Require(a.Text == Body && BoldRange.Same(older.Bold, editor.ReadBold()),
                    "Restoring a revision did not recover its distinct bold formatting.");
                app.Quit();
            }
            Console.WriteLine("Order, theme and formatting persisted, and version recovery restored the bold ranges.");
        }

        private static void DragToTop(ListBox list, int index)
        {
            Rectangle source = list.GetItemRectangle(index);
            Rectangle target = list.GetItemRectangle(0);
            Mouse(list, "OnMouseDown", source.Left + 9, source.Top + source.Height / 2);
            Mouse(list, "OnMouseMove", target.Left + 9, target.Top + 3);
            Mouse(list, "OnMouseUp", target.Left + 9, target.Top + 3);
        }

        private static void Mouse(ListBox list, string method, int x, int y)
        {
            typeof(Control).GetMethod(method, Private).Invoke(list, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x, y, 0) });
        }

        private static void Command(MemoEditor editor, Keys key)
        {
            typeof(MemoEditor).GetMethod("ProcessCmdKey", Private).Invoke(editor,
                new object[] { Message.Create(editor.Handle, 0, IntPtr.Zero, IntPtr.Zero), key });
        }

        private static void FinishAnimation(MemoWindow window)
        {
            Point inside = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
            window.UpdateInteraction(inside, false, Read<long>(window, "motionStart") + 250, false);
        }

        private static void Capture(Form form, string path)
        {
            using (var image = new Bitmap(form.Width, form.Height))
            {
                bool success;
                using (Graphics graphics = Graphics.FromImage(image))
                {
                    IntPtr dc = graphics.GetHdc();
                    try { success = PrintWindow(form.Handle, dc, 2); }
                    finally { graphics.ReleaseHdc(dc); }
                }
                if (!success)
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(path);
            }
        }

        private static T Read<T>(object target, string name) { return (T)target.GetType().GetField(name, Private).GetValue(target); }
        private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
        private static string Describe(List<BoldRange> ranges)
        {
            return ranges == null ? "regular" : string.Join(", ", ranges.Select(range => range.Start + "+" + range.Length));
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr window, IntPtr device, uint flags);
    }
}
