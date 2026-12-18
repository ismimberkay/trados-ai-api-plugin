using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TradosLlmProvider.UI
{
    internal static class RibbonIconFactory
    {
        public static readonly Icon EnabledIcon = CreateStatusIcon(Color.FromArgb(34, 160, 88), true);
        public static readonly Icon DisabledIcon = CreateStatusIcon(Color.FromArgb(132, 140, 152), false);
        public static readonly Icon RetranslateIcon = CreateRetranslateIcon(Color.FromArgb(47, 118, 232));

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static Icon CreateStatusIcon(Color badgeColor, bool isEnabled)
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);

                using (var fill = new SolidBrush(badgeColor))
                {
                    graphics.FillEllipse(fill, 2, 2, 28, 28);
                }

                using (var pen = new Pen(Color.White, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    if (isEnabled)
                    {
                        graphics.DrawLines(pen, new[]
                        {
                            new PointF(9.5f, 16.5f),
                            new PointF(14f, 21f),
                            new PointF(22.5f, 11.5f)
                        });
                    }
                    else
                    {
                        graphics.DrawLine(pen, 12.5f, 10.5f, 12.5f, 21.5f);
                        graphics.DrawLine(pen, 19.5f, 10.5f, 19.5f, 21.5f);
                    }
                }

                return ToManagedIcon(bitmap);
            }
        }

        private static Icon CreateRetranslateIcon(Color accentColor)
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);

                using (var fill = new SolidBrush(accentColor))
                {
                    graphics.FillEllipse(fill, 2, 2, 28, 28);
                }

                using (var pen = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    graphics.DrawArc(pen, 8.5f, 8.5f, 15f, 15f, -55f, 290f);
                }

                using (var arrowBrush = new SolidBrush(Color.White))
                {
                    graphics.FillPolygon(arrowBrush, new[]
                    {
                        new PointF(22.5f, 7.5f),
                        new PointF(24.5f, 14f),
                        new PointF(18f, 12.5f)
                    });
                }

                return ToManagedIcon(bitmap);
            }
        }

        private static Icon ToManagedIcon(Bitmap bitmap)
        {
            var hIcon = bitmap.GetHicon();
            try
            {
                using (var temp = Icon.FromHandle(hIcon))
                {
                    return (Icon)temp.Clone();
                }
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
    }
}
