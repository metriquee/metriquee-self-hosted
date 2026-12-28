using System.Text.RegularExpressions;

namespace Metriquee.Shared.Exceptions;

/// <summary>One frame of a JavaScript stack: what identifies it across builds, and whether it is the app's own code.</summary>
/// <param name="Key">"function file", without line, column or absolute path.</param>
/// <param name="IsApp">False for packages (<c>node_modules</c>), Node.js itself and built-in functions.</param>
/// <param name="IsAnonymous">True for a function without a name.</param>
public sealed record JavaScriptFrame(string Key, bool IsApp, bool IsAnonymous);

/// <summary>
///     Reads the stack text of V8 (Node.js), for <see cref="ExceptionFingerprint" />: "at fn (file:line:col)",
///     "at file:line:col", "at async fn (file:line:col)".
/// </summary>
public static partial class JavaScriptFrames
{
    private const string Anonymous = "<anonymous>";

    /// <summary>The frames, top first; lines that are not frames are skipped.</summary>
    public static IReadOnlyList<JavaScriptFrame> Parse(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace)) return [];

        var frames = new List<JavaScriptFrame>();
        foreach (var raw in stackTrace.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("at ", StringComparison.Ordinal)) continue;

            line = WithoutPrefix(line[3..].Trim(), "async ");
            var (function, location) = (Anonymous, line);
            var paren = line.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0 && line.EndsWith(')'))
                (function, location) = (Function(line[..paren]), line[(paren + 2)..^1]);
            if (location.Length == 0) continue;

            var file = Position().Replace(location, "").Replace('\\', '/');
            frames.Add(new JavaScriptFrame($"{function} {ShortFile(file)}", IsAppFile(file), function == Anonymous));
        }

        return frames;
    }

    // "Object.handler [as get]" and "handler" are the same function: V8 adds the receiver only sometimes.
    private static string Function(string name)
    {
        name = Alias().Replace(name.Trim(), "");
        name = WithoutPrefix(WithoutPrefix(name, "Object."), "Module.");
        return name.Length == 0 || name.EndsWith(Anonymous, StringComparison.Ordinal) ? Anonymous : name;
    }

    private static bool IsAppFile(string file) =>
        file.Contains('/') // "native", "index 0" and "<anonymous>" are not files
        && !file.StartsWith("node:", StringComparison.Ordinal)
        && !file.Contains("node_modules/", StringComparison.Ordinal)
        && !file.StartsWith("eval at ", StringComparison.Ordinal);

    // The file and its folder: enough to tell files apart, and the same on every server and in every
    // release folder. Build hashes in bundle names change with each build, so they are left out.
    private static string ShortFile(string file)
    {
        if (file.StartsWith("node:", StringComparison.Ordinal)) return file;

        var query = file.IndexOf('?');
        if (query > 0) file = file[..query];
        var parts = file.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return BuildHash().Replace(string.Join('/', parts.TakeLast(2)), "{…}");
    }

    private static string WithoutPrefix(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : value;

    [GeneratedRegex(@":\d+(?::\d+)?$")]
    private static partial Regex Position();

    [GeneratedRegex(@" \[as [^\]]*\]$")]
    private static partial Regex Alias();

    [GeneratedRegex(@"(?<![0-9a-zA-Z])(?=[0-9a-f]*\d)[0-9a-f]{6,}(?![0-9a-zA-Z])")]
    private static partial Regex BuildHash();
}
