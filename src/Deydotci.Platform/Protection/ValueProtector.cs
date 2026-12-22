using System.Security.Cryptography;
using System.Text;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Protection;

/// <summary>One encrypted value with its own wrapped data key. It is safe to store, log and back up.</summary>
public record SealedValue(WrappedKey Key, byte[] Bytes);

/// <summary>
/// Encrypts and decrypts confidential values. Each value gets a new data key, so replacing a value never needs the
/// right to read the old one. Only symmetric AES-256 is involved, so stored data has no RSA or elliptic-curve step for
/// a quantum computer to break.
/// </summary>
public sealed class ValueProtector(IKeyService keys)
{
    public async Task<SealedValue> SealAsync(Sensitive value, SealingContext context, CancellationToken cancellation)
    {
        var (key, wrapped) = await keys.CreateDataKeyAsync(context, cancellation);
        var plain = Encoding.UTF8.GetBytes(value.Reveal());
        try
        {
            return new(wrapped, Aes256.Encrypt(key, plain, context.ToBytes()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public async Task<Sensitive> OpenAsync(SealedValue value, SealingContext context, CancellationToken cancellation)
    {
        var key = await keys.UnwrapAsync(value.Key, context, cancellation);
        byte[] plain = [];
        try
        {
            plain = Aes256.Decrypt(key, value.Bytes, context.ToBytes());
            return new(Encoding.UTF8.GetString(plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}

/// <summary>AES-256-GCM over one byte array: a random nonce, the ciphertext and the authentication tag.</summary>
internal static class Aes256
{
    private const int Nonce = 12, Tag = 16;

    public static byte[] Encrypt(byte[] key, byte[] plain, byte[] context)
    {
        var output = new byte[Nonce + plain.Length + Tag];
        var span = output.AsSpan();
        RandomNumberGenerator.Fill(span[..Nonce]);
        using var aes = new AesGcm(key, Tag);
        aes.Encrypt(span[..Nonce], plain, span[Nonce..^Tag], span[^Tag..], context);
        return output;
    }

    public static byte[] Decrypt(byte[] key, byte[] input, byte[] context)
    {
        if (input.Length < Nonce + Tag) throw new ProtectionException("The encrypted value is incomplete.");
        var plain = new byte[input.Length - Nonce - Tag];
        var span = input.AsSpan();
        using var aes = new AesGcm(key, Tag);
        try
        {
            aes.Decrypt(span[..Nonce], span[Nonce..^Tag], span[^Tag..], plain, context);
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new ProtectionException("The encrypted value was changed, or it belongs somewhere else.", ex);
        }
        return plain;
    }
}
