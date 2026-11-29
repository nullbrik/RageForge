/* RAGEFORGE - RPF9 Cipher */

namespace RageForge.Gta6.Rpf9;

public interface IRpf9Cipher
{
    ulong HeaderKey(byte selector);

    ulong BlockKey(uint keyId, ReadOnlySpan<byte> iv);

    void BlockReset(ulong context, ReadOnlySpan<byte> iv);

    void BlockDecrypt(ulong context, Span<byte> data);

    void StreamDecrypt(uint keyId, ReadOnlySpan<byte> iv, Span<byte> data);
}
