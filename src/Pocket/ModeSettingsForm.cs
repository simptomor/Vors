using System;
using System.Drawing;
using System.Windows.Forms;

namespace SmartPocket
{
    internal sealed class ModeSettingsForm : PocketForm
    {
        internal readonly Settings Draft;
        private readonly int mode;
        private readonly CheckBox enabled;
        private NumericUpDown amount;
        private ComboBox destination;
        internal ModeSettingsForm(Settings settings, int mode, string title)
        {
            if (mode < 1 || mode > 3) throw new ArgumentOutOfRangeException("mode");
            Draft = settings.Copy(); this.mode = mode;
            Text = title + " — настройки"; Font = new Font("Segoe UI", 10);
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(490, 350); FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent; MaximizeBox = MinimizeBox = false;
            BackColor = Theme.Background;
            Label heading = Label(title, 20, 16, 450, 30); heading.Font = new Font(Font, FontStyle.Bold);
            enabled = new CheckBox { Text = "Включить этот режим", Checked = mode == 1 ? Draft.FileToImage : mode == 2 ? Draft.ImageToFile : Draft.SmartText, Location = new Point(20, 55), AutoSize = true };
            Controls.Add(enabled);
            if (mode == 1)
            {
                Label("Максимальный размер исходного файла, МБ", 20, 102, 450, 25);
                amount = Number(Draft.MaxImageFileMb, 1, 128, 20, 133);
                Label("Один скопированный файл станет изображением для вставки.\nОригинал сохраняется. Вставка — Ctrl+V.\nPNG, JPEG, BMP, GIF, TIFF, ICO и кодеки Windows.", 20, 184, 450, 90);
            }
            else if (mode == 2)
            {
                Label("Автоматически сохранять картинки в программу", 20, 102, 450, 25);
                destination = new ComboBox { Location = new Point(20, 134), Size = new Size(450, 28), DropDownStyle = ComboBoxStyle.DropDownList };
                destination.Items.Add(new Folder("Не отправлять автоматически", ""));
                try { foreach (string path in ProgramImages.List(ProgramImages.Root)) destination.Items.Add(new Folder(System.IO.Path.GetFileName(path), path)); } catch { }
                int selected = 0;
                for (int i = 1; i < destination.Items.Count; i++) if (((Folder)destination.Items[i]).Path == Draft.ImageDestination) selected = i;
                if (selected == 0 && !String.IsNullOrEmpty(Draft.ImageDestination)) { destination.Items.Add(new Folder(Draft.ImageDestination, Draft.ImageDestination)); selected = destination.Items.Count - 1; }
                destination.SelectedIndex = selected; Controls.Add(destination);
                Label("Картинка из буфера будет доступна как PNG-файл.\nВставка в папку — Ctrl+V. В выбранной программе\nхранятся 5 последних картинок.", 20, 184, 450, 90);
            }
            else if (mode == 3)
            {
                Label("Задержка между символами, мс", 20, 102, 450, 25);
                amount = Number(Draft.TypingIntervalMs, 5, 200, 20, 133);
                Label("Ctrl+V или Shift+Insert печатает текст из буфера.\nМеньше задержка — быстрее набор.\nEsc останавливает набор.", 20, 184, 450, 90);
            }
            Button save = new Button { Text = "Сохранить", Location = new Point(230, 302), Size = new Size(120, 32) };
            Button cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Location = new Point(360, 302), Size = new Size(110, 32) };
            save.Click += delegate { Commit(); DialogResult = DialogResult.OK; Close(); };
            Controls.Add(save); Controls.Add(cancel); CancelButton = cancel;
        }
        internal static bool ValidHotkey(Keys key)
        {
            Keys code = key & Keys.KeyCode, mods = key & Keys.Modifiers;
            if (code >= Keys.F1 && code <= Keys.F12) return true;
            if ((mods & (Keys.Control | Keys.Alt)) == 0) return false;
            if (!(code >= Keys.A && code <= Keys.Z || code >= Keys.D0 && code <= Keys.D9)) return false;
            // Keep the application's paste/copy/undo and window-management shortcuts available.
            if (mods == Keys.Control && (code == Keys.V || code == Keys.C || code == Keys.X || code == Keys.Z || code == Keys.A || code == Keys.S)) return false;
            return true;
        }
        internal static string HotkeyText(Keys keys) { return new KeysConverter().ConvertToString(keys); }
        private void Commit()
        {
            if (mode == 1) { Draft.FileToImage = enabled.Checked; Draft.MaxImageFileMb = (int)amount.Value; }
            if (mode == 2) { Draft.ImageToFile = enabled.Checked; Draft.ImageDestination = ((Folder)destination.SelectedItem).Path; }
            if (mode == 3) { Draft.SmartText = enabled.Checked; Draft.TypingIntervalMs = (int)amount.Value; }
        }
        private Label Label(string text, int x, int y, int width, int height) { Label label = new Label { Text = text, Location = new Point(x, y), Size = new Size(width, height), UseMnemonic = false }; Controls.Add(label); return label; }
        private NumericUpDown Number(int value, int min, int max, int x, int y) { NumericUpDown number = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), Location = new Point(x, y), Size = new Size(125, 28) }; Controls.Add(number); return number; }
        private sealed class Folder { internal readonly string Path; private readonly string name; internal Folder(string name, string path) { this.name = name; Path = path; } public override string ToString() { return name; } }
    }
}
