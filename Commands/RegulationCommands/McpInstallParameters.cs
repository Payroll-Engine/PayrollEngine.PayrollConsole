using System;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// McpInstall command parameters
/// </summary>
public class McpInstallParameters : ICommandParameters
{
    /// <summary>
    /// Server package file, file mask with exactly one match, or https URL
    /// </summary>
    public string Source { get; init; }

    /// <summary>
    /// Package store folder (default: environment variable or the folder of the current user)
    /// </summary>
    public string Store { get; init; }

    /// <summary>
    /// Dry-run mode: check the package, install nothing (default: Execute)
    /// </summary>
    public LexPackageRunMode RunMode { get; private init; } = LexPackageRunMode.Execute;

    /// <inheritdoc />
    public Type[] Toggles => [typeof(LexPackageRunMode)];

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
            return "Missing package file, file mask or https URL";
        }
        if (Store != null && string.IsNullOrWhiteSpace(Store))
        {
            return "Invalid Store: the folder is empty";
        }
        return null;
    }

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static McpInstallParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(Store));
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(Store)],
                [typeof(LexPackageRunMode)], 1),
            Source = positionals.Count > 0 ? positionals[0] : null,
            Store = parser.GetByName(nameof(Store)),
            RunMode = parser.GetEnumToggle(LexPackageRunMode.Execute)
        };
    }
}
