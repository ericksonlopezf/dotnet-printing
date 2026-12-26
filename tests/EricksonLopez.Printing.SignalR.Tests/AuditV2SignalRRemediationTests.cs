// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Result;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.SignalR.Tests;

public sealed class AuditV2SignalRRemediationTests
{
    [Fact]
    public void SEC_SIG_02_ValidateCaller_WhenBranchClaimIsMissing_FailsClosedUnlessExplicitlyOptedIn()
    {
        var validator = new ClaimsTenantPrintScopeValidator();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "tenant-1"),
            new Claim("company_id", "company-1")
        ], "Bearer"));

        var result = validator.ValidateCaller(principal, "tenant-1", "company-1", "branch-victim", "POS-01");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("PrinterHub.MissingBranchClaim");
        result.Error.Type.Should().Be(ErrorType.Unauthorized);

        // Opt-in company-wide branch access succeeds within same tenant and company
        var optInValidator = new ClaimsTenantPrintScopeValidator(Options.Create(new PrinterHubOptions
        {
            AllowCompanyWideBranchAccess = true
        }));
        var allowed = optInValidator.ValidateCaller(principal, "tenant-1", "company-1", "branch-victim", "POS-01");
        allowed.IsSuccess.Should().BeTrue();
        allowed.Value.ToGroupName().Should().Be("tenant:tenant-1:company:company-1:branch:branch-victim:printer:POS-01");

        // Null option collections fail closed cleanly without NullReferenceException
        var nullOptsValidator = new ClaimsTenantPrintScopeValidator(Options.Create(new PrinterHubOptions
        {
            TenantClaimTypes = [" ", "tenant_id"],
            CompanyClaimTypes = null!,
            RequiredPermissions = null!
        }));
        var nullCompanyResult = nullOptsValidator.ValidateCaller(principal, "tenant-1", "company-1", "branch-1", "POS-01");
        nullCompanyResult.IsFailure.Should().BeTrue();
        nullCompanyResult.Error.Code.Should().Be("PrinterHub.MissingCompanyClaim");
    }

    [Fact]
    public void PrintAgentScope_RejectsInvisibleFormatChars_MaxLength129_And_IsTurkishCultureInvariant()
    {
        PrintAgentScope.Create("t\u200B1", "c1", "b1", "P1").IsFailure.Should().BeTrue();
        PrintAgentScope.Create("t1", "c\u20281", "b1", "P1").IsFailure.Should().BeTrue();
        PrintAgentScope.Create("t1", "c1", "b\u20291", "P1").IsFailure.Should().BeTrue();
        PrintAgentScope.Create(new string('a', 129), "c1", "b1", "P1").IsFailure.Should().BeTrue();
        PrintAgentScope.Create(new string('a', 128), "c1", "b1", "P1").IsSuccess.Should().BeTrue();

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            var scope = PrintAgentScope.Create("TENANT-I", "COMPANY-I", "BRANCH-I", "receipt_i");
            scope.IsSuccess.Should().BeTrue();
            scope.Value.ToGroupName().Should().Be("tenant:tenant-i:company:company-i:branch:branch-i:printer:RECEIPT_I");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task CONC_SIG_03_PrinterHub_ParallelGroupMutationsAndAuditLogging_AreThreadSafe()
    {
        var groups = Substitute.For<IGroupManager>();
        var logger = Substitute.For<ILogger<PrinterHub>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var items = new Dictionary<object, object?>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-parallel");
        context.Items.Returns(items);
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1")
        ], "Bearer")));

        var hub = new PrinterHub(ClaimsTenantPrintScopeValidator.Default, logger)
        {
            Context = context,
            Groups = groups
        };

        var tasks = new List<Task>(40);
        for (var i = 0; i < 20; i++)
        {
            var idx = i;
            tasks.Add(Task.Run(() => hub.RegisterPrinter($"POS-{idx}")));
            tasks.Add(Task.Run(() => hub.UnregisterPrinter($"POS-{idx % 5}")));
        }

        await Task.WhenAll(tasks);
        await hub.OnDisconnectedAsync(null);

        // Verify security audit logging on rejected operations
        var actForbidden = () => hub.RegisterPrinterScoped("other-tenant", "c1", "b1", "POS-01");
        await actForbidden.Should().ThrowAsync<HubException>();

        var actUnregForbidden = () => hub.UnregisterPrinterScoped("other-tenant", "c1", "b1", "POS-01");
        await actUnregForbidden.Should().ThrowAsync<HubException>();

        logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task AddPrintingSignalR_WithoutTimeProviderRegistered_StillAppliesConfiguredPrinterHubOptions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddPrintingSignalR(opt =>
        {
            opt.MaxPayloadBytes = 8;
        });

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IHubPrinterDispatcher>();

        var oversized = new RawPrintDocument(new byte[32], "OversizedViaDi");
        var result = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", oversized);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.PayloadTooLarge);

        // Non-positive MaxPayloadBytes returns InvalidOptions
        var badDispatcher = new HubPrinterDispatcher(
            provider.GetRequiredService<IHubContext<PrinterHub, IPrinterHubClient>>(),
            TimeProvider.System,
            Options.Create(new PrinterHubOptions { MaxPayloadBytes = 0 }),
            logger: null);
        var badOptsResult = await badDispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", new RawPrintDocument([0x01]));
        badOptsResult.IsFailure.Should().BeTrue();
        badOptsResult.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
    }

    [Fact]
    public async Task HubPrinterDispatcher_UuidV7Monotonicity_And_PreEpochTimestamp_AreRfc9562Compliant()
    {
        var preEpochTime = new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var preEpochId = HubPrinterDispatcher.CreateSortableJobId(preEpochTime);
        preEpochId.Should().HaveLength(32);
        preEpochId[12].Should().Be('7');
        preEpochId[..12].Should().Be("000000000000");

        var baseTs = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);
        string? previous = null;
        for (var i = 0; i < 200; i++)
        {
            var id = HubPrinterDispatcher.CreateSortableJobId(baseTs.AddMilliseconds(i));
            id.Should().HaveLength(32);
            id[12].Should().Be('7');
            "89ab".Should().Contain(id[16].ToString());
            if (previous is not null)
            {
                string.CompareOrdinal(id, previous).Should().BePositive();
            }

            previous = id;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        services.AddSingleton<TimeProvider>(new PreEpochTimeProvider(preEpochTime));
        services.AddPrintingSignalR();

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IHubPrinterDispatcher>();

        var result = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-01", new RawPrintDocument([0x1B, 0x40], "PreEpochDoc"));
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task SignalRValidatorAndHub_AllAuthAndGroupManagementBranches_AreCovered()
    {
        var validator = new ClaimsTenantPrintScopeValidator();
        validator.ValidateCaller(null, "t1", "c1", "b1", "P1").Error.Code.Should().Be("PrinterHub.Unauthenticated");
        validator.ResolveCallerScope(null, "P1").Error.Code.Should().Be("PrinterHub.Unauthenticated");

        var noTenantUser = new ClaimsPrincipal(new ClaimsIdentity([new Claim("company_id", "c1")], "TestAuth"));
        validator.ValidateCaller(noTenantUser, "t1", "c1", "b1", "P1").Error.Code.Should().Be("PrinterHub.MissingTenantClaim");
        validator.ResolveCallerScope(noTenantUser, "P1").Error.Code.Should().Be("PrinterHub.MissingTenantClaim");

        var noCompanyUser = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", "t1")], "TestAuth"));
        validator.ValidateCaller(noCompanyUser, "t1", "c1", "b1", "P1").Error.Code.Should().Be("PrinterHub.MissingCompanyClaim");
        validator.ResolveCallerScope(noCompanyUser, "P1").Error.Code.Should().Be("PrinterHub.MissingCompanyClaim");

        var noBranchUser = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", "t1"), new Claim("company_id", "c1")], "TestAuth"));
        validator.ResolveCallerScope(noBranchUser, "P1", branchId: null).Error.Code.Should().Be("PrinterScope.InvalidBranch");

        var validUser = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1")
        ], "TestAuth"));

        var hubLogger = Substitute.For<ILogger<PrinterHub>>();
        using var singleArgHub = new PrinterHub(validator);
        singleArgHub.Should().NotBeNull();

        using var hub = new PrinterHub(validator, hubLogger);
        var context = Substitute.For<HubCallerContext>();
        var items = new Dictionary<object, object?>();
        context.ConnectionId.Returns("conn-branch-1");
        context.Items.Returns(items);
        context.User.Returns(validUser);
        var groups = Substitute.For<IGroupManager>();
        hub.Context = context;
        hub.Groups = groups;

        await hub.Invoking(h => h.RegisterPrinterScoped("t1", "c1", "b1", " ")).Should().ThrowAsync<ArgumentException>();
        await hub.RegisterPrinterScoped("t1", "c1", "b1", "POS-01");
        await hub.UnregisterPrinterScoped("t1", "c1", "b1", " ");
        await hub.UnregisterPrinterScoped("t1", "c1", "b1", "POS-01");

        await hub.RegisterPrinterAsync("POS-02");
        await hub.UnregisterPrinter(" ");
        await hub.UnregisterPrinterAsync("POS-02");

        // Trigger logger warning branches on unauthorized/cross-tenant unregister & register
        await hub.Invoking(h => h.RegisterPrinter("POS-01", "wrong-branch")).Should().ThrowAsync<HubException>();
        await hub.Invoking(h => h.RegisterPrinterScoped("wrong-tenant", "c1", "b1", "POS-01")).Should().ThrowAsync<HubException>();
        await hub.Invoking(h => h.UnregisterPrinter("POS-01", "wrong-branch")).Should().ThrowAsync<HubException>();
        await hub.Invoking(h => h.UnregisterPrinterScoped("wrong-tenant", "c1", "b1", "POS-01")).Should().ThrowAsync<HubException>();

        var badGroupAct = () => PrinterHub.GetPrinterGroupName("bad:tenant", "c1", "b1", "P1");
        badGroupAct.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task SignalR_LoggerMessages_FallbackClaims_GroupLifecycle_And_Boundaries_KillMutants()
    {
        // DI null guard and parameterless AddPrintingSignalR options registration
        IServiceCollection? nullServices = null;
        var actNullDi = () => nullServices!.AddPrintingSignalR();
        actNullDi.Should().Throw<ArgumentNullException>();

        var defaultServices = new ServiceCollection();
        defaultServices.AddLogging();
        defaultServices.AddPrintingSignalR();
        await using (var sp = defaultServices.BuildServiceProvider())
        {
            sp.GetRequiredService<IOptions<PrinterHubOptions>>().Value.MaxPayloadBytes.Should().Be(1_048_576);
        }

        // Fallback claim names ("tid", "cid", "bid") when primary claimType list contains null/whitespace entries
        var validator = new ClaimsTenantPrintScopeValidator(Options.Create(new PrinterHubOptions
        {
            TenantClaimTypes = [null!, "   ", "tenant_id", "tid"],
            CompanyClaimTypes = [null!, "company_id", "cid"],
            BranchClaimTypes = ["", "branch_id", "bid"]
        }));
        var fallbackUser = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("   ", "poison"),
            new Claim("tenant_id", "   "),
            new Claim("tid", "t-alt"),
            new Claim("cid", "c-alt"),
            new Claim("bid", "b-alt")
        ], "TestAuth"));
        var resolvedAlt = validator.ResolveCallerScope(fallbackUser, "POS-ALT");
        resolvedAlt.IsSuccess.Should().BeTrue();
        resolvedAlt.Value.ToGroupName().Should().Be("tenant:t-alt:company:c-alt:branch:b-alt:printer:POS-ALT");

        // PrintAgentScope created via factory is never empty
        resolvedAlt.Value.IsEmpty.Should().BeFalse();

        // HubPrinterDispatcher null request, exact MaxPayloadBytes == length success, UnixEpoch boundary, and CapturingLogger messages
        var dispLog = new CapturingLogger<HubPrinterDispatcher>();
        var hubContext = Substitute.For<IHubContext<PrinterHub, IPrinterHubClient>>();
        var clientProxy = Substitute.For<IPrinterHubClient>();
        clientProxy.OnPrintJobReceived(Arg.Any<PrintJobMessage>()).Returns(Task.CompletedTask);
        hubContext.Clients.Group(Arg.Any<string>()).Returns(clientProxy);

        var dispatcher = new HubPrinterDispatcher(
            hubContext,
            new PreEpochTimeProvider(DateTimeOffset.UnixEpoch),
            Options.Create(new PrinterHubOptions { MaxPayloadBytes = 4 }),
            dispLog);

        await dispatcher.Invoking(d => d.DispatchAsync(null!)).Should().ThrowAsync<ArgumentNullException>();

        // Rejected scope logs warning
        dispLog.Messages.Clear();
        (await dispatcher.DispatchAsync("bad:t", "c1", "b1", "P1", new RawPrintDocument([1]))).IsFailure.Should().BeTrue();
        dispLog.Messages.Should().ContainSingle().Which.Should().Contain("Dispatch rejected");

        // Payload == MaxPayloadBytes (4 == 4) SUCCEEDS and logs started + success; UnixEpoch timestamp produces 000000000000 prefix
        PrintJobMessage? sentMsg = null;
        clientProxy.OnPrintJobReceived(Arg.Do<PrintJobMessage>(m => sentMsg = m)).Returns(Task.CompletedTask);
        dispLog.Messages.Clear();
        (await dispatcher.DispatchAsync("t1", "c1", "b1", "P1", new RawPrintDocument([1, 2, 3, 4]))).IsSuccess.Should().BeTrue();
        sentMsg!.JobId[..12].Should().Be("000000000000");
        dispLog.Messages.Should().HaveCount(2);
        dispLog.Messages[0].Should().Contain("Dispatching print job");
        dispLog.Messages[1].Should().Contain("Successfully dispatched");

        // Payload == MaxPayloadBytes + 1 (5 > 4) FAILS and logs warning
        dispLog.Messages.Clear();
        (await dispatcher.DispatchAsync("t1", "c1", "b1", "P1", new RawPrintDocument([1, 2, 3, 4, 5]))).Error.Code.Should().Be(PrintingErrorCodes.PayloadTooLarge);
        dispLog.Messages.Should().ContainSingle().Which.Should().Contain("exceeds maximum");

        // Transport exception logs started + error
        dispLog.Messages.Clear();
        clientProxy.OnPrintJobReceived(Arg.Any<PrintJobMessage>()).Returns<Task>(_ => throw new InvalidOperationException("bus down"));
        (await dispatcher.DispatchAsync("t1", "c1", "b1", "P1", new RawPrintDocument([1, 2]))).Error.Code.Should().Be(PrintingErrorCodes.DispatchError);
        dispLog.Messages.Should().HaveCount(2);
        dispLog.Messages[1].Should().Contain("Failed to dispatch");

        // PrinterHub unauthenticated OnConnectedAsync log + abort, group lifecycle tracking, null Context.Items safety, and exception messages
        var hubLog = new CapturingLogger<PrinterHub>();
        using var hub = new PrinterHub(validator, hubLog);
        var context = Substitute.For<HubCallerContext>();
        var groups = Substitute.For<IGroupManager>();
        var items = new Dictionary<object, object?>();
        context.ConnectionId.Returns("conn-m1");
        context.Items.Returns(items);
        context.User.Returns((ClaimsPrincipal?)null);
        hub.Context = context;
        hub.Groups = groups;

        await hub.OnConnectedAsync();
        context.Received(1).Abort();
        hubLog.Messages.Should().ContainSingle().Which.Should().Contain("Aborted unauthenticated");

        // Authenticated OnConnectedAsync & OnDisconnectedAsync with 0 joined groups
        context.ClearReceivedCalls();
        context.User.Returns(fallbackUser);
        await hub.OnConnectedAsync();
        context.DidNotReceive().Abort();
        await hub.OnDisconnectedAsync(null);
        await groups.DidNotReceive().RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        // RegisterPrinterScoped -> UnregisterPrinterScoped removes from tracked set so OnDisconnectedAsync does NOT remove again
        var expectedGroup = "tenant:t-alt:company:c-alt:branch:b-alt:printer:P-1";
        await hub.RegisterPrinterScoped("t-alt", "c-alt", "b-alt", "P-1");
        await groups.Received(1).AddToGroupAsync("conn-m1", expectedGroup, Arg.Any<CancellationToken>());
        await hub.UnregisterPrinterScoped("t-alt", "c-alt", "b-alt", "P-1");
        await groups.Received(1).RemoveFromGroupAsync("conn-m1", expectedGroup, Arg.Any<CancellationToken>());

        groups.ClearReceivedCalls();
        await hub.OnDisconnectedAsync(null);
        await groups.DidNotReceive().RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        // RegisterPrinter -> OnDisconnectedAsync removes once and clears set so 2nd OnDisconnectedAsync does NOT remove again
        await hub.RegisterPrinter("P-2");
        await hub.OnDisconnectedAsync(null);
        await groups.Received(1).RemoveFromGroupAsync("conn-m1", "tenant:t-alt:company:c-alt:branch:b-alt:printer:P-2", Arg.Any<CancellationToken>());
        groups.ClearReceivedCalls();
        await hub.OnDisconnectedAsync(null);
        await groups.DidNotReceive().RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        // RegisterPrinter -> UnregisterPrinter removes from tracked set so OnDisconnectedAsync does NOT remove again
        await hub.RegisterPrinter("P-3");
        await hub.UnregisterPrinter("P-3");
        groups.ClearReceivedCalls();
        await hub.OnDisconnectedAsync(null);
        await groups.DidNotReceive().RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        // Null Context.Items safety on TrackGroupAddition / TrackGroupRemoval / OnDisconnectedAsync
        context.Items.Returns((IDictionary<object, object?>)null!);
        await hub.RegisterPrinter("P-NULL");
        await hub.UnregisterPrinter("P-NULL");
        await hub.OnDisconnectedAsync(null);

        // Non-empty warning logs and exception messages on rejected calls
        context.Items.Returns(items);
        hubLog.Messages.Clear();
        await hub.Invoking(h => h.RegisterPrinterScoped("t-alt", "c-alt", "b-alt", " ")).Should().ThrowAsync<ArgumentException>().WithMessage("*Printer name*");
        await hub.Invoking(h => h.RegisterPrinter("P1", "other-b")).Should().ThrowAsync<HubException>().WithMessage("Forbidden:*");
        await hub.Invoking(h => h.RegisterPrinterScoped("other-t", "c-alt", "b-alt", "P1")).Should().ThrowAsync<HubException>().WithMessage("Forbidden:*");
        await hub.Invoking(h => h.UnregisterPrinter("P1", "other-b")).Should().ThrowAsync<HubException>().WithMessage("Forbidden:*");
        await hub.Invoking(h => h.UnregisterPrinterScoped("other-t", "c-alt", "b-alt", "P1")).Should().ThrowAsync<HubException>().WithMessage("Forbidden:*");
        hubLog.Messages.Should().HaveCount(4);
        hubLog.Messages.Should().OnlyContain(m => m.Contains("Rejected"));

        // Verify RegisterPrinterScoped tracks group for OnDisconnectedAsync AND ConfigureAwait(false) prevents sync-over-async deadlock under a non-pumping SynchronizationContext
        groups.ClearReceivedCalls();
        groups.AddToGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.Delay(5));
        groups.RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.Delay(5));

        var completedWithoutDeadlock = await Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NonPumpingSynchronizationContext());
            try
            {
                return hub.RegisterPrinterScoped("t-alt", "c-alt", "b-alt", "P-SYNC-1").Wait(500)
                    && hub.UnregisterPrinterScoped("t-alt", "c-alt", "b-alt", "P-SYNC-1").Wait(500)
                    && hub.RegisterPrinterScoped("t-alt", "c-alt", "b-alt", "P-SYNC-DISC").Wait(500)
                    && hub.OnDisconnectedAsync(null).Wait(500);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });

        completedWithoutDeadlock.Should().BeTrue();
        await groups.Received(1).RemoveFromGroupAsync("conn-m1", "tenant:t-alt:company:c-alt:branch:b-alt:printer:P-SYNC-DISC", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ValidateCaller_DefaultClaimAliasesAndPermissionConjunction_EnforcesExactClaimTypeAndValue()
    {
        var defaultValidator = new ClaimsTenantPrintScopeValidator();
        var secondaryAliasPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tid", "t-def"),
            new Claim("cid", "c-def"),
            new Claim("bid", "b-def")
        ], "TestAuth"));

        var aliasResult = defaultValidator.ValidateCaller(secondaryAliasPrincipal, "t-def", "c-def", "b-def", "POS-DEF");
        aliasResult.IsSuccess.Should().BeTrue();
        aliasResult.Value.ToGroupName().Should().Be("tenant:t-def:company:c-def:branch:b-def:printer:POS-DEF");

        var permValidator = new ClaimsTenantPrintScopeValidator(Options.Create(new PrinterHubOptions
        {
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:write" }
        }));

        var wrongValuePrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1"),
            new Claim("permission", "printing:other")
        ], "TestAuth"));
        permValidator.ValidateCaller(wrongValuePrincipal, "t1", "c1", "b1", "POS-1")
            .Error.Code.Should().Be("PrinterHub.InsufficientPermissions");

        var wrongClaimTypePrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1"),
            new Claim("role", "printing:write")
        ], "TestAuth"));
        permValidator.ValidateCaller(wrongClaimTypePrincipal, "t1", "c1", "b1", "POS-1")
            .Error.Code.Should().Be("PrinterHub.InsufficientPermissions");
    }

    [Fact]
    public async Task DispatchAsync_DocumentIdempotencyKeyFallbackAndWhitespace_ResolvesTrimmedKeyOrUuidV7()
    {
        var hubContext = Substitute.For<IHubContext<PrinterHub, IPrinterHubClient>>();
        var clientProxy = Substitute.For<IPrinterHubClient>();
        PrintJobMessage? captured = null;
        clientProxy.OnPrintJobReceived(Arg.Do<PrintJobMessage>(m => captured = m)).Returns(Task.CompletedTask);
        hubContext.Clients.Group(Arg.Any<string>()).Returns(clientProxy);

        var dispatcher = new HubPrinterDispatcher(hubContext);

        var docWithKey = new RawPrintDocument([0x1B, 0x40], "DocWithIdem", idempotencyKey: "  doc-idem-99  ");
        var resWithKey = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-1", docWithKey, idempotencyKey: null);
        resWithKey.IsSuccess.Should().BeTrue();
        captured.Should().NotBeNull();
        captured!.JobId.Should().Be("doc-idem-99");
        captured.IdempotencyKey.Should().Be("doc-idem-99");

        var docWhitespaceKey = new RawPrintDocument([0x1B, 0x40], "DocWhitespaceIdem", idempotencyKey: "   ");
        var resWhitespace = await dispatcher.DispatchAsync("t1", "c1", "b1", "POS-1", docWhitespaceKey, idempotencyKey: null);
        resWhitespace.IsSuccess.Should().BeTrue();
        captured.JobId.Should().HaveLength(32);
    }

    [Fact]
    public async Task RegisterPrinter_CustomScopeValidatorInjectedInConstructor_UsesInjectedValidatorInsteadOfDefault()
    {
        var customScope = PrintAgentScope.Create("custom-t", "custom-c", "custom-b", "POS-CUSTOM").Value;
        var customValidator = Substitute.For<ITenantPrintScopeValidator>();
        customValidator.ResolveCallerScope(Arg.Any<ClaimsPrincipal?>(), "POS-CUSTOM", null)
            .Returns(Result<PrintAgentScope>.Success(customScope));

        var groups = Substitute.For<IGroupManager>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-custom-validator");
        context.Items.Returns(new Dictionary<object, object?>());
        context.User.Returns((ClaimsPrincipal?)null);

        using var hub = new PrinterHub(customValidator)
        {
            Context = context,
            Groups = groups
        };

        await hub.RegisterPrinter("POS-CUSTOM");

        await groups.Received(1).AddToGroupAsync(
            "conn-custom-validator",
            "tenant:custom-t:company:custom-c:branch:custom-b:printer:POS-CUSTOM",
            Arg.Any<CancellationToken>());
    }

    private sealed class NonPumpingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Drops posted continuations to simulate a blocked UI/request thread.
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class PreEpochTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
