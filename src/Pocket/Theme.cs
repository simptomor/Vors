using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SmartPocket
{
    internal static class Theme
    {
        internal static Color Background = Color.FromArgb(28, 28, 30);
        internal static Color Ink = Color.FromArgb(245, 245, 247);
        internal static Color Muted = Color.FromArgb(152, 152, 159);
        internal static Color Accent = Color.FromArgb(10, 132, 255);
        internal static Color AccentDark = Color.FromArgb(28, 53, 84);
        internal static Color Surface = Color.FromArgb(44, 44, 46);
        internal static Color ButtonFill = Color.FromArgb(58, 58, 60);
        internal static Color Stroke = Color.FromArgb(56, 56, 58);
        internal static bool IsLight { get; private set; }
        internal static event Action Changed;

        private static readonly string PreferredFont = ResolveFont();

        private static string ResolveFont()
        {
            string[] candidates = { "YS Text", "Yandex Sans Text", "YS Display", "Yandex Sans Display", "SF Pro Display", "Segoe UI Variable Display", "Segoe UI" };
            foreach (string name in candidates)
                if (Array.Exists(FontFamily.Families, f => String.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return name;
            return "Segoe UI";
        }

        internal static Font CreateFont(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font(PreferredFont, size, style);
        }

        internal static void SetLight(bool light)
        {
            IsLight = light;
            if (light)
            {
                Background = Color.FromArgb(242, 242, 247);
                Ink = Color.FromArgb(28, 28, 30);
                Muted = Color.FromArgb(110, 110, 115);
                Accent = Color.FromArgb(0, 122, 255);
                AccentDark = Color.FromArgb(220, 235, 255);
                Surface = Color.FromArgb(255, 255, 255);
                ButtonFill = Color.FromArgb(229, 229, 234);
                Stroke = Color.FromArgb(209, 209, 214);
            }
            else
            {
                Background = Color.FromArgb(28, 28, 30);
                Ink = Color.FromArgb(245, 245, 247);
                Muted = Color.FromArgb(152, 152, 159);
                Accent = Color.FromArgb(10, 132, 255);
                AccentDark = Color.FromArgb(28, 53, 84);
                Surface = Color.FromArgb(44, 44, 46);
                ButtonFill = Color.FromArgb(58, 58, 60);
                Stroke = Color.FromArgb(56, 56, 58);
            }
            if (Changed != null) Changed();
        }

        internal static void Apply(Control control)
        {
            if (control.Font != null && control.Font.FontFamily.Name != PreferredFont)
                control.Font = CreateFont(control.Font.Size, control.Font.Style);

            if (control is Form || control is TabPage)
            {
                control.BackColor = Background;
                control.ForeColor = Ink;
            }
            else if (control.ForeColor == SystemColors.ControlText || control.ForeColor == SystemColors.WindowText)
                control.ForeColor = Ink;

            var button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Stroke;
                button.FlatAppearance.MouseOverBackColor = AccentDark;
                button.FlatAppearance.MouseDownBackColor = Stroke;
                button.BackColor = ButtonFill;
                button.ForeColor = Ink;
                button.Cursor = Cursors.Hand;
            }
            else if (control is TextBoxBase || control is ListBox || control is ComboBox || control is UpDownBase)
            {
                control.BackColor = Surface;
                control.ForeColor = Ink;
            }

            var link = control as LinkLabel;
            if (link != null)
            {
                link.LinkColor = Accent;
                link.ActiveLinkColor = Ink;
                link.VisitedLinkColor = Accent;
            }

            var strip = control as ToolStrip;
            if (strip != null)
            {
                strip.BackColor = Surface;
                strip.Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
                foreach (ToolStripItem item in strip.Items) ApplyItem(item);
            }
            foreach (Control child in control.Controls) Apply(child);
        }

        private static void ApplyItem(ToolStripItem item)
        {
            item.ForeColor = Ink;
            var menu = item as ToolStripDropDownItem;
            if (menu != null)
                foreach (ToolStripItem child in menu.DropDownItems) ApplyItem(child);
        }

        internal static void DrawTab(object sender, DrawItemEventArgs e)
        {
            var tabs = (TabControl)sender;
            bool selected = e.Index == tabs.SelectedIndex;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(Background)) e.Graphics.FillRectangle(bg, e.Bounds);
            Rectangle pill = Rectangle.Inflate(e.Bounds, -2, -2);
            using (var path = RoundedRect(pill, 7))
            using (var brush = new SolidBrush(selected ? AccentDark : Surface))
                e.Graphics.FillPath(brush, path);
            using (var font = CreateFont(tabs.Font.Size, selected ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, font, pill, selected ? Accent : Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            public override Color MenuBorder { get { return Stroke; } }
            public override Color MenuItemBorder { get { return Stroke; } }
            public override Color MenuItemSelected { get { return AccentDark; } }
            public override Color MenuItemSelectedGradientBegin { get { return AccentDark; } }
            public override Color MenuItemSelectedGradientEnd { get { return AccentDark; } }
            public override Color ToolStripDropDownBackground { get { return Surface; } }
            public override Color ImageMarginGradientBegin { get { return Surface; } }
            public override Color ImageMarginGradientMiddle { get { return Surface; } }
            public override Color ImageMarginGradientEnd { get { return Surface; } }
        }
    }

    internal class PocketForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected PocketForm()
        {
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;
            Theme.Changed += HandleThemeChanged;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyChrome();
        }

        protected override void OnLoad(EventArgs e)
        {
            Theme.Apply(this);
            base.OnLoad(e);
        }

        private void ApplyChrome()
        {
            if (!IsHandleCreated) return;
            int dark = Theme.IsLight ? 0 : 1;
            if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
            int caption = Theme.Background.R | (Theme.Background.G << 8) | (Theme.Background.B << 16);
            int text = Theme.Ink.R | (Theme.Ink.G << 8) | (Theme.Ink.B << 16);
            DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
        }

        private void HandleThemeChanged()
        {
            if (IsDisposed) return;
            Theme.Apply(this);
            ApplyChrome();
            OnThemeApplied();
            Invalidate(true);
        }

        protected virtual void OnThemeApplied() { }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Theme.Changed -= HandleThemeChanged;
            base.Dispose(disposing);
        }
    }
}