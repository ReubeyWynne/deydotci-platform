using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Deydotci.Identity.SignIn;

public class ProviderSignInTests
{
    private static readonly Providers Registered = new([new("harbour", "Harbour", ["harbour.example"]), new("meridian", "Meridian", ["Meridian.example", "mdn.example"])]);

    [Theory]
    [Verifies(typeof(Providers), nameof(Providers.ForEmail))]
    [InlineData("ada@harbour.example", "harbour")]
    [InlineData(" Mia@MERIDIAN.example ", "meridian")]
    [InlineData("mia@mdn.example", "meridian")]
    [InlineData("ada@sub.harbour.example", null)]
    [InlineData("ada@notharbour.example", null)]
    [InlineData("ada@evil.example@harbour.example", null)]
    [InlineData("@harbour.example", null)]
    [InlineData("harbour.example", null)]
    [InlineData("", null)]
    public void OnlyAnExactDomainLeadsToAProvider(string email, string? expected) => Assert.Equal(expected, Registered.ForEmail(email)?.Key);

    [Fact]
    [Verifies(typeof(ProviderSignIn), nameof(ProviderSignIn.AddProviders))]
    public void TwoProvidersCannotShareADomain()
    {
        var settings = new Dictionary<string, string?>();
        foreach (var key in new[] { "harbour", "meridian" })
        {
            settings[$"Auth:Providers:{key}:Name"] = key;
            settings[$"Auth:Providers:{key}:Authority"] = $"https://{key}.example";
            settings[$"Auth:Providers:{key}:ClientId"] = "deydotci";
            settings[$"Auth:Providers:{key}:Domains:0"] = "same.example";
        }
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAuthentication().AddProviders(configuration));
    }
}
