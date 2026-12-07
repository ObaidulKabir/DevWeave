using System.Security.Cryptography;
using System.Text;
using DevWeave.Application.Abstractions;

namespace DevWeave.Infrastructure.Security;

/// <summary>
/// Encrypts secrets with AES-GCM under a key made from the server's signing key, so a copy of the database alone does not give
/// them away. After the signing key changes they can no longer be read, and whoever needs one makes a new one.
/// </summary>
public sealed class AesSecretProtector : ISecretProtector
{
    private const string Prefix = "v1.";
    private static readonly int NonceSize = AesGcm.NonceByteSizes.MaxSize;
    private static readonly int TagSize = AesGcm.TagByteSizes.MaxSize;
    private readonly byte[] _key;

    public AesSecretProtector(string signingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signingKey);
        // A key of its own, so that what is encrypted here never helps against what is signed elsewhere.
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(signingKey), 32, info: "devweave.secret-protector.v1"u8.ToArray());
    }

    public string Protect(string secret)
    {
        var plain = Encoding.UTF8.GetBytes(secret);
        var sealedBytes = new byte[NonceSize + TagSize + plain.Length];
        var nonce = sealedBytes.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize));
        return Prefix + Convert.ToBase64String(sealedBytes);
    }

    public string? Unprotect(string protectedSecret)
    {
        if (!protectedSecret.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        try
        {
            var sealedBytes = Convert.FromBase64String(protectedSecret[Prefix.Length..]);
            if (sealedBytes.Length < NonceSize + TagSize)
                return null;
            var plain = new byte[sealedBytes.Length - NonceSize - TagSize];
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(sealedBytes.AsSpan(0, NonceSize), sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
