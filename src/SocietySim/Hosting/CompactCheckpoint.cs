using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record CompactionPolicy(int RetainObservations = 64, int RetainTransfers = 64, int RetainUses = 64)
{
    public int? RetainHabitatChanges { get; init; }
    public int? RetainNeedDeltas { get; init; }
    public int? RetainSettledOrders { get; init; }
    public int? RetainSettledHazards { get; init; }
    public int? RetainSustainedEvents { get; init; }
    public int? RetainMarketSignals { get; init; }
    public int? RetainTrades { get; init; }
    public int? RetainCommunityFacts { get; init; }
    public bool? OmitCaravanManifests { get; init; }
}
public sealed record EpochSummary(string Encoding, long Sequence, int FoldedObservations, int FoldedTransfers, int FoldedUses)
{
    public int? FoldedHabitatChanges { get; init; }
    public int? FoldedNeedDeltas { get; init; }
    public long? FoldedMarketSignals { get; init; }
    public long? FoldedTrades { get; init; }
}
internal sealed record EpochMetadata(int Version, long Sequence, int FoldedObservations, int FoldedTransfers, int FoldedUses)
{
    public int? FoldedHabitatChanges { get; init; }
    public int? FoldedNeedDeltas { get; init; }
    public long? FoldedMarketSignals { get; init; }
    public long? FoldedTrades { get; init; }
}

public sealed partial class EngineSession
{
    private static readonly byte[] CompactHeader = "SocietySim.Host/B\n"u8.ToArray();
    private static readonly byte[] EpochHeader = "SocietySim.Host/E\n"u8.ToArray();
    private const int DecodedLimit = 256 * 1024 * 1024;
    private readonly string checkpointEncoding;
    private readonly CompactionPolicy compactionPolicy;
    private EpochSummary? publishedEpoch;

    private void WritePayload(Stream destination, IncrementalHash hash, Image snapshot, bool compact)
    {
        using var stored = new CheckpointPayloadStream(destination, hash, SaveLimit);
        CheckpointPayloadStream? plain = null;
        try
        {
            if (compact)
            {
                // Dispose the encoder before the caller finalizes the hash or publishes the file.
                // The serializer writes in pieces. Fastest packs each piece on its own, which makes the file much larger.
                using var encoder = new BrotliStream(stored, CompressionLevel.Optimal, leaveOpen: true);
                using (plain = new CheckpointPayloadStream(encoder, null, UnpackedSaveLimit)) JsonSerializer.Serialize(plain, snapshot, Json);
            }
            else JsonSerializer.Serialize(stored, snapshot, Json);
        }
        catch (InvalidDataException)
        {
            // How much the rest would have taken isn't known, so only the limit that refused the save counts as full.
            if (plain?.Refused == true) Interlocked.Exchange(ref unpackedSaveBytes, UnpackedSaveLimit.Allowed);
            else if (stored.Refused) Interlocked.Exchange(ref saveBytes, SaveLimit.Allowed);
            throw;
        }
        Interlocked.Exchange(ref saveBytes, stored.Written);
        if (plain != null) Interlocked.Exchange(ref unpackedSaveBytes, plain.Written);
    }

    private static Image ReadCompact(byte[] stored, out long total, JsonSerializerOptions? options = null)
    {
        total = 0;
        // Check the entire input before materializing objects. Stream decoding alone can hide trailing bytes.
        using (var decoder = new BrotliDecoder())
        {
            var scratch = new byte[64 * 1024];
            var remaining = stored.AsSpan();
            while (true)
            {
                var status = decoder.Decompress(remaining, scratch, out int used, out int written);
                remaining = remaining[used..];
                total += written;
                if (total > DecodedLimit) throw new InvalidDataException("Decoded checkpoint exceeds 256 MiB.");
                if (status == OperationStatus.Done && remaining.IsEmpty) break;
                if (status != OperationStatus.DestinationTooSmall || used == 0 && written == 0)
                    throw new InvalidDataException("Invalid, incomplete or trailing checkpoint data.");
            }
        }
        using var data = new MemoryStream(stored, false);
        using var reader = new BrotliStream(data, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<Image>(reader, options ?? Json) ?? throw new InvalidDataException("Missing checkpoint state.");
    }
}
