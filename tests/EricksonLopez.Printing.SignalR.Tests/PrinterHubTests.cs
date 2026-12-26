// Copyright © Erickson Lopez. MIT License.
namespace EricksonLopez.Printing.SignalR.Tests;

using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing.SignalR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

public sealed class PrinterHubTests
{
    private static HubCallerContext CreateAuthenticatedContext(
        string connectionId = "conn-42",
        string tenantId = "tenant-01",
        string companyId = "company-01",
        string branchId = "branch-01")
    {
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns(connectionId);
        context.Items.Returns(new Dictionary<object, object?>());
        var identity = new ClaimsIdentity(
        [
            new Claim("tenant_id", tenantId),
            new Claim("company_id", companyId),
            new Claim("branch_id", branchId)
        ],
        authenticationType: "Bearer");
        context.User.Returns(new ClaimsPrincipal(identity));
        return context;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RegisterPrinter_NullOrWhitespace_ThrowsArgumentException(string? invalidName)
    {
        var hub = new PrinterHub
        {
            Context = CreateAuthenticatedContext()
        };

        var act = () => hub.RegisterPrinter(invalidName!);

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*Printer name cannot be null or whitespace.*");
    }

    [Fact]
    public async Task RegisterPrinter_ValidName_EnrollsConnectionInTenantScopedNormalizedGroup()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = CreateAuthenticatedContext("conn-42", "Tenant-A", "Company-A", "Branch-1");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await hub.RegisterPrinter("  Kitchen_Printer  ");

        await groups.Received(1).AddToGroupAsync(
            "conn-42",
            "tenant:tenant-a:company:company-a:branch:branch-1:printer:KITCHEN_PRINTER",
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UnregisterPrinter_NullOrWhitespace_ReturnsEarlyWithoutGroupModification(string? invalidName)
    {
        var groups = Substitute.For<IGroupManager>();
        var context = CreateAuthenticatedContext("conn-42");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await hub.UnregisterPrinter(invalidName!);

        await groups.DidNotReceiveWithAnyArgs().RemoveFromGroupAsync(default!, default!, default);
    }

    [Fact]
    public async Task UnregisterPrinter_ValidName_RemovesConnectionFromTenantScopedNormalizedGroup()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = CreateAuthenticatedContext("conn-42", "t1", "c1", "b1");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await hub.UnregisterPrinter("Receipt_01");

        await groups.Received(1).RemoveFromGroupAsync(
            "conn-42",
            "tenant:t1:company:c1:branch:b1:printer:RECEIPT_01",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RegisterPrinterAsync_ValidName_EnrollsConnectionInTenantScopedGroup()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = CreateAuthenticatedContext("conn-99", "t9", "c9", "b9");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await hub.RegisterPrinterAsync("Bar_Printer");

        await groups.Received(1).AddToGroupAsync(
            "conn-99",
            "tenant:t9:company:c9:branch:b9:printer:BAR_PRINTER",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnregisterPrinterAsync_ValidName_RemovesConnectionFromTenantScopedGroup()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = CreateAuthenticatedContext("conn-99", "t9", "c9", "b9");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await hub.UnregisterPrinterAsync("Bar_Printer");

        await groups.Received(1).RemoveFromGroupAsync(
            "conn-99",
            "tenant:t9:company:c9:branch:b9:printer:BAR_PRINTER",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void GetPrinterGroupName_UntrimmedMixedCaseInputs_NormalizesTrimsAndAppliesStrictHierarchy()
    {
        var groupName = PrinterHub.GetPrinterGroupName("  Tenant-1 ", " Company-2 ", " Branch-3 ", "  Thermal-FrontDesk  ");
        groupName.Should().Be("tenant:tenant-1:company:company-2:branch:branch-3:printer:THERMAL-FRONTDESK");
    }

    [Fact]
    public void AddPrintingSignalR_NullServices_ThrowsArgumentNullException()
    {
        var act = () => PrintingSignalRServiceCollectionExtensions.AddPrintingSignalR(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("services");
    }

    [Fact]
    public void AddPrintingSignalR_ValidRegistration_ResolvesHubPrinterDispatcherAndScopeValidator()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPrintingSignalR(opts => opts.MaxPayloadBytes = 512_000);

        var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetService<IHubPrinterDispatcher>();
        var validator = provider.GetService<ITenantPrintScopeValidator>();

        dispatcher.Should().NotBeNull();
        dispatcher.Should().BeOfType<HubPrinterDispatcher>();
        validator.Should().NotBeNull();
        validator.Should().BeOfType<ClaimsTenantPrintScopeValidator>();
    }

    [Fact]
    public void PrintJobMessage_ValidArguments_PropertiesSetAndRetrievedCorrectly()
    {
        var now = new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
        var msg = new PrintJobMessage(
            "job-101",
            "tenant-1",
            "company-1",
            "branch-1",
            "POS-01",
            "Invoice-99",
            "AQIDBA==",
            now,
            "idem-101");

        msg.JobId.Should().Be("job-101");
        msg.TenantId.Should().Be("tenant-1");
        msg.CompanyId.Should().Be("company-1");
        msg.BranchId.Should().Be("branch-1");
        msg.PrinterName.Should().Be("POS-01");
        msg.DocumentName.Should().Be("Invoice-99");
        msg.PayloadBase64.Should().Be("AQIDBA==");
        msg.CreatedAt.Should().Be(now);
        msg.IdempotencyKey.Should().Be("idem-101");
    }

    [Fact]
    public void HubPrinterDispatcher_ConstructorNullGuards_ThrowsArgumentNullException()
    {
        var act = () => new HubPrinterDispatcher(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("hubContext");
    }

    [Fact]
    public async Task RegisterPrinter_WithSynchronizationContext_ConfiguresAwaitFalse()
    {
        var syncContext = new DisallowingSynchronizationContext();
        var groups = Substitute.For<IGroupManager>();
        groups.AddToGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.Run(async () => await Task.Delay(10).ConfigureAwait(false)));

        var context = CreateAuthenticatedContext("conn-42");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await Task.Run(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(syncContext);
            try
            {
                await hub.RegisterPrinter("POS-01").ConfigureAwait(false);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });

        syncContext.WasViolated.Should().BeFalse();
    }

    [Fact]
    public async Task UnregisterPrinter_WithSynchronizationContext_ConfiguresAwaitFalse()
    {
        var syncContext = new DisallowingSynchronizationContext();
        var groups = Substitute.For<IGroupManager>();
        groups.RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.Run(async () => await Task.Delay(10).ConfigureAwait(false)));

        var context = CreateAuthenticatedContext("conn-42");

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        await Task.Run(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(syncContext);
            try
            {
                await hub.UnregisterPrinter("POS-01").ConfigureAwait(false);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });

        syncContext.WasViolated.Should().BeFalse();
    }
}
