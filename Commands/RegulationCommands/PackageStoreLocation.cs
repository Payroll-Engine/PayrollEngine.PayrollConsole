using System;
using System.Reflection;
using System.Text.RegularExpressions;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Location of the local package store and identification of the console in installation records
/// </summary>
internal static partial class PackageStoreLocation
{
    /// <summary>Environment variable with the package store folder</summary>
    internal const string StoreVariable = "PAYROLL_ENGINE_PACKAGE_STORE";

    /// <summary>Environment variable with the bearer token for package downloads</summary>
    internal const string TokenVariable = "PAYROLL_ENGINE_PACKAGE_TOKEN";

    /// <summary>
    /// Resolve the store folder: the argument <c>Store:</c>, the environment variable, the user default
    /// </summary>
    /// <param name="storeArgument">Value of the argument <c>Store:</c>, null when not given</param>
    /// <param name="environment">Environment variable reader, default the process environment</param>
    internal static string Resolve(string storeArgument, Func<string, string> environment = null)
    {
        if (!string.IsNullOrWhiteSpace(storeArgument))
        {
            return storeArgument;
        }
        var variable = (environment ?? Environment.GetEnvironmentVariable)(StoreVariable);
        return !string.IsNullOrWhiteSpace(variable) ? variable : PackageStore.DefaultRoot();
    }

    /// <summary>
    /// Open the store; the folder must pass the path rule of the library
    /// </summary>
    /// <exception cref="PackageStoreException">The folder is not permitted</exception>
    internal static PackageStore Open(string storeArgument, Func<string, string> environment = null) =>
        PackageStore.Open(Resolve(storeArgument, environment));

    /// <summary>
    /// Open the store for server packages; the folder must pass the path rule of the library and must not be on
    /// a network drive (Windows)
    /// </summary>
    /// <exception cref="PackageStoreException">The folder is not permitted</exception>
    internal static PackageStore OpenForServer(string storeArgument, Func<string, string> environment = null) =>
        PackageStore.Open(Resolve(storeArgument, environment), rejectNetworkDrive: true);

    /// <summary>
    /// Major and minor version of the console, e.g. <c>1.3</c>; null when the version has no such form
    /// </summary>
    internal static string ConsolePlatformLine()
    {
        var match = PlatformLinePattern().Match(ConsoleVersion());
        return match.Success ? $"{match.Groups[1].Value}.{match.Groups[2].Value}" : null;
    }

    [GeneratedRegex(@"^(\d+)\.(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex PlatformLinePattern();

    /// <summary>
    /// Console version without build metadata, e.g. <c>1.3.1</c>
    /// </summary>
    internal static string ConsoleVersion()
    {
        var assembly = typeof(PackageStoreLocation).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = (string.IsNullOrWhiteSpace(informational) ? assembly.GetName().Version?.ToString(3) : informational)
                      ?? "0.0.0";
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }

    /// <summary>
    /// The tool entry of installation records and manifests, e.g. <c>pecmd LexInstall 1.3.1</c>
    /// </summary>
    internal static string Tool(string command) =>
        $"pecmd {command} {ConsoleVersion()}";
}
