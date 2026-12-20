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
    internal static class VerifyMemo5
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Original = "原便笺 📌\r\n有两行";
        private const string BeforeOverwrite = "改好的正文\r\n第二行保留";
        private const string Overwritten = "误覆盖的正文";
        private const string TaskOne = "采购灯泡";
        private const string TaskTwo = "核对 蓝莓314 ✨";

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
                else
                    Reopen(store);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Exercise(MemoStorage store, string directory)
        {
            File.WriteAllText(store.WorkspacePath,
                "{\"version\":1,\"notes\":[{\"text\":\"原便笺 📌\\n有两行\"}],\"recentlyDeleted\":[],\"settings\":{\"animate\":false,\"tabOpacity\":72,\"collapseDelay\":550}}",
                new UTF8Encoding(false));
            using (var app = new MemoApp(store))
            {
                Field<Timer>(app, "heartbeat").Stop();
                MemoData note = app.Notes.Single();
                Require(note.Text == Original && note.Tasks.Count == 0 && note.History.Count == 0 && app.Options.TabOpacity == 72,
                    "The previous workspace did not retain its note and settings.");
                app.OpenNote(note);
                Application.DoEvents();
                MemoWindow window = Window(app, note);
                var editor = Field<MemoEditor>(window, "editor");
                editor.Text = "正文第一次变更";
                editor.AppendText("\r\n紧接着输入");
                Require(note.History.Count == 1 && note.History[0].Text == Original,
                    "Continuous edits did not share the previous version.");
                typeof(MemoWindow).GetField("lastEdit", Private).SetValue(window, -3000L);
                editor.Text = BeforeOverwrite;
                Require(note.History.Count == 2 && note.History[0].Text.Contains("紧接着输入"),
                    "A separate editing session lost its prior content.");

                Field<Button>(window, "tasksView").PerformClick();
                var checklist = Field<ChecklistView>(window, "checklist");
                Require(note.ShowChecklist && checklist.Visible && !editor.Visible,
                    "The checklist and body could not be switched independently.");
                AddTask(checklist, TaskOne);
                AddTask(checklist, TaskTwo);
                Require(note.Tasks.Count == 2 && note.Tasks[1].Text == TaskTwo && note.Text == BeforeOverwrite,
                    "Adding tasks changed the body or lost an item.");
                var map = Field<Dictionary<MemoTask, TextBox>>(checklist, "taskInputs");
                TextBox firstInput = map[note.Tasks[0]];
                CheckBox check = firstInput.Parent.Controls.OfType<CheckBox>().Single();
                Check(check);
                Require(check.Checked && note.Tasks[0].Done && firstInput.Font.Strikeout,
                    "Checking a task did not apply and store the strikethrough.");
                Capture(window, Path.Combine(directory, "checklist.png"));

                firstInput.Text = "采购节能灯泡";
                MemoRevision chosen = note.History[0];
                Require(chosen.Text == BeforeOverwrite && chosen.Tasks[0].Done && chosen.Tasks[0].Text == TaskOne &&
                    chosen.Tasks[1].Text == TaskTwo && !chosen.Tasks[1].Done, "History did not store a deep copy of both task states.");
                Check(check);
                Require(!firstInput.Font.Strikeout && !note.Tasks[0].Done, "Unchecking a task did not remove the strike.");
                var remove = firstInput.Parent.Controls.OfType<Button>().Single();
                remove.PerformClick();
                Require(note.Tasks.Count == 1 && note.History[0].Tasks.Count == 2, "Removing an item did not keep its prior version.");
                Field<Button>(window, "textView").PerformClick();
                editor.Text = Overwritten;

                app.ShowHistory(note);
                Application.DoEvents();
                var history = Field<HistoryWindow>(app, "history");
                Field<ListBox>(history, "versions").SelectedIndex = note.History.IndexOf(chosen);
                var preview = Field<RichTextBox>(history, "preview");
                Require(preview.ReadOnly && MemoStorage.NormalizeText(preview.Text).Contains(BeforeOverwrite) &&
                    preview.Text.Contains("☑  " + TaskOne) && preview.Text.Contains("☐  " + TaskTwo),
                    "The historical preview did not show the original body and completion states.");
                Capture(history, Path.Combine(directory, "history.png"));
                Field<Button>(history, "restore").PerformClick();
                Require(note.Text == BeforeOverwrite && MemoStorage.NormalizeText(editor.Text) == BeforeOverwrite && note.Tasks.Count == 2 &&
                    note.Tasks[0].Text == TaskOne && note.Tasks[0].Done && !note.Tasks[1].Done,
                    "Restore did not recover the body and checklist together.");
                Require(note.History[0].Text == Overwritten && note.History[0].Tasks.Count == 1,
                    "Restoring a version did not preserve the overwritten current content.");

                app.ShowLibrary(false);
                Application.DoEvents();
                var library = Field<LibraryWindow>(app, "library");
                Field<TextBox>(library, "query").Text = "蓝莓314";
                var results = Field<ListBox>(library, "results");
                Require(results.Items.Count == 1 && results.Items[0].ToString().Contains("清单"),
                    "Full-text search did not include checklist items.");
                ClickResult(results);
                Require(note.ShowChecklist && checklist.Visible && map[note.Tasks[1]].SelectionStart == 3,
                    "A checklist search result did not open and locate that task.");

                string backup = Path.Combine(directory, "tasks-and-history.json");
                app.ExportNotes(backup);
                MemoData exported = MemoStorage.Import(backup).Single();
                Require(exported.Tasks[0].Done && exported.Tasks[0].Text == TaskOne &&
                    exported.History.Any(version => version.Text == Overwritten), "Export/import lost the checklist or revision history.");
                app.DeleteNote(note);
                app.RestoreNote(app.Deleted.Single());
                Application.DoEvents();
                Require(note.Tasks[0].Done && note.History.Any(version => version.Text == Overwritten) &&
                    Window(app, note).Bounds == app.Layout.Bounds(note, true), "Recovering a deleted note lost its checklist or history.");
                app.Quit();
            }
            CheckHistoryLimit();
            Console.WriteLine("V4 migration, checklist editing and strike, grouping, history preview and restore, search, backup and recent-delete recovery verified.");
        }

        private static void Reopen(MemoStorage store)
        {
            using (var app = new MemoApp(store))
            {
                Field<Timer>(app, "heartbeat").Stop();
                MemoData note = app.Notes.Single();
                app.OpenNote(note);
                Application.DoEvents();
                MemoWindow window = Window(app, note);
                var checklist = Field<ChecklistView>(window, "checklist");
                var inputs = Field<Dictionary<MemoTask, TextBox>>(checklist, "taskInputs");
                Require(note.Text == BeforeOverwrite && note.ShowChecklist && checklist.Visible &&
                    note.Tasks[0].Done && inputs[note.Tasks[0]].Font.Strikeout && !inputs[note.Tasks[1]].Font.Strikeout,
                    "Reopening did not restore the body and visible task checkmarks.");
                var prior = note.History.First(version => version.Text == Overwritten);
                app.RestoreRevision(note, prior);
                Require(note.Text == Overwritten && note.Tasks.Count == 1 && note.Tasks[0].Text == TaskTwo &&
                    note.History[0].Text == BeforeOverwrite && note.History[0].Tasks[0].Done,
                    "A second process could not restore the pre-recovery version without losing current content.");
                app.Quit();
            }
            Console.WriteLine("A fresh process restored the checklist, saved checkmarks and history, and could recover the previous version.");
        }

        private static void CheckHistoryLimit()
        {
            var note = new MemoData { Text = "0" };
            for (int index = 1; index <= 53; index++)
            {
                note.CaptureRevision();
                note.Text = index.ToString();
            }
            Require(note.History.Count == 50 && note.History[0].Text == "52" && note.History[49].Text == "3",
                "The expected recent history was not preserved at the retention limit.");
        }

        private static void AddTask(ChecklistView checklist, string text)
        {
            Field<TextBox>(checklist, "input").Text = text;
            Field<Button>(checklist, "add").PerformClick();
        }

        private static void Check(CheckBox check)
        {
            typeof(CheckBox).GetMethod("OnClick", Private).Invoke(check, new object[] { EventArgs.Empty });
        }

        private static void ClickResult(ListBox list)
        {
            Rectangle row = list.GetItemRectangle(0);
            typeof(Control).GetMethod("OnMouseClick", Private).Invoke(list,
                new object[] { new MouseEventArgs(MouseButtons.Left, 1, row.X + 5, row.Y + 5, 0) });
        }

        private static MemoWindow Window(MemoApp app, MemoData note)
        {
            return Field<Dictionary<MemoData, MemoWindow>>(app, "windows")[note];
        }

        private static void Capture(Form form, string path)
        {
            using (var picture = new Bitmap(form.Width, form.Height))
            {
                bool printed;
                using (var graphics = Graphics.FromImage(picture))
                {
                    IntPtr device = graphics.GetHdc();
                    try { printed = PrintWindow(form.Handle, device, 2); }
                    finally { graphics.ReleaseHdc(device); }
                }
                if (!printed)
                    form.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
                picture.Save(path);
            }
        }

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr window, IntPtr device, uint flags);

        private static T Field<T>(object target, string name)
        {
            return (T)target.GetType().GetField(name, Private).GetValue(target);
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition)
                throw new InvalidOperationException(reason);
        }
    }
}
