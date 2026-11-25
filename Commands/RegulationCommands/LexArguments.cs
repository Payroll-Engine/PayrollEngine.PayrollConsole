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

    // a word of two or more letters before the colon is an argument name; one letter is a drive, https:// a URL
    private static readonly Regex ArgumentName = new("^([A-Za-z]{2,}):(?!//)");

    // the toggles the console evaluates for every command
    private static readonly Type[] GlobalToggles =
        [typeof(DisplayLevel), typeof(ErrorMode), typeof(WaitMode), typeof(PathChangeMode)];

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

    /// <summary>
    /// The first problem of the argument list, null when valid: an unknown toggle, an unknown named argument
    /// (a misspelled name would otherwise be ignored) or more positional arguments than the command takes.
    /// The global toggles of the console are always allowed.
    /// </summary>
    /// <param name="parser">The command line</param>
    /// <param name="namedArguments">The named arguments of the command</param>
    /// <param name="toggleTypes">The toggle enums of the command</param>
    /// <param name="maxPositionals">The highest number of positional arguments</param>
    internal static string Problem(CommandLineParser parser, string[] namedArguments, Type[] toggleTypes,
        int maxPositionals)
    {
        var toggles = toggleTypes.Concat(GlobalToggles)
            .SelectMany(Enum.GetNames)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var positionals = 0;
        foreach (var argument in parser.Arguments.Skip(2))
        {
            if (string.IsNullOrWhiteSpace(argument))
            {
                continue;
            }
            if (IsToggle(argument))
            {
                if (!toggles.Contains(argument[1..]))
                {
                    return $"Unknown switch '{argument}'.";
                }
                continue;
            }
            if (namedArguments.Any(name => argument.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var unknown = ArgumentName.Match(argument);
            if (unknown.Success)
            {
                return $"Unknown argument '{unknown.Groups[1].Value}:'.";
            }
            positionals++;
            if (positionals > maxPositionals)
            {
                return $"Unexpected argument '{argument}'.";
            }
        }
        return null;
    }
}
