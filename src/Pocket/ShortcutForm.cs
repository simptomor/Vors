using System;
using System.Drawing;
using System.Windows.Forms;

namespace SmartPocket
{
    internal sealed class ShortcutForm : PocketForm
    {
        internal Keys Shortcut;
        internal ShortcutForm(Keys current)
        {
            Shortcut = current;
            Text = "Хоткей экспресс-редактора"; ClientSize = new Size(480, 230);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; Font = new Font("Segoe UI", 11); BackColor = Theme.Background;
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            Label instruction = new Label { Text = "Нажмите поле и новое сочетание клавиш", Location = new Point(20, 18), Size = new Size(440, 28) };
            TextBox capture = new TextBox { ReadOnly = true, ShortcutsEnabled = false, Text = ModeSettingsForm.HotkeyText(current), Location = new Point(20, 57), Size = new Size(440, 32), AccessibleName = "Новое сочетание клавиш" };
            Label hint = new Label { Text = "F1–F12 или Ctrl/Alt + буква или цифра.\nМожно добавить Shift.", Location = new Point(20, 103), Size = new Size(440, 54), ForeColor = Theme.Muted };
            capture.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                e.SuppressKeyPress = true; e.Handled = true;
                if (ModeSettingsForm.ValidHotkey(e.KeyData) && e.KeyData != (Keys.Alt | Keys.F4))
                {
                    Shortcut = e.KeyData; capture.Text = ModeSettingsForm.HotkeyText(Shortcut);
                    hint.Text = "Нажмите «Сохранить», чтобы применить сочетание.";
                }
            };
            Button save = new Button { Text = "Сохранить", DialogResult = DialogResult.OK, Location = new Point(200, 178), Size = new Size(126, 34) };
            Button cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Location = new Point(338, 178), Size = new Size(122, 34) };
            Controls.AddRange(new Control[] { instruction, capture, hint, save, cancel }); CancelButton = cancel;
            Shown += delegate { capture.Focus(); };
        }
    }
}
