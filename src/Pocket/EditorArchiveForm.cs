using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SmartPocket
{
    internal sealed class EditorArchiveForm : PocketForm
    {
        private readonly ListBox entries;

        private sealed class ArchiveRow
        {
            public readonly PocketEntry Entry;
            public ArchiveRow(PocketEntry entry) { Entry = entry; }

            public override string ToString()
            {
                return (Entry.IsImage ? "Картинка" : "Текст") + " · " + Entry.Time.ToString("dd.MM.yyyy HH:mm:ss");
            }
        }

        internal PocketEntry SelectedEntry
        {
            get
            {
                var row = entries.SelectedItem as ArchiveRow;
                return row == null ? null : row.Entry;
            }
        }

        internal EditorArchiveForm(IEnumerable<PocketEntry> archive)
        {
            Text = "Архив экспресс-редактора";
            ClientSize = new Size(420, 388);
            MinimumSize = new Size(360, 280);
            Font = new Font("Segoe UI", 10);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 2 };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            entries = new ListBox { Dock = DockStyle.Fill, AccessibleName = "Записи архива", IntegralHeight = false };
            foreach (var entry in archive) entries.Items.Add(new ArchiveRow(entry));
            layout.Controls.Add(entries, 0, 0);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var open = new Button { Text = "Открыть", DialogResult = DialogResult.OK, Width = 104, Height = 32 };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Width = 104, Height = 32 };
            actions.Controls.Add(open);
            actions.Controls.Add(cancel);
            layout.Controls.Add(actions, 0, 1);
            Controls.Add(layout);

            open.Enabled = entries.Items.Count > 0;
            if (open.Enabled) entries.SelectedIndex = 0;
            entries.SelectedIndexChanged += (sender, e) => open.Enabled = entries.SelectedIndex >= 0;
            entries.DoubleClick += (sender, e) => open.PerformClick();
            AcceptButton = open;
            CancelButton = cancel;
        }
    }
}
