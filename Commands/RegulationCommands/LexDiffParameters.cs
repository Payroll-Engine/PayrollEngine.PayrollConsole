using System;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// LexDiff command parameters: a package identifier with two installed versions, or two package files
/// </summary>
public class LexDiffParameters : ICommandParameters
{
    /// <summary>
    /// Package identifier of the installed versions (first form)
    /// </summary>
    public string PackageId { get; init; }

    /// <summary>
    /// First (older) installed version (first form)
    /// </summary>
    public string VersionA { get; init; }

    /// <summary>
    /// Second (newer) installed version (first form)
    /// </summary>
    public string VersionB { get; init; }

    /// <summary>
    /// First (older) package file (second form)
    /// </summary>
    public string FileA { get; init; }

    /// <summary>
    /// Second (newer) package file (second form)
    /// </summary>
    public string FileB { get; init; }

    /// <summary>
    /// Package store folder of the first form (default: environment variable or the folder of the current user)
    /// </summary>
    public string Store { get; init; }

    /// <summary>
    /// Compare one satellite only (default: all satellites)
    /// </summary>
    public string Satellite { get; init; }

    /// <summary>
    /// Number of positional arguments given
    /// </summary>
    public int ArgumentCount { get; init; }

    /// <summary>
    /// True for the form with two package files
    /// </summary>
    public bool IsFileForm => ArgumentCount == 2;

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
        if (ArgumentCount is not (2 or 3))
        {
            return "Expected <PackageId> <VersionA> <VersionB> or <FileA> <FileB>";
        }
        if (IsFileForm)
        {
            if (string.IsNullOrWhiteSpace(FileA) || string.IsNullOrWhiteSpace(FileB))
            {
                return "Missing package file";
            }
            if (Store != null)
            {
                return "Store applies to the form with package identifier and versions only";
            }
        }
        else if (string.IsNullOrWhiteSpace(PackageId) || string.IsNullOrWhiteSpace(VersionA) || string.IsNullOrWhiteSpace(VersionB))
        {
            return "Missing package identifier or version";
        }
        if (Store != null && string.IsNullOrWhiteSpace(Store))
        {
            return "Invalid Store: the folder is empty";
        }
        if (Satellite != null && string.IsNullOrWhiteSpace(Satellite))
        {
            return "Invalid Satellite: the name is empty";
        }
        return null;
    }

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static LexDiffParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(Store), nameof(Satellite));
        string At(int index) => positionals.Count > index ? positionals[index] : null;
        var files = positionals.Count == 2;
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(Store), nameof(Satellite)],
                [], 3),
            PackageId = files ? null : At(0),
            VersionA = files ? null : At(1),
            VersionB = files ? null : At(2),
            FileA = files ? At(0) : null,
            FileB = files ? At(1) : null,
            Store = parser.GetByName(nameof(Store)),
            Satellite = parser.GetByName(nameof(Satellite)),
            ArgumentCount = positionals.Count
        };
    }
}
