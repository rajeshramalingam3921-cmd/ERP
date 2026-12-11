using System.Security.Cryptography;
using System.Text;

namespace Rajex.Api.Auth;

/// <summary>
/// Time-based one-time passwords (RFC 6238 over RFC 4226 HOTP) as used by authenticator apps: HMAC-SHA1, 30-second steps,
/// 6 digits. Secrets are 160 random bits, shown to the user in Base32 (RFC 4648, no padding).
/// </summary>
public static class Totp
{
    public const int StepSeconds = 30;
    public const int Digits = 6;
    /// <summary>Codes of the previous and next step are accepted too (clock drift between the phone and the server).</summary>
    public const int Window = 1;

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    /// <summary>The code for one time step (RFC 4226 dynamic truncation).</summary>
    public static string Code(byte[] secret, long step, int digits = Digits)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(secret, counter, hash);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (binary % mod).ToString(new string('0', digits));
    }

    /// <summary>
    /// The time step whose code matches, within ±<see cref="Window"/> steps of <paramref name="now"/>, and later than
    /// <paramref name="lastUsedStep"/> (a code is accepted once). Null when the code does not match.
    /// </summary>
    public static long? Match(byte[] secret, string? code, DateTimeOffset now, long lastUsedStep)
    {
        var c = Normalize(code);
        if (c is null || c.Length != Digits) return null;
        var current = StepAt(now);
        long? found = null;
        // Every candidate is compared (constant work), so timing does not tell which step matched.
        for (var s = current - Window; s <= current + Window; s++)
        {
            var ok = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(c));
            if (ok && s > lastUsedStep && found is null) found = s;
        }
        return found;
    }

    /// <summary>Digits only (spaces and dashes that users type are dropped); null if anything else is present.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var s = code.Replace(" ", "").Replace("-", "").Trim();
        return s.All(char.IsAsciiDigit) ? s : null;
    }

    /// <summary>The <c>otpauth://</c> URI authenticator apps read from the QR code.</summary>
    public static string Uri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}" +
        $"?secret={Base32Encode(secret)}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Base32Encode(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Base32Decode(string text)
    {
        var s = text.Replace(" ", "").TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>(s.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var ch in s)
        {
            var v = Alphabet.IndexOf(ch);
            if (v < 0) throw new FormatException("Not a Base32 string.");
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }
        return output.ToArray();
    }
}
