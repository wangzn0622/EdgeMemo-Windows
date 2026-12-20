using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo6
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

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
                else if (args[0] == "reopen")
                    Reopen(storage);
                else
                    CheckEmpty(new MemoStorage(Path.Combine(args[1], "empty")));
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void Exercise(MemoStorage storage, string directory)
        {
            File.WriteAllText(storage.WorkspacePath,
                "{\"version\":1,\"notes\":[{\"text\":\"阅读清单\\n继续读第三章\"},{\"text\":\"周末计划\\n买咖啡豆\"},{\"text\":\"会议纪要\"}],\"settings\":{\"animate\":true,\"tabOpacity\":74}}",
                new UTF8Encoding(false));
            using (var app = new MemoApp(storage))
            {
                Field<Timer>(app, "heartbeat").Stop();
                var entries = app.Notes.ToList();
                var windows = Field<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoData first = entries[0], second = entries[1], third = entries[2];
                MemoWindow anchor = windows[first], chosen = windows[second];
                Require(app.Options.Toolbar == MemoToolbar.All, "An older workspace did not receive all toolbar buttons by default.");
                Point tab = anchor.Location;
                Point panel = app.Layout.Bounds(first, true).Location;
                ShowByHover(app, anchor);
                var list = DirectoryList(anchor);
                Require(list.Visible && list.Items.Count == 3 && list.Items[1].ToString().Contains("周末计划") &&
                    !Field<MemoEditor>(anchor, "editor").Visible, "The first hover did not show the complete active directory.");
                Require(Field<MemoData>(app, "lastOpened") == null, "Browsing the directory changed the last opened note.");
                Capture(anchor, Path.Combine(directory, "directory.png"));

                ClickItem(list, 1);
                Require(anchor.Bounds == app.Layout.Bounds(first, false),
                    "The original directory remained expanded during the handoff.");
                FinishAnimation(anchor);
                FinishAnimation(chosen);
                Require(anchor.Location == tab && chosen.Bounds == app.Layout.Bounds(second, true) &&
                    Field<MemoEditor>(chosen, "editor").Visible && !DirectoryList(chosen).Visible,
                    "Choosing a different note did not close the directory host and open the selected editor.");
                Require(app.Layout.Bounds(first, true).Location == panel && Field<MemoData>(app, "lastOpened") == second,
                    "Directory navigation moved a note or changed recency to the wrong note.");

                Field<Button>(chosen, "directoryButton").PerformClick();
                Require(DirectoryList(chosen).Visible && DirectoryList(chosen).Items.Count == 3, "The directory button did not return to the list.");
                app.DeleteNote(third);
                Require(DirectoryList(chosen).Items.Count == 2, "The directory did not refresh after deleting an active note.");
                ClickItem(DirectoryList(chosen), 1);
                Require(Field<MemoEditor>(chosen, "editor").Visible && !DirectoryList(chosen).Visible,
                    "Selecting the current note did not switch back to its editor.");
                ShowByHover(app, anchor);
                Require(Field<MemoEditor>(anchor, "editor").Visible && !DirectoryList(anchor).Visible,
                    "After choosing a note, reopening the original tab brought back the startup directory.");

                app.ShowSettings(second);
                Application.DoEvents();
                var settings = Field<SettingsWindow>(app, "settings");
                var checks = settings.Controls.OfType<CheckBox>().Where(box => box.Tag is MemoToolbar).ToList();
                Require(checks.Count == 6 && checks.All(box => box.Checked), "Settings did not expose all six toolbar options.");
                Capture(settings, Path.Combine(directory, "toolbar-settings.png"));
                int fullSearchLeft = Field<Button>(chosen, "search").Left;
                foreach (CheckBox option in checks)
                    option.Checked = (MemoToolbar)option.Tag == MemoToolbar.Search;
                Require(app.Options.Toolbar == MemoToolbar.Search && Field<Button>(chosen, "search").Left > fullSearchLeft,
                    "Hiding buttons did not compact the toolbar immediately.");
                Require(Field<Button>(chosen, "search").Visible && !Field<Button>(chosen, "history").Visible &&
                    !Field<Button>(chosen, "collapse").Visible && Field<Button>(chosen, "directoryButton").Visible,
                    "Customized buttons did not match the settings or made the directory inaccessible.");

                foreach (CheckBox option in checks)
                    option.Checked = false;
                Field<Button>(chosen, "directoryButton").PerformClick();
                Require(app.Options.Toolbar == 0 && DirectoryList(chosen).Visible, "A completely hidden toolbar blocked directory navigation.");
                ClickItem(DirectoryList(chosen), 1);
                app.Quit();
            }
            Console.WriteLine("First-hover directory, single-click selection, return navigation, live refresh and toolbar customization verified.");
        }

        private static void Reopen(MemoStorage storage)
        {
            using (var app = new MemoApp(storage))
            {
                Field<Timer>(app, "heartbeat").Stop();
                Require(app.Options.Toolbar == 0, "An explicitly empty toolbar was reset after restart.");
                Call(app, "OpenFromTray");
                MemoData last = app.Notes.Last();
                MemoWindow window = Field<Dictionary<MemoData, MemoWindow>>(app, "windows")[last];
                FinishAnimation(window);
                Require(DirectoryList(window).Visible && DirectoryList(window).Items.Count == 2,
                    "The first tray expansion after restart did not show the persisted directory.");
                ClickItem(DirectoryList(window), 1);
                Require(Field<Button>(window, "directoryButton").Visible && !Field<Button>(window, "search").Visible,
                    "The saved toolbar options did not apply after restart.");
                app.Quit();
            }
            Console.WriteLine("First-open directory and saved toolbar preferences verified in a fresh process.");
        }

        private static void CheckEmpty(MemoStorage storage)
        {
            storage.Save(new MemoDocument { Options = new MemoOptions { Animate = false } });
            using (var app = new MemoApp(storage))
            {
                Field<Timer>(app, "heartbeat").Stop();
                Call(app, "OpenFromTray");
                var host = Field<Form>(app, "emptyDirectory");
                var content = host.Controls.OfType<MemoDirectory>().Single();
                Require(host.Visible && Field<Label>(content, "empty").Visible, "The empty workspace did not show its directory.");
                Field<Button>(content, "create").PerformClick();
                Application.DoEvents();
                Require(host.IsDisposed && app.Notes.Count() == 1, "An empty directory could not create the first note.");
                app.Quit();
            }
            Console.WriteLine("The empty directory can create the first note.");
        }

        private static void ShowByHover(MemoApp app, MemoWindow window)
        {
            Point tab = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
            Point away = new Point(Screen.PrimaryScreen.WorkingArea.Left + 2, Screen.PrimaryScreen.WorkingArea.Top + 2);
            long now = app.Now;
            window.UpdateInteraction(away, false, now, false);
            window.UpdateInteraction(tab, false, now + 1, false);
            window.UpdateInteraction(tab, false, now + 150, false);
            FinishAnimation(window);
        }

        private static void FinishAnimation(MemoWindow window)
        {
            Point pointer = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
            window.UpdateInteraction(pointer, false, Field<long>(window, "motionStart") + 250, false);
        }

        private static ListBox DirectoryList(MemoWindow window)
        {
            return Field<ListBox>(Field<MemoDirectory>(window, "directory"), "notes");
        }

        private static void ClickItem(ListBox list, int index)
        {
            Rectangle bounds = list.GetItemRectangle(index);
            var click = new MouseEventArgs(MouseButtons.Left, 1, bounds.X + 5, bounds.Y + 5, 0);
            typeof(Control).GetMethod("OnMouseDown", Private).Invoke(list, new object[] { click });
            typeof(Control).GetMethod("OnMouseUp", Private).Invoke(list, new object[] { click });
        }

        private static void Capture(Form window, string path)
        {
            using (var image = new Bitmap(window.Width, window.Height))
            {
                window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(path);
            }
        }

        private static void Call(object target, string method) { target.GetType().GetMethod(method, Private).Invoke(target, null); }
        private static T Field<T>(object target, string name) { return (T)target.GetType().GetField(name, Private).GetValue(target); }
        private static void Require(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    }
}
