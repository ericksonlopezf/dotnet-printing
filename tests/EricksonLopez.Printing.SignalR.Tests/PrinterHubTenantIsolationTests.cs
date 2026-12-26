// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.SignalR.Tests;

public sealed class PrinterHubTenantIsolationTests
{
    [Fact]
    public void PrinterHub_ClassDeclaration_HasAuthorizeAttribute()
    {
        var attr = Attribute.GetCustomAttribute(typeof(PrinterHub), typeof(AuthorizeAttribute));
        attr.Should().NotBeNull();
    }

    [Fact]
    public async Task OnConnectedAsync_UnauthenticatedUser_AbortsConnectionImmediately()
    {
        var context = Substitute.For<HubCallerContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity()));
        var hub = new PrinterHub { Context = context };

        await hub.OnConnectedAsync();

        context.Received(1).Abort();
    }

    [Fact]
    public async Task RegisterPrinter_UnauthenticatedCaller_ThrowsHubExceptionAndNeverJoinsGroup()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-anon");
        context.User.Returns((ClaimsPrincipal?)null);

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        var act = () => hub.RegisterPrinter("EPSON-TM-T20");

        await act.Should().ThrowAsync<HubException>()
            .WithMessage("*Forbidden*authenticated*");
        await groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    [Fact]
    public async Task RegisterPrinterScoped_CrossTenantAttempt_ThrowsHubExceptionAndBlocksLeak()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-attacker");
        context.Items.Returns(new Dictionary<object, object?>());
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "tenant-attacker"),
            new Claim("company_id", "company-attacker"),
            new Claim("branch_id", "branch-attacker")
        ], "Bearer")));

        var hub = new PrinterHub
        {
            Context = context,
            Groups = groups
        };

        var act = () => hub.RegisterPrinterScoped("tenant-victim", "company-attacker", "branch-attacker", "EPSON-TM-T20");

        await act.Should().ThrowAsync<HubException>()
            .WithMessage("*another tenant*");
        await groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    [Fact]
    public async Task RegisterPrinterScoped_CrossCompanyOrBranchAttempt_ThrowsHubException()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-attacker");
        context.Items.Returns(new Dictionary<object, object?>());
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "tenant-1"),
            new Claim("company_id", "company-a"),
            new Claim("branch_id", "branch-a")
        ], "Bearer")));

        var hub = new PrinterHub { Context = context, Groups = groups };

        var crossCompany = () => hub.RegisterPrinterScoped("tenant-1", "company-b", "branch-a", "POS-1");
        await crossCompany.Should().ThrowAsync<HubException>().WithMessage("*another company*");

        var crossBranch = () => hub.RegisterPrinterScoped("tenant-1", "company-a", "branch-b", "POS-1");
        await crossBranch.Should().ThrowAsync<HubException>().WithMessage("*outside their assigned branch*");

        await groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    [Fact]
    public async Task RegisterPrinterScoped_ColonInjectionInPrinterOrBranch_ThrowsHubException()
    {
        var groups = Substitute.For<IGroupManager>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-1");
        context.Items.Returns(new Dictionary<object, object?>());
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "tenant-1"),
            new Claim("company_id", "company-1")
        ], "Bearer")));

        var hub = new PrinterHub { Context = context, Groups = groups };

        var act = () => hub.RegisterPrinterScoped("tenant-1", "company-1", "branch-1:printer:ADMIN", "POS-1");
        await act.Should().ThrowAsync<HubException>().WithMessage("*delimiters*");
    }

    [Fact]
    public async Task ClaimsTenantPrintScopeValidator_WithRequiredPermissions_RejectsMissingPermission()
    {
        var opts = Options.Create(new PrinterHubOptions
        {
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:read", "printing:write" }
        });
        var validator = new ClaimsTenantPrintScopeValidator(opts);
        var userWithoutPerm = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1")
        ], "Bearer"));

        var denied = validator.ResolveCallerScope(userWithoutPerm, "POS-1");
        denied.IsFailure.Should().BeTrue();
        denied.Error.Code.Should().Be("PrinterHub.InsufficientPermissions");

        var userWithPerm = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1"),
            new Claim("permission", "printing:read")
        ], "Bearer"));

        var allowed = validator.ResolveCallerScope(userWithPerm, "POS-1");
        allowed.IsSuccess.Should().BeTrue();
        allowed.Value.ToGroupName().Should().Be("tenant:t1:company:c1:branch:b1:printer:POS-1");

        await Task.CompletedTask;
    }

    [Fact]
    public async Task OnDisconnectedAsync_WithTrackedGroups_RemovesAllTrackedGroupsForConnection()
    {
        var groups = Substitute.For<IGroupManager>();
        var items = new Dictionary<object, object?>();
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-clean");
        context.Items.Returns(items);
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("tenant_id", "t1"),
            new Claim("company_id", "c1"),
            new Claim("branch_id", "b1")
        ], "Bearer")));

        var hub = new PrinterHub { Context = context, Groups = groups };
        await hub.RegisterPrinter("POS-1");
        await hub.RegisterPrinter("KITCHEN-1");

        await hub.OnDisconnectedAsync(null);

        await groups.Received(1).RemoveFromGroupAsync("conn-clean", "tenant:t1:company:c1:branch:b1:printer:POS-1", Arg.Any<CancellationToken>());
        await groups.Received(1).RemoveFromGroupAsync("conn-clean", "tenant:t1:company:c1:branch:b1:printer:KITCHEN-1", Arg.Any<CancellationToken>());
    }
}
