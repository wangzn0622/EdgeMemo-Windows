using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo4
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Keyphrase = "青柠 ProjectX";
        private const string SecondText = "收集箱\r\n这是另一张便笺";
        private const string ThirdText = "待处理 📌\r\n使用 PROJECTX 的便笺";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var store = new MemoStorage(args[1]);
                if (args[0] == "exercise")
                    Exercise(store, args[1]);
                else if (args[0] == "restore")
                    RestoreAfterRestart(store);
                else
                    VerifyFinalState(store);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static string BuildLongNote()
        {
            var text = new StringBuilder("收集箱\r\n");
            for (int line = 0; line < 70; line++)
                text.AppendLine("便笺里之前的文字 " + line);
            text.AppendLine("这里才出现青柠 ProjectX 的命中项。");
            for (int line = 0; line < 30; line++)
                text.AppendLine("下面是其他内容。");
            return text.ToString();
        }

        private static void Exercise(MemoStorage store, string directory)
        {
            var legacy = new MemoDocument { Options = new MemoOptions { Animate = true, CollapseDelay = 620, TabOpacity = 67 } };
            legacy.Notes.Add(new MemoData { Text = BuildLongNote() });
            legacy.Notes.Add(new MemoData { Text = SecondText });
            legacy.Notes.Add(new MemoData { Text = ThirdText });
            store.Save(legacy);
            using (var app = new MemoApp(store))
            {
                Field<Timer>(app, "heartbeat").Stop();
                var notes = app.Notes.ToList();
                var first = notes[0];
                var second = notes[1];
                var third = notes[2];
                Require(app.Options.CollapseDelay == 620 && app.Options.TabOpacity == 67 && !app.Deleted.Any(),
                    "A v3 workspace did not upgrade with its old settings and an empty trash.");
                Point tab = first.Tab.ToPoint();
                Point panel = first.Panel.ToPoint();
                app.ShowLibrary(false);
                Application.DoEvents();
                var library = Field<LibraryWindow>(app, "library");
                var query = Field<TextBox>(library, "query");
                var results = Field<ListBox>(library, "results");
                query.Text = "   ";
                Require(results.Items.Count == 0, "A blank query produced matches.");
                query.Text = "no match here";
                Require(results.Items.Count == 0, "An unknown query produced matches.");
                query.Text = "projectx";
                Require(results.Items.Count == 2, "Full text search missed an uppercase or body-only hit.");
                query.Text = "青柠 projectx";
                Require(results.Items.Count == 1 && results.Items[0].ToString().Contains(Keyphrase),
                    "The result lost the Chinese/English body match or its excerpt.");
                Capture(library, Path.Combine(directory, "search.png"));
                ClickResult(results, 0);
                var active = Field<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoWindow opened = active[first];
                FinishMotion(opened);
                var editor = Field<MemoEditor>(opened, "editor");
                Require(opened.Bounds == app.Layout.Bounds(first, true) &&
                    editor.SelectionStart == MemoEditor.EditIndex(first.Text, first.Text.IndexOf(Keyphrase, StringComparison.Ordinal)),
                    "A single results click did not open the matching note at the match.");
                Require(SendMessage(editor.Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero).ToInt32() > 0,
                    "Opening a deep body match did not scroll to the right region.");

                app.DeleteNote(first);
                Require(results.Items.Count == 0 && !active.ContainsKey(first) && app.Deleted.Single().Note == first,
                    "Deleting a note did not remove it from search and move it into recently deleted.");
                app.DeleteNote(second);
                app.DeleteNote(second);
                Require(app.Deleted.Count() == 2 && app.Deleted.First().Note == second,
                    "Recent deletes were duplicated or in the wrong order.");

                app.ShowLibrary(true);
                Application.DoEvents();
                var removed = Field<ListBox>(library, "deleted");
                var restore = Field<Button>(library, "restore");
                Require(removed.Items.Count == 2 && !restore.Enabled, "Recently deleted did not list the right notes.");
                Require(removed.Items[0].ToString().Contains("这是另一张便笺") && removed.Items[1].ToString().Contains("之前的文字"),
                    "Recently deleted did not distinguish notes with identical first lines.");
                removed.SelectedIndex = 1;
                Capture(library, Path.Combine(directory, "deleted.png"));
                restore.PerformClick();
                FinishMotion(active[first]);
                Require(app.Deleted.Count() == 1 && app.Notes.Contains(first) && removed.Items.Count == 1 &&
                    active[first].Bounds == app.Layout.Bounds(first, true) && first.Tab.ToPoint() == tab &&
                    first.Panel.ToPoint() == panel && first.Text == BuildLongNote(),
                    "Restoring through the UI did not recover the original content and positions.");

                app.ShowLibrary(false);
                query.Text = "ProjectX";
                Require(results.Items.Count == 2, "A restored note was missing from search.");
                Field<MemoEditor>(active[first], "editor").Text += "新写的独特词";
                query.Text = "独特词";
                Require(results.Items.Count == 1, "Search did not see current editor content.");
                Field<MemoEditor>(active[first], "editor").Text = BuildLongNote();
                Require(results.Items.Count == 0, "Editing an open note left a stale match in the search list.");

                app.DeleteNote(third);
                app.DeleteNote(first);
                string backup = Path.Combine(directory, "backup.json");
                app.ExportNotes(backup);
                Require(MemoStorage.Import(backup).Count == 0, "An active-notes backup unexpectedly included recently deleted records.");
                Require(app.Deleted.Count() == 3 && !app.Notes.Any(), "Deleting all notes left one in the active workspace.");
                app.Quit();
            }
            Console.WriteLine("Backwards compatibility, mixed-language full text search, single-click caret navigation, and in-app trash recovery verified.");
        }

        private static void RestoreAfterRestart(MemoStorage store)
        {
            using (var app = new MemoApp(store))
            {
                Field<Timer>(app, "heartbeat").Stop();
                Require(!app.Notes.Any() && app.Deleted.Select(entry => entry.Note.Text).SequenceEqual(
                    new[] { BuildLongNote(), ThirdText, SecondText }), "The recently deleted list did not survive restart in order.");
                var record = app.Deleted.ElementAt(1);
                Point tab = record.Note.Tab.ToPoint();
                Point panel = record.Note.Panel.ToPoint();
                app.ShowLibrary(true);
                Application.DoEvents();
                var library = Field<LibraryWindow>(app, "library");
                Field<ListBox>(library, "deleted").SelectedIndex = 1;
                Field<Button>(library, "restore").PerformClick();
                var recovered = app.Notes.Single();
                Require(app.Deleted.Count() == 2 && recovered.Text == ThirdText && recovered.Tab.ToPoint() == tab &&
                    recovered.Panel.ToPoint() == panel, "Restoring after restarting did not recover the original data.");
                app.Quit();
            }
            Console.WriteLine("Deletion history and recovery survived a fresh process.");
        }

        private static void VerifyFinalState(MemoStorage store)
        {
            MemoDocument restored = store.OpenWorkspace();
            Require(restored.Notes.Count == 1 && restored.Notes[0].Text == ThirdText && restored.Deleted.Count == 2,
                "The restored note and trash were not committed together.");
            Console.WriteLine("The restored workspace persisted with one active note and two remaining in recently deleted.");
        }

        private static void FinishMotion(MemoWindow window)
        {
            Application.DoEvents();
            var pointer = new Point(window.Left + 2, window.Top + 2);
            window.UpdateInteraction(pointer, false, Field<long>(window, "motionStart") + 300, false);
        }

        private static void ClickResult(ListBox list, int index)
        {
            Rectangle row = list.GetItemRectangle(index);
            typeof(Control).GetMethod("OnMouseClick", Private).Invoke(list,
                new object[] { new MouseEventArgs(MouseButtons.Left, 1, row.X + 5, row.Y + 5, 0) });
        }

        private static void Capture(Form form, string path)
        {
            using (var picture = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
                picture.Save(path);
            }
        }

        private static T Field<T>(object target, string name)
        {
            return (T)target.GetType().GetField(name, Private).GetValue(target);
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition)
                throw new InvalidOperationException(reason);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr handle, uint message, IntPtr wparam, IntPtr lparam);
    }
}
