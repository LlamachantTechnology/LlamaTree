namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Which files a comment gets nothing changed in by itself, by the file's path alone: what the sorting of feedback
/// asks, and the one place it asks. It keeps no list: both classes are <see cref="PullRequestProtected"/>'s, the
/// same that the code which takes a candidate for a pull request's head goes by, so that what is proposed here and
/// what is taken there cannot come apart. What the person named for the project beside it
/// (<see cref="ProjectProtected"/>) is handed on to the same two questions, and nothing is asked of it here.
/// </summary>
internal static class PrFeedbackProtected
{
    /// <summary>
    /// <see cref="PullRequestProtected.Ci"/>: what runs in CI, who owns what, and what tells git how to treat files.
    /// A change to one is refused when a candidate is taken, whatever was granted, so nothing is ever proposed on one.
    /// </summary>
    public const string Ci = "ci";
    /// <summary>
    /// <see cref="PullRequestProtected.Build"/>: what a build and its dependencies are read from, a build's scripts
    /// among them. A task may have to change one; a comment gets that proposed only where the person's scope names
    /// that very file.
    /// </summary>
    public const string Build = "build";

    /// <summary>The class of <paramref name="path"/>: <see cref="Ci"/>, <see cref="Build"/>, or null when it is in neither.</summary>
    public static string? ClassOf(string path, ProjectProtected? project = null) => PullRequestProtected.Ci(path, project) ? Ci : PullRequestProtected.Build(path, project) ? Build : null;

    /// <summary>Whether nothing is ever proposed on <paramref name="path"/>, whatever the scope names.</summary>
    public static bool Never(string path, ProjectProtected? project = null) => PullRequestProtected.Ci(path, project);

    /// <summary>Whether <paramref name="path"/> is of the class that is proposed on only where the scope names the very file.</summary>
    public static bool NamedOnly(string path, ProjectProtected? project = null) => PullRequestProtected.Build(path, project);
}
