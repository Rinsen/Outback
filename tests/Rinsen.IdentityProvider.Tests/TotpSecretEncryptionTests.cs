using System;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using Rinsen.IdentityProvider.LocalAccounts;
using Xunit;

namespace Rinsen.IdentityProvider.Tests;

/// <summary>
/// ADM-024: the TOTP secret is encrypted at rest at the LocalAccountStorage
/// boundary. These tests exercise the encode/decode helpers directly (the full
/// round-trip needs a SQL Server, which is not available in the test environment)
/// to prove the stored form is not the raw secret and that decryption restores a
/// secret that still verifies TOTP codes.
/// </summary>
public class TotpSecretEncryptionTests
{
    private static LocalAccountStorage CreateStorage()
    {
        var services = new ServiceCollection();
        // AddDataProtection() with no PersistKeysTo* uses ephemeral in-memory
        // keys — exactly what a unit test needs (no key persistence required).
        services.AddDataProtection();

        using var provider = services.BuildServiceProvider();
        var dataProtection = provider.GetRequiredService<IDataProtectionProvider>();

        // The connection string is never used by the encode/decode helpers.
        return new LocalAccountStorage(new IdentityOptions { ConnectionString = "dummy" }, dataProtection);
    }

    [Fact]
    public void Encode_Then_Decode_RoundTripsAndStillVerifiesTotp()
    {
        var storage = CreateStorage();
        var secret = RandomNumberGenerator.GetBytes(64);

        var decoded = storage.DecodeTotpSecret(storage.EncodeTotpSecret(secret));

        Assert.Equal(secret, decoded);

        // The decoded secret must be the real one: a TOTP code computed with the
        // original secret verifies against the decoded secret.
        var code = new Totp(secret).ComputeTotp();
        Assert.True(new Totp(decoded).VerifyTotp(code, out _, VerificationWindow.RfcSpecifiedNetworkDelay));
    }

    [Fact]
    public void Encode_ProducesVersionedCiphertext_NotTheRawSecret()
    {
        var storage = CreateStorage();
        var secret = RandomNumberGenerator.GetBytes(64);

        var encoded = storage.EncodeTotpSecret(secret);

        // Versioned format: 1-byte version prefix + ciphertext.
        Assert.Equal(1, encoded[0]);
        Assert.True(encoded.Length > 64, "the ciphertext must be longer than the raw secret");

        // The raw 64-byte secret must not appear verbatim in the stored form.
        Assert.False(ContainsSubstring(encoded, secret), "the raw secret must not be stored in plaintext");
    }

    [Fact]
    public void Encode_Then_Decode_IsNotIdenticalToInput()
    {
        var storage = CreateStorage();
        var secret = RandomNumberGenerator.GetBytes(64);

        var encoded = storage.EncodeTotpSecret(secret);

        Assert.NotEqual(secret, encoded);
    }

    [Fact]
    public void Decode_LegacyRawSixtyFourByteValue_IsReturnedAsIs()
    {
        var storage = CreateStorage();
        var legacyRaw = RandomNumberGenerator.GetBytes(64);

        // A 64-byte value is unambiguously a pre-encryption (legacy) secret: the
        // old column was varbinary(64). It must be returned untouched so it
        // keeps working, and is re-encrypted transparently on the next write.
        Assert.Equal(legacyRaw, storage.DecodeTotpSecret(legacyRaw));
    }

    [Fact]
    public void Encode_EmptySecret_RoundTripsAsEmpty()
    {
        var storage = CreateStorage();

        var encoded = storage.EncodeTotpSecret(Array.Empty<byte>());
        Assert.Empty(encoded);

        Assert.Empty(storage.DecodeTotpSecret(Array.Empty<byte>()));
    }

    [Fact]
    public void Decode_UnrecognizedFormat_Throws()
    {
        var storage = CreateStorage();

        // A value that is neither empty, nor a 64-byte legacy secret, nor a
        // versioned ciphertext must fail loudly rather than be mis-decoded.
        var bogus = new byte[70];
        bogus[0] = 0x7f; // not the version byte

        Assert.ThrowsAny<Exception>(() => storage.DecodeTotpSecret(bogus));
    }

    private static bool ContainsSubstring(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || needle.Length > haystack.Length)
        {
            return false;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }
}
