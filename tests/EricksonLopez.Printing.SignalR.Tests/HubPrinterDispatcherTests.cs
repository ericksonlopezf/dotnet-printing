// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.SignalR.Tests;

public sealed class HubPrinterDispatcherTests
{
    private readonly IHubContext<PrinterHub, IPrinterHubClient> _hubContext = Substitute.For<IHubContext<PrinterHub, IPrinterHubClient>>();
    private readonly IHubClients<IPrinterHubClient> _hubClients = Substitute.For<IHubClients<IPrinterHubClient>>();
    private readonly IPrinterHubClient _clientProxy = Substitute.For<IPrinterHubClient>();

    public HubPrinterDispatcherTests()
    {
        _hubContext.Clients.Returns(_hubClients);
        _hubClients.Group(Arg.Any<string>()).Returns(_clientProxy);
    }

    [Fact]
    public async Task DispatchAsync_ValidDocument_SendsPrintJobMessageToTenantIsolatedGroup()
    {
        var fixedTime = new DateTimeOffset(2026, 9, 4, 15, 30, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedTime);
        var logger = Substitute.For<ILogger<HubPrinterDispatcher>>();
        var dispatcher = new HubPrinterDispatcher(_hubContext, timeProvider, logger);
        var doc = new RawPrintDocument(Encoding.UTF8.GetBytes("Test"), "Receipt");

        var result = await dispatcher.DispatchAsync("tenant-1", "company-1", "branch-1", "POS-01", doc);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue();
        _hubClients.Received(1).Group("tenant:tenant-1:company:company-1:branch:branch-1:printer:POS-01");
        await _clientProxy.Received(1).OnPrintJobReceived(
            Arg.Is<PrintJobMessage>(m =>
                m.JobId.Length == 32 &&
                m.IdempotencyKey == m.JobId &&
                m.TenantId == "tenant-1" &&
                m.CompanyId == "company-1" &&
                m.BranchId == "branch-1" &&
                m.PrinterName == "POS-01" &&
                m.DocumentName == "Receipt" &&
                m.PayloadBase64 == Convert.ToBase64String(Encoding.UTF8.GetBytes("Test")) &&
                m.CreatedAt == fixedTime));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad:delimiter")]
    public async Task DispatchAsync_InvalidPrinterName_ReturnsValidationError(string? invalidName)
    {
        var logger = Substitute.For<ILogger<HubPrinterDispatcher>>();
        var dispatcher = new HubPrinterDispatcher(_hubContext, null, logger);
        var doc = new RawPrintDocument(Encoding.UTF8.GetBytes("Test"));

        var result = await dispatcher.DispatchAsync("t1", "c1", "b1", invalidName!, doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Printer.InvalidName");
    }

    [Fact]
    public async Task DispatchAsync_PayloadExceedsMaxLimit_ReturnsPayloadTooLargeError()
    {
        var opts = Options.Create(new PrinterHubOptions { MaxPayloadBytes = 16 });
        var dispatcher = new HubPrinterDispatcher(_hubContext, null, opts, null);
        var doc = new RawPrintDocument(new byte[32], "Oversized");

        var result = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Printer.PayloadTooLarge");
        await _clientProxy.DidNotReceiveWithAnyArgs().OnPrintJobReceived(default!);
    }

    [Fact]
    public async Task DispatchAsync_NullDocument_ThrowsArgumentNullException()
    {
        var dispatcher = new HubPrinterDispatcher(_hubContext);
        var act = () => dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", null!);
        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task DispatchAsync_ScopedRequest_PropagatesExplicitIdempotencyKey()
    {
        var fixedTime = new DateTimeOffset(2026, 9, 4, 15, 30, 0, TimeSpan.Zero);
        var dispatcher = new HubPrinterDispatcher(_hubContext, new FixedTimeProvider(fixedTime));
        var doc = new RawPrintDocument(Encoding.UTF8.GetBytes("Test"), "Receipt", "doc-idem");
        var req = new ScopedPrintJobRequest("TenantA", "CompanyA", "BranchA", "POS-01", doc, "req-idem-override");

        var result = await dispatcher.DispatchAsync(req);

        result.IsSuccess.Should().BeTrue();
        await _clientProxy.Received(1).OnPrintJobReceived(
            Arg.Is<PrintJobMessage>(m =>
                m.JobId == "req-idem-override" &&
                m.IdempotencyKey == "req-idem-override" &&
                m.TenantId == "tenanta" &&
                m.CompanyId == "companya" &&
                m.BranchId == "brancha"));
    }

    [Fact]
    public async Task DispatchAsync_WhenHubThrowsException_ReturnsUnavailableError()
    {
        var logger = Substitute.For<ILogger<HubPrinterDispatcher>>();
        _clientProxy.When(c => c.OnPrintJobReceived(Arg.Any<PrintJobMessage>()))
            .Do(_ => throw new InvalidOperationException("SignalR connection pool exhausted"));

        var dispatcher = new HubPrinterDispatcher(_hubContext, null, logger);
        var doc = new RawPrintDocument([0x1B, 0x40], "Receipt");

        var result = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Printer.DispatchError");
        result.Error.Description.Should().Contain("SignalR connection pool exhausted");
    }

    [Fact]
    public async Task DispatchAsync_PreCancelledToken_ThrowsOperationCanceledExceptionImmediately()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var dispatcher = new HubPrinterDispatcher(_hubContext);
        var doc = new RawPrintDocument([0x1B, 0x40], "Receipt");

        var act = () => dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", doc, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await _clientProxy.DidNotReceiveWithAnyArgs().OnPrintJobReceived(default!);
    }

    [Fact]
    public async Task DispatchAsync_WithSynchronizationContext_ConfiguresAwaitFalse()
    {
        var syncContext = new DisallowingSynchronizationContext();
        var yieldingClient = Substitute.For<IPrinterHubClient>();
        yieldingClient.OnPrintJobReceived(Arg.Any<PrintJobMessage>()).Returns(_ => Task.Run(async () =>
        {
            await Task.Delay(10).ConfigureAwait(false);
        }));

        var hubClients = Substitute.For<IHubClients<IPrinterHubClient>>();
        hubClients.Group(Arg.Any<string>()).Returns(yieldingClient);
        var hubContext = Substitute.For<IHubContext<PrinterHub, IPrinterHubClient>>();
        hubContext.Clients.Returns(hubClients);

        var dispatcher = new HubPrinterDispatcher(hubContext);
        var doc = new RawPrintDocument(Encoding.UTF8.GetBytes("Test"), "Receipt");

        await Task.Run(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(syncContext);
            try
            {
                var result = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", doc).ConfigureAwait(false);
                result.IsSuccess.Should().BeTrue();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });

        syncContext.WasViolated.Should().BeFalse();
    }
}
