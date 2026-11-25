using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Compares two versions of a lex package: two installed versions of a package, or two package files.
/// A thin wrapper over <see cref="LexPackageDiff"/>; the console needs no backend and changes nothing.
/// </summary>
[Command("LexDiff")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class LexDiffCommand : CommandBase<LexDiffParameters>
{
    private const int LabelWidth = 17;
    private const int EntryWidth = 34;

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, LexDiffParameters parameters)
    {
        DisplayTitle(context.Console, "Lex Diff");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            if (parameters.IsFileForm)
            {
                context.Console.DisplayTextLine(Line("Package A", parameters.FileA ?? "-"));
                context.Console.DisplayTextLine(Line("Package B", parameters.FileB ?? "-"));
            }
            else
            {
                context.Console.DisplayTextLine(Line("Package id", parameters.PackageId ?? "-"));
                context.Console.DisplayTextLine(Line("Version A", parameters.VersionA ?? "-"));
                context.Console.DisplayTextLine(Line("Version B", parameters.VersionB ?? "-"));
                context.Console.DisplayTextLine(Line("Store folder",
                    PackageStoreLocation.Resolve(parameters.Store, EnvironmentVariable)));
            }
            context.Console.DisplayTextLine(Line("Satellite", string.IsNullOrWhiteSpace(parameters.Satellite) ? "all" : parameters.Satellite));
        }
        context.Console.DisplayNewLine();

        var problem = parameters.Problem();
        if (problem != null)
        {
            context.Console.DisplayErrorLine(problem);
            return Task.FromResult((int)ProgramExitCode.InvalidOptions);
        }

        try
        {
            var satellite = string.IsNullOrWhiteSpace(parameters.Satellite) ? null : parameters.Satellite;
            LexPackageDiff diff;
            if (parameters.IsFileForm)
            {
                diff = CompareFiles(parameters, satellite, out var failure);
                if (diff == null)
                {
                    return Task.FromResult(Fail(context, ProgramExitCode.InvalidInput, failure));
                }
            }
            else
            {
                PackageStore store;
                try
                {
                    store = PackageStoreLocation.Open(parameters.Store, EnvironmentVariable);
                }
                catch (PackageStoreException exception)
                {
                    context.Console.DisplayErrorLine(exception.Message);
                    return Task.FromResult((int)ProgramExitCode.InvalidOptions);
                }
                diff = CompareInstalled(new LexPackageStore(store), store, parameters, satellite, out var failure);
                if (diff == null)
                {
                    return Task.FromResult(Fail(context, ProgramExitCode.InvalidInput, failure));
                }
            }

            Display(context.Console, diff);
            Log.Information("LexDiff {Package} {VersionA} -> {VersionB}: {Satellites} satellite(s)",
                diff.PackageId, diff.VersionA, diff.VersionB, diff.Satellites.Count);
            return Task.FromResult((int)ProgramExitCode.Ok);
        }
        catch (Exception exception) when (exception is PackageFormatException or ArgumentException)
        {
            return Task.FromResult(Fail(context, ProgramExitCode.InvalidInput, exception.Message));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PackageStoreException)
        {
            return Task.FromResult(Fail(context, ProgramExitCode.GenericError, exception.Message));
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            return Task.FromResult(Fail(context, ProgramExitCode.GenericError, exception.GetBaseException().Message));
        }
    }

    private static LexPackageDiff CompareInstalled(LexPackageStore lexStore, PackageStore store,
        LexDiffParameters parameters, string satellite, out string failure)
    {
        failure = null;
        var versionA = lexStore.Resolve(parameters.PackageId, parameters.VersionA);
        var versionB = lexStore.Resolve(parameters.PackageId, parameters.VersionB);
        if (versionA == null || versionB == null)
        {
            var missing = versionA == null ? parameters.VersionA : parameters.VersionB;
            failure = $"Version {missing} of {parameters.PackageId} is not installed in store {store.Root}.";
            return null;
        }
        return LexPackageDiff.Compare(versionA, versionB, satellite);
    }

    private static LexPackageDiff CompareFiles(LexDiffParameters parameters, string satellite, out string failure)
    {
        var fileA = LexInstallCommand.ResolveFile(parameters.FileA, out failure);
        if (fileA == null)
        {
            return null;
        }
        var fileB = LexInstallCommand.ResolveFile(parameters.FileB, out failure);
        if (fileB == null)
        {
            return null;
        }
        failure = null;
        using var archiveA = LexPackageArchive.Open(fileA);
        using var archiveB = LexPackageArchive.Open(fileB);
        foreach (var (archive, file) in new[] { (archiveA, fileA), (archiveB, fileB) })
        {
            var problems = archive.Verify();
            if (problems.Count > 0)
            {
                failure = $"Package {Path.GetFileName(file)} is invalid: {problems[0]}";
                return null;
            }
        }
        return LexPackageDiff.Compare(archiveA, archiveB, satellite);
    }

    private static void Display(ICommandConsole console, LexPackageDiff diff)
    {
        console.DisplayTextLine(Line("Package", diff.PackageId));
        console.DisplayTextLine(Line("Versions", $"{diff.VersionA} -> {diff.VersionB}"));
        foreach (var satellite in diff.Satellites)
        {
            DisplaySatellite(console, satellite);
        }
        console.DisplayTextLine(Line("Summary", Summary(diff)));
    }

    private static void DisplaySatellite(ICommandConsole console, LexSatelliteDiff satellite)
    {
        var state = satellite.Kind switch
        {
            LexDiffKind.Added => $"added ({satellite.Entries.Count} entries)",
            LexDiffKind.Removed => $"removed ({satellite.Entries.Count} entries)",
            LexDiffKind.Changed => "changed",
            _ => "unchanged"
        };
        console.DisplayTextLine(Line("Satellite", satellite.Name.PadRight(LabelWidth)) + state);
        if (satellite.Kind != LexDiffKind.Changed)
        {
            return;
        }

        var width = Math.Max(EntryWidth, satellite.Entries.Select(x => x.Key.Length + 4).DefaultIfEmpty(0).Max() + 2);
        foreach (var entry in satellite.Entries)
        {
            var text = $"  {Symbol(entry.Kind)} {entry.Key}";
            console.DisplayTextLine(entry.Kind == LexDiffKind.Changed
                ? text.PadRight(width) + string.Join(", ", entry.Fields)
                : text);
        }
        foreach (var source in satellite.Sources)
        {
            console.DisplayTextLine($"  {Symbol(source.Kind)} source {source.Url}");
        }
        foreach (var index in satellite.Index)
        {
            console.DisplayTextLine(index.Key == null
                ? $"  {Symbol(index.Kind)} lookup {index.Lookup}"
                : $"  {Symbol(index.Kind)} index {index.Lookup}.{index.Key}");
        }
        if (satellite.Entries.Count == 0 && satellite.Sources.Count == 0 && satellite.Index.Count == 0)
        {
            console.DisplayTextLine("  ~ source hash only (no compared field changed)");
        }
    }

    /// <summary>
    /// Counts of the summary: satellites of all kinds, entries and sources of the changed satellites
    /// </summary>
    private static string Summary(LexPackageDiff diff)
    {
        var changed = diff.Satellites.Where(x => x.Kind == LexDiffKind.Changed).ToList();
        return $"satellites {Counts(diff.Satellites.Select(x => x.Kind))}; " +
               $"entries {Counts(changed.SelectMany(x => x.Entries).Select(x => x.Kind))}; " +
               $"sources {Counts(changed.SelectMany(x => x.Sources).Select(x => x.Kind))}";
    }

    private static string Counts(IEnumerable<LexDiffKind> kinds)
    {
        var list = kinds.ToList();
        return $"+{list.Count(x => x == LexDiffKind.Added)} -{list.Count(x => x == LexDiffKind.Removed)} " +
               $"~{list.Count(x => x == LexDiffKind.Changed)}";
    }

    private static string Symbol(LexDiffKind kind) =>
        kind switch
        {
            LexDiffKind.Added => "+",
            LexDiffKind.Removed => "-",
            _ => "~"
        };

    /// <summary>
    /// Display the failure in one line and log it
    /// </summary>
    private static int Fail(CommandContext context, ProgramExitCode exitCode, string message)
    {
        context.Console.DisplayErrorLine(message);
        Log.Error("LexDiff failed ({ExitCode}): {Message}", (int)exitCode, message);
        return (int)exitCode;
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        LexDiffParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- LexDiff");
        console.DisplayTextLine("      Compare two versions of a lex package: satellites, entries, sources and lookup index.");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      Two forms: a package identifier with two installed versions, or two package files");
        console.DisplayTextLine("      (checked like LexInstall /dryrun, nothing is installed). Evidence documents are not compared.");
        console.DisplayTextLine("      Differences are no error (exit code 0). Exit code 6 if a version or file is missing or invalid.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package identifier [PackageId], or first package file [FileA]");
        console.DisplayTextLine("          2. first version [VersionA], or second package file [FileB]");
        console.DisplayTextLine("          3. second version [VersionB] (package identifier form only)");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Store: package store folder (package identifier form only; default: PAYROLL_ENGINE_PACKAGE_STORE or the folder of the current user)");
        console.DisplayTextLine("          Satellite: compare this satellite only (default: all satellites)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          LexDiff Example.Regulation.XX.Lex 2026.1 2026.2");
        console.DisplayTextLine("          LexDiff Example.Regulation.XX.Lex 2026.1 2026.2 Satellite:Data.Tax.2026");
        console.DisplayTextLine("          LexDiff Example.Regulation.XX.Lex.2026.1.lexpkg Example.Regulation.XX.Lex.2026.2.lexpkg");
    }
}
