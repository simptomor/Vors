using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal sealed partial class RegionPicker
    {
        private readonly List<RegionAnnotation> annotations = new List<RegionAnnotation>();
        private readonly Dictionary<AnnotationTool, Forms.Button> toolButtons = new Dictionary<AnnotationTool, Forms.Button>();
        private readonly Color toolbarColor = Color.FromArgb(20, 28, 33);
        private Forms.FlowLayoutPanel toolbar;
        private Forms.Button undoButton;
        private Forms.TextBox editor;
        private Point textOrigin;
        private AnnotationTool tool;
        private RegionAnnotation draft;
        private float annotationScale = 1;
        private bool exporting;

        private void BeginEditing(Rectangle bounds, Point cursor)
        {
            selection = bounds;
            Point screenPoint = new Point(desktop.X + cursor.X, desktop.Y + cursor.Y);
            var monitor = Native.MonitorFromPoint(screenPoint, 2);
            uint x, y;
            if (Native.GetDpiForMonitor(monitor, 0, out x, out y) == 0) annotationScale = x / 96f;
            var screen = Forms.Screen.FromPoint(screenPoint).Bounds;
            screen.Offset(-desktop.X, -desktop.Y);
            BuildToolbar(screen);
            SelectTool(AnnotationTool.Pencil);
        }

        private void BuildToolbar(Rectangle screen)
        {
            toolbar = new Forms.FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
                MaximumSize = new Size(Math.Max(1, screen.Width - 16), 0),
                BackColor = toolbarColor, Padding = new Forms.Padding(4)
            };
            foreach (var item in new[]
            {
                new KeyValuePair<AnnotationTool, string>(AnnotationTool.Pencil, "Карандаш"),
                new KeyValuePair<AnnotationTool, string>(AnnotationTool.Line, "Линия"),
                new KeyValuePair<AnnotationTool, string>(AnnotationTool.Arrow, "Стрелка"),
                new KeyValuePair<AnnotationTool, string>(AnnotationTool.Text, "Текст")
            })
                toolButtons.Add(item.Key, AddToolbarButton(item.Value, () => SelectTool(item.Key)));
            undoButton = AddToolbarButton("Отменить", UndoAnnotation);
            undoButton.Enabled = false;
            AddToolbarButton("В буфер", () => Export(false));
            AddToolbarButton("Сохранить PNG…", () => Export(true));
            Controls.Add(toolbar);
            toolbar.PerformLayout();

            var size = toolbar.GetPreferredSize(toolbar.MaximumSize);
            int left = Math.Max(screen.Left + 8, Math.Min(selection.Left, screen.Right - size.Width - 8));
            int below = selection.Bottom + 8;
            int above = selection.Top - size.Height - 8;
            int top = below + size.Height <= screen.Bottom - 8 ? below
                : above >= screen.Top + 8 ? above : screen.Bottom - size.Height - 8;
            toolbar.Location = new Point(left, Math.Max(screen.Top + 8, top));
        }

        private Forms.Button AddToolbarButton(string title, Action action)
        {
            var button = new Forms.Button
            {
                Text = title, AutoSize = true, AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
                FlatStyle = Forms.FlatStyle.Flat, BackColor = Color.FromArgb(39, 53, 61),
                ForeColor = Color.White, Margin = new Forms.Padding(2),
                Padding = new Forms.Padding(5, 2, 5, 2), UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(64, 84, 92);
            button.Click += (sender, e) => action();
            toolbar.Controls.Add(button);
            return button;
        }

        private void SelectTool(AnnotationTool next)
        {
            FinishText(true);
            tool = next;
            Cursor = tool == AnnotationTool.Text ? Forms.Cursors.IBeam : Forms.Cursors.Cross;
            foreach (var item in toolButtons)
                item.Value.BackColor = item.Key == tool ? Color.FromArgb(36, 90, 71) : Color.FromArgb(39, 53, 61);
        }

        private void StartAnnotation(Point point)
        {
            if (!selection.Contains(point))
            {
                FinishText(true);
                return;
            }
            FinishText(true);
            if (tool == AnnotationTool.Text)
            {
                StartText(point);
                return;
            }
            draft = new RegionAnnotation(tool, point, annotationScale);
            Capture = true;
            Invalidate(selection);
        }

        private void UpdateAnnotation(Point point)
        {
            if (draft == null) return;
            draft.MoveTo(ClampToSelection(point));
            Invalidate(selection);
        }

        private bool FinishAnnotation(Point point)
        {
            if (draft == null) return false;
            draft.MoveTo(ClampToSelection(point));
            var completed = draft;
            draft = null;
            Capture = false;
            AddAnnotation(completed);
            Invalidate(selection);
            return true;
        }

        private void CancelStroke()
        {
            if (draft == null) return;
            draft = null;
            Invalidate(selection);
        }

        private Point ClampToSelection(Point point)
        {
            return new Point(Math.Max(selection.Left, Math.Min(point.X, selection.Right - 1)),
                Math.Max(selection.Top, Math.Min(point.Y, selection.Bottom - 1)));
        }

        private void StartText(Point point)
        {
            int minimumWidth = Math.Min(selection.Width, (int)(96 * annotationScale));
            int height = Math.Min(selection.Height, (int)(34 * annotationScale));
            textOrigin = new Point(Math.Min(point.X, selection.Right - minimumWidth), Math.Min(point.Y, selection.Bottom - height));
            int width = Math.Min(selection.Right - textOrigin.X, (int)(320 * annotationScale));
            editor = new Forms.TextBox
            {
                BorderStyle = Forms.BorderStyle.FixedSingle, BackColor = toolbarColor, ForeColor = Color.White,
                Font = new Font("Segoe UI", 22 * annotationScale, FontStyle.Bold, GraphicsUnit.Pixel),
                Multiline = true, AcceptsReturn = true, MaxLength = 1000,
                Bounds = new Rectangle(textOrigin, new Size(width, height)),
                AccessibleName = "Текст на снимке"
            };
            editor.TextChanged += (sender, e) =>
            {
                var size = Forms.TextRenderer.MeasureText(editor.Text + " ", editor.Font,
                    new Size(Math.Max(1, width - 8), Int32.MaxValue), Forms.TextFormatFlags.WordBreak | Forms.TextFormatFlags.TextBoxControl);
                editor.Height = Math.Min(selection.Bottom - textOrigin.Y, Math.Max(height, size.Height + 9));
            };
            Controls.Add(editor);
            editor.BringToFront();
            editor.Focus();
            undoButton.Enabled = true;
        }

        private void FinishText(bool commit)
        {
            if (editor == null) return;
            var entry = editor;
            editor = null;
            if (commit)
                AddAnnotation(new RegionAnnotation(AnnotationTool.Text, textOrigin, annotationScale, entry.Text,
                    new Size(Math.Max(1, entry.Width - 5), selection.Bottom - textOrigin.Y)));
            var font = entry.Font;
            entry.Dispose();
            font.Dispose();
            undoButton.Enabled = annotations.Count > 0;
            Invalidate(selection);
        }

        private bool ProcessEditorKey(Forms.Keys key)
        {
            if (exporting) return true;
            if (selection.IsEmpty) return false;
            if (editor != null && editor.Focused)
            {
                if (key == Forms.Keys.Enter || key == Forms.Keys.Escape)
                {
                    FinishText(key == Forms.Keys.Enter);
                    return true;
                }
                if (key == (Forms.Keys.Shift | Forms.Keys.Enter))
                {
                    editor.SelectedText = Environment.NewLine;
                    return true;
                }
                if (key != (Forms.Keys.Control | Forms.Keys.S)) return false;
            }
            if (key == (Forms.Keys.Control | Forms.Keys.C)) Export(false);
            else if (key == (Forms.Keys.Control | Forms.Keys.S)) Export(true);
            else if (key == (Forms.Keys.Control | Forms.Keys.Z)) UndoAnnotation();
            else return false;
            return true;
        }

        private void AddAnnotation(RegionAnnotation annotation)
        {
            if (!annotation.HasContent) return;
            annotations.Add(annotation);
            undoButton.Enabled = true;
        }

        private void UndoAnnotation()
        {
            if (editor != null) FinishText(false);
            else if (annotations.Count > 0) annotations.RemoveAt(annotations.Count - 1);
            undoButton.Enabled = annotations.Count > 0 || editor != null;
            Invalidate(selection);
        }

        private void DrawAnnotations(Graphics graphics, bool preview)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SetClip(selection, CombineMode.Intersect);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var annotation in annotations) annotation.Draw(graphics);
                if (preview && draft != null) draft.Draw(graphics);
            }
            finally { graphics.Restore(state); }
        }

        private BitmapSource RenderSelection()
        {
            using (var crop = image.Clone(selection, image.PixelFormat))
            {
                using (var graphics = Graphics.FromImage(crop))
                {
                    graphics.TranslateTransform(-selection.X, -selection.Y);
                    DrawAnnotations(graphics, false);
                }
                return ScreenshotOutput.FromBitmap(crop);
            }
        }

        private async void Export(bool save)
        {
            if (exporting || selection.IsEmpty) return;
            FinishText(true);
            exporting = true;
            toolbar.Enabled = false;
            try
            {
                var snapshot = RenderSelection();
                if (save)
                {
                    using (var dialog = new Forms.SaveFileDialog
                    {
                        Title = "Сохранить снимок", Filter = "Изображение PNG (*.png)|*.png",
                        DefaultExt = "png", AddExtension = true, FileName = ScreenshotOutput.DefaultFileName(),
                        RestoreDirectory = true
                    })
                    {
                        if (dialog.ShowDialog(this) != Forms.DialogResult.OK) return;
                        ScreenshotOutput.Save(snapshot, dialog.FileName);
                    }
                }
                else await ScreenshotOutput.CopyAsync(snapshot);
                Result = new RegionCaptureResult(snapshot, save);
                DialogResult = Forms.DialogResult.OK;
            }
            catch (Exception)
            {
                Forms.MessageBox.Show(this, save ? "Не удалось сохранить снимок" : "Не удалось скопировать снимок",
                    "Vors", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
            }
            finally
            {
                exporting = false;
                toolbar.Enabled = true;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) FinishText(false);
            base.Dispose(disposing);
        }
    }
}
