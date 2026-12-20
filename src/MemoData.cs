using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;

namespace EdgeMemo
{
    [DataContract]
    internal sealed class MemoDocument
    {
        [DataMember(Name = "version", IsRequired = true)]
        public int Version = 1;

        [DataMember(Name = "notes", IsRequired = true)]
        public List<MemoData> Notes = new List<MemoData>();

        [DataMember(Name = "settings", EmitDefaultValue = false)]
        public MemoOptions Options;

        [DataMember(Name = "recentNote", EmitDefaultValue = false)]
        public int? RecentNote;

        [DataMember(Name = "recentlyDeleted", EmitDefaultValue = false)]
        public List<DeletedMemo> Deleted;

        [DataMember(Name = "backupId", EmitDefaultValue = false)]
        public string BackupId;

        [DataMember(Name = "backupCreated", EmitDefaultValue = false)]
        public DateTime? BackupCreated;
    }

    [DataContract]
    internal sealed class DeletedMemo
    {
        [DataMember(Name = "note", IsRequired = true)]
        public MemoData Note;

        [DataMember(Name = "deletedAt", IsRequired = true)]
        public DateTime DeletedAt;
    }

    [DataContract]
    internal sealed class MemoTask
    {
        [DataMember(Name = "text", IsRequired = true)]
        public string Text;

        [DataMember(Name = "done", EmitDefaultValue = false)]
        public bool Done;

        internal MemoTask Copy() { return new MemoTask { Text = Text, Done = Done }; }
    }

    [DataContract]
    internal sealed class BoldRange
    {
        [DataMember(Name = "start", IsRequired = true)]
        public int Start;

        [DataMember(Name = "length", IsRequired = true)]
        public int Length;

        internal static bool Same(List<BoldRange> first, List<BoldRange> second)
        {
            int count = first == null ? 0 : first.Count;
            if (count != (second == null ? 0 : second.Count))
                return false;
            for (int i = 0; i < count; i++)
            {
                if (first[i].Start != second[i].Start || first[i].Length != second[i].Length)
                    return false;
            }
            return true;
        }
    }

    [DataContract]
    internal sealed class MemoRevision
    {
        [DataMember(Name = "savedAt", IsRequired = true)]
        public DateTime CapturedAt;

        [DataMember(Name = "text", IsRequired = true)]
        public string Text;

        [DataMember(Name = "tasks", EmitDefaultValue = false)]
        public List<MemoTask> Tasks;

        [DataMember(Name = "bold", EmitDefaultValue = false)]
        public List<BoldRange> Bold;

        internal bool Matches(MemoData note)
        {
            if (Text != note.Text || !BoldRange.Same(Bold, note.Bold) || Tasks.Count != note.Tasks.Count)
                return false;
            for (int index = 0; index < Tasks.Count; index++)
            {
                MemoTask saved = Tasks[index], current = note.Tasks[index];
                if (saved.Text != current.Text || saved.Done != current.Done)
                    return false;
            }
            return true;
        }
    }

    [DataContract]
    internal sealed class MemoData
    {
        internal const int HistoryLimit = 50;

        [DataMember(Name = "text", IsRequired = true)]
        public string Text = string.Empty;

        [DataMember(Name = "tab", EmitDefaultValue = false)]
        public MemoPosition Tab;

        [DataMember(Name = "panel", EmitDefaultValue = false)]
        public MemoPosition Panel;

        [DataMember(Name = "tasks", EmitDefaultValue = false)]
        public List<MemoTask> Tasks = new List<MemoTask>();

        [DataMember(Name = "history", EmitDefaultValue = false)]
        public List<MemoRevision> History = new List<MemoRevision>();

        [DataMember(Name = "showChecklist", EmitDefaultValue = false)]
        public bool ShowChecklist;

        [DataMember(Name = "lastEdited", EmitDefaultValue = false)]
        public DateTime? LastEdited;

        [DataMember(Name = "bold", EmitDefaultValue = false)]
        public List<BoldRange> Bold;

        [DataMember(Name = "tags", EmitDefaultValue = false)]
        public List<string> Tags = new List<string>();

        [DataMember(Name = "color", EmitDefaultValue = false)]
        public int? Color;

        internal static List<string> NormalizeTags(IEnumerable<string> tags)
        {
            var result = new List<string>();
            if (tags == null)
                return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string value in tags)
            {
                string tag = (value ?? string.Empty).Trim();
                if (tag.Length != 0 && seen.Add(tag))
                    result.Add(tag);
            }
            return result;
        }

        internal void CaptureRevision()
        {
            if (History.Count != 0 && History[0].Matches(this))
                return;
            History.Insert(0, new MemoRevision { CapturedAt = DateTime.UtcNow, Text = Text, Bold = Bold,
                Tasks = Tasks.ConvertAll(task => task.Copy()) });
            if (History.Count > HistoryLimit)
                History.RemoveRange(HistoryLimit, History.Count - HistoryLimit);
        }

        internal bool RestoreRevision(MemoRevision version)
        {
            if (!History.Contains(version) || version.Matches(this))
                return false;
            CaptureRevision();
            Text = version.Text;
            Bold = version.Bold;
            Tasks = version.Tasks.ConvertAll(task => task.Copy());
            return true;
        }

        internal string Label
        {
            get
            {
                using (var reader = new StringReader(Text))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length != 0)
                            return ShortenTitle(line);
                    }
                }
                foreach (MemoTask item in Tasks)
                {
                    string title = item.Text.Trim();
                    if (title.Length != 0)
                        return ShortenTitle(title);
                }
                return "空白便笺";
            }
        }

        private static string ShortenTitle(string title)
        {
            if (title.Length <= 34)
                return title;
            int end = char.IsHighSurrogate(title[33]) ? 33 : 34;
            return title.Substring(0, end) + "…";
        }
    }

    [DataContract]
    internal sealed class MemoPosition
    {
        [DataMember(Name = "x")]
        public int X;

        [DataMember(Name = "y")]
        public int Y;

        internal MemoPosition(Point position)
        {
            X = position.X;
            Y = position.Y;
        }

        internal Point ToPoint() { return new Point(X, Y); }
    }

    [Flags]
    internal enum MemoToolbar
    {
        History = 1,
        Search = 2,
        Pin = 4,
        Create = 8,
        Settings = 16,
        Collapse = 32,
        All = History | Search | Pin | Create | Settings | Collapse
    }

    [DataContract]
    internal sealed class MemoBackupOptions
    {
        [DataMember(Name = "enabled", EmitDefaultValue = false)]
        public bool Enabled;

        [DataMember(Name = "folder", EmitDefaultValue = false)]
        public string Folder;

        [DataMember(Name = "retentionDays")]
        public int RetentionDays = 30;

        internal void Normalize()
        {
            RetentionDays = RetentionDays <= 0 ? 30 : Math.Min(3650, RetentionDays);
            if (string.IsNullOrWhiteSpace(Folder))
                Enabled = false;
        }
    }

    [DataContract]
    internal sealed class MemoOptions
    {
        [DataMember(Name = "animate")]
        public bool Animate = true;

        [DataMember(Name = "collapseDelay")]
        public int CollapseDelay = 480;

        [DataMember(Name = "tabOpacity")]
        public int TabOpacity = 75;

        [DataMember(Name = "toolbarButtons")]
        public MemoToolbar Toolbar = MemoToolbar.All;

        [DataMember(Name = "manualDirectoryOrder", EmitDefaultValue = false)]
        public bool ManualDirectoryOrder;

        [DataMember(Name = "themeColor", EmitDefaultValue = false)]
        public int? ThemeColor;

        [DataMember(Name = "newNoteHotkey")]
        public ShortcutBinding NewNoteShortcut = DefaultNewShortcut();

        [DataMember(Name = "openRecentHotkey")]
        public ShortcutBinding OpenRecentShortcut = DefaultOpenShortcut();

        [DataMember(Name = "searchHotkey")]
        public ShortcutBinding SearchShortcut = DefaultSearchShortcut();

        [DataMember(Name = "backup", EmitDefaultValue = false)]
        public MemoBackupOptions Backup = new MemoBackupOptions();

        [OnDeserializing]
        private void SetDefaults(StreamingContext context)
        {
            Animate = true;
            CollapseDelay = 480;
            TabOpacity = 75;
            Toolbar = MemoToolbar.All;
            NewNoteShortcut = DefaultNewShortcut();
            OpenRecentShortcut = DefaultOpenShortcut();
            SearchShortcut = DefaultSearchShortcut();
        }

        internal void Normalize()
        {
            CollapseDelay = Math.Min(1800, Math.Max(250, CollapseDelay));
            TabOpacity = Math.Min(100, Math.Max(45, TabOpacity));
            Toolbar &= MemoToolbar.All;
            if (NewNoteShortcut != null && !NewNoteShortcut.IsValid)
                NewNoteShortcut = null;
            if (OpenRecentShortcut != null && !OpenRecentShortcut.IsValid)
                OpenRecentShortcut = null;
            if (SearchShortcut != null && !SearchShortcut.IsValid)
                SearchShortcut = null;
            if (Backup == null)
                Backup = new MemoBackupOptions();
            Backup.Normalize();
        }

        private static ShortcutBinding DefaultNewShortcut() { return new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.N); }
        private static ShortcutBinding DefaultOpenShortcut() { return new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.M); }
        private static ShortcutBinding DefaultSearchShortcut() { return new ShortcutBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.F); }
    }

    internal sealed class MemoStorage
    {
        internal readonly string WorkspacePath;
        private readonly string legacyPath;

        internal MemoStorage(string directory)
        {
            WorkspacePath = Path.Combine(directory, "workspace.json");
            legacyPath = Path.Combine(directory, "note.txt");
        }

        internal MemoDocument OpenWorkspace()
        {
            try
            {
                MemoDocument document = ReadDocument(WorkspacePath);
                if (document.Options == null)
                    document.Options = new MemoOptions();
                if (document.Deleted == null)
                    document.Deleted = new List<DeletedMemo>();
                document.Options.Normalize();
                return document;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }

            var initial = new MemoDocument { Options = new MemoOptions(), Deleted = new List<DeletedMemo>() };
            string text = string.Empty;
            try { text = File.ReadAllText(legacyPath, Encoding.UTF8); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            initial.Notes.Add(new MemoData { Text = NormalizeText(text) });
            WriteDocument(WorkspacePath, initial);
            return initial;
        }

        internal void Save(MemoDocument document) { WriteDocument(WorkspacePath, document); }

        internal static void WriteBackup(string path, MemoDocument source, DateTime now)
        {
            WriteDocument(path, new MemoDocument
            {
                Notes = source.Notes, Deleted = source.Deleted, Options = source.Options,
                RecentNote = source.RecentNote, BackupId = source.BackupId, BackupCreated = now
            }, false);
        }

        internal static MemoDocument ReadBackup(string path)
        {
            MemoDocument backup = ReadDocument(path);
            if (!backup.BackupCreated.HasValue || backup.Options == null || backup.Deleted == null)
                throw new SerializationException("请选择由贴边便笺创建的整库备份。");
            backup.Options.Normalize();
            return backup;
        }

        internal string SaveBeforeRestore(MemoDocument document, DateTime now)
        {
            string recovery = Path.Combine(Path.GetDirectoryName(WorkspacePath), "Recovery",
                "BeforeRestore-" + now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            WriteBackup(recovery, document, now);
            return recovery;
        }

        internal static List<MemoData> Import(string path)
        {
            if (string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase))
                return new List<MemoData> { new MemoData { Text = NormalizeText(File.ReadAllText(path, Encoding.UTF8)) } };
            return ReadDocument(path).Notes;
        }

        internal void Export(string path, IEnumerable<MemoData> notes)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(WorkspacePath), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFullPath(path), Path.GetFullPath(legacyPath), StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择其他导出位置。");

            WriteDocument(path, new MemoDocument { Notes = new List<MemoData>(notes) });
        }

        internal static string NormalizeText(string text)
        {
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        private static MemoDocument ReadDocument(string path)
        {
            using (var input = File.OpenRead(path))
            {
                var serializer = new DataContractJsonSerializer(typeof(MemoDocument));
                var document = serializer.ReadObject(input) as MemoDocument;
                if (document == null || document.Version != 1 || document.Notes == null)
                    throw new SerializationException("此文件不是受支持的便笺备份。");

                foreach (MemoData note in document.Notes)
                    NormalizeNote(note);
                if (document.Deleted != null)
                {
                    foreach (DeletedMemo entry in document.Deleted)
                    {
                        if (entry == null || entry.DeletedAt == default(DateTime))
                            throw new SerializationException("最近删除记录不完整。");
                        NormalizeNote(entry.Note);
                    }
                }
                return document;
            }
        }

        private static void NormalizeNote(MemoData note)
        {
            if (note == null || note.Text == null)
                throw new SerializationException("便笺内容缺失。");
            note.Text = NormalizeText(note.Text);
            note.Tags = MemoData.NormalizeTags(note.Tags);
            note.Bold = NormalizeBold(note.Bold, note.Text);
            note.Tasks = NormalizeTasks(note.Tasks);
            if (note.History == null)
                note.History = new List<MemoRevision>();
            foreach (MemoRevision version in note.History)
            {
                if (version == null || version.Text == null || version.CapturedAt == default(DateTime))
                    throw new SerializationException("便笺历史版本不完整。");
                version.Text = NormalizeText(version.Text);
                version.Bold = NormalizeBold(version.Bold, version.Text);
                version.Tasks = NormalizeTasks(version.Tasks);
            }
        }

        private static List<BoldRange> NormalizeBold(List<BoldRange> ranges, string text)
        {
            if (ranges == null || ranges.Count == 0)
                return null;
            int length = MemoEditor.EditIndex(text, text.Length);
            ranges.Sort((left, right) => (left == null ? -1 : left.Start).CompareTo(right == null ? -1 : right.Start));
            var normalized = new List<BoldRange>();
            foreach (BoldRange range in ranges)
            {
                if (range == null || range.Start < 0 || range.Length <= 0 || range.Start >= length)
                    continue;
                int end = range.Start + Math.Min(range.Length, length - range.Start);
                BoldRange previous = normalized.Count == 0 ? null : normalized[normalized.Count - 1];
                if (previous != null && previous.Start + previous.Length >= range.Start)
                    previous.Length = Math.Max(previous.Length, end - previous.Start);
                else
                    normalized.Add(new BoldRange { Start = range.Start, Length = end - range.Start });
            }
            return normalized.Count == 0 ? null : normalized;
        }

        private static List<MemoTask> NormalizeTasks(List<MemoTask> tasks)
        {
            if (tasks == null)
                return new List<MemoTask>();
            foreach (MemoTask task in tasks)
            {
                if (task == null || task.Text == null)
                    throw new SerializationException("便笺清单内容缺失。");
                task.Text = task.Text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            }
            return tasks;
        }

        private static void WriteDocument(string path, MemoDocument document, bool replace = true)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, ".memo-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(MemoDocument)).WriteObject(stream, document);
                    stream.Flush(true);
                }
                if (replace && File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
