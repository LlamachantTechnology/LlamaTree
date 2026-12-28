using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Turns at what a set of checks can't share: a database, a port, a folder outside the copy. The person names each
/// such thing (<see cref="CheckProfile.Resources"/>); a go at the checks holds every one it names for as long as it
/// runs, and another go that names one of them waits, whichever run it is for, and whichever LlamaTree on this machine
/// started it. Goes that name nothing in common don't wait for each other.
/// </summary>
/// <remarks>
/// Within this process the turn is a queue; between processes it is a file each holds open, alone. Several are always
/// taken in the same order, so two goes can't each hold what the other waits for. Waiting can be cancelled, and what
/// is held is let go however the go ends.
/// </remarks>
internal static class CheckLeases
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Turns = new(StringComparer.Ordinal);

    /// <summary>A resource's name as it is compared: whatever its capitals or the spaces round it.</summary>
    public static string KeyOf(string name) => name.Trim().ToLowerInvariant();

    /// <summary>The file that is held open for a resource, alone, by whichever process has it.</summary>
    internal static string FileOf(string key) =>
        Path.Combine(Path.GetTempPath(), "llamatree-leases", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".lock");

    private sealed class Lease : IDisposable
    {
        public readonly List<(SemaphoreSlim Turn, FileStream? File)> Held = [];
        private int let;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref let, 1) != 0) return;
            for (var i = Held.Count - 1; i >= 0; i--)
            {
                try { Held[i].File?.Dispose(); } catch (IOException) { }
                Held[i].Turn.Release();
            }
        }
    }

    /// <summary>
    /// Waits for every one of <paramref name="resources"/> and holds them until what is returned is disposed.
    /// <paramref name="waiting"/> is told once, with the resource's name, when one isn't free at once. Throws
    /// <see cref="OperationCanceledException"/> when cancelled, holding nothing.
    /// </summary>
    public static async Task<IDisposable> AcquireAsync(IEnumerable<string> resources, CancellationToken ct, Action<string>? waiting = null)
    {
        var lease = new Lease();
        try
        {
            foreach (var key in resources.Select(KeyOf).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
            {
                var turn = Turns.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
                var told = false;
                if (!turn.Wait(0, CancellationToken.None))
                {
                    waiting?.Invoke(key);
                    told = true;
                    await turn.WaitAsync(ct);
                }
                lease.Held.Add((turn, null));
                // And between processes: a file only one of them can have open.
                var file = FileOf(key);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        lease.Held[^1] = (turn, new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1));
                        break;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        break;   // no place to keep such a file here: the turn within this process still holds
                    }
                    catch (IOException) when (!Directory.Exists(Path.GetDirectoryName(file)))
                    {
                        break;   // the same: its folder can't be made, which no waiting will change
                    }
                    catch (IOException)
                    {
                        if (!told) { waiting?.Invoke(key); told = true; }
                        await Task.Delay(150, ct);
                    }
                }
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }
}
