using System;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// LexPack command parameters
/// </summary>
public class LexPackParameters : ICommandParameters
{
    /// <summary>
    /// Path of the package declaration lex-package.json
    /// </summary>
    public string Declaration { get; init; }

    /// <summary>
    /// Output folder (default: nupkgs next to the declaration)
    /// </summary>
    public string Output { get; init; }

    /// <summary>
    /// Evidence level that overrides the declaration: snapshot or evidence
    /// </summary>
    public string Evidence { get; init; }

    /// <summary>
    /// Dry-run mode: all checks, nothing written (default: Execute)
    /// </summary>
    public LexPackageRunMode RunMode { get; private init; } = LexPackageRunMode.Execute;

    /// <summary>
    /// Print the JSON Schema of the declaration and exit
    /// </summary>
    public LexSchemaMode SchemaMode { get; private init; } = LexSchemaMode.NoSchema;

    /// <summary>
    /// The evidence level of the argument, null when not given or invalid
    /// </summary>
    public LexEvidenceLevel? EvidenceLevel =>
        string.IsNullOrWhiteSpace(Evidence) ? null :
        Enum.TryParse<LexEvidenceLevel>(Evidence, true, out var level) && Enum.IsDefined(level) ? level : null;

    /// <inheritdoc />
    public Type[] Toggles =>
    [
        typeof(LexPackageRunMode),
        typeof(LexSchemaMode)
    ];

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
        if (SchemaMode == LexSchemaMode.Schema)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(Declaration))
        {
            return "Missing declaration (path of lex-package.json)";
        }
        if (Evidence != null && EvidenceLevel == null)
        {
            return $"Invalid Evidence '{Evidence}': snapshot or evidence expected";
        }
        if (Output != null && string.IsNullOrWhiteSpace(Output))
        {
            return "Invalid Output: the folder is empty";
        }
        return null;
    }

    /// <inheritdoc />
    public string Test() => null;

    /// <summary>
    /// Parse command parameters
    /// </summary>
    public static LexPackParameters ParserFrom(CommandLineParser parser)
    {
        var positionals = LexArguments.Positionals(parser, nameof(Output), nameof(Evidence));
        return new()
        {
            ArgumentProblem = LexArguments.Problem(parser, [nameof(Output), nameof(Evidence)],
                [typeof(LexPackageRunMode), typeof(LexSchemaMode)], 1),
            Declaration = positionals.Count > 0 ? positionals[0] : null,
            Output = parser.GetByName(nameof(Output)),
            Evidence = parser.GetByName(nameof(Evidence)),
            RunMode = parser.GetEnumToggle(LexPackageRunMode.Execute),
            SchemaMode = parser.GetEnumToggle(LexSchemaMode.NoSchema)
        };
    }
}
