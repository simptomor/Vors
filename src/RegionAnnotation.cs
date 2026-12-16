using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Vors
{
    internal enum AnnotationTool { Pencil, Line, Arrow, Text }

    internal sealed class RegionAnnotation
    {
        private readonly AnnotationTool tool;
        private readonly Point origin;
        private readonly List<Point> points;
        private Point end;
        private readonly string text;
        private readonly Size textSize;
        private readonly float scale;

        public RegionAnnotation(AnnotationTool tool, Point origin, float scale, string text = null,
            Size textSize = default(Size))
        {
            this.tool = tool;
            this.origin = end = origin;
            this.scale = scale;
            this.text = text;
            this.textSize = textSize;
            if (tool == AnnotationTool.Pencil) points = new List<Point> { origin };
        }

        public bool HasContent
        {
            get
            {
                if (tool == AnnotationTool.Text) return !String.IsNullOrWhiteSpace(text);
                return points != null || end != origin;
            }
        }

        public void MoveTo(Point point)
        {
            if (point == end) return;
            end = point;
            if (points != null) points.Add(point);
        }

        public void Draw(Graphics graphics)
        {
            if (!HasContent) return;
            var color = Color.FromArgb(224, 41, 52);
            using (var outline = new Pen(Color.White, 5.5f * scale))
            using (var stroke = new Pen(color, 3f * scale))
            using (var fill = new SolidBrush(color))
            using (var path = new GraphicsPath())
            {
                outline.StartCap = outline.EndCap = stroke.StartCap = stroke.EndCap = LineCap.Round;
                outline.LineJoin = stroke.LineJoin = LineJoin.Round;
                if (tool == AnnotationTool.Text)
                {
                    using (var font = new FontFamily("Segoe UI"))
                    using (var format = StringFormat.GenericTypographic)
                        path.AddString(text, font, (int)FontStyle.Bold, 22 * scale,
                            new Rectangle(origin, textSize), format);
                    graphics.DrawPath(outline, path);
                    graphics.FillPath(fill, path);
                }
                else if (points != null && points.Count == 1)
                {
                    float radius = 2.75f * scale;
                    graphics.FillEllipse(Brushes.White, origin.X - radius, origin.Y - radius, radius * 2, radius * 2);
                    radius = 1.5f * scale;
                    graphics.FillEllipse(fill, origin.X - radius, origin.Y - radius, radius * 2, radius * 2);
                }
                else
                {
                    if (points != null) path.AddLines(points.ToArray());
                    else
                    {
                        path.AddLine(origin, end);
                        if (tool == AnnotationTool.Arrow) AddArrowhead(path);
                    }
                    graphics.DrawPath(outline, path);
                    graphics.DrawPath(stroke, path);
                }
            }
        }

        private void AddArrowhead(GraphicsPath path)
        {
            float dx = end.X - origin.X, dy = end.Y - origin.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            float head = Math.Min(15 * scale, length * 0.6f);
            float x = dx / length, y = dy / length;
            var left = new PointF(end.X - x * head + y * head * 0.52f, end.Y - y * head - x * head * 0.52f);
            var right = new PointF(end.X - x * head - y * head * 0.52f, end.Y - y * head + x * head * 0.52f);
            path.StartFigure();
            path.AddLines(new PointF[] { left, end, right });
        }
    }
}
