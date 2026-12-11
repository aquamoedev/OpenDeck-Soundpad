using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace OpenDeckSoundpad
{
    internal static class Screen
    {
        // OpenDeck's built-in strip font lacks CJK glyphs. Rasterize the user's tags
        // with Windows font fallback; the same PNG is shown on the deck and in its preview.
        public static string Draw(string heading, string label, bool button)
        {
            int width = button ? 144 : 200;
            int height = button ? 144 : 100;
            using (var bitmap = new Bitmap(width, height))
            using (var g = Graphics.FromImage(bitmap))
            using (var accent = new SolidBrush(Color.FromArgb(106, 224, 194)))
            using (var header = new Font("Microsoft YaHei UI", 17, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit })
            {
                g.Clear(Color.FromArgb(17, 26, 34));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.FillRectangle(accent, 0, 0, 4, height);
                g.DrawString(heading, header, accent, new RectangleF(11, 3, width - 18, 26), format);
                var box = new RectangleF(10, 29, width - 18, height - 31);
                // Fit common long labels on multiple lines before ellipsizing unusually long tags.
                for (int size = 25; size >= 15; size -= 2)
                {
                    using (var font = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        int chars, lines;
                        g.MeasureString(label, font, box.Size, StringFormat.GenericDefault, out chars, out lines);
                        if (chars < label.Length && size > 15) continue;
                        g.DrawString(label, font, Brushes.White, box, format);
                        break;
                    }
                }
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
                }
            }
        }
    }
}
