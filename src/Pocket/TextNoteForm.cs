using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace SmartPocket
{
    internal static class NoteRenderer
    {
        internal static Bitmap Render(string text, string caption, int theme, int width, int fontSize, bool square, Bitmap corner, int opacity)
        {
            Color[] backgrounds = { Color.White, Color.FromArgb(255, 249, 233), Color.FromArgb(30, 38, 56), Color.FromArgb(235, 244, 240) };
            Color[] accents = { Color.FromArgb(76, 175, 80), Color.FromArgb(202, 137, 65), Color.FromArgb(126, 169, 223), Color.FromArgb(57, 124, 104) };
            Color bg = backgrounds[theme], ink = theme == 2 ? Color.FromArgb(244, 245, 248) : Color.FromArgb(25, 29, 32);
            int pad = width / 9, band = width / 17;
            using (Font font = new Font("Segoe UI", fontSize, FontStyle.Regular, GraphicsUnit.Pixel))
            using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags = StringFormatFlags.MeasureTrailingSpaces;
                SizeF measured;
                using (Bitmap probe = new Bitmap(1, 1)) using (Graphics g = Graphics.FromImage(probe))
                    measured = g.MeasureString(text, font, width - 2 * pad, format);
                int height = square ? width : Math.Max(width * 3 / 4, (int)Math.Ceiling(measured.Height) + 2 * pad + band + width / 15);
                if (height > 6000 || (square && measured.Height > height - 2 * pad - band - width / 15))
                    throw new InvalidOperationException("Текст не помещается. Уменьшите шрифт или выберите формат «По тексту».");
                Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                try
                {
                    using (Graphics g = Graphics.FromImage(result))
                    {
                        g.Clear(bg); g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        int bandY = height - band - width / 15;
                        if (corner != null && opacity > 0)
                        {
                            int cw = width / 2, ch = Math.Min(bandY, width * 3 / 5);
                            using (Bitmap faded = new Bitmap(cw, ch, PixelFormat.Format32bppArgb))
                            {
                                using (Graphics fg = Graphics.FromImage(faded))
                                {
                                    fg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                    float scale = Math.Min((float)cw / corner.Width, (float)ch / corner.Height);
                                    int iw = Math.Max(1, (int)(corner.Width * scale)), ih = Math.Max(1, (int)(corner.Height * scale));
                                    fg.DrawImage(corner, cw - iw, ch - ih, iw, ih);
                                }
                                // Fade both upper and left edges; retain source transparency.
                                Rectangle area = new Rectangle(0, 0, cw, ch);
                                BitmapData data = faded.LockBits(area, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                                try
                                {
                                    byte[] row = new byte[cw * 4];
                                    for (int y = 0; y < ch; y++)
                                    {
                                        IntPtr ptr = IntPtr.Add(data.Scan0, y * data.Stride);
                                        System.Runtime.InteropServices.Marshal.Copy(ptr, row, 0, row.Length);
                                        for (int x = 0; x < cw; x++)
                                        {
                                            double fade = Math.Min(1, x / (cw * .65)) * Math.Min(1, y / (ch * .65));
                                            row[x * 4 + 3] = (byte)(row[x * 4 + 3] * fade * opacity / 100.0);
                                        }
                                        System.Runtime.InteropServices.Marshal.Copy(row, 0, ptr, row.Length);
                                    }
                                }
                                finally { faded.UnlockBits(data); }
                                g.DrawImageUnscaled(faded, width - cw, bandY - ch);
                            }
                        }
                        using (Brush brush = new SolidBrush(ink)) g.DrawString(text, font, brush, new RectangleF(pad, pad, width - 2 * pad, bandY - pad), format);
                        using (Brush brush = new SolidBrush(accents[theme])) g.FillRectangle(brush, 0, bandY, width, band);
                        using (Font label = new Font("Segoe UI", width / 34f, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (Brush brush = new SolidBrush(theme == 2 ? Color.FromArgb(25, 35, 50) : Color.FromArgb(15, 35, 25)))
                        using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                            g.DrawString(caption, label, brush, new RectangleF(pad / 2, bandY, width - pad, band), center);
                    }
                    return result;
                }
                catch { result.Dispose(); throw; }
            }
        }
    }

    internal sealed class TextNoteForm : PocketForm
    {
        private readonly PocketHistory history;
        private readonly RichTextBox content = new RichTextBox();
        private readonly TextBox caption = new TextBox { Text = "анекдот" };
        private readonly ComboBox template = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox shape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown fontSize = new NumericUpDown { Minimum = 18, Maximum = 72, Value = 36 };
        private readonly NumericUpDown opacity = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 55 };
        private readonly PictureBox preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Surface };
        private readonly Label message = new Label { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(8) };
        private readonly Button create = new Button { Text = "Создать картинку", AutoSize = true };
        private Bitmap corner;
        private bool initialized;
        internal Bitmap Result;
        internal TextNoteForm(string text, PocketHistory history)
        {
            this.history = history;
            Text = "Текст → красивая заметка"; Size = new Size(1050, 760); MinimumSize = new Size(850, 650);
            StartPosition = FormStartPosition.CenterParent; TopMost = true; Font = new Font("Segoe UI", 10);
            Panel settings = new Panel { Dock = DockStyle.Left, Width = 320, Padding = new Padding(14), AutoScroll = true };
            FlowLayoutPanel fields = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            template.Items.AddRange(new object[] { "Анекдот · как в примере", "Тёплая бумага", "Ночная заметка", "Мята" }); template.SelectedIndex = 0;
            shape.Items.AddRange(new object[] { "Квадрат 900 × 900", "По тексту · ширина 900" }); shape.SelectedIndex = 0;
            content.Text = text; content.Height = 175; content.AcceptsTab = true;
            AddField(fields, "Текст заметки", content); fields.Controls.Add(new TextSymbols(content)); AddField(fields, "Шаблон", template); AddField(fields, "Надпись на полоске", caption);
            AddField(fields, "Формат", shape); AddField(fields, "Размер текста", fontSize); AddField(fields, "Видимость картинки, %", opacity);
            Button latest = new Button { Text = "Картинка из последнего кармана", AutoSize = true };
            latest.Click += delegate { for (int i = history.Items.Count - 1; i >= 0; i--) if (history.Items[i].IsImage) { SetCorner(history.Items[i]); return; } message.Text = "В карманах пока нет картинки. Скопируйте изображение."; };
            Button clear = new Button { Text = "Убрать картинку", AutoSize = true };
            clear.Click += delegate { if (corner != null) corner.Dispose(); corner = null; RefreshPreview(); };
            fields.Controls.Add(latest); fields.Controls.Add(clear); fields.Controls.Add(new Label { Text = "Скопируйте другую картинку — она появится в правом нижнем углу.", Width = 280, Height = 52 });
            Panel options = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            options.Controls.Add(fields); settings.AutoScroll = false;
            create.Dock = DockStyle.Bottom; create.Height = 42;
            settings.Controls.Add(options); settings.Controls.Add(create); options.BringToFront();
            Controls.Add(preview); Controls.Add(settings); Controls.Add(message); preview.BringToFront();
            content.TextChanged += delegate { RefreshPreview(); }; caption.TextChanged += delegate { RefreshPreview(); };
            template.SelectedIndexChanged += delegate { RefreshPreview(); }; shape.SelectedIndexChanged += delegate { RefreshPreview(); };
            fontSize.ValueChanged += delegate { RefreshPreview(); }; opacity.ValueChanged += delegate { RefreshPreview(); };
            create.Click += delegate { if (preview.Image == null) return; Result = new Bitmap(preview.Image); DialogResult = DialogResult.OK; Close(); };
            history.Captured += HistoryCaptured;
            initialized = true; RefreshPreview();
        }
        private static void AddField(FlowLayoutPanel panel, string title, Control control)
        {
            panel.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0, 8, 0, 3) }); control.Width = 280; panel.Controls.Add(control);
        }
        private void HistoryCaptured(object sender, EventArgs e)
        {
            if (history.Items.Count > 0 && history.Items[history.Items.Count - 1].IsImage) SetCorner(history.Items[history.Items.Count - 1]);
        }
        private void SetCorner(PocketEntry entry)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream(entry.DraftPng ?? entry.Png)) using (Image image = Image.FromStream(stream))
                { Bitmap next = new Bitmap(image); if (corner != null) corner.Dispose(); corner = next; }
                RefreshPreview();
            }
            catch (Exception ex) { message.Text = "Не удалось добавить картинку: " + ex.Message; }
        }
        private void RefreshPreview()
        {
            if (!initialized) return;
            Image old = preview.Image; preview.Image = null; if (old != null) old.Dispose(); create.Enabled = false;
            try
            {
                if (String.IsNullOrWhiteSpace(content.Text)) { message.Text = "Введите текст заметки."; return; }
                preview.Image = NoteRenderer.Render(content.Text, caption.Text, template.SelectedIndex, 900, (int)fontSize.Value, shape.SelectedIndex == 0, corner, (int)opacity.Value);
                create.Enabled = true; message.Text = "Предпросмотр · после создания картинка появится отдельным карманом. Текст сохранится.";
            }
            catch (Exception ex) { message.Text = ex.Message; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { history.Captured -= HistoryCaptured; if (preview.Image != null) { preview.Image.Dispose(); preview.Image = null; } if (corner != null) corner.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
