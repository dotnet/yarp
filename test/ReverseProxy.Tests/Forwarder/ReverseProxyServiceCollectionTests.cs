// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Yarp.ReverseProxy.Configuration;

namespace Yarp.ReverseProxy.Forwarder;

public class ReverseProxyServiceCollectionTests
{

    [Fact]
    public void ConfigureHttpClient_Works()
    {
        new ServiceCollection()
            .AddReverseProxy()
            .ConfigureHttpClient((_, _) => { });
    }

    [Fact]
    public void ConfigureHttpClient_ThrowIfCustomServiceAdded()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            new ServiceCollection()
                .AddSingleton<IForwarderHttpClientFactory, CustomForwarderHttpClientFactory>()
                .AddReverseProxy()
                .ConfigureHttpClient((_, _) => { });
        });
    }

    [Theory]
    [InlineData("value1", false)]
    [InlineData("value2", true)]
    public void ConfigureHttpClient_SameHttpClientConfig_CallbackRunsOnlyIfMetadataChanged(string newValue, bool metadataChanged)
    {
        var calls = 0;
        var services = new ServiceCollection().AddLogging();
        services.AddReverseProxy().ConfigureHttpClient((_, _) => calls++);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IForwarderHttpClientFactory>();

        var oldMetadata = new Dictionary<string, string> { { "key", "value1" } };
        var oldClient = factory.CreateClient(new ForwarderHttpClientContext
        {
            NewConfig = HttpClientConfig.Empty,
            NewMetadata = oldMetadata,
        });
        Assert.Equal(1, calls);

        var newClient = factory.CreateClient(new ForwarderHttpClientContext
        {
            OldConfig = HttpClientConfig.Empty,
            OldMetadata = oldMetadata,
            OldClient = oldClient,
            NewConfig = HttpClientConfig.Empty,
            NewMetadata = new Dictionary<string, string> { { "key", newValue } },
        });

        Assert.Equal(metadataChanged ? 2 : 1, calls);
        Assert.Equal(metadataChanged, !ReferenceEquals(oldClient, newClient));
    }

    private class CustomForwarderHttpClientFactory : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context)
        {
            throw new NotImplementedException();
        }
    }
}
