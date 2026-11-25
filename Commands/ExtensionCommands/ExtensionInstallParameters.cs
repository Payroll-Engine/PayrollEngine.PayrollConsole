using System;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;

namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// ExtensionInstall command parameters
/// </summary>
public class ExtensionInstallParameters : ICommandParameters
{
    /// <summary>
    /// Extension package file or file mask with exactly one match
    /// </summary>
    public string Source { get; init; }

    /// <summary>
    /// Install mode (default: New)
    /// </summary>
    public ExtensionInstallMode InstallMode { get; private init; } = ExtensionInstallMode.New;

    /// <summary>
    /// Dry-run mode: check the package, install nothing (default: Execute)
    /// </summary>
    public LexPackageRunMode RunMode { get; private init; } = LexPackageRunMode.Execute;

    /// <inheritdoc />
    public Type[] Toggles => [typeof(ExtensionInstallMode), typeof(LexPackageRunMode)];

    /// <summary>
    /// The first problem of the argument list (unknown switch or argument, too many positional arguments)
    /// </summary>
    public string ArgumentProblem { get; private init; }

    /// <summary>
    /// The first problem of the arguments, null when valid (reported with exit code 5)
    /// </summary>
    public string Problem()
    {
        if (ArgumentProblem != null)
        {
            return ArgumentProblem;
        }
        if (string.IsNullOrWhiteSpace(Source))
        {
            return "Missing extension package file";
        }
        if (Source.Contains("://", StringComparison.Ordinal))
        {
            return "Extension packages are installed from a file, download the package first";
        }
        return null;
    }

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static ExtensionInstallParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser);
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [],
                [typeof(ExtensionInstallMode), typeof(LexPackageRunMode)], 1),
            Source = positionals.Count > 0 ? positionals[0] : null,
            InstallMode = parser.GetEnumToggle(ExtensionInstallMode.New),
            RunMode = parser.GetEnumToggle(LexPackageRunMode.Execute)
        };
    }
}
