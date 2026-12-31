namespace Otomasyon.SharedKernel;

/// <summary>
/// A list inside a record the screens read, compared by its items as <see cref="VersionBytes"/> compares a version by its bytes:
/// two readings of the same rows are equal.
/// </summary>
public readonly struct ListValue<T>(IReadOnlyList<T> items) : IEquatable<ListValue<T>>
{
    public IReadOnlyList<T> Items { get; } = items;

    public static bool operator ==(ListValue<T> left, ListValue<T> right) => left.Equals(right);

    public static bool operator !=(ListValue<T> left, ListValue<T> right) => !left.Equals(right);

    public bool Equals(ListValue<T> other) =>
        Items is null || other.Items is null ? ReferenceEquals(Items, other.Items) : Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => obj is ListValue<T> other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items ?? [])
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}
