using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Deydotci.SessionKeys;

/// <summary>A host's cookies after a restart, through ASP.NET Core's own key management.</summary>
[Verifies(typeof(SessionKeysSetup)), Verifies(typeof(KeyFileEncryptor)), Verifies(typeof(KeyFileDecryptor)), Verifies(typeof(KeyFiles))]
public sealed class KeyFilesTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("session-keys-");

    private string Stored => string.Concat(folder.GetFiles("*.xml").Select(file => File.ReadAllText(file.FullName)));

    public void Dispose() => folder.Delete(recursive: true);

    private string NewFile(string? content = null)
    {
        var path = Path.Combine(folder.FullName, Path.GetRandomFileName() + ".key");
        File.WriteAllText(path, content ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + "\n");
        return path;
    }

    /// <summary>Starts a host. Each call is a new start, which shares only the folder and the files.</summary>
    private IDataProtector Start(string host, params string[] files)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(files.Select((file, i) => KeyValuePair.Create($"SessionKeys:Files:{i}", (string?)file))).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSessionKeys(configuration, host, required: true, keys => keys.PersistKeysToFileSystem(folder));
        var provider = services.BuildServiceProvider();
        provider.CheckSessionKeys();
        return provider.GetDataProtector("cookie");
    }

    [Fact]
    public void ARestartedHostReadsItsCookiesAndStoresNoReadableKey()
    {
        var file = NewFile();
        var cookie = Start("web", file).Protect("Ada");
        Assert.Equal("Ada", Start("web", file).Unprotect(cookie));
        Assert.Contains("encryptedWithKeyFile", Stored);
        Assert.DoesNotContain("masterKey", Stored);
        Assert.DoesNotContain(File.ReadAllText(file).Trim(), Stored);
        Assert.Single(folder.GetFiles("*.xml"));
    }

    [Fact]
    public void ANewFileGoesFirstWhileTheOldOneStillDecrypts()
    {
        var (old, next) = (NewFile(), NewFile());
        var cookie = Start("web", old).Protect("Ada");
        Assert.Equal("Ada", Start("web", next, old).Unprotect(cookie));
        // Without the old file, the host makes a new key. It starts, and people sign in again.
        var later = Start("web", next);
        Assert.Throws<CryptographicException>(() => later.Unprotect(cookie));
        Assert.Equal("Ben", Start("web", next).Unprotect(later.Protect("Ben")));
    }

    [Fact]
    public void AnotherHostCannotOpenTheStoredKeysEvenWithTheSameFile()
    {
        var file = NewFile();
        var (id, bytes) = new KeyFiles("web", [file]).Encrypt("secret"u8);
        Assert.Equal("secret"u8, new KeyFiles("web", [file]).Decrypt(id, bytes));
        Assert.ThrowsAny<CryptographicException>(() => new KeyFiles("identity", [file]).Decrypt(id, bytes));
        bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => new KeyFiles("web", [file]).Decrypt(id, bytes));
        Assert.Throws<CryptographicException>(() => new KeyFiles("web", [file]).Decrypt(id, bytes.AsSpan(..5)));
    }

    [Fact]
    public void AHostWithoutAUsableFileDoesNotStart()
    {
        Assert.Contains("SessionKeys:Files", Assert.Throws<InvalidOperationException>(() => Start("web")).Message);
        Assert.Contains("can't be read", Assert.Throws<InvalidOperationException>(() => Start("web", Path.Combine(folder.FullName, "missing.key"))).Message);
        foreach (var content in new[] { "", "not base64!", Convert.ToBase64String(new byte[16]), Convert.ToBase64String(new byte[33]) })
        {
            var message = Assert.Throws<InvalidOperationException>(() => Start("web", NewFile(content))).Message;
            Assert.Contains("openssl rand -base64 32", message);
            if (content.Length > 0) Assert.DoesNotContain(content, message);
        }
    }

    [Fact]
    public void AHostThatCannotStoreItsKeysDoesNotStart()
    {
        var file = NewFile();
        var blocked = new DirectoryInfo(NewFile("a file where the folder should be"));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSessionKeys(new ConfigurationBuilder().AddInMemoryCollection([new("SessionKeys:Files:0", file)]).Build(), "web", true, keys => keys.PersistKeysToFileSystem(blocked));
        Assert.ThrowsAny<Exception>(services.BuildServiceProvider().CheckSessionKeys);
    }
}
