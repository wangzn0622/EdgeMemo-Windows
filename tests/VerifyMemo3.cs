using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class VerifyMemo3
    {
        private const uint TestModifiers = (uint)(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift);
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class HotkeyTestHost
        {
            private readonly Dictionary<Tuple<IntPtr, int>, Tuple<uint, uint>> bindings =
                new Dictionary<Tuple<IntPtr, int>, Tuple<uint, uint>>();

            internal HotkeyDispatcher Dispatcher;
            internal readonly bool Native;

            internal HotkeyTestHost()
            {
                using (var probe = new HotkeyDispatcher())
                {
                    int status = probe.Bind(ShortcutAction.NewNote, new ShortcutBinding((HotkeyModifiers)TestModifiers, Keys.F4));
                    Native = status != HotkeyDispatcher.AccessDenied;
                }
                Dispatcher = Native ? new HotkeyDispatcher() : new HotkeyDispatcher(Register, Unregister);
                if (!Native)
                    Console.WriteLine("The Windows sandbox denies RegisterHotKey. Using controlled registration results through the real message dispatcher.");
            }

            internal int Register(IntPtr handle, int id, uint modifiers, uint key)
            {
                if (Native)
                    return RegisterHotKey(handle, id, modifiers, key) ? 0 : Marshal.GetLastWin32Error();

                var combination = Tuple.Create(modifiers & 0xF, key);
                if (bindings.ContainsValue(combination))
                    return HotkeyDispatcher.AlreadyRegistered;
                bindings.Add(Tuple.Create(handle, id), combination);
                return 0;
            }

            internal int Unregister(IntPtr handle, int id)
            {
                if (Native)
                    return UnregisterHotKey(handle, id) ? 0 : Marshal.GetLastWin32Error();
                return bindings.Remove(Tuple.Create(handle, id)) ? 0 : 1419;
            }

            internal void CheckDisposed()
            {
                if (!Native)
                    Require(bindings.Count == 0, "The app did not release all bindings on disposal.");
            }
        }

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
                    VerifyReopen(store);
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
            File.WriteAllText(store.WorkspacePath,
                "{\"notes\":[{\"text\":\"之前的便笺\"},{\"text\":\"第二张\"}],\"settings\":{\"animate\":false,\"collapseDelay\":600,\"tabOpacity\":68},\"version\":1}",
                new UTF8Encoding(false));
            CheckStartup(directory);
            var host = new HotkeyTestHost();
            using (var app = new MemoApp(store, host.Dispatcher))
            {
                Field<Timer>(app, "heartbeat").Stop();
                Require(app.Notes.Count() == 2 && app.Notes.First().Text == "之前的便笺" && app.Options.TabOpacity == 68,
                    "The previous workspace format was not preserved.");
                Require(app.Options.NewNoteShortcut.Matches(new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.N)) &&
                    app.Options.OpenRecentShortcut.Matches(new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.M)),
                    "An older workspace did not receive the shortcut defaults.");
                var windows = Field<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoData first = app.Notes.First();
                MemoData second = app.Notes.Last();
                MemoWindow window = windows[first];
                app.OpenNote(first);
                var pin = Field<CheckBox>(window, "pin");
                ClickPin(pin);
                Require(pin.Checked, "Clicking the pin did not fix the expanded note.");
                var away = new Point(Screen.PrimaryScreen.WorkingArea.Left, Screen.PrimaryScreen.WorkingArea.Top);
                var inside = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
                window.UpdateInteraction(inside, false, 1000, false);
                window.UpdateInteraction(away, false, 2000, false);
                window.UpdateInteraction(away, false, 4000, false);
                Require(window.Bounds == app.Layout.Bounds(first, true), "A pinned note collapsed when the pointer left.");
                Require(!Field<CheckBox>(windows[second], "pin").Checked, "Pinning changed another note.");
                Capture(window, Path.Combine(directory, "pinned.png"));
                ClickPin(pin);
                window.UpdateInteraction(away, false, 4100, false);
                window.UpdateInteraction(away, false, 4700, false);
                Require(!pin.Checked && window.Bounds == app.Layout.Bounds(first, false), "Unpinning did not restore auto collapse.");
                app.OpenNote(first);
                ClickPin(pin);
                Call(window, "FoldManually");
                Require(window.Bounds == app.Layout.Bounds(first, false) && !pin.Checked, "Manual collapse kept the temporary pin.");
                app.OpenNote(first);
                ClickPin(pin);
                app.ShowSettings(first);
                Application.DoEvents();
                Capture(Field<SettingsWindow>(app, "settings"), Path.Combine(directory, "settings.png"));
                using (var dialog = new ShortcutWindow(app, ShortcutAction.NewNote, "新建便笺"))
                {
                    dialog.Show();
                    Application.DoEvents();
                    Capture(dialog, Path.Combine(directory, "shortcut.png"));
                    dialog.Close();
                }

                var newBinding = BindFreeShortcut(app, ShortcutAction.NewNote, Keys.F5);
                var recentBinding = BindFreeShortcut(app, ShortcutAction.OpenRecent, Keys.F8);
                Require(app.ShortcutActive(ShortcutAction.NewNote) && app.ShortcutActive(ShortcutAction.OpenRecent),
                    "The custom shortcuts did not acquire native registrations.");
                Require(app.TrySetShortcut(ShortcutAction.NewNote, recentBinding) != null &&
                    app.Shortcut(ShortcutAction.NewNote).Matches(newBinding), "A duplicate shortcut replaced the working binding.");
                CheckOccupiedShortcut(app, host, newBinding);
                Require(app.TrySetShortcut(ShortcutAction.NewNote, null) == null && !app.ShortcutActive(ShortcutAction.NewNote),
                    "Clearing a shortcut did not release the registration.");

                app.OpenNote(first);
                Call(window, "FoldManually");
                AskForShortcut(app, ShortcutAction.OpenRecent);
                Require(window.Bounds == app.Layout.Bounds(first, true), "The recent-note shortcut did not open its target. Actual "
                    + window.Bounds + ", expected " + app.Layout.Bounds(first, true) + ", recent " + Field<MemoData>(app, "lastOpened").Label);
                var rebound = BindFreeShortcut(app, ShortcutAction.NewNote, Keys.F5);
                AskForShortcut(app, ShortcutAction.NewNote);
                Require(app.Notes.Count() == 3 && windows[app.Notes.Last()].Bounds == app.Layout.Bounds(app.Notes.Last(), true),
                    "The new-note shortcut did not create and open a note. Count " + app.Notes.Count() + ", bounds " +
                    windows[app.Notes.Last()].Bounds + ", expected " + app.Layout.Bounds(app.Notes.Last(), true));
                Require(app.TrySetShortcut(ShortcutAction.NewNote, null) == null, "Clearing the rebound shortcut failed.");
                app.OpenNote(second);
                app.Quit();
                using (var probe = new Control())
                {
                    Require(host.Register(probe.Handle, 21, (uint)rebound.Modifiers, (uint)rebound.Key) == 0,
                        "A cleared shortcut remained registered.");
                    host.Unregister(probe.Handle, 21);
                }
            }
            host.CheckDisposed();
            Console.WriteLine("Pinning, v2 migration, Startup shortcut creation and removal, hotkey dispatch and conflict handling verified.");
        }

        private static void VerifyReopen(MemoStorage store)
        {
            var host = new HotkeyTestHost();
            using (var app = new MemoApp(store, host.Dispatcher))
            {
                Field<Timer>(app, "heartbeat").Stop();
                var windows = Field<Dictionary<MemoData, MemoWindow>>(app, "windows");
                MemoData first = app.Notes.First(), second = app.Notes.ElementAt(1);
                Require(app.Shortcut(ShortcutAction.NewNote) == null && !app.ShortcutActive(ShortcutAction.NewNote),
                    "A cleared shortcut was restored as the default.");
                Require(app.Shortcut(ShortcutAction.OpenRecent) != null && app.ShortcutActive(ShortcutAction.OpenRecent),
                    "The chosen recent-note shortcut survived on disk but did not register.");
                Require(!Field<CheckBox>(windows[first], "pin").Checked && windows[first].Bounds == app.Layout.Bounds(first, false),
                    "A temporary pin persisted after application exit.");
                AskForShortcut(app, ShortcutAction.OpenRecent);
                Require(windows[second].Bounds == app.Layout.Bounds(second, true) &&
                    windows[first].Bounds == app.Layout.Bounds(first, false), "The persisted recency did not target the correct note.");
                app.Quit();
            }
            host.CheckDisposed();
            Console.WriteLine("Temporary pin reset and hotkey preferences and recent note survived restart.");
        }

        private static void CheckStartup(string directory)
        {
            string folder = Path.Combine(directory, "startup");
            string executable = Path.Combine(directory, "测试便笺 App.exe");
            File.Copy(Application.ExecutablePath, executable);
            var startup = new WindowsStartup(executable, folder);
            Require(startup.RegisteredTarget() == null, "Startup must be opt-in.");
            startup.SetEnabled(true);
            string result = startup.RegisteredTarget();
            Require(startup.MatchesCurrentExecutable(result) && File.Exists(Path.Combine(folder, "EdgeMemo.lnk")),
                "The Windows shortcut did not preserve the target path.");
            var moved = new WindowsStartup(Path.Combine(directory, "elsewhere.exe"), folder);
            Require(!moved.MatchesCurrentExecutable(result), "A moved app was shown as already configured for the new path.");
            startup.SetEnabled(false);
            startup.SetEnabled(false);
            Require(startup.RegisteredTarget() == null, "Turning off startup did not remove the shortcut.");
        }

        private static ShortcutBinding BindFreeShortcut(MemoApp app, ShortcutAction action, Keys start)
        {
            for (Keys key = start; key <= Keys.F11; key++)
            {
                var binding = new ShortcutBinding((HotkeyModifiers)TestModifiers, key);
                if (app.TrySetShortcut(action, binding) == null)
                    return binding;
            }
            throw new InvalidOperationException("There was no unoccupied native shortcut for this test.");
        }

        private static void CheckOccupiedShortcut(MemoApp app, HotkeyTestHost host, ShortcutBinding original)
        {
            using (var blocker = new Control())
            {
                const uint modifiers = (uint)(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Windows);
                for (Keys key = Keys.F1; key <= Keys.F11; key++)
                {
                    if (host.Register(blocker.Handle, 17, modifiers, (uint)key) != 0)
                        continue;
                    try
                    {
                        Require(app.TrySetShortcut(ShortcutAction.NewNote, new ShortcutBinding((HotkeyModifiers)modifiers, key)) != null &&
                            app.Shortcut(ShortcutAction.NewNote).Matches(original) && app.ShortcutActive(ShortcutAction.NewNote),
                            "A Windows hotkey conflict replaced the existing binding.");
                    }
                    finally { host.Unregister(blocker.Handle, 17); }
                    return;
                }
            }
            throw new InvalidOperationException("The test could not reserve an external binding.");
        }

        private static void AskForShortcut(MemoApp app, ShortcutAction action)
        {
            var dispatcher = Field<HotkeyDispatcher>(app, "dispatcher");
            var registered = (System.Collections.IDictionary)typeof(HotkeyDispatcher).GetField("registered", Private).GetValue(dispatcher);
            object registration = registered[action];
            var id = (int)registration.GetType().GetField("Id", Private).GetValue(registration);
            Require(PostMessage(dispatcher.Handle, 0x0312, (IntPtr)id, IntPtr.Zero), "Could not post the native hotkey message.");
            Application.DoEvents();
        }

        private static void ClickPin(CheckBox pin)
        {
            typeof(CheckBox).GetMethod("OnClick", Private).Invoke(pin, new object[] { EventArgs.Empty });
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

        private static void Call(object target, string method)
        {
            target.GetType().GetMethod(method, Private).Invoke(target, null);
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition)
                throw new InvalidOperationException(reason);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
    }
}
