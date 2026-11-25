using System;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// McpConfig command parameters
/// </summary>
public class McpConfigParameters : ICommandParameters
{
    /// <summary>
    /// Profile name
    /// </summary>
    public string Profile { get; init; }

    /// <summary>
    /// Package identifier (default: the installed server package, if there is exactly one)
    /// </summary>
    public string PackageId { get; init; }

    /// <summary>
    /// Version (default: the highest installed version without pre-release suffix)
    /// </summary>
    public string Version { get; init; }

    /// <summary>
    /// Client entry layout as given: <c>mcpServers</c> (default) or <c>vscode</c>
    /// </summary>
    public string Client { get; init; }

    /// <summary>
    /// New file for the entry (default: the entry is part of the output)
    /// </summary>
    public string Output { get; init; }

    /// <summary>
    /// Package store folder (default: environment variable or the folder of the current user)
    /// </summary>
    public string Store { get; init; }

    /// <summary>
    /// The client entry layout; valid only when <see cref="Problem"/> is null
    /// </summary>
    public McpClientFormat Format =>
        string.Equals(Client, "vscode", StringComparison.OrdinalIgnoreCase) ? McpClientFormat.Vscode : McpClientFormat.McpServers;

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
        if (string.IsNullOrWhiteSpace(Profile))
        {
            return "Missing profile name";
        }
        if (Client != null && !string.Equals(Client, "mcpServers", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Client, "vscode", StringComparison.OrdinalIgnoreCase))
        {
            return $"Invalid Client '{Client}': mcpServers or vscode expected";
        }
        if (Output != null && string.IsNullOrWhiteSpace(Output))
        {
            return "Invalid Output: the file name is empty";
        }
        if (PackageId != null && string.IsNullOrWhiteSpace(PackageId))
        {
            return "Invalid PackageId: the value is empty";
        }
        if (Version != null && string.IsNullOrWhiteSpace(Version))
        {
            return "Invalid Version: the value is empty";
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
    public static McpConfigParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(PackageId), nameof(Version), nameof(Client),
            nameof(Output), nameof(Store));
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(PackageId), nameof(Version), nameof(Client), nameof(Output), nameof(Store)],
                [], 1),
            Profile = positionals.Count > 0 ? positionals[0] : null,
            PackageId = parser.GetByName(nameof(PackageId)),
            Version = parser.GetByName(nameof(Version)),
            Client = parser.GetByName(nameof(Client)),
            Output = parser.GetByName(nameof(Output)),
            Store = parser.GetByName(nameof(Store))
        };
    }
}
