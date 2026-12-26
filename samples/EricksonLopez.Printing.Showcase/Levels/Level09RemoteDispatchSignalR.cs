// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.SignalR;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.Showcase.Levels;

public sealed class Level09RemoteDispatchSignalR : ILevel
{
    public int LevelNumber => 9;

    public string Title => "Official Satellite Packages (SignalR Web-to-Edge)";

    public Task RunAsync() => ExecuteAsync();

    public static async Task ExecuteAsync()
    {
        Console.WriteLine("\n================================================================================");
        Console.WriteLine("  LEVEL 09: REMOTE DISPATCH — MULTI-TENANT CLOUD-TO-EDGE SIGNALR BRIDGE");
        Console.WriteLine("================================================================================\n");

        // 1. Configure strict RBAC + 4D Tenant Scope Validation (PrinterHubOptions & ITenantPrintScopeValidator)
        var hubOptions = Options.Create(new PrinterHubOptions
        {
            MaxPayloadBytes = 512_000,
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:agent" }
        });
        ITenantPrintScopeValidator validator = new ClaimsTenantPrintScopeValidator(hubOptions);

        var scopePreview = PrintAgentScope.Create("tenant-demo", "company-demo", "branch-main", "FrontDesk");
        Console.WriteLine($"[1] Canonical 4D SignalR Group Key: '{scopePreview.Value.ToGroupName()}'");

        // 2. Edge Agent with IdempotencyKey Deduplication
        var localPhysicalPrinter = new SimulatedEdgeHardwarePrinter();
        var edgeAgent = new EdgeStorePrinterAgent("FrontDesk", localPhysicalPrinter);

        // 3. Group-Aware In-Memory SignalR Backplane & PrinterHub Enrollment
        var mockHubContext = new GroupRoutingHubContext();
        mockHubContext.RegisterConnection("edge-conn-001", edgeAgent);

        using (var printerHub = new PrinterHub(validator)
        {
            Context = new MockHubCallerContext("edge-conn-001"),
            Groups = mockHubContext.Groups
        })
        {
            await printerHub.RegisterPrinter("FrontDesk");
            await printerHub.RegisterPrinterAsync("Kitchen-Line-1");
            await printerHub.UnregisterPrinter("Kitchen-Line-1");
            await printerHub.UnregisterPrinterAsync("FrontDesk");
            await printerHub.RegisterPrinterScoped("tenant-demo", "company-demo", "branch-main", "FrontDesk");
            Console.WriteLine("[2] Authenticated edge agent enrolled in isolated 4D printer group.\n");
        }

        var dispatcher = new HubPrinterDispatcher(mockHubContext, TimeProvider.System, hubOptions, logger: null);

        // 4. Composing and Dispatching a Scoped Print Job (plus duplicate replay verifying edge deduplication)
        var serverReceipt = new RawPrintDocument(
            bytes: Encoding.UTF8.GetBytes("ONLINE ORDER #CLOUD-771\n1x Margherita Pizza\n1x Soda 500ml\n"),
            documentName: "CloudOnlineOrder",
            idempotencyKey: "JOB-CLOUD-771",
            isIdempotent: true);

        var scopedRequest = new ScopedPrintJobRequest(
            TenantId: "tenant-demo",
            CompanyId: "company-demo",
            BranchId: "branch-main",
            PrinterId: "FrontDesk",
            Document: serverReceipt,
            IdempotencyKey: "JOB-CLOUD-771");

        Console.WriteLine("[3] Dispatching ScopedPrintJobRequest (and replaying duplicate IdempotencyKey):");
        var dispatchResult = await dispatcher.DispatchAsync(scopedRequest);
        var replayResult = await dispatcher.DispatchAsync(scopedRequest);

        // Dispatch to a different tenant must NEVER reach edgeAgent in tenant-demo
        var otherTenantResult = await dispatcher.DispatchAsync("tenant-other", "company-other", "branch-other", "FrontDesk", serverReceipt);

        Console.WriteLine($"    Primary Dispatch: IsSuccess={dispatchResult.IsSuccess}, Replay: IsSuccess={replayResult.IsSuccess}, OtherTenantPublished: {otherTenantResult.IsSuccess}");
        Console.WriteLine($"    Edge Agent Messages Received (strictly tenant-demo): {edgeAgent.ReceivedCount}");
        Console.WriteLine($"    Physical Prints Executed After Idempotency Dedup:    {localPhysicalPrinter.PrintedJobsCount}");
        Console.WriteLine($"    Last Physical Output Decoded: '{localPhysicalPrinter.LastPrintedString?.Trim()}'\n");

        // 5. Validation Protection
        Console.WriteLine("[4] Dispatch Validation Protection:");
        var invalidDispatch = await dispatcher.DispatchAsync("tenant-demo", "company-demo", "branch-main", "", serverReceipt);
        Console.WriteLine($"    Empty name rejected: IsFailure={invalidDispatch.IsFailure}, Code='{invalidDispatch.Error.Code}'");

        Console.WriteLine("\n✔ Level 09 completed successfully.\n");
    }

    private sealed class EdgeStorePrinterAgent : IPrinterHubClient
    {
        private readonly string _printerName;
        private readonly IPrinterClient _hardwareClient;
        private readonly HashSet<string> _processedKeys = new(StringComparer.Ordinal);
        public int ReceivedCount { get; private set; }

        public EdgeStorePrinterAgent(string printerName, IPrinterClient hardwareClient)
        {
            _printerName = printerName;
            _hardwareClient = hardwareClient;
        }

        public async Task OnPrintJobReceived(PrintJobMessage job)
        {
            ReceivedCount++;
            if (!string.IsNullOrWhiteSpace(job.IdempotencyKey) && !_processedKeys.Add(job.IdempotencyKey))
            {
                Console.WriteLine($"    [EdgeAgent:{_printerName}] Duplicate IdempotencyKey '{job.IdempotencyKey}' suppressed (0 duplicate paper).");
                return;
            }

            Console.WriteLine($"    [EdgeAgent:{_printerName}] Printing JobId='{job.JobId}', Doc='{job.DocumentName}'");
            var rawBytes = Convert.FromBase64String(job.PayloadBase64);
            var localDoc = new RawPrintDocument(rawBytes, job.DocumentName, job.IdempotencyKey, isIdempotent: false);
            var printResult = await _hardwareClient.PrintAsync(localDoc);
            Console.WriteLine($"    [EdgeAgent:{_printerName}] Hardware transmission: Success={printResult.IsSuccess}");
        }
    }

    private sealed class SimulatedEdgeHardwarePrinter : IPrinterClient
    {
        public int PrintedJobsCount { get; private set; }
        public string? LastPrintedString { get; private set; }

        public Task<EricksonLopez.Result.Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
        {
            PrintedJobsCount++;
            LastPrintedString = Encoding.UTF8.GetString(document.GetMemory().Span);
            return Task.FromResult(EricksonLopez.Result.Result<bool>.Success(true));
        }
    }

    private sealed class GroupRoutingHubContext : IHubContext<PrinterHub, IPrinterHubClient>
    {
        private readonly Dictionary<string, IPrinterHubClient> _connections = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _groups = new(StringComparer.Ordinal);
        private readonly IHubClients<IPrinterHubClient> _clients;

        public GroupRoutingHubContext()
        {
            Groups = new RoutingGroupManager(_groups);
            _clients = new RoutingHubClients(_connections, _groups);
        }

        public void RegisterConnection(string connectionId, IPrinterHubClient client) => _connections[connectionId] = client;

        public IHubClients<IPrinterHubClient> Clients
        {
            [System.Diagnostics.CodeAnalysis.RequiresDynamicCode("SignalR client proxy generation requires dynamic code.")]
            get => _clients;
        }

        public IGroupManager Groups { get; }
    }

    private sealed class RoutingGroupManager(Dictionary<string, HashSet<string>> groups) : IGroupManager
    {
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            if (!groups.TryGetValue(groupName, out var members))
            {
                members = new HashSet<string>(StringComparer.Ordinal);
                groups[groupName] = members;
            }

            members.Add(connectionId);
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            if (groups.TryGetValue(groupName, out var members))
            {
                members.Remove(connectionId);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class RoutingHubClients(
        Dictionary<string, IPrinterHubClient> connections,
        Dictionary<string, HashSet<string>> groups) : IHubClients<IPrinterHubClient>
    {
        private static readonly IPrinterHubClient NoOp = new FanoutPrinterHubClient([]);

        public IPrinterHubClient All => new FanoutPrinterHubClient([.. connections.Values]);
        public IPrinterHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => NoOp;
        public IPrinterHubClient Client(string connectionId) => connections.TryGetValue(connectionId, out var c) ? c : NoOp;
        public IPrinterHubClient Clients(IReadOnlyList<string> connectionIds) => NoOp;

        public IPrinterHubClient Group(string groupName)
        {
            if (!groups.TryGetValue(groupName, out var memberIds) || memberIds.Count == 0)
            {
                return NoOp;
            }

            var targets = new List<IPrinterHubClient>(memberIds.Count);
            foreach (var id in memberIds)
            {
                if (connections.TryGetValue(id, out var client))
                {
                    targets.Add(client);
                }
            }

            return new FanoutPrinterHubClient(targets);
        }

        public IPrinterHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => NoOp;
        public IPrinterHubClient Groups(IReadOnlyList<string> groupNames) => NoOp;
        public IPrinterHubClient User(string userId) => NoOp;
        public IPrinterHubClient Users(IReadOnlyList<string> userIds) => NoOp;
    }

    private sealed class FanoutPrinterHubClient(IReadOnlyList<IPrinterHubClient> targets) : IPrinterHubClient
    {
        public async Task OnPrintJobReceived(PrintJobMessage job)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                await targets[i].OnPrintJobReceived(job);
            }
        }
    }

    private sealed class MockHubCallerContext(string connectionId) : HubCallerContext
    {
        private readonly IDictionary<object, object?> _items = new Dictionary<object, object?>();
        private readonly IFeatureCollection _features = new FeatureCollection();

        public override string ConnectionId { get; } = connectionId;
        public override string? UserIdentifier => "edge-agent";
        public override ClaimsPrincipal? User { get; } = new ClaimsPrincipal(
            new ClaimsIdentity(
            [
                new Claim("tenant_id", "tenant-demo"),
                new Claim("company_id", "company-demo"),
                new Claim("branch_id", "branch-main"),
                new Claim("permission", "printing:agent")
            ],
            authenticationType: "Bearer"));
        public override IDictionary<object, object?> Items => _items;
        public override IFeatureCollection Features => _features;
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
}
