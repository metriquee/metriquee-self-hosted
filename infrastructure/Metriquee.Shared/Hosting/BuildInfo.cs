using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace Metriquee.Shared.Hosting;

/// <summary>
/// Which build of Metriquee this container is actually running.
/// </summary>
/// <remarks>
/// Baked into the image at build time (<c>ARG APP_VERSION</c> / <c>ARG GIT_SHA</c> in the Dockerfile,
/// supplied by the release workflow), not read from compose. That matters: the image reports what it
/// *is*, so it stays right even when someone edits <c>METRIQUEE_VERSION</c> in <c>.env</c> without
/// pulling, or runs a locally built image against a released compose file.
///
/// A build from source with no <c>APP_VERSION</c> reports <see cref="DevVersion"/> — an honest "this
/// is not a release" rather than a version number nobody can look up.
/// </remarks>
public sealed class BuildInfo
{
    public const string DevVersion = "0.0.0-dev";

    public BuildInfo(IConfiguration configuration)
    {
        Version = Normalize(configuration["METRIQUEE_VERSION"]) ?? AssemblyVersion() ?? DevVersion;
        Revision = Normalize(configuration["METRIQUEE_REVISION"]) ?? "unknown";
    }

    /// <summary>Release version, e.g. <c>1.4.2</c>. <see cref="DevVersion"/> for unreleased builds.</summary>
    public string Version { get; }

    /// <summary>Full commit SHA the image was built from, or <c>unknown</c>.</summary>
    public string Revision { get; }

    private static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        // Compose substitutes an unset variable as an empty string rather than omitting it, so
        // blank has to be treated the same as absent.
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string? AssemblyVersion()
    {
        var informational = typeof(BuildInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational)) return null;

        // SourceLink appends "+<sha>" to the informational version; the SHA is reported separately.
        var plus = informational.IndexOf('+');
        var version = plus >= 0 ? informational[..plus] : informational;

        // The SDK default for a project without an explicit version is "1.0.0", which would be a
        // lie on an unreleased build. Fall through to the dev marker instead.
        return version is "1.0.0" or "" ? null : version;
    }
}
