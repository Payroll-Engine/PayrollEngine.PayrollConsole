using System;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// McpServers command parameters
/// </summary>
public class McpServersParameters : ICommandParameters
{
    /// <summary>
    /// Package identifier filter (default: all server packages)
    /// </summary>
    public string PackageId { get; init; }

    /// <summary>
    /// Package store folder (default: environment variable or the folder of the current user)
    /// </summary>
    public string Store { get; init; }

    /// <summary>
    /// Check depth: content hash only, or every installed file (default: Quick)
    /// </summary>
    public LexPackagesVerifyMode VerifyMode { get; private init; } = LexPackagesVerifyMode.Quick;

    /// <inheritdoc />
    public Type[] Toggles => [typeof(LexPackagesVerifyMode)];

    /// <summary>
    /// The first problem of the argument list (unknown switch or argument, too many positional arguments)
    /// </summary>
    public string ArgumentProblem { get; private init; }

    /// <summary>
    /// The first problem of the arguments, null when valid (reported with exit code 5)
    /// </summary>
    public string Problem() =>
        ArgumentProblem ?? (Store != null && string.IsNullOrWhiteSpace(Store) ? "Invalid Store: the folder is empty" : null);

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static McpServersParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(Store));
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(Store)],
                [typeof(LexPackagesVerifyMode)], 1),
            PackageId = positionals.Count > 0 ? positionals[0] : null,
            Store = parser.GetByName(nameof(Store)),
            VerifyMode = parser.GetEnumToggle(LexPackagesVerifyMode.Quick)
        };
    }
}
