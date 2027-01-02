using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Desktop;

// The installed probe uses a real, disposable WinForms target in a separate process.
// No files, timers, accounts or communication back to the client.
internal static class ProbeWindow
{
    public static int Run(string desktop)
    {
        if (!AppPrivateDesktop.On(desktop)) return 2;
        using var form = new Form { Name = "Controls", Text = "Control check", ClientSize = new Size(360, 270) };
        var field = new TextBox { Name = "Field", Dock = DockStyle.Top };
        var items = new ListBox { Name = "Options", Dock = DockStyle.Top };
        items.Items.AddRange(["first", "second"]);
        var button = new Button { Name = "Confirm", Text = "Confirm", Dock = DockStyle.Top };
        var result = new TextBox { Name = "Result", ReadOnly = true, Dock = DockStyle.Top };
        button.Click += (_, _) => result.Text = field.Text + "-" + items.SelectedItem;
        form.Controls.AddRange([result, button, items, field]);
        Application.Run(form);
        return 0;
    }
}
