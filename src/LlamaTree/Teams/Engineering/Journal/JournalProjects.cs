namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>Shape only, for the tests of the sixth review.</summary>
internal sealed record ProjectAnswer(string? Key, string? Code = null, string? Why = null, string? Was = null, string? Now = null)
{
    public bool Ok => Code == null;
}

/// <summary>Shape only, for the tests of the sixth review: nothing is remembered yet, and a checkout has whatever journal its files give.</summary>
internal sealed class JournalProjects(string dataFolder, JournalSeal? seal = null, TimeProvider? time = null, JournalFiles? files = null)
{
    public string Path => System.IO.Path.Combine(dataFolder, "engineering-journal-projects.json");

    public ProjectAnswer For(string repository, string mainCheckout)
    {
        _ = (seal, time, files);
        return EngineeringJournal.TryProjectKey(repository, mainCheckout, out var key, out var why) ? new ProjectAnswer(key) : new ProjectAnswer(null, JournalCode.Unavailable, why);
    }

    public ProjectAnswer Say(string mainCheckout, bool carryOver, JournalPerson by) => new(null, JournalCode.Invalid, "Not answered yet.");
}
