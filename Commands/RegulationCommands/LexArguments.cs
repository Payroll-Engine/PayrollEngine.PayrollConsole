using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Argument helpers of the lex commands
/// </summary>
internal static class LexArguments
{
    private static readonly Regex NamedArgument = new("^[A-Za-z]+:(?!//)");

    /// <summary>
    /// A positional argument is missing when a named argument (Name:value) takes its place
    /// </summary>
    internal static string Positional(string argument) =>
        argument != null && NamedArgument.IsMatch(argument) ? null : argument;

    /// <summary>
    /// The positional arguments after the command name, in order. Toggles (<c>/name</c>, <c>-name</c>) and the
    /// named arguments given in <paramref name="namedArguments"/> are skipped. A value that starts with a path
    /// separator but contains a further separator, a dot or a colon is a path (a Linux file path
    /// <c>/home/me/file.lexpkg</c>), not a toggle.
    /// </summary>
    internal static List<string> Positionals(CommandLineParser parser, params string[] namedArguments) =>
        parser.Arguments
            .Skip(2)
            .Where(x => !string.IsNullOrWhiteSpace(x) && !IsToggle(x) &&
                        !namedArguments.Any(name => x.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>
    /// Whether the argument is a toggle such as <c>/dryrun</c> and not a file path
    /// </summary>
    internal static bool IsToggle(string argument) =>
        argument.Length > 1 && (argument[0] == '/' || argument[0] == '-') &&
        argument.IndexOfAny(['/', '\\', '.', ':'], 1) < 0;
}
