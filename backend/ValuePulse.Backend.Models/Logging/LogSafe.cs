using System.Text.RegularExpressions;

namespace ValuePulse.Backend.Models.Logging;

/// <summary>
/// Makes a request-derived value safe to put in a log entry: line breaks and other control characters become spaces
/// (so a value can't fake extra log lines — log forging) and very long values are cut. Use it for anything a caller
/// sent (ids, names, questions, paths) that goes into a log message.
/// </summary>
public static class LogSafe
{
    public const int MaxLength = 500;

    // control characters (CR, LF, tab, NUL, …) and the Unicode line/paragraph separators
    private static readonly Regex Unsafe = new(@"[\p{Cc}  ]", RegexOptions.Compiled);

    public static string Clean(object? value)
    {
        // Regex.Replace is what CodeQL recognises as the log-forging sanitizer; every path returns its result
        var cleaned = Unsafe.Replace(value?.ToString() ?? "", " ");
        return cleaned.Length <= MaxLength ? cleaned : cleaned[..MaxLength] + "…";
    }
}
