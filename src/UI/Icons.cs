using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VideoGrab.UI
{
    public enum IconKind
    {
        Download, Playlist, Globe, Gear,
        Folder, Video, Music, Image, More, Check, Stop, Close, ChevronDown, ChevronLeft, ChevronRight,
        Filter, Refresh, Alert, CheckCircle, Person
    }

    /// <summary>用 GDI+ 矢量绘制的线性图标集合，避免外部图片资源与字体缺字问题。</summary>
    internal static class Icons
    {
        public static void Draw(Graphics g, IconKind kind, RectangleF r, Color color, float stroke = 0f)
        {
            if (stroke <= 0f) stroke = Math.Max(1.4f, r.Width * 0.095f);
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, stroke))
            using (var brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float X(float v) { return r.X + v * r.Width; }
                float Y(float v) { return r.Y + v * r.Height; }
                float W(float v) { return v * r.Width; }
                float H(float v) { return v * r.Height; }

                switch (kind)
                {
                    case IconKind.Download:
                        g.DrawLine(pen, X(0.5f), Y(0.1f), X(0.5f), Y(0.62f));
                        g.DrawLines(pen, new[] { new PointF(X(0.24f), Y(0.42f)), new PointF(X(0.5f), Y(0.66f)), new PointF(X(0.76f), Y(0.42f)) });
                        g.DrawLines(pen, new[] { new PointF(X(0.14f), Y(0.66f)), new PointF(X(0.14f), Y(0.88f)), new PointF(X(0.86f), Y(0.88f)), new PointF(X(0.86f), Y(0.66f)) });
                        break;

                    case IconKind.Playlist:
                        for (int i = 0; i < 3; i++)
                        {
                            float yy = 0.24f + i * 0.26f;
                            g.FillEllipse(brush, X(0.14f) - stroke * 0.6f, Y(yy) - stroke * 0.6f, stroke * 1.2f, stroke * 1.2f);
                            g.DrawLine(pen, X(0.34f), Y(yy), X(0.88f), Y(yy));
                        }
                        break;

                    case IconKind.Globe:
                        g.DrawEllipse(pen, X(0.1f), Y(0.1f), W(0.8f), H(0.8f));
                        g.DrawEllipse(pen, X(0.32f), Y(0.1f), W(0.36f), H(0.8f));
                        g.DrawLine(pen, X(0.1f), Y(0.5f), X(0.9f), Y(0.5f));
                        break;

                    case IconKind.Gear:
                        {
                            float cx = X(0.5f), cy = Y(0.5f), rx = W(0.5f), ry = H(0.5f);
                            g.DrawEllipse(pen, cx - rx * 0.3f, cy - ry * 0.3f, rx * 0.6f, ry * 0.6f);
                            g.DrawEllipse(pen, cx - rx * 0.56f, cy - ry * 0.56f, rx * 1.12f, ry * 1.12f);
                            for (int i = 0; i < 8; i++)
                            {
                                double a = Math.PI / 4 * i;
                                float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                                g.DrawLine(pen, cx + c * rx * 0.62f, cy + s * ry * 0.62f, cx + c * rx * 0.9f, cy + s * ry * 0.9f);
                            }
                            break;
                        }

                    case IconKind.Folder:
                        g.DrawPolygon(pen, new[]
                        {
                            new PointF(X(0.1f), Y(0.24f)), new PointF(X(0.38f), Y(0.24f)), new PointF(X(0.47f), Y(0.36f)),
                            new PointF(X(0.9f), Y(0.36f)), new PointF(X(0.9f), Y(0.84f)), new PointF(X(0.1f), Y(0.84f))
                        });
                        break;

                    case IconKind.Video:
                        using (var p = Theme.Round(new RectangleF(X(0.08f), Y(0.18f), W(0.84f), H(0.64f)), W(0.12f)))
                            g.DrawPath(pen, p);
                        g.FillPolygon(brush, new[] { new PointF(X(0.4f), Y(0.34f)), new PointF(X(0.4f), Y(0.66f)), new PointF(X(0.68f), Y(0.5f)) });
                        break;

                    case IconKind.Music:
                        g.FillEllipse(brush, X(0.14f), Y(0.62f), W(0.28f), H(0.22f));
                        g.DrawLine(pen, X(0.42f), Y(0.72f), X(0.42f), Y(0.18f));
                        g.DrawLines(pen, new[] { new PointF(X(0.42f), Y(0.2f)), new PointF(X(0.8f), Y(0.3f)), new PointF(X(0.8f), Y(0.48f)) });
                        break;

                    case IconKind.Image:
                        using (var p = Theme.Round(new RectangleF(X(0.08f), Y(0.14f), W(0.84f), H(0.72f)), W(0.1f)))
                            g.DrawPath(pen, p);
                        g.DrawEllipse(pen, X(0.26f), Y(0.3f), W(0.14f), H(0.14f));
                        g.DrawLines(pen, new[] { new PointF(X(0.14f), Y(0.72f)), new PointF(X(0.4f), Y(0.5f)), new PointF(X(0.56f), Y(0.64f)), new PointF(X(0.68f), Y(0.54f)), new PointF(X(0.88f), Y(0.72f)) });
                        break;

                    case IconKind.More:
                        {
                            float d = Math.Max(stroke * 1.15f, 2.2f);
                            for (int i = 0; i < 3; i++)
                                g.FillEllipse(brush, X(0.18f + i * 0.32f) - d / 2f, Y(0.5f) - d / 2f, d, d);
                            break;
                        }

                    case IconKind.Check:
                        g.DrawLines(pen, new[] { new PointF(X(0.16f), Y(0.52f)), new PointF(X(0.4f), Y(0.76f)), new PointF(X(0.86f), Y(0.26f)) });
                        break;

                    case IconKind.Stop:
                        using (var p = Theme.Round(new RectangleF(X(0.22f), Y(0.22f), W(0.56f), H(0.56f)), W(0.14f)))
                            g.FillPath(brush, p);
                        break;

                    case IconKind.Close:
                        g.DrawLine(pen, X(0.2f), Y(0.2f), X(0.8f), Y(0.8f));
                        g.DrawLine(pen, X(0.8f), Y(0.2f), X(0.2f), Y(0.8f));
                        break;

                    case IconKind.ChevronDown:
                        g.DrawLines(pen, new[] { new PointF(X(0.18f), Y(0.34f)), new PointF(X(0.5f), Y(0.68f)), new PointF(X(0.82f), Y(0.34f)) });
                        break;

                    case IconKind.ChevronLeft:
                        g.DrawLines(pen, new[] { new PointF(X(0.64f), Y(0.16f)), new PointF(X(0.32f), Y(0.5f)), new PointF(X(0.64f), Y(0.84f)) });
                        break;

                    case IconKind.ChevronRight:
                        g.DrawLines(pen, new[] { new PointF(X(0.36f), Y(0.16f)), new PointF(X(0.68f), Y(0.5f)), new PointF(X(0.36f), Y(0.84f)) });
                        break;

                    case IconKind.Filter:
                        g.DrawPolygon(pen, new[]
                        {
                            new PointF(X(0.12f), Y(0.2f)), new PointF(X(0.88f), Y(0.2f)), new PointF(X(0.58f), Y(0.54f)),
                            new PointF(X(0.58f), Y(0.84f)), new PointF(X(0.42f), Y(0.72f)), new PointF(X(0.42f), Y(0.54f))
                        });
                        break;

                    case IconKind.Refresh:
                        g.DrawArc(pen, X(0.14f), Y(0.14f), W(0.72f), H(0.72f), -40, 290);
                        g.DrawLines(pen, new[] { new PointF(X(0.56f), Y(0.12f)), new PointF(X(0.8f), Y(0.28f)), new PointF(X(0.58f), Y(0.44f)) });
                        break;

                    case IconKind.Alert:
                        g.DrawEllipse(pen, X(0.1f), Y(0.1f), W(0.8f), H(0.8f));
                        g.DrawLine(pen, X(0.5f), Y(0.28f), X(0.5f), Y(0.56f));
                        g.FillEllipse(brush, X(0.5f) - stroke * 0.62f, Y(0.72f) - stroke * 0.62f, stroke * 1.24f, stroke * 1.24f);
                        break;

                    case IconKind.CheckCircle:
                        g.FillEllipse(brush, r);
                        using (var wp = new Pen(Color.White, Math.Max(1.6f, stroke)))
                        {
                            wp.StartCap = LineCap.Round;
                            wp.EndCap = LineCap.Round;
                            wp.LineJoin = LineJoin.Round;
                            g.DrawLines(wp, new[] { new PointF(X(0.26f), Y(0.52f)), new PointF(X(0.44f), Y(0.7f)), new PointF(X(0.74f), Y(0.34f)) });
                        }
                        break;

                    case IconKind.Person:
                        g.FillEllipse(brush, X(0.34f), Y(0.14f), W(0.32f), H(0.32f));
                        using (var p = new GraphicsPath())
                        {
                            p.AddArc(X(0.16f), Y(0.52f), W(0.68f), H(0.66f), 180, 180);
                            p.CloseFigure();
                            g.FillPath(brush, p);
                        }
                        break;
                }
            }
            g.SmoothingMode = old;
        }
    }
}