using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>Whether a link is to a pull request that is known to be there.</summary>
internal static class PrLinkState
{
    /// <summary>A draft is being made for it: no number is confirmed yet, and nothing may be done as if one were.</summary>
    public const string Pending = "pending";
    /// <summary>The pull request's number and its own id were read back from the host.</summary>
    public const string Confirmed = "confirmed";
}

/// <summary>
/// Which pull request a run is linked to, exactly: the host, both repositories by the ids the host gives them (a fork
/// with a branch of the same name is another repository), both refs in full, the pull request by its number and by
/// its own id, and the repository here that it was linked from. A branch's name or a number alone is never the
/// identity: the whole of this is, by its <see cref="Fingerprint"/>, which is what a snapshot, a repair and an action
/// name their link by.
/// </summary>
/// <param name="Host">The host by its canonical name ("github.com").</param>
/// <param name="BaseRepositoryId">The id the host gives the repository the pull request is into.</param>
/// <param name="HeadRepositoryId">The id the host gives the repository its branch is in: the same, or a fork's. Null when that repository is gone (a fork that was deleted): the pull request can still be read, and nothing can be sent to its branch.</param>
/// <param name="BaseRef">The ref it is into, in full ("refs/heads/main").</param>
/// <param name="HeadRef">The ref it is from, in full.</param>
/// <param name="LocalRepository">The repository here, as the run knows it (<see cref="EngineeringRun.RepoIdentity"/>).</param>
/// <param name="RunId">The run it is linked to; null for a pull request that is only watched.</param>
/// <param name="Number">The pull request's number in the base repository; null while it is <see cref="PrLinkState.Pending"/>.</param>
/// <param name="NodeId">The pull request's own id on the host, which stays the same if the repository is renamed or moved; null while pending.</param>
/// <param name="PendingOperation">The operation that makes, or made, the draft (<see cref="ActionIntent.OperationId"/>); null for a pull request that was already there.</param>
internal sealed record PrLink(string Host, string BaseRepositoryId, string? HeadRepositoryId, string BaseRef, string HeadRef, string LocalRepository, string? RunId, int? Number, string? NodeId, string? PendingOperation)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "prLink";

    /// <summary>A <see cref="PrLinkState"/>.</summary>
    public string State => Number != null ? PrLinkState.Confirmed : PrLinkState.Pending;

    /// <summary>This link with the pull request that was made for it, as read back from the host. Another link by its fingerprint: what was bound to the pending one isn't bound to this.</summary>
    public PrLink Confirm(int number, string nodeId) => this with { Number = number, NodeId = nodeId };

    /// <summary>What keeps this from being a whole link, in words; null when it is one.</summary>
    public string? Problem =>
        !FactRules.Host(Host) ? "The host is not a host's canonical name (lower case, with no scheme, port or path)."
        : !FactRules.Id(BaseRepositoryId) || HeadRepositoryId != null && !FactRules.Id(HeadRepositoryId) ? "A repository is not named by the id the host gives it."
        : HeadRepositoryId == null && Number == null ? "A draft can't be made from a repository that is gone."
        : !FactRules.Ref(BaseRef) || !FactRules.Ref(HeadRef) ? "A ref is not written in full (refs/heads/…): a branch's name alone is not an identity."
        : !FactRules.Id(LocalRepository) ? "The repository here is not named."
        : RunId != null && !FactRules.Id(RunId) ? "The run is not named by its id."
        : PendingOperation != null && !FactRules.Id(PendingOperation) ? "The operation that makes the draft is not named by its id."
        : Number == null != (NodeId == null) ? "A pull request is known by its number and its own id together: one without the other is neither pending nor confirmed."
        : Number is <= 0 ? "The pull request's number is not a number a pull request has."
        : NodeId != null && !FactRules.Id(NodeId) ? "The pull request's own id is not an id."
        : Number == null && PendingOperation == null ? "A link with no pull request yet has to say which operation is making one."
        : null;

    /// <summary>As it is kept: every property written, what is absent as null.</summary>
    public JsonObject ToJson() => new()
    {
        ["schema"] = Schema, ["host"] = Host, ["baseRepositoryId"] = BaseRepositoryId, ["headRepositoryId"] = HeadRepositoryId, ["baseRef"] = BaseRef, ["headRef"] = HeadRef,
        ["localRepository"] = LocalRepository, ["run"] = RunId, ["number"] = Number, ["nodeId"] = NodeId, ["pendingOperation"] = PendingOperation,
    };

    /// <summary>The identity of the link: a digest of all of it (<see cref="Canonical.Digest"/>).</summary>
    public string Fingerprint => Canonical.Digest(Record, ToJson());

    /// <summary>For a person: the host, the number and the two branches. Never read back.</summary>
    public string Text => $"{Host} {(Number is { } n ? "#" + n : "(draft not made yet)")}: {HeadRef} into {BaseRef}";

    /// <summary>The link kept as <paramref name="json"/>, or why it isn't read.</summary>
    public static FactRead<PrLink> Read(string? json) => FactObject.Read(json, "The pull request link", Schema, o =>
    {
        var link = new PrLink(o.Text("host"), o.Text("baseRepositoryId"), o.TextOrNull("headRepositoryId"), o.Text("baseRef"), o.Text("headRef"), o.Text("localRepository"),
            o.TextOrNull("run"), o.IntOrNull("number", int.MinValue), o.TextOrNull("nodeId"), o.TextOrNull("pendingOperation"));
        return link.Problem is { } problem ? throw o.NotWhole(problem) : link;
    });
}
