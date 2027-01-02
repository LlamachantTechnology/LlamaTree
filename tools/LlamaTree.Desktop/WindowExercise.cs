using System.Diagnostics;
using System.Windows.Automation;
using LlamaTree.Teams.Engineering.ApplicationTests;
using Condition = System.Windows.Automation.Condition;

namespace LlamaTree.Desktop;

internal sealed class WindowExercise : IDisposable
{
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly OwnedWindow owned;
    private readonly TimeSpan limit;
    private TimeSpan deadline;

    public WindowExercise(DesktopTarget target, int seconds)
    {
        deadline = limit = TimeSpan.FromSeconds(seconds);
        owned = new OwnedWindow(target, () => elapsed.Elapsed >= limit);
    }

    private void Guard(AutomationElement? element = null)
    {
        if (elapsed.Elapsed >= deadline || elapsed.Elapsed >= limit) throw new DesktopStop("timeout");
        owned.Check(element);
    }

    private static bool Visible(AutomationElement e) => !e.Current.IsOffscreen && !e.Current.BoundingRectangle.IsEmpty &&
        e.Current.BoundingRectangle.Width > 0 && e.Current.BoundingRectangle.Height > 0;

    private AutomationElement? Find(AutomationElement parent, Condition query, bool required)
    {
        while (true)
        {
            Guard(parent);
            var matches = parent.FindAll(TreeScope.Descendants, query);
            if (matches.Count > 1) throw new DesktopStop("ambiguous");
            if (matches.Count == 1)
            {
                var element = matches[0];
                Guard(element);
                if (element.Current.IsPassword) throw new DesktopStop("unsupported");
                if (!required || Visible(element)) return element;
            }
            else if (!required) return null;
            // Bounded polling for exposure, never a guessed delay before taking an action.
            Task.Delay(40).GetAwaiter().GetResult();
        }
    }

    private AutomationElement? ById(string id, bool required) =>
        Find(owned.Root, new PropertyCondition(AutomationElement.AutomationIdProperty, id), required);

    private T Pattern<T>(AutomationElement e, AutomationPattern pattern) where T : class
    {
        Guard(e);
        if (!Visible(e) || !e.Current.IsEnabled || e.Current.IsPassword ||
            !e.TryGetCurrentPattern(pattern, out var value) || value is not T result) throw new DesktopStop("unsupported");
        Guard(e);
        return result;
    }

    private string Value(string id)
    {
        var e = ById(id, true)!;
        if (e.Current.ControlType == ControlType.Text && owned.StaticCaption(e) is { } caption) return caption;
        if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return ((ValuePattern)value).Current.Value;
        if (e.Current.ControlType == ControlType.Text) return e.Current.Name;
        throw new DesktopStop("unsupported");
    }

    private void Set(string id, string text)
    {
        var e = ById(id, true)!;
        var field = Pattern<ValuePattern>(e, ValuePattern.Pattern);
        if (field.Current.IsReadOnly) throw new DesktopStop("unsupported");
        Guard(e);
        field.SetValue(text);
        Guard(e);
        if (field.Current.Value != text) throw new DesktopStop("unsupported");
    }

    private void Select(string id, string item)
    {
        var list = ById(id, true)!;
        var selection = Pattern<SelectionPattern>(list, SelectionPattern.Pattern);
        var row = Find(list, new PropertyCondition(AutomationElement.NameProperty, item), true)!;
        var choice = Pattern<SelectionItemPattern>(row, SelectionItemPattern.Pattern);
        if (!Automation.Compare(choice.Current.SelectionContainer, list)) throw new DesktopStop("unsupported");
        Guard(row);
        choice.Select();
        Guard(row);
        if (!choice.Current.IsSelected || !selection.Current.GetSelection().Any(e => Automation.Compare(row, e)))
            throw new DesktopStop("unsupported");
    }

    private void Invoke(string id)
    {
        var e = ById(id, true)!;
        Pattern<InvokePattern>(e, InvokePattern.Pattern).Invoke();
        Guard();
    }

    public void CheckPatterns()
    {
        Set("Field", "local");
        Select("Options", "second");
        Invoke("Confirm");
        while (Value("Result") != "local-second") Guard();
        Guard();
    }

    public DesktopReading[] Run(DesktopStep[] steps)
    {
        var reads = new List<DesktopReading>();
        foreach (var step in steps)
        {
            var args = step.Arguments;
            string Given(string key) => args.GetProperty(key).GetString()!;
            deadline = args.TryGetProperty("timeoutSeconds", out var seconds)
                ? elapsed.Elapsed + TimeSpan.FromSeconds(seconds.GetDouble()) : limit;
            Guard();
            switch (step.Action)
            {
                case "setValue": Set(Given("automationId"), Given("value")); break;
                case "invoke": Invoke(Given("automationId")); break;
                case "select": Select(Given("automationId"), Given("item")); break;
                // The booking view reopens its store on Reload. Never relaunch or rebind the process.
                case "reopen": Invoke("BookingReload"); break;
                case "observe": break;
                default: throw new DesktopStop("unsupported");
            }

            foreach (var key in step.Reads)
            {
                var id = key[(key.IndexOf('.') + 1)..];
                if (key.StartsWith("value.", StringComparison.Ordinal))
                {
                    var text = Value(id);
                    if (text.Length > 1000) throw new DesktopStop("unsupported");
                    reads.Add(new(step.Id, key, text, null));
                }
                else
                {
                    var element = ById(id, false);
                    reads.Add(new(step.Id, key, null, element != null && Visible(element)));
                }
                Guard();
            }
            Guard();
        }
        return [.. reads];
    }

    public void Dispose() => owned.Dispose();
}
