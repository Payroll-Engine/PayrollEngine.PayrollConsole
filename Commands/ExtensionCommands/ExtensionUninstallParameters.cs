using System;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;

namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// ExtensionUninstall command parameters
/// </summary>
public class ExtensionUninstallParameters : ICommandParameters
{
    /// <summary>
    /// Extension name
    /// </summary>
    public string Name { get; init; }

    /// <inheritdoc />
    public Type[] Toggles => null;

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
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "Missing extension name";
        }
        return null;
    }

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static ExtensionUninstallParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser);
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [], [], 1),
            Name = positionals.Count > 0 ? positionals[0] : null
        };
    }
}
