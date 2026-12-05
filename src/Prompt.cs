using System;
using System.Drawing;
using System.Windows.Forms;

namespace GlobalToneFX;

/// <summary>WinForms 没有内置的输入框，这里补一个（保存自定义预设时用）。</summary>
public static class Prompt
{
    public static string Show(string text, string caption, string defaultValue)
    {
        using var form = new Form
        {
            Text = caption,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(460, 150),
            Font = new Font("Microsoft YaHei UI", 11F),
        };

        var lbl = new Label { Text = text, AutoSize = true, Location = new Point(18, 18), MaximumSize = new Size(424, 0) };
        var tb = new TextBox { Text = defaultValue ?? "", Location = new Point(18, 56), Width = 424 };
        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Location = new Point(258, 100), Size = new Size(88, 32) };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(354, 100), Size = new Size(88, 32) };

        form.Controls.Add(lbl);
        form.Controls.Add(tb);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        tb.SelectAll();
        return form.ShowDialog() == DialogResult.OK ? tb.Text : null;
    }
}
