# Save a larger world

Leave checkpointEncoding absent for the original Host/1 JSON format. With a current starter, `modules` advertises br1 in checkpointEncodings. The optional format stores a lossless Brotli stream. All actors, receipts and memories remain in the save.

## Migrate a copy

1. Stop the old writer. Retain the old starter, manifest, game save, engine slot and matching payload digest together. Work on a new copy of that pair.
2. Add `"checkpointEncoding":"br1"` to a copy of the manifest. In C# use `manifest with { CheckpointEncoding="br1" }`. Run check-config. Unknown encodings are rejected. Keep this field on every configure call for this session.
3. Open the copy with the previous receipt using OpenVerified or the expected SHA-256 argument to connect. A br1 session accepts both formats. Its next save uses br1. The operator server saves on orderly shutdown, so merely starting and stopping that server can convert the copy.
4. Call beginSave, then poll saveStatus with its ticket until durable. Record the new payloadSha256 with the matching game generation. Do not publish a failed or pending generation. A later write can replace the slot. Keep the paired copy in its own location.
5. Reopen the converted pair with the new manifest and digest. Compare actor state, stock and outstanding actions. For rollback, switch to the original matched pair. A legacy reader or a default session cannot open the converted copy.

## Format and limits

Both formats use a header ending in a newline, then 32 binary SHA-256 bytes covering the exact stored payload, then that payload. Host/1 starts with `SocietySim.Host/1`. The compressed header is `SocietySim.Host/B`. It carries one complete Brotli stream. A digest identifies a generation within the trusted host. Protect it separately from the file if callers could change both.

Both cap stored payloads at 128 MiB. The br1 reader verifies the payload and any paired digest before checking the stream for truncation, extra data and a 256 MiB expansion ceiling. It checks the entire stream before materializing the JSON. The writer bounds both sizes before replacing the previous slot. Growing or poorly compressible histories can exceed either bound. No automatic pruning occurs.

Measure peak process memory and reopen time on the host. A byte cap does not guarantee a memory ceiling. Snapshot capture still copies indexes on the caller thread. The background writer handles encoding and disk I/O. Smaller files can cost additional CPU. Use tests/check_compact.py with a starter ZIP and tests/check_dense_history.py with the same ZIP, population sizes and --compact to exercise these tradeoffs.
