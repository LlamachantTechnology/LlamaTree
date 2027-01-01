namespace BookingSample;

/// <summary>
/// The booking window. Every control has a name, which is the id UI Automation finds it by (its AutomationId), and
/// none of them is renamed: BookingWindow, BookingLayout, BookingStartLabel, BookingStart, BookingEndLabel,
/// BookingEnd, BookingSubmit, BookingResult, BookingCount, BookingList, BookingReload.
/// </summary>
internal sealed class BookingForm : Form
{
    private readonly BookingStore store;
    private readonly TextBox start = new() { Name = "BookingStart", AccessibleName = "Start (UTC)", Width = 220, PlaceholderText = "2030-01-15T10:00:00Z" };
    private readonly TextBox end = new() { Name = "BookingEnd", AccessibleName = "End (UTC)", Width = 220, PlaceholderText = "2030-01-15T11:00:00Z" };
    private readonly Button submit = new() { Name = "BookingSubmit", Text = "Book", AutoSize = true };
    // Let the accessible name follow the visible label text, including after a reload.
    private readonly Label result = new() { Name = "BookingResult", AutoSize = true };
    private readonly Label count = new() { Name = "BookingCount", AutoSize = true };
    private readonly ListBox list = new() { Name = "BookingList", AccessibleName = "Existing bookings", Width = 360, Height = 160 };
    private readonly Button reload = new() { Name = "BookingReload", Text = "Reload", AutoSize = true };

    public BookingForm(BookingStore store)
    {
        this.store = store;
        Name = "BookingWindow";
        Text = "Bookings";
        ClientSize = new Size(420, 400);

        var layout = new TableLayoutPanel { Name = "BookingLayout", Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Padding = new Padding(12) };
        layout.Controls.Add(new Label { Name = "BookingStartLabel", Text = "Start (UTC)", AutoSize = true }, 0, 0);
        layout.Controls.Add(start, 1, 0);
        layout.Controls.Add(new Label { Name = "BookingEndLabel", Text = "End (UTC)", AutoSize = true }, 0, 1);
        layout.Controls.Add(end, 1, 1);
        layout.Controls.Add(submit, 1, 2);
        layout.Controls.Add(result, 0, 3);
        layout.SetColumnSpan(result, 2);
        layout.Controls.Add(count, 0, 4);
        layout.SetColumnSpan(count, 2);
        layout.Controls.Add(list, 0, 5);
        layout.SetColumnSpan(list, 2);
        layout.Controls.Add(reload, 0, 6);
        Controls.Add(layout);
        AcceptButton = submit;

        submit.Click += (_, _) => Book();
        reload.Click += (_, _) => Reload();
        Reload();
    }

    /// <summary>Asks for the booking written in the two fields, says what came of it, and reads the bookings again.</summary>
    private void Book()
    {
        result.Text = Times.TryRead(start.Text.Trim(), out var from) && Times.TryRead(end.Text.Trim(), out var to)
            ? store.Add(from, to).Message
            : Times.Needed;
        Reload();
    }

    /// <summary>The list and the number are what the store has now, read again: never what this window remembers.</summary>
    private void Reload()
    {
        var all = store.All();
        count.Text = all.Count == 1 ? "1 booking" : all.Count + " bookings";
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var b in all) list.Items.Add(Times.Text(b.Start) + " to " + Times.Text(b.End));
        list.EndUpdate();
    }
}
