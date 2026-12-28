using System.Text;
using System.Text.RegularExpressions;
using Metriquee.Shared.Contracts;

namespace Metriquee.Shared.Exceptions;

/// <summary>
///     What makes two exceptions the same issue: the exception type and the first few frames of the
///     app's own code in the stack (method names only: no file, line or arguments, so a rebuild or an
///     edit elsewhere in the file keeps the issue). Framework frames (System.*, Microsoft.*, the Metriquee
///     SDK) are skipped; a stack with no app frame uses its first frames. Only an exception without any
///     stack is told apart by its message, with numbers, GUIDs and quoted text replaced by <c>{…}</c>, so
///     "Order 41 not found" and "Order 42 not found" stay one issue.
///
///     JavaScript stacks (a batch whose SDK says <c>javascript</c>) are read by their own rule: see
///     <see cref="ComputeJavaScript" />. Everything else, .NET included, keeps the rule above, so its
///     existing issues keep their keys.
/// </summary>
public static partial class ExceptionFingerprint
{
    public const int MaxFrames = 5;

    private static readonly string[] FrameworkPrefixes =
        ["System.", "Microsoft.", "Metriquee.NetCore.", "Swashbuckle.", "Newtonsoft.", "Npgsql.", "MongoDB.", "Grpc."];

    /// <summary>The fingerprint text (type and frames, or type and normalized message); hashed by <see cref="IssueKey" />.</summary>
    /// <param name="language">The language the batch's SDK reports; null for the .NET SDK and older ones.</param>
    public static string Compute(string type, string message, string? stackTrace, string? language = null)
    {
        if (string.Equals(language, SdkLanguages.JavaScript, StringComparison.OrdinalIgnoreCase))
            return ComputeJavaScript(type, message, stackTrace);

        var frames = Frames(stackTrace);
        if (frames.Count == 0) return $"{type}\nmessage:{NormalizeMessage(message)}";

        var app = frames.Where(f => !FrameworkPrefixes.Any(p => f.StartsWith(p, StringComparison.Ordinal))).ToList();
        var chosen = (app.Count > 0 ? app : frames).Take(MaxFrames);
        return $"{type}\n{string.Join("\n", chosen)}";
    }

    /// <summary>
    ///     The JavaScript rule: the first frames of the app's own code as "function file" (packages, Node.js and
    ///     built-ins skipped; all frames when none is the app's). Most JavaScript errors have the type "Error"
    ///     and many are thrown in functions without a name, so the normalized message is part of the
    ///     fingerprint too, unless the topmost app frame is a named function.
    /// </summary>
    private static string ComputeJavaScript(string type, string message, string? stackTrace)
    {
        var frames = JavaScriptFrames.Parse(stackTrace);
        var app = frames.Where(f => f.IsApp).ToList();
        var chosen = (app.Count > 0 ? app : frames).Take(MaxFrames).Select(f => f.Key).ToList();
        if (app.Count == 0 || app[0].IsAnonymous) chosen.Add($"message:{NormalizeMessage(message)}");
        return $"{type}\n{string.Join("\n", chosen)}";
    }

    /// <summary>The methods of a .NET stack trace, top first: "Namespace.Type.Method", compiler-generated numbers normalized.</summary>
    public static IReadOnlyList<string> Frames(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace)) return [];

        var frames = new List<string>();
        foreach (var raw in stackTrace.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("at ", StringComparison.Ordinal)) continue; // "--- End of stack trace ---" etc.

            var method = line[3..];
            var paren = method.IndexOf('(');
            if (paren > 0) method = method[..paren];
            method = method.Trim();
            if (method.Length == 0) continue;

            // Lambdas and async state machines carry build-dependent ordinals (<Main>b__0_1, <>c__DisplayClass5_0).
            frames.Add(GeneratedOrdinal().Replace(method, "__"));
        }

        return frames;
    }

    /// <summary>The message with the parts that differ between occurrences replaced by <c>{…}</c>.</summary>
    public static string NormalizeMessage(string message)
    {
        var s = QuotedText().Replace(message, "{…}");
        s = Guid().Replace(s, "{…}");
        s = HexNumber().Replace(s, "{…}");
        s = Number().Replace(s, "{…}");
        return s.Trim();
    }

    [GeneratedRegex("""'[^']*'|"[^"]*"|`[^`]*`|‘[^’]*’|“[^”]*”""")]
    private static partial Regex QuotedText();

    [GeneratedRegex(@"\b[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}\b")]
    private static partial Regex Guid();

    [GeneratedRegex(@"\b0x[0-9a-fA-F]+\b")]
    private static partial Regex HexNumber();

    [GeneratedRegex(@"\d+(?:[.,:]\d+)*")]
    private static partial Regex Number();

    [GeneratedRegex(@"__\d+(?:_\d+)?")]
    private static partial Regex GeneratedOrdinal();
}
