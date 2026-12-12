using System.Security.Cryptography;

namespace SocietySim.Hosting;

// Serialize once into the temporary file, enforcing the envelope limit before each write.
internal sealed class CheckpointPayloadStream(Stream destination, IncrementalHash? hash, int limit) : Stream
{
    private long written;

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > limit - written) throw new InvalidDataException(hash==null
            ? "Decoded checkpoint exceeds 256 MiB." : "Checkpoint exceeds 128 MiB.");
        destination.Write(buffer);
        hash?.AppendData(buffer);
        written += buffer.Length;
    }

    public override void Flush() => destination.Flush();
    public override bool CanWrite => true;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
