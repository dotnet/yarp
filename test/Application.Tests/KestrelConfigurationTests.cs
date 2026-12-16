// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Yarp.Application.Tests;

public class KestrelConfigurationTests
{
    private static KestrelServerLimits GetLimits(Dictionary<string, string?>? config = null)
    {
        using var app = new YarpTestApp();
        if (config is not null)
        {
            app.Configure(config);
        }

        return app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;
    }

    [Fact]
    public void Limits_AreBoundFromConfiguration()
    {
        var limits = GetLimits(new()
        {
            ["Kestrel:Limits:MaxRequestBodySize"] = "1000",
            ["Kestrel:Limits:MaxConcurrentConnections"] = "50",
            ["Kestrel:Limits:RequestHeadersTimeout"] = "00:00:10",
        });

        Assert.Equal(1000, limits.MaxRequestBodySize);
        Assert.Equal(50, limits.MaxConcurrentConnections);
        Assert.Equal(TimeSpan.FromSeconds(10), limits.RequestHeadersTimeout);
    }

    [Fact]
    public void MinDataRates_AreBoundFromConfiguration()
    {
        var limits = GetLimits(new()
        {
            ["Kestrel:Limits:MinRequestBodyDataRate:BytesPerSecond"] = "100",
            ["Kestrel:Limits:MinRequestBodyDataRate:GracePeriod"] = "00:01:00",
            ["Kestrel:Limits:MinResponseDataRate:BytesPerSecond"] = "50",
            ["Kestrel:Limits:MinResponseDataRate:GracePeriod"] = "00:00:30",
        });

        Assert.Equal(100, limits.MinRequestBodyDataRate!.BytesPerSecond);
        Assert.Equal(TimeSpan.FromMinutes(1), limits.MinRequestBodyDataRate.GracePeriod);
        Assert.Equal(50, limits.MinResponseDataRate!.BytesPerSecond);
        Assert.Equal(TimeSpan.FromSeconds(30), limits.MinResponseDataRate.GracePeriod);
    }

    [Fact]
    public void MinDataRate_PartialConfiguration_KeepsTheOtherDefault()
    {
        var defaults = new KestrelServerLimits();

        var limits = GetLimits(new()
        {
            ["Kestrel:Limits:MinRequestBodyDataRate:GracePeriod"] = "00:01:00",
        });

        Assert.Equal(defaults.MinRequestBodyDataRate!.BytesPerSecond, limits.MinRequestBodyDataRate!.BytesPerSecond);
        Assert.Equal(TimeSpan.FromMinutes(1), limits.MinRequestBodyDataRate.GracePeriod);
    }

    [Fact]
    public void Limits_AreBound_AlongsideEndpointAndCertificateSettings()
    {
        // Endpoints and certificates in the same section are read by Kestrel's own configuration
        // loader (for example Aspire's Kestrel__Certificates__Default__Path); binding must skip them.
        var limits = GetLimits(new()
        {
            ["Kestrel:Certificates:Default:Path"] = "/certs/cert.pem",
            ["Kestrel:Certificates:Default:KeyPath"] = "/certs/key.pem",
            ["Kestrel:Endpoints:Http:Url"] = "http://localhost:5000",
            ["Kestrel:Limits:MaxRequestBodySize"] = "1000",
        });

        Assert.Equal(1000, limits.MaxRequestBodySize);
    }

    [Fact]
    public void Limits_WithoutConfiguration_AreKestrelDefaults()
    {
        var defaults = new KestrelServerLimits();

        var limits = GetLimits();

        Assert.Equal(defaults.MaxRequestBodySize, limits.MaxRequestBodySize);
        Assert.Equal(defaults.MinRequestBodyDataRate!.BytesPerSecond, limits.MinRequestBodyDataRate!.BytesPerSecond);
        Assert.Equal(defaults.MinRequestBodyDataRate.GracePeriod, limits.MinRequestBodyDataRate.GracePeriod);
        Assert.Equal(defaults.MinResponseDataRate!.BytesPerSecond, limits.MinResponseDataRate!.BytesPerSecond);
        Assert.Equal(defaults.MinResponseDataRate.GracePeriod, limits.MinResponseDataRate.GracePeriod);
    }
}
