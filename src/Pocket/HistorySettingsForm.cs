using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
namespace SmartPocket
{
    internal sealed class HistorySettingsForm : PocketForm
    {
        internal readonly Settings Draft;
        internal HistorySettingsForm(Settings settings)
        {
            Draft = settings.Copy();
            Text = "История буфера — папка и лимит";
            Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(580, 290); FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            Controls.Add(new Label { Text = "Папка сохранения текста и фото", Location = new Point(20, 18), AutoSize = true });
            TextBox folder = new TextBox { Text = settings.HistoryFolder, Location = new Point(20, 50), Size = new Size(420, 28) };
            Controls.Add(folder);
            Button browse = new Button { Text = "Выбрать…", Location = new Point(450, 48), Size = new Size(110, 32) };
            browse.Click += delegate { using (FolderBrowserDialog picker = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "Папка истории буфера" }) { if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath; } };
            Controls.Add(browse);
            Controls.Add(new Label { Text = "Всего записей во вкладках и архиве", Location = new Point(20, 100), AutoSize = true });
            NumericUpDown limit = new NumericUpDown { Minimum = 1, Maximum = PocketHistory.TotalLimit,
                Value = Math.Max(1, Math.Min(PocketHistory.TotalLimit, settings.HistoryCapacity)), Location = new Point(440, 97), Size = new Size(120, 28) };
            Controls.Add(limit);
            Controls.Add(new Label { Text = "До 5 рабочих вкладок. В архиве до 30 записей на один месяц.\nПросроченные записи и записи сверх лимита удаляются.\nТекст хранится в TXT, картинки — в PNG. При смене папки\nистория копируется в новую, файлы в прежней папке остаются.", Location = new Point(20, 143), Size = new Size(545, 85) });
            Button save = new Button { Text = "Сохранить", Location = new Point(310, 240), Size = new Size(120, 32) };
            save.Click += delegate {
                try {
                    if (String.IsNullOrWhiteSpace(folder.Text)) throw new IOException("Выберите папку.");
                    string path = Path.GetFullPath(folder.Text.Trim()); Directory.CreateDirectory(path);
                    string probe = Path.Combine(path, ".pocket-write-" + Guid.NewGuid().ToString("N"));
                    using (FileStream stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { stream.WriteByte(0); }
                    Draft.HistoryDirectory = path; Draft.HistoryCapacity = (int)limit.Value;
                    DialogResult = DialogResult.OK; Close();
                } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Папка недоступна", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            Button cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Location = new Point(440, 240), Size = new Size(120, 32) };
            Controls.Add(save); Controls.Add(cancel); CancelButton = cancel;
        }
    }
}
