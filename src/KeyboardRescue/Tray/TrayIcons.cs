using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeyboardRescue.Tray
{
    internal enum TrayState { Idle, Working, Ok, Problem }

    /// <summary>Keyboard glyph drawn at runtime (no image files), with a coloured status dot.</summary>
    internal static class TrayIcons
    {
        private const string KeyboardGlyph = "";
        private static readonly Dictionary<TrayState, Icon> Cache = new Dictionary<TrayState, Icon>();

        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);

        public static Icon Get(TrayState state)
        {
            Icon icon;
            if (!Cache.TryGetValue(state, out icon)) Cache[state] = icon = Draw(state);
            return icon;
        }

        private static Icon Draw(TrayState state)
        {
            const int size = 32;
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    var fg = LightTaskbar() ? Color.FromArgb(28, 28, 28) : Color.White;
                    using (var font = new Font(GlyphFamily(), 22f, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(fg))
                    using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(KeyboardGlyph, font, brush, new RectangleF(0, -1, size, size), format);

                    Color? dot = state == TrayState.Working ? Color.FromArgb(255, 176, 32)
                        : state == TrayState.Ok ? Color.FromArgb(46, 204, 64)
                        : state == TrayState.Problem ? Color.FromArgb(232, 48, 48)
                        : (Color?)null;
                    if (dot.HasValue)
                    {
                        using (var b = new SolidBrush(dot.Value)) g.FillEllipse(b, 17, 17, 14, 14);
                        using (var p = new Pen(LightTaskbar() ? Color.White : Color.Black, 1.5f)) g.DrawEllipse(p, 17, 17, 14, 14);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        private static string GlyphFamily()
        {
            var installed = new InstalledFontCollection().Families.Select(f => f.Name).ToList();
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                if (installed.Contains(name)) return name;
            return "Segoe UI Symbol";
        }

        private static bool LightTaskbar()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
    }
}
