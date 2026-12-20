using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo2
    {
        private const string Legacy = "旧版便笺 📌\r\n\r\n第二行";
        private const string Edited = "新版内容\r\n保留第一张";
        private const string EditedSecond = "第二张便笺\r\n也会保存";
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string directory = args[1];
                var store = new MemoStorage(directory);
                if (args[0] == "reopen")
                    CheckReopen(store, directory);
                else if (args[0] == "message-loop")
                    RunMessageLoop(store);
                else
                    Exercise(store, directory);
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
            string legacyPath = Path.Combine(directory, "note.txt");
            File.WriteAllText(legacyPath, Legacy.Replace("\r\n", "\n"), new UTF8Encoding(false));
            using (var app = new MemoApp(store))
            {
                Field<System.Windows.Forms.Timer>(app, "heartbeat").Stop();
                Application.DoEvents();
                MemoData first = app.Notes.Single();
                MemoWindow window = Windows(app)[first];
                Require(first.Text == Legacy, "Legacy migration changed the note.");
                Rectangle tab = window.Bounds;
                Require(tab.Width == app.Layout.Px(26) && Math.Abs(window.Opacity - 0.75) < 0.02,
                    "The docked label did not have its compact size and opacity.");
                Capture(window, Path.Combine(directory, "tab.png"));

                Point onTab = Center(tab);
                long time = app.Now;
                window.UpdateInteraction(onTab, false, time, false);
                window.UpdateInteraction(onTab, false, time + 149, false);
                long start = Field<long>(window, "motionStart");
                window.UpdateInteraction(onTab, false, start + 115, false);
                int width = window.Width;
                Require(width > tab.Width && width < app.Layout.Px(358) && window.Opacity > 0.75 && window.Opacity < 1,
                    "Opening did not show an intermediate animation frame.");
                window.UpdateInteraction(onTab, false, start + 231, false);
                Rectangle panel = window.Bounds;
                Require(panel == app.Layout.Bounds(first, true) && panel.Width == app.Layout.Px(358),
                    "Animation did not land at the expanded position.");
                Capture(window, Path.Combine(directory, "panel.png"));
                window.UpdateInteraction(onTab, false, start + 1800, false);
                window.UpdateInteraction(onTab, false, start + 2400, false);
                Require(window.Bounds == panel, "A stationary pointer on the original tab caused a hover loop.");

                Point onPanel = Center(panel);
                Point away = new Point(Screen.PrimaryScreen.WorkingArea.Left + 2, Screen.PrimaryScreen.WorkingArea.Top + 2);
                window.UpdateInteraction(onPanel, false, start + 2450, false);
                window.UpdateInteraction(away, false, start + 2500, false);
                window.UpdateInteraction(away, false, start + 2500 + app.Options.CollapseDelay, false);
                start = Field<long>(window, "motionStart");
                window.UpdateInteraction(away, false, start + 102, false);
                Require(window.Width > tab.Width && window.Width < panel.Width, "Closing skipped its intermediate frame.");
                window.UpdateInteraction(away, false, start + 206, false);
                Require(window.Bounds == tab, "Moving away did not return to the original tab.");

                window.OpenManually();
                FinishAnimation(window, onPanel);
                Point originalTab = first.Tab.ToPoint();
                Point originalPanel = first.Panel.ToPoint();
                Drag(window, Field<Panel>(window, "header"), onPanel, -app.Layout.Px(95), -app.Layout.Px(45));
                Require(first.Panel.ToPoint() != originalPanel && first.Tab.ToPoint() == originalTab,
                    "Dragging the panel did not preserve the separate docked position.");
                Point movedPanel = first.Panel.ToPoint();

                window.PrepareTabMove();
                FinishAnimation(window, onTab);
                Require(window.Bounds == tab, "The move-tab action did not show the tab.");
                Drag(window, window, onTab, -app.Layout.Px(62), app.Layout.Px(33));
                Require(first.Tab.ToPoint() != originalTab && first.Panel.ToPoint() == movedPanel,
                    "Dragging the tab changed the expanded position or failed to save the docked position.");
                Point movedTab = first.Tab.ToPoint();

                MemoData second = app.CreateNote();
                Require(app.Notes.Count() == 2 && !app.Layout.Bounds(first, false).IntersectsWith(app.Layout.Bounds(second, false)),
                    "New notes overlapped tabs or did not open separately.");
                Field<MemoEditor>(window, "editor").Text = Edited;
                Field<MemoEditor>(Windows(app)[second], "editor").Text = EditedSecond;
                PumpUntil(delegate { return store.OpenWorkspace().Notes.Any(note => note.Text == EditedSecond); });

                app.ShowSettings(first);
                Application.DoEvents();
                SettingsWindow settings = Field<SettingsWindow>(app, "settings");
                Capture(settings, Path.Combine(directory, "settings.png"));
                Field<CheckBox>(settings, "animate").Checked = false;
                Field<TrackBar>(settings, "visibility").Value = 60;
                Field<NumericUpDown>(settings, "delay").Value = 0.7m;
                window.PrepareTabMove();
                Require(window.Bounds.Location == movedTab && Math.Abs(window.Opacity - 0.90) < 0.02,
                    "Move mode did not highlight the docked tab.");
                window.OpenManually();
                Require(window.Bounds.Location == movedPanel && window.Opacity == 1,
                    "The animation setting did not take effect immediately.");
                Call(window, "FoldManually");
                Require(Math.Abs(window.Opacity - 0.60) < 0.02, "The tab visibility setting did not take effect.");

                string backup = Path.Combine(directory, "roundtrip.json");
                app.ExportNotes(backup);
                List<MemoData> exported = MemoStorage.Import(backup);
                Require(exported.Count == 2 && exported[0].Text == Edited && exported[0].Panel.ToPoint() == movedPanel &&
                    exported[0].Tab.ToPoint() == movedTab, "The backup changed note text or positions.");
                Require(app.ImportNotes(backup) == 2 && app.Notes.Count() == 4 &&
                    app.Notes.First() == first && first.Text == Edited, "Import did not preserve the existing notes.");
                string textFile = Path.Combine(directory, "import.txt");
                File.WriteAllText(textFile, "导入的纯文本\n另起一行", Encoding.UTF8);
                Require(app.ImportNotes(textFile) == 1 && app.Notes.Last().Text == "导入的纯文本\r\n另起一行", "Text import failed.");
                string broken = Path.Combine(directory, "bad.json");
                File.WriteAllText(broken, "{ invalid");
                try
                {
                    app.ImportNotes(broken);
                    throw new InvalidOperationException("Invalid JSON was accepted.");
                }
                catch (SerializationException) { }
                Require(app.Notes.Count() == 5, "Invalid import modified existing notes.");

                MemoData deleted = app.Notes.ElementAt(3);
                app.DeleteNote(deleted);
                Require(app.Notes.Count() == 4 && !Windows(app).ContainsKey(deleted), "Deleting a note kept its tab.");
                using (var locked = new FileStream(store.WorkspacePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Field<MemoEditor>(window, "editor").Text = Edited + "\r\n保存会重试";
                    PumpUntil(delegate { return Field<Label>(window, "status").Text == "保存失败，正在重试"; });
                    Require(store.OpenWorkspace().Notes[0].Text == Edited, "A failed write damaged persisted notes.");
                }
                PumpUntil(delegate { return store.OpenWorkspace().Notes[0].Text.EndsWith("保存会重试"); });
                Field<MemoEditor>(window, "editor").Text = Edited + "\r\n退出前修改";
                app.Quit();
            }
            File.WriteAllText(legacyPath, "这次不应重复迁移");
            Console.WriteLine("Legacy data, opening and closing frames, drag positions, multiple notes, settings, and import/export verified.");
        }

        private static void RunMessageLoop(MemoStorage storage)
        {
            using (var app = new MemoApp(storage))
            using (var timer = new System.Windows.Forms.Timer { Interval = 50 })
            {
                MemoData note = app.Notes.First();
                MemoWindow window = Windows(app)[note];
                Rectangle expected = app.Layout.Bounds(note, true);
                var elapsed = Stopwatch.StartNew();
                bool opened = false;
                timer.Tick += delegate
                {
                    opened = window.Bounds == expected;
                    if (!opened && elapsed.ElapsedMilliseconds < 3500)
                        return;
                    timer.Stop();
                    app.Quit();
                };
                timer.Start();
                ThreadPool.QueueUserWorkItem(delegate { app.RequestOpen(); });
                Application.Run(app);
                Require(opened, "The real Windows message loop did not process the existing-instance reopen request.");
            }
            Console.WriteLine("The Windows message loop handled the reopen request and exited cleanly.");
        }

        private static void CheckReopen(MemoStorage storage, string directory)
        {
            List<MemoData> exported = MemoStorage.Import(Path.Combine(directory, "roundtrip.json"));
            using (var app = new MemoApp(storage))
            {
                Field<System.Windows.Forms.Timer>(app, "heartbeat").Stop();
                MemoData first = app.Notes.First();
                Require(app.Notes.Count() == 4 && first.Text == Edited + "\r\n退出前修改" &&
                    first.Tab.ToPoint() == exported[0].Tab.ToPoint() && first.Panel.ToPoint() == exported[0].Panel.ToPoint(),
                    "The fresh process did not restore the notes and both saved positions.");
                Require(!app.Options.Animate && app.Options.TabOpacity == 60 && app.Options.CollapseDelay == 700,
                    "Settings did not survive a process restart.");
                Require(MemoStorage.NormalizeText(Field<MemoEditor>(Windows(app)[first], "editor").Text) == first.Text, "The restored note was not shown in the editor.");
                app.Quit();
            }
            Console.WriteLine("Notes, both positions, settings and the final edit restored in a fresh process.");
        }

        private static Dictionary<MemoData, MemoWindow> Windows(MemoApp app)
        {
            return Field<Dictionary<MemoData, MemoWindow>>(app, "windows");
        }

        private static void Drag(MemoWindow window, Control grip, Point start, int dx, int dy)
        {
            Call(window, "BeginDrag", grip, start);
            Call(window, "ContinueDrag", new Point(start.X + dx, start.Y + dy));
            Call(window, "EndDrag", true);
        }

        private static void FinishAnimation(MemoWindow window, Point point)
        {
            window.UpdateInteraction(point, false, Field<long>(window, "motionStart") + 300, false);
        }

        private static void PumpUntil(Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 4000)
            {
                Application.DoEvents();
                if (condition())
                    return;
                Thread.Sleep(15);
            }
            throw new InvalidOperationException("Autosave did not write the notes.");
        }

        private static void Capture(Form form, string path)
        {
            using (var picture = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
                picture.Save(path);
            }
        }

        private static Point Center(Rectangle rectangle)
        {
            return new Point(rectangle.Left + rectangle.Width / 2, rectangle.Top + rectangle.Height / 2);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static T Field<T>(object target, string name)
        {
            return (T)target.GetType().GetField(name, Private).GetValue(target);
        }

        private static void Call(object target, string name, params object[] args)
        {
            target.GetType().GetMethod(name, Private).Invoke(target, args);
        }
    }
}
