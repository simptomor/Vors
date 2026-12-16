using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SmartPocket
{
    internal static class Theme
    {
        internal static readonly Color Background = Color.FromArgb(21, 28, 33);
        internal static readonly Color Ink = Color.FromArgb(242, 247, 247);
        internal static readonly Color Muted = Color.FromArgb(166, 183, 190);
        internal static readonly Color Accent = Color.FromArgb(161, 240, 202);
        internal static readonly Color AccentDark = Color.FromArgb(25, 59, 51);
        internal static readonly Color Surface = Color.FromArgb(27, 36, 43);
        internal static readonly Color ButtonFill = Color.FromArgb(39, 53, 61);
        internal static readonly Color Stroke = Color.FromArgb(52, 67, 74);

        internal static void Apply(Control control)
        {
            if (control.ForeColor == SystemColors.ControlText || control.ForeColor == SystemColors.WindowText)
                control.ForeColor = Ink;

            var button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Stroke;
                button.FlatAppearance.MouseOverBackColor = AccentDark;
                button.FlatAppearance.MouseDownBackColor = Stroke;
                button.BackColor = ButtonFill;
                button.Cursor = Cursors.Hand;
            }
            else if (control is TextBoxBase || control is ListBox || control is ComboBox || control is UpDownBase)
                control.BackColor = Surface;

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
            using (var brush = new SolidBrush(selected ? AccentDark : Surface)) e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, tabs.Font, e.Bounds, selected ? Accent : Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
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
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
        }

        protected override void OnLoad(EventArgs e)
        {
            Theme.Apply(this);
            base.OnLoad(e);
        }
    }
}
