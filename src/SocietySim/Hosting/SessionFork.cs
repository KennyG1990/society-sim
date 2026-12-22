using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record ForkOptions(
    int MaxOperations = 1024,
    long MaxTickAdvance = 10_000,
    int MaxMemoryBytes = 64 * 1024 * 1024,
    bool ReadOnly = false);

public sealed record ForkInfo(
    string ForkId,
    string World,
    string[] Enabled,
    string SnapshotSha256,
    int SnapshotBytes,
    bool ReadOnly,
    int MaxOperations,
    int OperationsUsed,
    long BaseTick,
    long MaxTickAdvance,
    long CurrentTick);

public sealed record ForkStatusView(ForkInfo[] Forks);

public sealed record ForkQuery(string? ForkId = null);

internal sealed class ForkBudget(
    bool readOnly,
    int maxOperations,
    long baseTick,
    long maxTickAdvance,
    string snapshotSha256,
    int snapshotBytes)
{
    internal readonly bool ReadOnly = readOnly;
    internal readonly int MaxOperations = maxOperations;
    internal readonly long BaseTick = baseTick;
    internal readonly long MaxTickAdvance = maxTickAdvance;
    internal readonly string SnapshotSha256 = snapshotSha256;
    internal readonly int SnapshotBytes = snapshotBytes;
    internal int OperationsUsed;
}

public sealed partial class EngineSession
{
    private const int MaxConcurrentForks = 8;
    private readonly bool isFork;
    private readonly ForkBudget? forkBudget;
    private HostPlan currentPlan = null!;
    private string[]? currentDomains;
    private readonly Dictionary<string, EngineSession> activeForks = new(StringComparer.Ordinal);
    private long forkSequence;
    private long stateMutationVersion;
    internal long StateMutationVersion => stateMutationVersion;

    private EngineSession(EngineSession parent, Image clonedImage, HostPlan plan, string[]? domains, ForkBudget budget)
    {
        isFork = true;
        forkBudget = budget;
        world = parent.world;
        checkpointEncoding = parent.checkpointEncoding;
        compactionPolicy = parent.compactionPolicy;
        slot = null;
        lease = null;
        image = clonedImage;
        Volatile.Write(ref publishedEpoch, Volatile.Read(ref parent.publishedEpoch));
        LoadTerminalActors(image);
        Apply(plan, domains);
    }

    public EngineSession Fork(ForkOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork)
            throw new InvalidOperationException("Nested counterfactual forks are not supported.");
        var opts = options ?? new ForkOptions();
        if (opts.MaxOperations is < 1 or > 100_000)
            throw new ArgumentException("Fork maxOperations must be between 1 and 100000.");
        if (opts.MaxTickAdvance is < 0 or > 1_000_000)
            throw new ArgumentException("Fork maxTickAdvance must be between 0 and 1000000.");
        if (opts.MaxMemoryBytes is < 256 or > MaxCheckpointBytes)
            throw new ArgumentException($"Fork maxMemoryBytes must be between 256 and {MaxCheckpointBytes}.");

        Image snapshot = Capture();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, Json);
        if (bytes.Length > opts.MaxMemoryBytes)
            throw new InvalidOperationException("Fork snapshot exceeds configured maxMemoryBytes budget.");
        string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Image cloned = JsonSerializer.Deserialize<Image>(bytes, Json)
            ?? throw new InvalidDataException("Failed to clone session image for fork.");
        var budget = new ForkBudget(opts.ReadOnly, opts.MaxOperations, CurrentMaxTick(), opts.MaxTickAdvance, sha, bytes.Length);
        return new EngineSession(this, cloned, currentPlan, currentDomains?.ToArray(), budget);
    }

    public ForkInfo OpenFork(ForkOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork)
            throw new InvalidOperationException("Nested counterfactual forks are not supported.");
        if (activeForks.Count >= MaxConcurrentForks)
            throw new InvalidOperationException($"Maximum of {MaxConcurrentForks} concurrent forks exceeded.");
        var fork = Fork(options);
        try
        {
            string id = $"fork-{++forkSequence}";
            activeForks.Add(id, fork);
            return BuildForkInfo(id, fork);
        }
        catch
        {
            fork.Dispose();
            throw;
        }
    }

    public ForkStatusView ForkStatus(string? forkId = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork)
            throw new InvalidOperationException("Nested counterfactual forks are not supported.");
        if (forkId != null)
        {
            ModuleCatalog.CheckId(forkId, "forkId");
            if (!activeForks.TryGetValue(forkId, out var fork))
                throw new KeyNotFoundException($"Unknown fork '{forkId}'.");
            return new([BuildForkInfo(forkId, fork)]);
        }
        var items = activeForks
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => BuildForkInfo(kv.Key, kv.Value))
            .ToArray();
        return new(items);
    }

    public bool CloseFork(string forkId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (isFork)
            throw new InvalidOperationException("Nested counterfactual forks are not supported.");
        ModuleCatalog.CheckId(forkId, "forkId");
        if (!activeForks.Remove(forkId, out var fork))
            return false;
        fork.Dispose();
        return true;
    }

    internal EngineSession RequireFork(string forkId)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ModuleCatalog.CheckId(forkId, "forkId");
        if (!activeForks.TryGetValue(forkId, out var fork))
            throw new KeyNotFoundException($"Unknown fork '{forkId}'.");
        return fork;
    }

    private void DisposeForks()
    {
        if (activeForks.Count == 0) return;
        foreach (var fork in activeForks.Values)
            fork.Dispose();
        activeForks.Clear();
    }

    private static ForkInfo BuildForkInfo(string forkId, EngineSession fork)
    {
        var b = fork.forkBudget!;
        return new(
            forkId,
            fork.world,
            fork.active.Order(StringComparer.Ordinal).ToArray(),
            b.SnapshotSha256,
            b.SnapshotBytes,
            b.ReadOnly,
            b.MaxOperations,
            b.OperationsUsed,
            b.BaseTick,
            b.MaxTickAdvance,
            fork.CurrentMaxTick());
    }

    internal void CheckForkMutation(long? targetTick = null)
    {
        if (forkBudget == null) return;
        ObjectDisposedException.ThrowIf(disposed, this);
        if (forkBudget.ReadOnly)
            throw new InvalidOperationException("Fork session is read-only.");
        if (forkBudget.OperationsUsed >= forkBudget.MaxOperations)
            throw new InvalidOperationException("Fork operation budget exceeded.");
        if (targetTick is long t && t > checked(forkBudget.BaseTick + forkBudget.MaxTickAdvance))
            throw new InvalidOperationException("Fork tick advance budget exceeded.");
    }

    internal void CommitForkMutation()
    {
        stateMutationVersion++;
        if (forkBudget != null)
            forkBudget.OperationsUsed++;
    }

    internal bool RecordApplied(
        bool applied,
        long tick,
        string category,
        string kind,
        string? eventId = null,
        string? actorId = null,
        string? otherActorId = null,
        string? siteId = null,
        string? subjectId = null,
        string? referenceId = null,
        long? amount = null,
        bool isPrivate = false)
    {
        if (!applied) return false;
        CommitForkMutation();
        EmitDelta(tick, category, kind, eventId, actorId, otherActorId, siteId, subjectId, referenceId, amount, isPrivate);
        return true;
    }

    internal T RecordMutation<T>(
        T result,
        long tick,
        string category,
        string kind,
        string? eventId = null,
        string? actorId = null,
        string? otherActorId = null,
        string? siteId = null,
        string? subjectId = null,
        string? referenceId = null,
        long? amount = null,
        bool isPrivate = false)
    {
        CommitForkMutation();
        EmitDelta(tick, category, kind, eventId, actorId, otherActorId, siteId, subjectId, referenceId, amount, isPrivate);
        return result;
    }
}
