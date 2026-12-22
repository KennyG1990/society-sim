#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using SocietySim.Hosting;

/// <summary>Compressed saves stay close to what one pass over the same contents gives, in the same format as before (#291).</summary>
internal static class SaveCompressionContract
{
    private const int Memories = 1500;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        byte[] plain = Exercise(root, null);
        foreach (string encoding in new[] { "br1", "br2" })
            Exercise(root, encoding, plain);
        Console.WriteLine("PASS: SaveCompression (#291) size, format and older-save contract verified.");
    }

    private static HostManifest Manifest(string? encoding) =>
        new(1, "save-compression", ["actorIds", "witnesses", "accountIds", "openingBalances"], ["memory", "economy"])
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new(Memories, Memories, 64) : null
        };

    private static byte[] Exercise(string root, string? encoding, byte[]? plain = null)
    {
        string slot = Path.Combine(root, $"size-{encoding ?? "plain"}.sim");
        using (var game = EngineSession.Connect(Manifest(encoding), slot))
        {
            game.RegisterActor("clerk");
            game.OpenAccount(new("till", "coin", 0));
            game.OpenAccount(new("purse", "coin", Memories));
            for (int i = 0; i < Memories; i++)
            {
                // Vary the text the way a real world does, without randomness.
                string text = $"Barrel {i * 7919 % 9973} reached shed {i % 11} from pier {i * 31 % 17}.";
                game.Observe(new($"seen/{i}", i + 1, text, ["clerk"]));
                game.Transfer(new($"paid/{i}", "purse", "till", 1));
            }
            game.Save();
        }

        byte[] file = File.ReadAllBytes(slot);
        int header = Array.IndexOf(file, (byte)'\n') + 1;
        byte[] payload = file[(header + SHA256.HashSizeInBytes)..];
        Require(SHA256.HashData(payload).AsSpan().SequenceEqual(file.AsSpan(header, SHA256.HashSizeInBytes)),
            "The stored digest must cover the stored payload.");
        if (encoding == null) return payload;

        byte[] contents = Unpack(payload);
        if (encoding == "br1")
            Require(contents.AsSpan().SequenceEqual(plain), "br1 must hold the same contents as a plain save.");

        // The serializer hands the encoder small pieces. The Fastest level packs each one on its own.
        int onePass = Pack(contents, CompressionLevel.Optimal, contents.Length).Length;
        Require(payload.Length <= onePass + onePass / 50,
            $"{encoding} stored {payload.Length} bytes where one pass over the same contents gives {onePass}.");

        // Rebuild the save an older version would have written: Fastest, in 16 KB pieces. It must still open with the same state.
        byte[] weak = Pack(contents, CompressionLevel.Fastest, 16 * 1024);
        Require(payload.Length < weak.Length, $"{encoding} must be smaller than an older save ({payload.Length} against {weak.Length}).");
        string older = Path.Combine(root, $"older-{encoding}.sim");
        File.WriteAllBytes(older, [.. file[..header], .. SHA256.HashData(weak), .. weak]);
        using var current = EngineSession.Connect(Manifest(encoding), slot);
        using var previous = EngineSession.Connect(Manifest(encoding), older);
        Require(previous.ExportCheckpointBytes().AsSpan().SequenceEqual(current.ExportCheckpointBytes()),
            $"An older {encoding} save must open with the same state.");
        Require(previous.Balance("till").Amount == Memories, "Lost transfers while opening an older save.");
        return payload;
    }

    private static byte[] Pack(byte[] contents, CompressionLevel level, int piece)
    {
        using var target = new MemoryStream();
        using (var encoder = new BrotliStream(target, level, leaveOpen: true))
            for (int at = 0; at < contents.Length; at += piece)
                encoder.Write(contents, at, Math.Min(piece, contents.Length - at));
        return target.ToArray();
    }

    private static byte[] Unpack(byte[] payload)
    {
        using var decoder = new BrotliStream(new MemoryStream(payload), CompressionMode.Decompress);
        using var target = new MemoryStream();
        decoder.CopyTo(target);
        return target.ToArray();
    }
}
