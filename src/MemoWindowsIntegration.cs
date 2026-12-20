using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;

namespace EdgeMemo
{
    [Flags]
    internal enum HotkeyModifiers : uint { Alt = 1, Control = 2, Shift = 4, Windows = 8 }
    internal enum ShortcutAction { NewNote, OpenRecent, Search }

    [DataContract]
    internal sealed class ShortcutBinding
    {
        [DataMember(Name = "modifiers", IsRequired = true)]
        public HotkeyModifiers Modifiers;

        [DataMember(Name = "key", IsRequired = true)]
        public int Key;

        internal ShortcutBinding(HotkeyModifiers modifiers, Keys key)
        {
            Modifiers = modifiers;
            Key = (int)key;
        }

        internal bool IsValid
        {
            get
            {
                const HotkeyModifiers mask = HotkeyModifiers.Control | HotkeyModifiers.Alt |
                    HotkeyModifiers.Shift | HotkeyModifiers.Windows;
                return (Modifiers & ~mask) == 0 && SupportedKeys.Contains((Keys)Key) &&
                    (Modifiers != 0 || (Key >= (int)Keys.F1 && Key <= (int)Keys.F11));
            }
        }

        internal bool Matches(ShortcutBinding other)
        {
            return other != null && Key == other.Key && Modifiers == other.Modifiers;
        }

        public override string ToString()
        {
            var parts = new List<string>(5);
            if ((Modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
            if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
            if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
            if ((Modifiers & HotkeyModifiers.Windows) != 0) parts.Add("Win");
            parts.Add(KeyLabel((Keys)Key));
            return string.Join(" + ", parts);
        }

        internal static string KeyLabel(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
                return ((int)key - (int)Keys.D0).ToString();
            if (key == Keys.PageUp) return "Page Up";
            if (key == Keys.PageDown) return "Page Down";
            return key.ToString();
        }

        internal static readonly List<Keys> SupportedKeys = BuildKeyList();

        private static List<Keys> BuildKeyList()
        {
            var keys = new List<Keys>();
            for (Keys key = Keys.A; key <= Keys.Z; key++) keys.Add(key);
            for (Keys key = Keys.D0; key <= Keys.D9; key++) keys.Add(key);
            for (Keys key = Keys.F1; key <= Keys.F11; key++) keys.Add(key);
            keys.AddRange(new[] { Keys.Space, Keys.Insert, Keys.Delete, Keys.Home, Keys.End, Keys.PageUp,
                Keys.PageDown, Keys.Left, Keys.Up, Keys.Right, Keys.Down });
            return keys;
        }
    }

    internal sealed class HotkeyDispatcher : Control
    {
        private sealed class Registration
        {
            internal int Id;
            internal ShortcutBinding Binding;
        }

        private const int HotkeyMessage = 0x0312;
        private const uint NoRepeat = 0x4000;
        internal const int AccessDenied = 5, AlreadyRegistered = 1409;
        private readonly Dictionary<ShortcutAction, Registration> registered = new Dictionary<ShortcutAction, Registration>();
        private readonly Func<IntPtr, int, uint, uint, int> register;
        private readonly Func<IntPtr, int, int> unregister;
        private int nextId = 1;

        internal event Action<ShortcutAction> ShortcutPressed;

        internal HotkeyDispatcher() : this(RegisterWithWindows, UnregisterWithWindows) { }

        internal HotkeyDispatcher(Func<IntPtr, int, uint, uint, int> register, Func<IntPtr, int, int> unregister)
        {
            this.register = register;
            this.unregister = unregister;
        }

        internal bool IsRegistered(ShortcutAction action) { return registered.ContainsKey(action); }

        internal int Bind(ShortcutAction action, ShortcutBinding binding)
        {
            Registration old;
            registered.TryGetValue(action, out old);
            if (old != null && old.Binding.Matches(binding))
                return 0;

            int id = 0;
            if (binding != null)
            {
                do
                {
                    id = nextId;
                    nextId = nextId == 0xBFFF ? 1 : nextId + 1;
                } while (ContainsId(id));

                int result = register(Handle, id, (uint)binding.Modifiers | NoRepeat, (uint)binding.Key);
                if (result != 0)
                    return result;
            }

            // Keep the old binding registered until Windows accepts its replacement.
            int releaseResult = old == null ? 0 : unregister(Handle, old.Id);
            if (releaseResult != 0)
            {
                if (id != 0)
                    unregister(Handle, id);
                return releaseResult;
            }
            if (binding == null)
                registered.Remove(action);
            else
                registered[action] = new Registration { Id = id, Binding = binding };
            return 0;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == HotkeyMessage)
            {
                int id = message.WParam.ToInt32();
                foreach (var entry in registered)
                {
                    if (entry.Value.Id == id)
                    {
                        var handler = ShortcutPressed;
                        if (handler != null)
                            handler(entry.Key);
                        return;
                    }
                }
            }
            base.WndProc(ref message);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && IsHandleCreated)
            {
                foreach (Registration registration in registered.Values)
                    unregister(Handle, registration.Id);
                registered.Clear();
            }
            base.Dispose(disposing);
        }

        private static int RegisterWithWindows(IntPtr window, int id, uint modifiers, uint key)
        {
            return RegisterHotKey(window, id, modifiers, key) ? 0 : Marshal.GetLastWin32Error();
        }

        private static int UnregisterWithWindows(IntPtr window, int id)
        {
            return UnregisterHotKey(window, id) ? 0 : Marshal.GetLastWin32Error();
        }

        private bool ContainsId(int id)
        {
            foreach (Registration registration in registered.Values)
            {
                if (registration.Id == id)
                    return true;
            }
            return false;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }

    internal sealed class WindowsStartup
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, IntPtr findData, uint flags);
            void GetIDList(out IntPtr itemList);
            void SetIDList(IntPtr itemList);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int capacity);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int capacity);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out ushort hotkey);
            void SetHotkey(ushort hotkey);
            void GetShowCmd(out int showCommand);
            void SetShowCmd(int showCommand);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        private readonly string folder;
        private readonly string executable;

        internal WindowsStartup(string executable, string folder = null)
        {
            this.folder = folder ?? Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            this.executable = Path.GetFullPath(executable);
        }

        internal string RegisteredTarget()
        {
            string path = ShortcutPath();
            try { File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }

            IShellLink link = null;
            try
            {
                link = (IShellLink)new ShellLink();
                ((IPersistFile)link).Load(path, 0);
                var target = new StringBuilder(32768);
                const uint rawPath = 4;
                link.GetPath(target, target.Capacity, IntPtr.Zero, rawPath);
                return target.ToString();
            }
            catch (COMException error) { throw new IOException("无法读取自启快捷方式。", error); }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
        }

        internal bool MatchesCurrentExecutable(string registration)
        {
            return registration != null && string.Equals(executable,
                Environment.ExpandEnvironmentVariables(registration), StringComparison.OrdinalIgnoreCase);
        }

        internal void SetEnabled(bool enabled)
        {
            string path = ShortcutPath();
            if (!enabled)
            {
                try { File.Delete(path); }
                catch (DirectoryNotFoundException) { }
                return;
            }

            Directory.CreateDirectory(folder);
            IShellLink link = null;
            try
            {
                link = (IShellLink)new ShellLink();
                link.SetPath(executable);
                link.SetWorkingDirectory(Path.GetDirectoryName(executable));
                link.SetDescription("贴边便笺");
                ((IPersistFile)link).Save(path, true);
            }
            catch (COMException error) { throw new IOException("无法保存自启快捷方式。", error); }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
        }

        private string ShortcutPath()
        {
            if (string.IsNullOrEmpty(folder))
                throw new DirectoryNotFoundException("无法定位 Windows 启动文件夹。");
            return Path.Combine(folder, "EdgeMemo.lnk");
        }
    }
}
