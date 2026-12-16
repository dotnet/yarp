// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Model;

namespace Yarp.ReverseProxy.Health;

internal sealed class DestinationHealthUpdater : IDestinationHealthUpdater, IDisposable
{
    private readonly ConditionalWeakTable<DestinationState, PassiveReactivationState> _reactivationStates = new();
    private readonly EntityActionScheduler<DestinationReactivation> _scheduler;
    private readonly IClusterDestinationsUpdater _clusterUpdater;
    private readonly ILogger<DestinationHealthUpdater> _logger;

    public DestinationHealthUpdater(
        TimeProvider timeProvider,
        IClusterDestinationsUpdater clusterDestinationsUpdater,
        ILogger<DestinationHealthUpdater> logger)
    {
        ArgumentNullException.ThrowIfNull(clusterDestinationsUpdater);
        ArgumentNullException.ThrowIfNull(logger);

        _scheduler = new EntityActionScheduler<DestinationReactivation>(Reactivate, autoStart: true, runOnce: true, timeProvider);
        _clusterUpdater = clusterDestinationsUpdater;
        _logger = logger;
    }

    public void SetActive(ClusterState cluster, IEnumerable<NewActiveDestinationHealth> newHealthPairs)
    {
        var changed = false;
        foreach (var newHealthPair in newHealthPairs)
        {
            var destination = newHealthPair.Destination;
            var newHealth = newHealthPair.NewActiveHealth;

            var healthState = destination.Health;
            if (newHealth != healthState.Active)
            {
                healthState.Active = newHealth;
                changed = true;
                if (newHealth == DestinationHealth.Unhealthy)
                {
                    Log.ActiveDestinationHealthStateIsSetToUnhealthy(_logger, destination.DestinationId, cluster.ClusterId);
                }
                else
                {
                    Log.ActiveDestinationHealthStateIsSet(_logger, destination.DestinationId, cluster.ClusterId, newHealth);
                }
            }
        }

        if (changed)
        {
            _clusterUpdater.UpdateAvailableDestinations(cluster);
        }
    }

    public void SetPassive(ClusterState cluster, DestinationState destination, DestinationHealth newHealth, TimeSpan reactivationPeriod)
    {
        _ = SetPassiveAsync(cluster, destination, newHealth, reactivationPeriod);
    }

    internal Task SetPassiveAsync(ClusterState cluster, DestinationState destination, DestinationHealth newHealth, TimeSpan reactivationPeriod)
    {
        var healthState = destination.Health;
        var reactivationState = _reactivationStates.GetValue(destination, static _ => new PassiveReactivationState());
        lock (reactivationState)
        {
            if (newHealth == healthState.Passive)
            {
                return Task.CompletedTask;
            }

            healthState.Passive = newHealth;
            ScheduleReactivation(cluster, destination, reactivationState, ++reactivationState.Generation, newHealth, reactivationPeriod);
        }

        return Task.Factory.StartNew(c => UpdateDestinations(c!), cluster, CancellationToken.None, TaskCreationOptions.RunContinuationsAsynchronously, TaskScheduler.Default);
    }

    private void UpdateDestinations(object cluster)
    {
        _clusterUpdater.UpdateAvailableDestinations((ClusterState)cluster);
    }

    private void ScheduleReactivation(ClusterState cluster, DestinationState destination, PassiveReactivationState reactivationState, long generation, DestinationHealth newHealth, TimeSpan reactivationPeriod)
    {
        var reactivation = new DestinationReactivation(cluster, destination, reactivationState, generation);
        if (newHealth == DestinationHealth.Unhealthy)
        {
            _scheduler.ScheduleEntity(reactivation, reactivationPeriod);
            Log.UnhealthyDestinationIsScheduledForReactivation(_logger, destination.DestinationId, reactivationPeriod);
        }
        else
        {
            _scheduler.UnscheduleEntity(reactivation);
        }
    }

    public void Dispose()
    {
        _scheduler.Dispose();
    }

    private Task Reactivate(DestinationReactivation reactivation)
    {
        var reactivated = false;
        lock (reactivation.State)
        {
            var healthState = reactivation.Destination.Health;
            if (reactivation.State.Generation == reactivation.Generation && healthState.Passive == DestinationHealth.Unhealthy)
            {
                healthState.Passive = DestinationHealth.Unknown;
                reactivation.State.Generation++;
                reactivated = true;
            }
        }

        if (reactivated)
        {
            Log.PassiveDestinationHealthResetToUnknownState(_logger, reactivation.Destination.DestinationId);
            _clusterUpdater.UpdateAvailableDestinations(reactivation.Cluster);
        }

        return Task.CompletedTask;
    }

    private sealed class PassiveReactivationState
    {
        public long Generation;
    }

    private sealed class DestinationReactivation : IEquatable<DestinationReactivation>
    {
        public DestinationReactivation(ClusterState cluster, DestinationState destination, PassiveReactivationState state, long generation)
        {
            Cluster = cluster;
            Destination = destination;
            State = state;
            Generation = generation;
        }

        public ClusterState Cluster { get; }
        public DestinationState Destination { get; }
        public PassiveReactivationState State { get; }
        public long Generation { get; }

        // Generation is a callback validity token, not part of the scheduled destination identity.
        public bool Equals(DestinationReactivation? other) =>
            other is not null && ReferenceEquals(Cluster, other.Cluster) && ReferenceEquals(Destination, other.Destination);

        public override bool Equals(object? obj) => Equals(obj as DestinationReactivation);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Cluster), RuntimeHelpers.GetHashCode(Destination));
    }

    private static class Log
    {
        private static readonly Action<ILogger, string, TimeSpan, Exception?> _unhealthyDestinationIsScheduledForReactivation = LoggerMessage.Define<string, TimeSpan>(
            LogLevel.Warning,
            EventIds.UnhealthyDestinationIsScheduledForReactivation,
            "Destination `{destinationId}` marked as 'Unhealthy` by the passive health check is scheduled for a reactivation in `{reactivationPeriod}`.");

        private static readonly Action<ILogger, string, Exception?> _passiveDestinationHealthResetToUnknownState = LoggerMessage.Define<string>(
            LogLevel.Information,
            EventIds.PassiveDestinationHealthResetToUnknownState,
            "Passive health state of the destination `{destinationId}` is reset to 'Unknown`.");

        private static readonly Action<ILogger, string, string, Exception?> _activeDestinationHealthStateIsSetToUnhealthy = LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            EventIds.ActiveDestinationHealthStateIsSetToUnhealthy,
            "Active health state of destination `{destinationId}` on cluster `{clusterId}` is set to 'Unhealthy'.");

        private static readonly Action<ILogger, string, string, DestinationHealth, Exception?> _activeDestinationHealthStateIsSet = LoggerMessage.Define<string, string, DestinationHealth>(
            LogLevel.Information,
            EventIds.ActiveDestinationHealthStateIsSet,
            "Active health state of destination `{destinationId}` on cluster `{clusterId}` is set to '{newHealthState}'.");

        public static void ActiveDestinationHealthStateIsSetToUnhealthy(ILogger logger, string destinationId, string clusterId)
        {
            _activeDestinationHealthStateIsSetToUnhealthy(logger, destinationId, clusterId, null);
        }

        public static void ActiveDestinationHealthStateIsSet(ILogger logger, string destinationId, string clusterId, DestinationHealth newHealthState)
        {
            _activeDestinationHealthStateIsSet(logger, destinationId, clusterId, newHealthState, null);
        }

        public static void UnhealthyDestinationIsScheduledForReactivation(ILogger logger, string destinationId, TimeSpan reactivationPeriod)
        {
            _unhealthyDestinationIsScheduledForReactivation(logger, destinationId, reactivationPeriod, null);
        }

        public static void PassiveDestinationHealthResetToUnknownState(ILogger logger, string destinationId)
        {
            _passiveDestinationHealthResetToUnknownState(logger, destinationId, null);
        }
    }
}
