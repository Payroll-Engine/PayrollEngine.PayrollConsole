using System;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// McpUninstall command parameters
/// </summary>
public class McpUninstallParameters : ICommandParameters
{
    /// <summary>
    /// Package identifier
    /// </summary>
    public string PackageId { get; init; }

    /// <summary>
    /// Version to remove (default: all versions of the package)
    /// </summary>
    public string Version { get; init; }

    /// <summary>
    /// Package store folder (default: environment variable or the folder of the current user)
    /// </summary>
    public string Store { get; init; }

    /// <inheritdoc />
    public Type[] Toggles => [];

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
        if (string.IsNullOrWhiteSpace(PackageId))
        {
            return "Missing package identifier";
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
    public static McpUninstallParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(Store));
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(Store)],
                [], 2),
            PackageId = positionals.Count > 0 ? positionals[0] : null,
            Version = positionals.Count > 1 ? positionals[1] : null,
            Store = parser.GetByName(nameof(Store))
        };
    }
}
