using System.Security.Cryptography;

namespace Deydotci.SessionKeys;

/// <summary>
/// The key files of one host. Each holds 32 random bytes as Base64 text. The first file encrypts, and every file in the
/// list decrypts, so a new file goes first in the list before the old one leaves it.
/// </summary>
public sealed class KeyFiles
{
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;

    private readonly byte[] host;
    private readonly (string Id, byte[] Key)[] keys;

    /// <param name="host">The host's name. A value that one host encrypted doesn't open for another one, even with the same file.</param>
    /// <param name="paths">The files, with the one that encrypts first.</param>
    public KeyFiles(string host, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) throw new ArgumentException("Name at least one key file.", nameof(paths));
        this.host = System.Text.Encoding.UTF8.GetBytes(host);
        keys = [.. paths.Select(Read).Select(key => (IdOf(key), key))];
    }

    /// <summary>Encrypts with AES-256-GCM. The answer names the key, and holds the nonce, the ciphertext and the tag.</summary>
    public (string KeyId, byte[] Bytes) Encrypt(ReadOnlySpan<byte> plain)
    {
        var (id, key) = keys[0];
        var output = new byte[NonceSize + plain.Length + TagSize];
        var span = output.AsSpan();
        RandomNumberGenerator.Fill(span[..NonceSize]);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(span[..NonceSize], plain, span[NonceSize..^TagSize], span[^TagSize..], host);
        return (id, output);
    }

    public byte[] Decrypt(string keyId, ReadOnlySpan<byte> input)
    {
        if (Array.Find(keys, candidate => candidate.Id == keyId).Key is not { } key)
            throw new CryptographicException($"No key file of this host has the ID {keyId}. Add the file that encrypted this key to SessionKeys:Files.");
        if (input.Length < NonceSize + TagSize) throw new CryptographicException("The encrypted key is incomplete.");
        var plain = new byte[input.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(input[..NonceSize], input[NonceSize..^TagSize], input[^TagSize..], plain, host);
        return plain;
    }

    /// <summary>A short name for a key, which reveals nothing about it.</summary>
    private static string IdOf(byte[] key) => Convert.ToHexStringLower(HMACSHA256.HashData(key, "deydotci key file"u8).AsSpan(..8));

    private static byte[] Read(string path)
    {
        // The messages name the file and never its content.
        string text;
        try { text = File.ReadAllText(path).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new InvalidOperationException($"The key file {path} can't be read.", ex); }
        var key = new byte[KeySize];
        return Convert.TryFromBase64String(text, key, out var written) && written == KeySize ? key
            : throw new InvalidOperationException($"The key file {path} must hold {KeySize} random bytes as Base64. Create one with: openssl rand -base64 {KeySize}");
    }
}
