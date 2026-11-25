using System;
using System.Linq;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Packs the frozen lex snapshots of data satellites into a lex package (.lexpkg).
/// A thin wrapper over <see cref="LexPackageBuilder"/>; the console needs no backend.
/// </summary>
[Command("LexPack")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class LexPackCommand : CommandBase<LexPackParameters>
{
    private const int LabelWidth = 17;

    /// <inheritdoc />
    protected override async Task<int> Execute(CommandContext context, LexPackParameters parameters)
    {
        // /schema — print the JSON Schema of the declaration and exit
        if (parameters.SchemaMode == LexSchemaMode.Schema)
        {
            context.Console.DisplayTextLine(LexPackageDeclaration.SchemaJson);
            return (int)ProgramExitCode.Ok;
        }

        DisplayTitle(context.Console, "Lex Pack");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            context.Console.DisplayTextLine(Line("Output", string.IsNullOrWhiteSpace(parameters.Output) ? "-" : parameters.Output));
            context.Console.DisplayTextLine(Line("Evidence mode", string.IsNullOrWhiteSpace(parameters.Evidence) ? "-" : parameters.Evidence));
            context.Console.DisplayTextLine(Line("Run mode", parameters.RunMode));
        }
        context.Console.DisplayNewLine();

        var problem = parameters.Problem();
        if (problem != null)
        {
            context.Console.DisplayErrorLine(problem);
            return (int)ProgramExitCode.InvalidOptions;
        }

        try
        {
            var dryRun = parameters.RunMode == LexPackageRunMode.DryRun;
            var result = await LexPackageBuilder.PackAsync(new LexPackOptions
            {
                DeclarationPath = parameters.Declaration,
                OutputDirectory = string.IsNullOrWhiteSpace(parameters.Output) ? null : parameters.Output,
                Evidence = parameters.EvidenceLevel,
                DryRun = dryRun,
                Tool = PackageStoreLocation.Tool("LexPack")
            });

            foreach (var notice in result.Notices)
            {
                context.Console.DisplayInfoLine(Line("Notice", notice));
            }

            if (!result.Succeeded)
            {
                foreach (var finding in result.Findings)
                {
                    context.Console.DisplayErrorLine(
                        $"Rejected  {finding.Satellite ?? "-"}  {finding.Rule}  {finding.Subject ?? "-"}: {finding.Message}");
                }
                var rejected = $"LexPack rejected the declaration: {result.Findings.Count} finding(s).";
                context.Console.DisplayErrorLine(rejected);
                Log.Error("{Message}", rejected);
                return (int)ProgramExitCode.InvalidInput;
            }

            DisplayResult(context.Console, parameters, result, dryRun);
            Log.Information("LexPack {Mode} {PackageFile}", dryRun ? "checked" : "wrote", result.PackagePath);
            return (int)ProgramExitCode.Ok;
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            context.Console.DisplayErrorLine(exception.GetBaseException().Message);
            return (int)ProgramExitCode.GenericError;
        }
    }

    private static void DisplayResult(ICommandConsole console, LexPackParameters parameters, LexPackResult result,
        bool dryRun)
    {
        var manifest = result.Manifest;
        console.DisplayTextLine(Line("Declaration", parameters.Declaration));
        console.DisplayTextLine(Line("Package", manifest.PackageId));
        console.DisplayTextLine(Line("Version", manifest.Version));
        console.DisplayTextLine(Line("Evidence", manifest.Evidence.ToString().ToLowerInvariant()));

        var width = manifest.Satellites.Count == 0 ? 0 : manifest.Satellites.Max(x => x.Name.Length) + 4;
        foreach (var satellite in manifest.Satellites)
        {
            var entries = result.Snapshots.TryGetValue(satellite.Name, out var snapshot)
                ? snapshot.Values.Count.ToString()
                : "-";
            var content = satellite.Files.Count(x => x.Kind == LexFileKind.Content);
            var evidence = satellite.Files.Count(x => x.Kind == LexFileKind.Evidence);
            var notPacked = satellite.OmittedFiles.Count > 0 ? $" ({satellite.OmittedFiles.Count} not packed)" : string.Empty;
            console.DisplayTextLine(Line("Satellite",
                $"{satellite.Name.PadRight(width)}entries {entries}  content {content}  evidence {evidence}{notPacked}"));
        }

        console.DisplayTextLine(Line("Content hash", manifest.ContentHash));
        console.DisplayTextLine(Line("Package file", result.PackagePath));
        if (dryRun)
        {
            console.DisplayTextLine(Line("Result", "Dry run: nothing written"));
            return;
        }
        console.DisplayTextLine(Line("Package size", $"{Math.Max(1, (result.PackageSize + 1023) / 1024)} KB"));
        console.DisplayTextLine(Line("Package SHA-256", result.PackageSha256));
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        LexPackParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- LexPack");
        console.DisplayTextLine("      Pack the frozen lex snapshots of data satellites into a lex package (.lexpkg).");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      The declaration lex-package.json lists the satellites; each needs a current snapshot.json.");
        console.DisplayTextLine("      A package file of the same name is never overwritten.");
        console.DisplayTextLine("      Exit code 6 if the declaration is rejected.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. path of the declaration [Declaration] (lex-package.json)");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Output: target folder (default: nupkgs next to the declaration)");
        console.DisplayTextLine("          Evidence: snapshot or evidence (overrides the declaration)");
        console.DisplayTextLine("      Toggles:");
        console.DisplayTextLine("          run mode: /execute (default) or /dryrun (all checks, nothing written)");
        console.DisplayTextLine("      Special:");
        console.DisplayTextLine("          /schema  — print the JSON Schema of the declaration and exit");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          LexPack 2026/lex-package.json");
        console.DisplayTextLine("          LexPack 2026/lex-package.json /dryrun");
        console.DisplayTextLine("          LexPack 2026/lex-package.json Output:C:\\Packages Evidence:evidence");
        console.DisplayTextLine("          LexPack /schema");
    }
}
