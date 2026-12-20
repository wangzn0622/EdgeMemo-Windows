using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace EdgeMemo
{
    internal static class MemoTheme
    {
        private enum Tone { Paper, Header, Tab, Rule, Surface, Button, ButtonHover, HeaderHover, PinActive }

        internal sealed class Palette
        {
            internal readonly Color Accent;
            internal readonly Color[] Colors;
            internal readonly int? CustomColor;

            internal Palette(Color accent, Color[] colors, int? customColor)
            {
                Accent = accent;
                Colors = colors;
                CustomColor = customColor;
            }

            internal Color Paper { get { return Colors[(int)Tone.Paper]; } }
            internal Color Header { get { return Colors[(int)Tone.Header]; } }
            internal Color Tab { get { return Colors[(int)Tone.Tab]; } }
            internal Color Rule { get { return Colors[(int)Tone.Rule]; } }
        }

        private static readonly Color DefaultAccent = Color.FromArgb(247, 196, 97);
        private static readonly Color[] Defaults =
        {
            Color.FromArgb(255, 250, 237), Color.FromArgb(255, 231, 178), Color.FromArgb(236, 226, 202),
            Color.FromArgb(230, 217, 182), Color.FromArgb(255, 253, 246), Color.FromArgb(251, 242, 220),
            Color.FromArgb(249, 224, 174), Color.FromArgb(247, 215, 148), Color.FromArgb(241, 199, 117)
        };
        private static Palette palette = new Palette(DefaultAccent, Defaults, null);
        internal static Palette Current { get { return palette; } }
        internal static Color Accent { get { return palette.Accent; } }
        internal static Color Paper { get { return palette.Paper; } }
        internal static Color Header { get { return palette.Header; } }
        internal static Color Tab { get { return palette.Tab; } }
        internal static Color Rule { get { return palette.Rule; } }
        internal static Color Surface { get { return palette.Colors[(int)Tone.Surface]; } }
        internal static Color Button { get { return palette.Colors[(int)Tone.Button]; } }
        internal static Color ButtonHover { get { return palette.Colors[(int)Tone.ButtonHover]; } }
        internal static Color HeaderHover { get { return palette.Colors[(int)Tone.HeaderHover]; } }
        internal static Color PinActive { get { return palette.Colors[(int)Tone.PinActive]; } }
        internal static readonly Color Ink = Color.FromArgb(58, 45, 28);
        internal static readonly Color Muted = Color.FromArgb(118, 95, 61);
        internal static readonly Color Saved = Color.FromArgb(87, 116, 68);
        internal static readonly Color Error = Color.FromArgb(165, 65, 35);

        internal static Color AccentFor(int? value)
        {
            return value.HasValue ? Color.FromArgb(value.Value | unchecked((int)0xFF000000)) : Accent;
        }

        internal static Palette ForNote(int? argb)
        {
            return argb.HasValue ? Build(argb.Value) : Current;
        }

        private static Palette Build(int argb)
        {
            Color accent = AccentFor(argb);
            return new Palette(accent, new[]
            {
                Mix(Color.FromArgb(255, 253, 248), accent, 0.11),
                Mix(Color.FromArgb(252, 249, 244), accent, 0.38),
                Mix(Color.FromArgb(235, 231, 225), accent, 0.22),
                Mix(Color.FromArgb(216, 209, 197), accent, 0.28),
                Mix(Color.FromArgb(255, 254, 251), accent, 0.05),
                Mix(Color.FromArgb(249, 245, 237), accent, 0.20),
                Mix(Color.FromArgb(250, 245, 233), accent, 0.44),
                Mix(Color.FromArgb(247, 242, 233), accent, 0.50),
                Mix(Color.FromArgb(245, 239, 226), accent, 0.59)
            }, argb);
        }

        internal static void Change(int? argb, IEnumerable<Form> openForms = null)
        {
            Palette old = palette;
            palette = argb.HasValue ? Build(argb.Value) : new Palette(DefaultAccent, Defaults, null);
            if (openForms == null)
                return;

            foreach (Form form in openForms)
            {
                var note = form as MemoWindow;
                if (note != null)
                    note.ApplyNotePalette();
                else
                    Recolor(form, old, palette);
            }
        }

        internal static void Recolor(Control root, Palette from, Palette to)
        {
            var colors = new Dictionary<int, Color>();
            for (int i = 0; i < from.Colors.Length; i++)
                colors[from.Colors[i].ToArgb()] = to.Colors[i];
            Apply(root, colors, to);
            root.Invalidate(true);
        }

        private static void Apply(Control control, Dictionary<int, Color> colors, Palette palette)
        {
            foreach (Control child in control.Controls)
                Apply(child, colors, palette);

            var directory = control as MemoDirectory;
            if (directory != null)
                directory.Palette = palette;
            var checklist = control as ChecklistView;
            if (checklist != null)
                checklist.Palette = palette;

            Color updated;
            if (colors.TryGetValue(control.BackColor.ToArgb(), out updated))
                control.BackColor = updated;
            var button = control as ButtonBase;
            if (button != null)
            {
                var appearance = button.FlatAppearance;
                if (colors.TryGetValue(appearance.BorderColor.ToArgb(), out updated))
                    appearance.BorderColor = updated;
                if (colors.TryGetValue(appearance.MouseOverBackColor.ToArgb(), out updated))
                    appearance.MouseOverBackColor = updated;
                if (colors.TryGetValue(appearance.CheckedBackColor.ToArgb(), out updated))
                    appearance.CheckedBackColor = updated;
            }
        }

        private static Color Mix(Color background, Color accent, double strength)
        {
            return Color.FromArgb(
                (int)Math.Round(background.R + (accent.R - background.R) * strength),
                (int)Math.Round(background.G + (accent.G - background.G) * strength),
                (int)Math.Round(background.B + (accent.B - background.B) * strength));
        }
    }
}
