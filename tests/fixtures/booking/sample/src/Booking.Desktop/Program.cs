using System.Reflection;
using System.Text;

namespace BookingSample;

// The booking window: the same bookings as the service given the same folder, by the same rules.
//
//   --store FOLDER     where bookings.json is kept (needed)
//   --seed NAME        puts the seed's booking in a store that has none yet (one-booking-0900-1200-utc)
//   --now TIME         the time it is, which never moves (2030-01-01T00:00:00Z when not given)
//   --describe FILE    shows no window: writes a line for each control (its name, its kind and the id UI Automation
//                      finds it by, with tabs between) to FILE, and ends. FILE is a new file in the store's folder,
//                      never one that is there already: anything else ends the program with 2
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? Value(string name)
        {
            var at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        if (Value("--store") is not { } folder) return 2;
        var now = SampleClock.Default;
        if (Value("--now") is { } given && !Times.TryRead(given, out now)) return 2;
        var describe = Value("--describe");
        if (describe != null && OwnFiles.Refusal(folder, describe) != null) return 2;
        var store = new BookingStore(Path.GetFullPath(folder), now);
        try
        {
            if (Value("--seed") is { } seed) store.Seed(seed);
        }
        catch (ArgumentException)
        {
            return 2;
        }

        ApplicationConfiguration.Initialize();
        using var form = new BookingForm(store);
        if (describe != null)
            try
            {
                OwnFiles.WriteNew(describe, Describe(form));
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 2;
            }
        Application.Run(form);
        return 0;
    }

    private static string Describe(Control top)
    {
        var lines = new StringBuilder();
        void Add(Control control)
        {
            lines.Append(control.Name).Append('\t').Append(control.GetType().Name).Append('\t').Append(AutomationId(control)).Append('\n');
            foreach (Control child in control.Controls) Add(child);
        }
        Add(top);
        return lines.ToString();
    }

    /// <summary>The id Windows Forms gives UI Automation for a control; "?" where this version of it keeps that somewhere else.</summary>
    private static string AutomationId(Control control)
    {
        var accessible = control.AccessibilityObject;
        for (var type = accessible.GetType(); type != null; type = type.BaseType)
            if (type.GetProperty("AutomationId", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } id)
                return id.GetValue(accessible) as string ?? "";
        return "?";
    }
}
