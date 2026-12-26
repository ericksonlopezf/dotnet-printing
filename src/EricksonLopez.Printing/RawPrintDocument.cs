// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EricksonLopez.Printing;

/// <summary>Represents an in-memory print document backed by a raw byte array.</summary>
/// <remarks>
/// The constructor wraps the supplied <see cref="byte"/> array directly for zero-copy throughput; callers must not mutate
/// the array after construction. When defensive isolation from caller-owned buffers is required, use <see cref="CopyFrom"/>.
/// </remarks>
public sealed class RawPrintDocument : IPrintDocument
{
    private readonly byte[] _bytes;

    /// <inheritdoc />
    public string DocumentName { get; }

    /// <inheritdoc />
    public string? IdempotencyKey { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RawPrintDocument"/> class with the specified byte payload and metadata.
    /// </summary>
    /// <param name="bytes">The raw byte payload representing the print commands.</param>
    /// <param name="documentName">The human-readable name of the document.</param>
    /// <param name="idempotencyKey">An optional unique identifier for job deduplication.</param>
    /// <param name="isIdempotent"><see langword="true"/> if the document is safe to retransmit on failure; otherwise, <see langword="false"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> or <paramref name="documentName"/> is <see langword="null"/>.</exception>
    public RawPrintDocument(byte[] bytes, string documentName = "PrintJob", string? idempotencyKey = null, bool isIdempotent = false)
    {
        _bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        DocumentName = documentName ?? throw new ArgumentNullException(nameof(documentName));
        IdempotencyKey = idempotencyKey;
        IsIdempotent = isIdempotent;
    }

    /// <summary>
    /// Creates a new <see cref="RawPrintDocument"/> by copying the specified byte span into an isolated internal array.
    /// </summary>
    /// <param name="bytes">The source byte span to copy defensively.</param>
    /// <param name="documentName">The human-readable name of the document.</param>
    /// <param name="idempotencyKey">An optional unique identifier for job deduplication.</param>
    /// <param name="isIdempotent"><see langword="true"/> if the document is safe to retransmit on failure; otherwise, <see langword="false"/>.</param>
    /// <returns>An isolated <see cref="RawPrintDocument"/> instance unaffected by subsequent mutations of <paramref name="bytes"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="documentName"/> is <see langword="null"/>.</exception>
    public static RawPrintDocument CopyFrom(
        ReadOnlySpan<byte> bytes,
        string documentName = "PrintJob",
        string? idempotencyKey = null,
        bool isIdempotent = false)
    {
        ArgumentNullException.ThrowIfNull(documentName);
        return new RawPrintDocument(bytes.ToArray(), documentName, idempotencyKey, isIdempotent);
    }

    /// <inheritdoc />
    public byte[] GetBytes() => _bytes;

    /// <inheritdoc />
    public bool IsEmpty => _bytes.Length == 0;

    /// <inheritdoc />
    public bool IsIdempotent { get; }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.</exception>
    public ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return stream.WriteAsync(_bytes, cancellationToken);
    }

    /// <inheritdoc />
    public ReadOnlyMemory<byte> GetMemory() => _bytes.AsMemory();
}
