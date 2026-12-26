// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;

namespace EricksonLopez.Printing.Zpl;

/// <summary>
/// Provides zero-reflection, Native AOT-safe Zebra Programming Language (ZPL II) sanitization and control-injection prevention routines.
/// </summary>
public static class ZplSanitizer
{
    private static readonly string[] _hostAndFormatDirectives =
    [
        "^XA", "^XZ", "^CC", "~CC", "^CT", "~CT", "^CD", "~CD",
        "^DF", "^XF", "^ID", "^JUR", "^JUS", "^JUF", "^JUN", "^MMD", "^MMT",
        "~DY", "~DG", "~DB", "~DS", "~DT", "~DU", "~EG", "~HI", "~HM", "~HS", "~HU",
        "~JA", "~JB", "~JC", "~JD", "~JE", "~JF", "~JG", "~JI", "~JL", "~JN", "~JO",
        "~JP", "~JQ", "~JR", "~JS", "~JX", "~KB", "~NC", "~NR", "~NT", "~PL", "~PP",
        "~PR", "~PS", "~RO", "~SC", "~SD", "~TA", "~WC", "~WQ"
    ];

    /// <summary>
    /// Escapes untrusted text losslessly for embedding inside a ZPL <c>^FH_^FD...^FS</c> hexadecimal field block.
    /// Escapes <c>_</c>, <c>^</c>, <c>~</c>, <c>\</c>, and ASCII control characters (<c>0x00..0x1F</c>, <c>0x7F</c>) as <c>_XX</c> hex pairs.
    /// </summary>
    /// <param name="input">The untrusted character span to escape.</param>
    /// <returns>The hex-escaped string safe for inclusion after <c>^FH_^FD</c>.</returns>
    public static string EscapeForFieldHex(ReadOnlySpan<char> input)
    {
        if (input.IsEmpty)
        {
            return string.Empty;
        }

        var needsEscape = false;
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch is '_' or '^' or '~' or '\\' || ch < 0x20 || ch == 0x7F)
            {
                needsEscape = true;
                break;
            }
        }

        if (!needsEscape)
        {
            return input.ToString();
        }

        var sb = new StringBuilder(input.Length + 8);
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            switch (ch)
            {
                case '_':
                    sb.Append("_5F");
                    break;
                case '^':
                    sb.Append("_5E");
                    break;
                case '~':
                    sb.Append("_7E");
                    break;
                case '\\':
                    sb.Append("_5C");
                    break;
                default:
                    if (ch < 0x20 || ch == 0x7F)
                    {
                        AppendHexEscape(sb, (byte)ch);
                    }
                    else
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Strips ZPL command-injection directives (such as <c>^XA</c>, <c>^XZ</c>, <c>~JR</c>, <c>~DY</c>, <c>~DG</c>, <c>^DF</c>, <c>^CC</c>, <c>~CT</c>),
    /// raw <c>^</c>/<c>~</c> command prefixes, and C0/C1 control characters from untrusted input without splitting UTF-16 surrogate pairs.
    /// </summary>
    /// <param name="input">The untrusted text to sanitize.</param>
    /// <param name="maxLength">The maximum length of the returned sanitized string in UTF-16 code units. Must be greater than zero.</param>
    /// <returns>A sanitized plain-text string stripped of ZPL control-injection sequences.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is less than or equal to zero.</exception>
    public static string StripControlInjectionSequences(ReadOnlySpan<char> input, int maxLength = 512)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        if (input.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(input.Length, maxLength));
        var index = 0;

        while (index < input.Length && sb.Length < maxLength)
        {
            var ch = input[index];

            if (char.IsControl(ch))
            {
                if (ch is '\r' or '\n' or '\t' && sb.Length > 0 && sb[^1] != ' ')
                {
                    sb.Append(' ');
                }

                index++;
                continue;
            }

            if (ch is '^' or '~')
            {
                var skipped = TryMatchDirectiveLength(input[index..]);
                if (skipped > 0)
                {
                    index += skipped;
                    continue;
                }

                index++;
                continue;
            }

            if (char.IsHighSurrogate(ch))
            {
                if (index + 1 < input.Length && char.IsLowSurrogate(input[index + 1]))
                {
                    if (sb.Length + 2 > maxLength)
                    {
                        break;
                    }

                    sb.Append(ch);
                    sb.Append(input[index + 1]);
                    index += 2;
                    continue;
                }

                index++;
                continue;
            }

            if (char.IsLowSurrogate(ch))
            {
                index++;
                continue;
            }

            sb.Append(ch);
            index++;
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Inspects <paramref name="input"/> for embedded ZPL host/format command injection attempts or raw ASCII control bytes (<c>NUL</c>, <c>ESC</c>).
    /// </summary>
    /// <param name="input">The character span to inspect.</param>
    /// <returns><see langword="true"/> if a ZPL command directive or binary control injection sequence is detected; otherwise, <see langword="false"/>.</returns>
    public static bool ContainsHostCommandAttempt(ReadOnlySpan<char> input)
    {
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch is '\0' or '\x1B')
            {
                return true;
            }

            if (ch is '^' or '~' && i + 1 < input.Length && char.IsLetter(input[i + 1]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Sanitizes barcode payload data by keeping only printable ASCII characters (<c>0x20..0x7E</c>) while stripping ZPL command delimiters (<c>^</c> and <c>~</c>).
    /// </summary>
    /// <param name="input">The candidate barcode value.</param>
    /// <param name="maxLength">The maximum allowable length. Must be greater than zero.</param>
    /// <returns>A sanitized ASCII barcode payload string.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is less than or equal to zero.</exception>
    public static string SanitizeBarcodeData(ReadOnlySpan<char> input, int maxLength = 128)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        var trimmed = input.Trim();
        if (trimmed.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(trimmed.Length, maxLength));
        for (var i = 0; i < trimmed.Length && sb.Length < maxLength; i++)
        {
            var ch = trimmed[i];
            if (ch >= 0x20 && ch <= 0x7E && ch != '^' && ch != '~')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static int TryMatchDirectiveLength(ReadOnlySpan<char> slice)
    {
        for (var i = 0; i < _hostAndFormatDirectives.Length; i++)
        {
            var directive = _hostAndFormatDirectives[i];
            if (slice.StartsWith(directive.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                if (directive is "^CC" or "~CC" or "^CT" or "~CT" or "^CD" or "~CD" && slice.Length > directive.Length)
                {
                    return directive.Length + 1;
                }

                return directive.Length;
            }
        }

        if (slice.Length >= 3 && char.IsAsciiLetter(slice[1]) && char.IsAsciiLetterOrDigit(slice[2]))
        {
            return 3;
        }

        if (slice.Length >= 2 && char.IsAsciiLetter(slice[1]))
        {
            return 2;
        }

        return 0;
    }

    private static void AppendHexEscape(StringBuilder sb, byte value)
    {
        const string HexAlphabet = "0123456789ABCDEF";
        sb.Append('_');
        sb.Append(HexAlphabet[value >> 4]);
        sb.Append(HexAlphabet[value & 0x0F]);
    }
}
