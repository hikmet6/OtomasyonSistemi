namespace Otomasyon.SharedKernel;

/// <summary>
/// The version of a row inside a record the screens read. A record compares an array by reference, so two readings of an
/// unchanged row would differ; a record that keeps its version in a field of this type is compared by its bytes instead:
/// selections, boxes and "is this news" see one row as one.
/// </summary>
public readonly struct VersionBytes(byte[]? bytes) : IEquatable<VersionBytes>
{
    public byte[]? Bytes { get; } = bytes;

    public static bool operator ==(VersionBytes left, VersionBytes right) => left.Equals(right);

    public static bool operator !=(VersionBytes left, VersionBytes right) => !left.Equals(right);

    public bool Equals(VersionBytes other) =>
        Bytes is null || other.Bytes is null ? Bytes == other.Bytes : Bytes.AsSpan().SequenceEqual(other.Bytes);

    public override bool Equals(object? obj) => obj is VersionBytes other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(Bytes);
        return hash.ToHashCode();
    }
}
