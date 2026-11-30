using System.Security.Cryptography;

namespace Artefactus.Core;

/// <summary>
/// A 128-bit identifier that sorts by creation time: 48 bits of Unix milliseconds and 80 bits of randomness, written as
/// 26 Crockford base32 characters. Within one millisecond new ids keep increasing, so sorting the strings is enough.
/// </summary>
public readonly struct Ulid : IComparable<Ulid>, IComparable, IEquatable<Ulid>
{
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    const int Length = 26;
    const long MaxTimestamp = (1L << 48) - 1;
    static readonly UInt128 MaxRandom = (UInt128.One << 80) - 1;
    static readonly object Gate = new();
    static long _lastTimestamp = -1;
    static UInt128 _lastRandom;

    readonly long _timestamp;
    readonly UInt128 _random;

    Ulid(long timestamp, UInt128 random)
    {
        _timestamp = timestamp;
        _random = random;
    }

    /// <summary>The moment the id was created, in UTC.</summary>
    public DateTimeOffset Timestamp => DateTimeOffset.FromUnixTimeMilliseconds(_timestamp);

    /// <summary>Creates an id for now, or for <paramref name="at"/>, strictly greater than every id made before it.</summary>
    public static Ulid New() => New(SystemClock.Instance.UtcNow);

    public static Ulid New(DateTimeOffset at)
    {
        var timestamp = at.ToUnixTimeMilliseconds();
        if (timestamp < 0 || timestamp > MaxTimestamp)
            throw new ArgumentOutOfRangeException(nameof(at), "The moment does not fit in a ULID.");

        lock (Gate)
        {
            if (timestamp > _lastTimestamp)
            {
                _lastTimestamp = timestamp;
                _lastRandom = NewRandom();
            }
            else
            {
                // The clock stood still or went back: keep the timestamp monotonic and advance the random part.
                timestamp = _lastTimestamp;
                _lastRandom++;
                if (_lastRandom > MaxRandom)
                {
                    if (_lastTimestamp >= MaxTimestamp)
                        throw new InvalidOperationException("The ULID space of this millisecond is exhausted.");
                    _lastTimestamp++;
                    _lastRandom = 0;
                    timestamp = _lastTimestamp;
                }
            }

            return new Ulid(timestamp, _lastRandom);
        }
    }

    public static Ulid Parse(string text)
    {
        if (!TryParse(text, out var id)) throw new FormatException("A ULID is 26 Crockford base32 characters.");
        return id;
    }

    public static bool TryParse(string? text, out Ulid ulid)
    {
        ulid = default;
        if (text is null || text.Length != Length) return false;

        UInt128 value = 0;
        for (var i = 0; i < Length; i++)
        {
            var digit = Decode(text[i]);
            // The first character holds the two unused bits of the 130-bit encoding.
            if (digit < 0 || (i == 0 && digit > 7)) return false;
            value = (value << 5) | (uint)digit;
        }

        ulid = new Ulid((long)(ulong)(value >> 80), value & MaxRandom);
        return true;
    }

    public int CompareTo(Ulid other)
    {
        var byTime = _timestamp.CompareTo(other._timestamp);
        return byTime != 0 ? byTime : _random.CompareTo(other._random);
    }

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        Ulid other => CompareTo(other),
        _ => throw new ArgumentException("A ULID can only be compared with another ULID.", nameof(obj)),
    };

    public bool Equals(Ulid other) => _timestamp == other._timestamp && _random == other._random;
    public override bool Equals(object? obj) => obj is Ulid other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_timestamp, _random);

    public static bool operator ==(Ulid left, Ulid right) => left.Equals(right);
    public static bool operator !=(Ulid left, Ulid right) => !left.Equals(right);
    public static bool operator <(Ulid left, Ulid right) => left.CompareTo(right) < 0;
    public static bool operator >(Ulid left, Ulid right) => left.CompareTo(right) > 0;
    public static bool operator <=(Ulid left, Ulid right) => left.CompareTo(right) <= 0;
    public static bool operator >=(Ulid left, Ulid right) => left.CompareTo(right) >= 0;

    public override string ToString()
    {
        var value = ((UInt128)(ulong)_timestamp << 80) | _random;
        Span<char> chars = stackalloc char[Length];
        for (var i = Length - 1; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(value & 31)];
            value >>= 5;
        }

        return new string(chars);
    }

    static UInt128 NewRandom()
    {
        Span<byte> bytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(bytes);
        UInt128 value = 0;
        foreach (var b in bytes) value = (value << 8) | b;
        return value;
    }

    static int Decode(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        'A' or 'a' => 10,
        'B' or 'b' => 11,
        'C' or 'c' => 12,
        'D' or 'd' => 13,
        'E' or 'e' => 14,
        'F' or 'f' => 15,
        'G' or 'g' => 16,
        'H' or 'h' => 17,
        'J' or 'j' => 18,
        'K' or 'k' => 19,
        'M' or 'm' => 20,
        'N' or 'n' => 21,
        'P' or 'p' => 22,
        'Q' or 'q' => 23,
        'R' or 'r' => 24,
        'S' or 's' => 25,
        'T' or 't' => 26,
        'V' or 'v' => 27,
        'W' or 'w' => 28,
        'X' or 'x' => 29,
        'Y' or 'y' => 30,
        'Z' or 'z' => 31,
        'I' or 'i' or 'L' or 'l' => 1,
        'O' or 'o' => 0,
        _ => -1,
    };
}