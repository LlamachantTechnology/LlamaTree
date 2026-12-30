namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What is kept of one thing in the temporary store.</summary>
internal sealed record TempEntry(string Id, string Purpose, string Digest, long Bytes, DateTime CreatedAt, DateTime ExpiresAt);

/// <summary>The protected temporary store of one profile. (To be written: F2 of LT-244-P56-01.)</summary>
internal sealed class EngineeringTempStore(string dataFolder, TimeProvider? time = null, JournalFiles? files = null)
{
    public const string FolderName = "engineering-temp";
    public const int MaxEntry = 1 << 20, MaxEntries = 500;
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private static Exception Todo() => new NotImplementedException("The temporary store isn't written yet: " + nameof(dataFolder));

    public string Folder => System.IO.Path.Combine(dataFolder, FolderName);
    public TempEntry Put(string purpose, byte[] content, TimeSpan lifetime, IEnumerable<string>? checkouts = null) => throw Todo();
    public byte[]? Read(string id) => throw Todo();
    public TempEntry? Find(string id) => throw Todo();
    public bool Remove(string id) => throw Todo();
    public int Sweep() => throw Todo();
}
