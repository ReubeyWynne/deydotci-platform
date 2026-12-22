using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Protection;

/// <summary>What one encrypted value belongs to. Encryption binds all three parts, so a value copied to another place can't be opened there.</summary>
public readonly record struct SealingContext(RootOrganisationId Organisation, Guid Owner, string Kind)
{
    /// <summary>The bytes that authenticate the context. Both IDs have a fixed length, so two contexts can't join into the same text.</summary>
    public byte[] ToBytes() => System.Text.Encoding.UTF8.GetBytes($"deydotci/v1|{Organisation.Value:N}|{Owner:N}|{Kind}");
}

/// <summary>A data key that a master key encrypted, in the key service's own format. It is safe to store beside the data that it protects.</summary>
public record WrappedKey(string MasterKey, string Value);

/// <summary>
/// The service that holds the master keys, one for each organisation. Master keys never leave it. The interface has the
/// two calls that managed key services share: create a data key, and unwrap one.
/// </summary>
/// <remarks>
/// Every implementation wraps with AES-256, authenticates the context, and throws <see cref="ProtectionException"/>
/// when it can't answer. ADR 011 explains the choice of OpenBao.
/// </remarks>
public interface IKeyService
{
    /// <summary>Creates a random 256-bit data key. The caller clears the plain bytes after use.</summary>
    Task<(byte[] Plain, WrappedKey Wrapped)> CreateDataKeyAsync(SealingContext context, CancellationToken cancellation);

    /// <summary>Returns the plain data key, for the context that it was created for. The caller clears it after use.</summary>
    Task<byte[]> UnwrapAsync(WrappedKey key, SealingContext context, CancellationToken cancellation);
}

/// <summary>A value can't be encrypted or decrypted: its key is gone, the key service didn't answer, or the stored bytes changed.</summary>
public class ProtectionException(string message, Exception? inner = null) : Exception(message, inner);
