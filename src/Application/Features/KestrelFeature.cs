// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Yarp.Application.Features;

public static class KestrelFeature
{
    /// <summary>
    /// Binds the <c>Kestrel</c> configuration section to <see cref="KestrelServerOptions"/>, so server
    /// limits can be set without a custom image (for example <c>Kestrel__Limits__MaxRequestBodySize</c>).
    /// </summary>
    public static IHostApplicationBuilder AddKestrelConfiguration(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection("Kestrel");

        builder.Services.Configure<KestrelServerOptions>(options =>
        {
            section.Bind(options);

            // MinDataRate has get-only properties, which the binder skips, so these two are built here.
            var limits = section.GetSection(nameof(KestrelServerOptions.Limits));
            options.Limits.MinRequestBodyDataRate = BindMinDataRate(
                limits.GetSection(nameof(KestrelServerLimits.MinRequestBodyDataRate)), options.Limits.MinRequestBodyDataRate);
            options.Limits.MinResponseDataRate = BindMinDataRate(
                limits.GetSection(nameof(KestrelServerLimits.MinResponseDataRate)), options.Limits.MinResponseDataRate);
        });

        return builder;
    }

    // A value that isn't configured keeps the current one.
    private static MinDataRate? BindMinDataRate(IConfigurationSection section, MinDataRate? current)
    {
        var bytesPerSecond = section.GetValue<double?>(nameof(MinDataRate.BytesPerSecond));
        var gracePeriod = section.GetValue<TimeSpan?>(nameof(MinDataRate.GracePeriod));

        if (bytesPerSecond is null && gracePeriod is null)
        {
            return current;
        }

        if (current is null && (bytesPerSecond is null || gracePeriod is null))
        {
            throw new InvalidOperationException(
                $"'{section.Path}' needs both {nameof(MinDataRate.BytesPerSecond)} and {nameof(MinDataRate.GracePeriod)} when the rate is not already set.");
        }

        return new MinDataRate(bytesPerSecond ?? current!.BytesPerSecond, gracePeriod ?? current!.GracePeriod);
    }
}
