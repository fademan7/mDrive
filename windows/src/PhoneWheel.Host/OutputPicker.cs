namespace PhoneWheel.Host;

internal static class OutputPicker
{
    internal static string? Choose()
    {
        Application.EnableVisualStyles();
        using var dialog = new Form {
            Text = "mDrive · Choose driving mode", ClientSize = new Size(475, 275),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.Dpi,
            BackColor = Color.FromArgb(20, 28, 34), ForeColor = Color.White, Font = new Font("Segoe UI", 10)
        };
        dialog.Controls.Add(new Label { Text = "Driving mode", Bounds = new(22, 16, 410, 38), Font = new Font(dialog.Font.FontFamily, 18, FontStyle.Bold) });
        string? selected = null;
        Button Choice(string title, int top, string mode)
        {
            var button = new Button { Text = title, TextAlign = ContentAlignment.MiddleLeft, Padding = new(12, 0, 0, 0),
                Bounds = new(22, top, 430, 65), BackColor = Color.FromArgb(39, 57, 65), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = Color.FromArgb(87, 141, 143);
            button.Click += (_, _) => {
                if (mode == "wheel" && !File.Exists(VJoyWheel.LibraryPath)) {
                    MessageBox.Show(dialog, "Install the signed x64 vJoy 2.2.2 driver in its default location. In Configure vJoy, enable Device 1 with X/Y/Z/Rx/Ry and 16 buttons.", "Wheel setup");
                    return;
                }
                selected = mode;
                dialog.Close();
            };
            dialog.Controls.Add(button);
            return button;
        }
        dialog.AcceptButton = Choice("Xbox controller\nGamepad controls and vibration", 64, "vigem");
        Choice("Wheel · Experimental\nIndependent steering and pedal axes via vJoy", 140, "wheel");
        var setup = new LinkLabel { Text = "Get the signed vJoy driver", Bounds = new(23, 226, 370, 30), LinkColor = Color.Turquoise };
        setup.LinkClicked += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0") { UseShellExecute = true });
        dialog.Controls.Add(setup);
        dialog.ShowDialog();
        return selected;
    }
}
