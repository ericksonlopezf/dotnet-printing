// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Printing.SignalR.Tests;

internal sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _fixedTime;

    public FixedTimeProvider(DateTimeOffset fixedTime)
    {
        _fixedTime = fixedTime;
    }

    public override DateTimeOffset GetUtcNow() => _fixedTime;
}
