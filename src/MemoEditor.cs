using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal sealed class MemoEditor : RichTextBox
    {
        private const int GetCharacterFormat = 0x043A;
        private const int SetCharacterFormat = 0x0444;
        private const int GetScrollPosition = 0x04DD;
        private const int SetScrollPosition = 0x04DE;
        private const int SetRedraw = 0x000B;
        private const int PasteMessage = 0x0302;
        private const uint Bold = 1;
        private static readonly IntPtr Selection = new IntPtr(1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CharacterFormat
        {
            internal uint Size, Mask, Effects;
            internal int Height, Offset;
            internal uint TextColor;
            internal byte CharacterSet, PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            internal string Face;
        }

        internal event EventHandler BoldChanged;

        internal static int EditIndex(string text, int offset)
        {
            int index = offset;
            for (int i = 0; i < offset; i++)
            {
                if (text[i] == '\r')
                    index--;
            }
            return index;
        }

        internal static void ApplyBold(RichTextBox editor, List<BoldRange> ranges)
        {
            if (ranges == null)
                return;
            int start = editor.SelectionStart, length = editor.SelectionLength;
            foreach (BoldRange range in ranges)
            {
                editor.Select(range.Start, range.Length);
                WriteBold(editor, true);
            }
            editor.Select(start, length);
        }

        internal List<BoldRange> ReadBold()
        {
            if (TextLength == 0)
                return null;

            int start = SelectionStart, length = SelectionLength;
            bool? insertionBold = length == 0 ? ReadSelectionBold() : null;
            Point scroll = Point.Empty;
            SendMessage(Handle, GetScrollPosition, IntPtr.Zero, ref scroll);
            bool redraw = Visible;
            if (redraw)
                SendMessage(Handle, SetRedraw, IntPtr.Zero, IntPtr.Zero);

            var ranges = new List<BoldRange>();
            try
            {
                ReadRange(0, TextLength, ranges);
            }
            finally
            {
                Select(start, length);
                if (insertionBold.HasValue && ReadSelectionBold() != insertionBold)
                    WriteBold(this, insertionBold.Value);
                SendMessage(Handle, SetScrollPosition, IntPtr.Zero, ref scroll);
                if (redraw)
                {
                    SendMessage(Handle, SetRedraw, new IntPtr(1), IntPtr.Zero);
                    Invalidate();
                }
            }
            return ranges.Count == 0 ? null : ranges;
        }

        internal void ResetBold()
        {
            SelectAll();
            if (ReadSelectionBold() != false)
                WriteBold(this, false);
            Select(0, 0);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.B))
            {
                WriteBold(this, ReadSelectionBold() != true);
                if (SelectionLength != 0)
                    OnBoldChanged();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Z) && CanUndo)
            {
                Undo();
                OnBoldChanged();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Y) && CanRedo)
            {
                Redo();
                OnBoldChanged();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == PasteMessage)
            {
                try
                {
                    DataFormats.Format plainText = DataFormats.GetFormat(DataFormats.UnicodeText);
                    if (CanPaste(plainText))
                        Paste(plainText);
                }
                catch (ExternalException) { }
                return;
            }
            base.WndProc(ref message);
        }

        private void OnBoldChanged()
        {
            var handler = BoldChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        private void ReadRange(int start, int length, List<BoldRange> ranges)
        {
            Select(start, length);
            bool? bold = ReadSelectionBold();
            if (bold == true)
            {
                BoldRange previous = ranges.Count == 0 ? null : ranges[ranges.Count - 1];
                if (previous != null && previous.Start + previous.Length == start)
                    previous.Length += length;
                else
                    ranges.Add(new BoldRange { Start = start, Length = length });
            }
            else if (!bold.HasValue && length > 1)
            {
                int split = length / 2;
                ReadRange(start, split, ranges);
                ReadRange(start + split, length - split, ranges);
            }
        }

        private bool? ReadSelectionBold()
        {
            var format = new CharacterFormat { Size = (uint)Marshal.SizeOf(typeof(CharacterFormat)) };
            SendMessage(Handle, GetCharacterFormat, Selection, ref format);
            return (format.Mask & Bold) == 0 ? (bool?)null : (format.Effects & Bold) != 0;
        }

        private static void WriteBold(RichTextBox editor, bool bold)
        {
            var format = new CharacterFormat
            {
                Size = (uint)Marshal.SizeOf(typeof(CharacterFormat)),
                Mask = Bold,
                Effects = bold ? Bold : 0
            };
            SendMessage(editor.Handle, SetCharacterFormat, Selection, ref format);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref CharacterFormat format);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref Point point);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
