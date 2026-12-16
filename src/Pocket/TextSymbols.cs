using System;
using System.Drawing;
using System.Windows.Forms;

namespace SmartPocket
{
    // ToolStrip keeps the text caret and selection when its buttons are clicked.
    internal sealed class TextSymbols : ToolStrip
    {
        private readonly RichTextBox editor;
        internal TextSymbols(RichTextBox editor)
        {
            this.editor = editor;
            GripStyle = ToolStripGripStyle.Hidden; Dock = DockStyle.None;
            AutoSize = false; Size = new Size(280, 32); Padding = new Padding(0);
            RenderMode = ToolStripRenderMode.System; TabStop = false;
            ToolStripButton dash = new ToolStripButton("—") { ToolTipText = "Длинное тире", AutoToolTip = false };
            dash.Click += delegate { Insert(editor, "—"); }; Items.Add(dash);
            ToolStripDropDownButton signs = Group("Знаки");
            Add(signs, "—  Длинное тире", "—"); Add(signs, "–  Короткое тире", "–");
            ToolStripMenuItem quotes = new ToolStripMenuItem("« »  Кавычки вокруг выделения");
            quotes.Click += delegate { WrapQuotes(editor); }; signs.DropDownItems.Add(quotes);
            Add(signs, "…  Многоточие", "…"); Add(signs, "→  Стрелка", "→"); Add(signs, "↳  Вложенный пункт", "↳ ");
            Add(signs, "№  Номер", "№ "); Add(signs, "✓  Галочка", "✓ "); Add(signs, "×  Крестик", "×"); Add(signs, "°  Градус", "°");
            ToolStripDropDownButton lists = Group("Списки");
            Add(lists, "•  Маркер", "• "); Add(lists, "◦  Подпункт", "◦ ");
            Add(lists, "☐  Задача", "☐ "); Add(lists, "☑  Выполнено", "☑ ");
            Add(lists, "✅  Готово", "✅ "); Add(lists, "❌  Нет", "❌ ");
            Add(lists, "📌  Важное", "📌 "); Add(lists, "💡  Идея", "💡 ");
            Add(lists, "⭐  Избранное", "⭐ "); Add(lists, "⚠️  Внимание", "⚠️ ");
            ToolStripDropDownButton emotions = Group("Эмоции");
            Add(emotions, "🙂  Улыбка", "🙂"); Add(emotions, "😄  Радость", "😄");
            Add(emotions, "😂  Смех", "😂"); Add(emotions, "😉  Подмигивание", "😉");
            Add(emotions, "😍  Восторг", "😍"); Add(emotions, "😢  Грусть", "😢");
            Add(emotions, "😮  Удивление", "😮"); Add(emotions, "😠  Злость", "😠");
            Add(emotions, "❤️  Сердце", "❤️"); Add(emotions, "👍  Нравится", "👍");
        }
        private ToolStripDropDownButton Group(string title)
        {
            ToolStripDropDownButton group = new ToolStripDropDownButton(title); Items.Add(group); return group;
        }
        private void Add(ToolStripDropDownButton group, string title, string symbol)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(title);
            item.Click += delegate { Insert(editor, symbol); }; group.DropDownItems.Add(item);
        }
        internal static void Insert(RichTextBox editor, string symbol)
        {
            if (editor.IsDisposed || editor.ReadOnly) return;
            editor.SelectedText = symbol; editor.Focus(); editor.ScrollToCaret();
        }
        internal static void WrapQuotes(RichTextBox editor)
        {
            if (editor.IsDisposed || editor.ReadOnly) return;
            int start = editor.SelectionStart, length = editor.SelectionLength;
            editor.SelectedText = "«" + editor.SelectedText + "»";
            editor.Select(start + 1, length); editor.Focus(); editor.ScrollToCaret();
        }
    }
}
