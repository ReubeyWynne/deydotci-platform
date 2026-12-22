using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace Deydotci.SessionKeys;

/// <summary>Encrypts each Data Protection key with the host's key file, before the host stores it.</summary>
public sealed class KeyFileEncryptor(KeyFiles files) : IXmlEncryptor
{
    // Data Protection stores the decryptor's name and creates it from that name. Nothing else refers to its constructor,
    // so the native build would remove it.
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(KeyFileDecryptor))]
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var plain = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        try
        {
            var (id, bytes) = files.Encrypt(plain);
            return new(new XElement(KeyFileDecryptor.Element, new XAttribute(KeyFileDecryptor.KeyId, id), Convert.ToBase64String(bytes)), typeof(KeyFileDecryptor));
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}

/// <summary>Opens what <see cref="KeyFileEncryptor"/> wrote. Its full name is part of every stored key, so renaming it signs everyone out.</summary>
public sealed class KeyFileDecryptor(IServiceProvider services) : IXmlDecryptor
{
    internal const string Element = "encryptedWithKeyFile", KeyId = "keyFile";

    private readonly KeyFiles files = services.GetRequiredService<KeyFiles>();

    public XElement Decrypt(XElement encryptedElement)
    {
        var id = (string?)encryptedElement.Attribute(KeyId) ?? throw new CryptographicException("The stored key doesn't name its key file.");
        var plain = files.Decrypt(id, Convert.FromBase64String(encryptedElement.Value));
        try { return XElement.Parse(Encoding.UTF8.GetString(plain)); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
