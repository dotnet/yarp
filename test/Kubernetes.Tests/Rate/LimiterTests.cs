// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Yarp.Tests.Common;

namespace Yarp.Kubernetes.Controller.Rate.Tests;

public class LimiterTests
{
    private readonly DateTimeOffset _startTime = new DateTimeOffset(2020, 10, 14, 12, 34, 56, TimeSpan.Zero);

    [Fact]
    public void FirstTokenIsAvailable()
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 1, timeProvider);

        var allowed = limiter.Allow();

        Assert.True(allowed);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    [InlineData(300)]
    public void AsManyAsBurstTokensAreAvailableRightAway(int burst)
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), burst, timeProvider);

        var allowed = new List<bool>();
        foreach (var index in Enumerable.Range(1, burst))
        {
            allowed.Add(limiter.Allow());
        }
        var notAllowed = limiter.Allow();

        Assert.All(allowed, item => Assert.True(item));
        Assert.False(notAllowed);
    }

    [Fact]
    public void TokensBecomeAvailableAtLimitPerSecondRate()
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 50, timeProvider);

        var initiallyAllowed = limiter.AllowN(timeProvider.GetUtcNow(), 50);
        var thenNotAllowed1 = limiter.Allow();

        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        var oneTokenAvailable = limiter.Allow();
        var thenNotAllowed2 = limiter.Allow();

        timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        var twoTokensAvailable1 = limiter.Allow();
        var twoTokensAvailable2 = limiter.Allow();
        var thenNotAllowed3 = limiter.Allow();

        Assert.True(initiallyAllowed);
        Assert.False(thenNotAllowed1);
        Assert.True(oneTokenAvailable);
        Assert.False(thenNotAllowed2);
        Assert.True(twoTokensAvailable1);
        Assert.True(twoTokensAvailable2);
        Assert.False(thenNotAllowed3);
    }

    [Fact]
    public void ReserveTellsYouHowLongToWait()
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 50, timeProvider);

        var initiallyAllowed = limiter.AllowN(timeProvider.GetUtcNow(), 50);
        var thenNotAllowed1 = limiter.Allow();

        var reserveOne = limiter.Reserve();
        var delayOne = reserveOne.Delay();

        var reserveTwoMore = limiter.Reserve(timeProvider.GetUtcNow(), 2);
        var delayTwoMore = reserveTwoMore.Delay();

        timeProvider.Advance(TimeSpan.FromMilliseconds(450));

        var reserveAlreadyAvailable = limiter.Reserve();
        var delayAlreadyAvailable = reserveAlreadyAvailable.Delay();

        var reserveHalfAvailable = limiter.Reserve();
        var delayHalfAvailable = reserveHalfAvailable.Delay();

        Assert.True(initiallyAllowed);
        Assert.False(thenNotAllowed1);
        Assert.True(reserveOne.Ok);
        Assert.Equal(TimeSpan.FromMilliseconds(100), delayOne);
        Assert.True(reserveTwoMore.Ok);
        Assert.Equal(TimeSpan.FromMilliseconds(300), delayTwoMore);
        Assert.True(reserveAlreadyAvailable.Ok);
        Assert.Equal(TimeSpan.Zero, delayAlreadyAvailable);
        Assert.True(reserveHalfAvailable.Ok);
        Assert.Equal(TimeSpan.FromMilliseconds(50), delayHalfAvailable);
    }

    [Fact]
    public async Task WaitAsyncCausesPauseLikeReserve()
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 5, timeProvider);

        for (var i = 0; i < 5; i++)
        {
            Assert.True(limiter.WaitAsync(CancellationToken.None).IsCompletedSuccessfully);
        }

        var waitOne = limiter.WaitAsync(CancellationToken.None);
        Assert.False(waitOne.IsCompleted);
        timeProvider.VerifyTimer(0, TimeSpan.FromMilliseconds(100));
        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        timeProvider.FireTimer(0);
        await waitOne;

        var waitTwoMore = limiter.WaitAsync(2, CancellationToken.None);
        Assert.False(waitTwoMore.IsCompleted);
        timeProvider.VerifyTimer(1, TimeSpan.FromMilliseconds(200));
        timeProvider.Advance(TimeSpan.FromMilliseconds(200));
        timeProvider.FireTimer(1);
        await waitTwoMore;

        timeProvider.Advance(TimeSpan.FromMilliseconds(150));

        Assert.True(limiter.WaitAsync(CancellationToken.None).IsCompletedSuccessfully);

        var waitHalfAvailable = limiter.WaitAsync(CancellationToken.None);
        Assert.False(waitHalfAvailable.IsCompleted);
        timeProvider.VerifyTimer(2, TimeSpan.FromMilliseconds(50));
        timeProvider.Advance(TimeSpan.FromMilliseconds(50));
        timeProvider.FireTimer(2);
        await waitHalfAvailable;
    }

    [Fact]
    public async Task ManyWaitsStackUp()
    {
        var timeProvider = new SignalingTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 1, timeProvider);
        Assert.True(limiter.Allow());

        // Only the first wait gets a reservation. The other one has to try again after 100ms.
        var waitOne = limiter.WaitAsync(CancellationToken.None);
        var waitTwo = limiter.WaitAsync(CancellationToken.None);
        timeProvider.VerifyTimer(0, TimeSpan.FromMilliseconds(100));
        timeProvider.VerifyTimer(1, TimeSpan.FromMilliseconds(100));
        await timeProvider.WaitForTimerAsync();
        await timeProvider.WaitForTimerAsync();

        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        timeProvider.FireTimer(0);
        await waitOne;
        Assert.False(waitTwo.IsCompleted);

        // The retry runs on a continuation, so wait until it has scheduled its next delay.
        timeProvider.FireTimer(1);
        await timeProvider.WaitForTimerAsync();
        Assert.False(waitTwo.IsCompleted);
        timeProvider.VerifyTimer(2, TimeSpan.FromMilliseconds(100));

        timeProvider.Advance(TimeSpan.FromMilliseconds(100));
        timeProvider.FireTimer(2);
        await waitTwo;
    }

    [Fact]
    public async Task WaitAsyncCanBeCanceledDuringDelay()
    {
        var timeProvider = new TestTimeProvider(_startTime);
        var limiter = new Limiter(new Limit(10), 1, timeProvider);
        Assert.True(limiter.Allow());
        using var cancellation = new CancellationTokenSource();

        var wait = limiter.WaitAsync(cancellation.Token);
        Assert.False(wait.IsCompleted);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    private sealed class SignalingTimeProvider : TestTimeProvider
    {
        private readonly SemaphoreSlim _timerCreated = new(0);

        public SignalingTimeProvider(DateTimeOffset initialTime) : base(initialTime)
        {
        }

        public Task WaitForTimerAsync() => _timerCreated.WaitAsync();

        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _timerCreated.Release();
            return timer;
        }
    }
}
