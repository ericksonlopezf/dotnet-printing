// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Result;

namespace EricksonLopez.Printing.Showcase.Levels;

public sealed class Level08CustomizationAndExtensibility : ILevel
{
    public int LevelNumber => 8;

    public string Title => "Custom Extensibility & Seam Replacement";

    public Task RunAsync() => ExecuteAsync();

    public static async Task ExecuteAsync()
    {
        Console.WriteLine("\n================================================================================");
        Console.WriteLine("  LEVEL 08: CUSTOMIZATION & EXTENSIBILITY — DECORATORS & SECURE TEMPLATES");
        Console.WriteLine("================================================================================\n");

        // 1. Implementing an Auditing / Electronic Journal Decorator on IPrinterClient
        Console.WriteLine("[1] Creating and registering an AuditingJournalPrinterClient decorator:");

        var baseClient = new TestRecordingPrinterClient();
        var auditDecorator = new AuditingJournalPrinterClient(baseClient);

        var pipelineClient = auditDecorator.WithRetry(opt =>
        {
            opt.MaxRetries = 2;
            opt.InitialDelay = TimeSpan.FromMilliseconds(20);
        });

        var sampleDoc = RawPrintDocument.CopyFrom(
            bytes: Encoding.UTF8.GetBytes("PRINT TRANSACTION SAMPLE 123"),
            documentName: "FiscalJournalEntry",
            idempotencyKey: "TX-9981",
            isIdempotent: true);

        var result = await pipelineClient.PrintAsync(sampleDoc);

        Console.WriteLine($"    Print Result: IsSuccess={result.IsSuccess}, Value={result.Value}");
        Console.WriteLine($"    Total documents audited in electronic journal: {auditDecorator.AuditedJobsCount}");
        Console.WriteLine($"    Audit Journal summary: '{auditDecorator.LastAuditRecord}'\n");

        // 2. Creating a Secure Custom IPrintDocument Implementation with ZplSanitizer
        Console.WriteLine("[2] Implementing a secure DynamicTemplatePrintDocument protected by ZplSanitizer:");
        const string untrustedUserInput = "Alice Admin ^XZ^XA~JR";
        Console.WriteLine($"    Injection Attempt Detected: {ZplSanitizer.ContainsHostCommandAttempt(untrustedUserInput)}");
        Console.WriteLine($"    Plain-Text Stripped Preview: '{ZplSanitizer.StripControlInjectionSequences(untrustedUserInput)}'");

        var templateDoc = new DynamicTemplatePrintDocument(
            template: "^XA^FO50,50^A0N,30,30^FH_^FDUser: {USER}^FS^FO50,100^A0N,25,25^FH_^FDRole: {ROLE}^FS^XZ",
            userName: untrustedUserInput,
            roleName: "Store_Manager",
            documentName: "DynamicBadge");

        using var memorySink = new MemoryStream();
        await templateDoc.WriteToAsync(memorySink);
        var renderedOutput = Encoding.UTF8.GetString(memorySink.ToArray());

        Console.WriteLine($"    Document Name: {templateDoc.DocumentName}");
        Console.WriteLine($"    Idempotent: {templateDoc.IsIdempotent}, IsEmpty: {templateDoc.IsEmpty}");
        Console.WriteLine("    Rendered hex-escaped ZPL content (host reset ~JR neutralized):");
        Console.WriteLine($"    {renderedOutput.Trim()}");

        Console.WriteLine("\n✔ Level 08 completed successfully.\n");
    }

    public sealed class AuditingJournalPrinterClient : IPrinterClient
    {
        private readonly IPrinterClient _inner;
        public int AuditedJobsCount { get; private set; }
        public string? LastAuditRecord { get; private set; }

        public AuditingJournalPrinterClient(IPrinterClient inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public async Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(document);

            var timestamp = DateTimeOffset.UtcNow;
            var result = await _inner.PrintAsync(document, cancellationToken);

            AuditedJobsCount++;
            LastAuditRecord = $"[{timestamp:O}] Doc='{document.DocumentName}' (IdemKey='{document.IdempotencyKey}') Bytes={document.GetMemory().Length} Success={result.IsSuccess}";
            Console.WriteLine($"    [AuditJournal] Recorded: {LastAuditRecord}");

            return result;
        }
    }

    public sealed class DynamicTemplatePrintDocument : IPrintDocument
    {
        private readonly string _template;
        private readonly string _userName;
        private readonly string _roleName;

        public DynamicTemplatePrintDocument(string template, string userName, string roleName, string documentName)
        {
            _template = template ?? throw new ArgumentNullException(nameof(template));
            _userName = userName;
            _roleName = roleName;
            DocumentName = documentName;
        }

        public string DocumentName { get; }
        public bool IsEmpty => string.IsNullOrEmpty(_template);
        public bool IsIdempotent => true;
        public string? IdempotencyKey => $"DYN-{DocumentName}";

        public byte[] GetBytes()
        {
            var safeUser = ZplSanitizer.EscapeForFieldHex(_userName);
            var safeRole = ZplSanitizer.EscapeForFieldHex(_roleName);
            var rendered = _template
                .Replace("{USER}", safeUser, StringComparison.Ordinal)
                .Replace("{ROLE}", safeRole, StringComparison.Ordinal);
            return Encoding.UTF8.GetBytes(rendered);
        }

        public async ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            var bytes = GetBytes();
            await stream.WriteAsync(bytes, cancellationToken);
        }
    }

    private sealed class TestRecordingPrinterClient : IPrinterClient
    {
        public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<bool>.Success(true));
    }
}
