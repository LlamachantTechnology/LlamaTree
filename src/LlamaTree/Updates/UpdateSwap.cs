using LlamaTree.Terminal;

namespace LlamaTree.Updates;

/// <summary>
/// The swap that ends an update on macOS (LlamaTree.app) and of a Linux copy unpacked from the .tar.gz (its folder):
/// the new copy, put in a folder beside the app while it was still open, takes the app's place once it has closed. The
/// copy that was there is only deleted once the new one is in its place (see <see cref="Commands"/>), and one left
/// aside by a swap that was cut short moves itself back when it's opened (see <see cref="MoveBack"/>).
/// </summary>
internal static class UpdateSwap
{
    /// <summary>The start of the name of the folder, beside the app, an update is copied into.</summary>
    internal const string StagingPrefix = ".llamatree-update-";

    /// <summary>The folder in that one the app that was there is moved to, under its own name, while the new one takes its place.</summary>
    internal const string Kept = "previous";

    /// <summary>
    /// What the swap says of itself, beside the app's logs (llamatree-update.log), written as they are: it runs after
    /// the app has closed, so there's no one to tell.
    /// </summary>
    internal static AppLog Log => new(AppLog.DefaultFolder, "update");

    /// <summary>
    /// The swap, in POSIX sh: waits for the app to exit (<paramref name="running"/>, a command that succeeds while it
    /// hasn't; at most <paramref name="tries"/> fifths of a second: two minutes), moves <paramref name="app"/> aside
    /// into <paramref name="staging"/>, moves the copy there (<paramref name="newName"/>) into its place, and starts the
    /// app with <paramref name="launch"/> (a command, given where it is as "$app"). What it never does is delete the
    /// only copy:
    /// <list type="bullet">
    /// <item>still running when the wait is up: nothing is swapped;</item>
    /// <item>the new copy in place: the folder, with the old copy in it, is deleted, and only then;</item>
    /// <item>the new copy can't go in: the old one is moved back, and only the unused new copy is deleted;</item>
    /// <item>the old one can't be moved back either: it stays in the folder, <paramref name="log"/> says where, and it's
    /// started from there (see <see cref="MoveBack"/>).</item>
    /// </list>
    /// Something else turning up where the app was, between the two moves, counts as a move that failed: mv would put
    /// the copy inside it and call that a success. It's looked for before each move, and after it by identity: the
    /// folder at the app's place must be the one that was moved (the same device and inode, which a rename keeps; a
    /// folder whose identity can't be read counts as not the one, and is never moved). Not by name: a
    /// Linux install holds a LlamaTree program of its own, named as its folder is. An old copy that went inside what
    /// turned up is taken back out to where the log says it is; if it can't be, the log says where it is instead.
    /// <para>
    /// A hang-up or a request to end is ignored during the swap, so only a kill or the power going can stop it between
    /// the two moves; that leaves the old copy in the folder, as the last case does, and the log already says where:
    /// it's written before the first move.
    /// </para>
    /// </summary>
    internal static string Commands(string app, string staging, string newName, string log, string running, string launch, int tries = 600)
    {
        var q = CommandLineResolver.ShellQuote;
        return $$"""
            app={{q(app)}}
            staging={{q(staging)}}
            log={{q(log)}}
            new="$staging"/{{q(newName)}}
            kept="$staging/{{Kept}}"
            old="$kept"/{{q(Path.GetFileName(app))}}
            say() { { printf '%s update %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$1" >> "$log"; } 2>/dev/null; }
            running() { {{running}}; }
            vacant() { [ ! -e "$app" ] && [ ! -L "$app" ]; }
            inode() { stat -c '%d:%i' "$1" 2>/dev/null || stat -f '%d:%i' "$1" 2>/dev/null; }
            is() { n=$(inode "$1"); [ -n "$n" ] && [ "$n" = "$2" ]; }
            was=
            unused() { rm -rf "$new"; rmdir "$kept" "$staging" 2>/dev/null; }
            i=0
            while running && [ $i -lt {{tries}} ]; do sleep 0.2; i=$((i+1)); done
            trap '' HUP INT TERM
            if running; then
                say "WARN LlamaTree was still running, so the update wasn't installed."
                unused
            else
                say "INFO Installing the update: $app is moved to $old while the new one takes its place. If nothing follows this, the update was cut short and LlamaTree is at $old: move it back to $app, or open it there and it moves itself back."
                if ! { mkdir -p "$kept" && mv "$app" "$old"; }; then
                    say "WARN $app couldn't be moved aside, so the update wasn't installed."
                    unused
                elif vacant && was=$(inode "$new") && [ -n "$was" ] && mv "$new" "$app" && is "$app" "$was"; then
                    rm -rf "$staging"
                    say "INFO The update is installed."
                elif vacant && was=$(inode "$old") && [ -n "$was" ] && mv "$old" "$app" && is "$app" "$was"; then
                    say "WARN The update couldn't be put in place, so the LlamaTree that was there was put back."
                    unused
                else
                    vacant || say "WARN Something else turned up at $app during the update, so the swap was stopped."
                    # Put inside what turned up there: taken back out to where the log says it is, if it can be.
                    inside="$app"/{{q(Path.GetFileName(app))}}
                    if [ ! -e "$old" ] && is "$inside" "$was" && ! mv "$inside" "$old"; then
                        say "ERROR The update couldn't be put in place, and the LlamaTree that was there went inside what turned up at $app. It is at $inside: move it back to $app yourself, once what's there has been moved away."
                        old=$inside
                    else
                        say "ERROR The update couldn't be put in place, and the LlamaTree that was there couldn't be put back. It is kept at $old: move it back to $app, or open it where it is and it moves itself back."
                    fi
                    app=$old
                fi
            fi
            trap - HUP INT TERM
            {{launch}}
            """.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Where an app kept aside by a swap belongs: for &lt;folder&gt;/.llamatree-update-…/previous/&lt;name&gt;,
    /// &lt;folder&gt;/&lt;name&gt;. Null for an app anywhere else.
    /// </summary>
    internal static string? HomeOf(string app)
    {
        app = Path.TrimEndingDirectorySeparator(app);
        var kept = Path.GetDirectoryName(app);
        var staging = Path.GetDirectoryName(kept);
        var folder = Path.GetDirectoryName(staging);
        if (folder == null || Path.GetFileName(kept) != Kept || !Path.GetFileName(staging)!.StartsWith(StagingPrefix, StringComparison.Ordinal)) return null;
        return Path.Combine(folder, Path.GetFileName(app));
    }

    /// <summary>
    /// At the app's start: when this copy (<paramref name="app"/>) is one a swap moved aside and never got back to (the
    /// swap was killed between its two moves, or couldn't move it back) and nothing is where it belongs, moves it back
    /// there, and deletes what's left of the update. Where it now is, to be started from there; null when it wasn't
    /// moved, having said why in <paramref name="log"/> if it should have been, and it runs where it is.
    /// </summary>
    internal static string? MoveBack(string app, AppLog log)
    {
        app = Path.TrimEndingDirectorySeparator(app);
        if (HomeOf(app) is not { } home || Directory.Exists(home) || File.Exists(home)) return null;
        try { Directory.Move(app, home); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write("ERROR", $"An update was cut short, and LlamaTree couldn't be moved back from {app} to {home}: {AppLog.Describe(ex)}");
            return null;
        }
        log.Write("WARN", $"An update was cut short: LlamaTree was moved back from {app} to {home}.");
        // What's left of the update: the folder it was kept in, which must be empty by now, and then the copy that never went in.
        var kept = Path.GetDirectoryName(app)!;
        try
        {
            Directory.Delete(kept);
            Directory.Delete(Path.GetDirectoryName(kept)!, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return home;
    }
}
