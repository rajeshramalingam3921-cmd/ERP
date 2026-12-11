using System.Text;
using Rajex.Api.Auth;

namespace Rajex.Tests.Unit;

public class TotpTests
{
    // RFC 6238 appendix B, SHA-1 secret "12345678901234567890".
    private static readonly byte[] Rfc = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Matches_the_RFC_6238_test_vectors(long unixTime, string expected)
    {
        var step = Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixTime));
        Assert.Equal(expected, Totp.Code(Rfc, step, 8));
        Assert.Equal(expected[2..], Totp.Code(Rfc, step)); // six digits: the same value modulo 10^6
    }

    [Fact]
    public void Accepts_one_step_either_side_once_and_never_an_older_step()
    {
        var secret = Totp.NewSecret();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);
        var step = Totp.StepAt(now);
        Assert.Equal(step, Totp.Match(secret, Totp.Code(secret, step), now, 0));
        Assert.Equal(step - 1, Totp.Match(secret, Totp.Code(secret, step - 1), now, 0));
        Assert.Equal(step + 1, Totp.Match(secret, Totp.Code(secret, step + 1), now, 0));
        Assert.Null(Totp.Match(secret, Totp.Code(secret, step - 2), now, 0));
        Assert.Null(Totp.Match(secret, Totp.Code(secret, step + 2), now, 0));
        // Replay: a step at or before the last accepted one is refused.
        Assert.Null(Totp.Match(secret, Totp.Code(secret, step), now, step));
        Assert.Null(Totp.Match(secret, Totp.Code(secret, step - 1), now, step - 1));
        Assert.Equal(step + 1, Totp.Match(secret, Totp.Code(secret, step + 1), now, step));
        // Typing aids and junk.
        var c = Totp.Code(secret, step);
        Assert.Equal(step, Totp.Match(secret, $"{c[..3]} {c[3..]}", now, 0));
        Assert.Null(Totp.Match(secret, "12345", now, 0));
        Assert.Null(Totp.Match(secret, "abcdef", now, 0));
        Assert.Null(Totp.Match(secret, null, now, 0));
    }

    [Fact]
    public void Base32_round_trips_and_matches_RFC_4648()
    {
        Assert.Equal("MZXW6YTBOI", Totp.Base32Encode(Encoding.ASCII.GetBytes("foobar")));
        Assert.Equal("foobar", Encoding.ASCII.GetString(Totp.Base32Decode("mzxw 6ytb oi")));
        var secret = Totp.NewSecret();
        Assert.Equal(20, secret.Length);
        Assert.Equal(secret, Totp.Base32Decode(Totp.Base32Encode(secret)));
        Assert.Throws<FormatException>(() => Totp.Base32Decode("not base32!"));
    }

    [Fact]
    public void Builds_the_authenticator_uri()
    {
        var uri = Totp.Uri("Rajex ERP", "asha@example.com", Encoding.ASCII.GetBytes("foobar"));
        Assert.Equal("otpauth://totp/Rajex%20ERP:asha%40example.com?secret=MZXW6YTBOI&issuer=Rajex%20ERP&algorithm=SHA1&digits=6&period=30", uri);
    }
}
