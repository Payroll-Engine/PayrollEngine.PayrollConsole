using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;

namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Installs an extension package (zip) into the extensions folder of the console
/// </summary>
[Command("ExtensionInstall")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class ExtensionInstallCommand : CommandBase<ExtensionInstallParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Extensions folder, default: the extensions folder of the running console (tests)</summary>
    internal string ExtensionsPath { get; set; }

    /// <summary>Extension folders loaded by the console, default: the loaded extensions of the running console (tests)</summary>
    internal IEnumerable<string> LoadedPaths { get; set; }

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, ExtensionInstallParameters parameters)
    {
        var console = context.Console;
        var extensionsPath = ExtensionsPath ?? ExtensionCatalog.ExtensionsPath;
        DisplayTitle(console, "Extension install");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            console.DisplayTextLine(Line("Package source", parameters.Source ?? "-"));
            console.DisplayTextLine(Line("Extensions", extensionsPath ?? "-"));
            console.DisplayTextLine(Line("Install mode", parameters.InstallMode));
            console.DisplayTextLine(Line("Run mode", parameters.RunMode));
        }
        console.DisplayNewLine();

        var problem = parameters.Problem();
        if (problem != null)
        {
            return Task.FromResult(Fail(console, ProgramExitCode.InvalidOptions, problem));
        }
        if (string.IsNullOrWhiteSpace(extensionsPath))
        {
            return Task.FromResult(Fail(console, ProgramExitCode.GenericError, "Unknown extensions folder of the console."));
        }

        var packageFile = LexInstallCommand.ResolveFile(parameters.Source, out var fileProblem);
        if (packageFile == null)
        {
            return Task.FromResult(Fail(console, ProgramExitCode.InvalidInput, fileProblem));
        }

        try
        {
            var loadedPaths = LoadedPaths ?? ExtensionCatalog.Extensions
                .Where(x => x.Status == ExtensionStatus.Loaded)
                .Select(x => x.Path);
            var result = new ExtensionInstaller(extensionsPath, loadedPaths).Install(packageFile,
                parameters.InstallMode, parameters.RunMode == LexPackageRunMode.DryRun);
            DisplayResult(console, packageFile, result);
            Log.Information("ExtensionInstall {Extension} {Version}: {Outcome}", result.Manifest.Name,
                result.Manifest.Version, result.Outcome);
            return Task.FromResult((int)ProgramExitCode.Ok);
        }
        catch (ExtensionInstallException exception)
        {
            return Task.FromResult(Fail(console, exception.ExitCode, exception.Message));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(Fail(console, ProgramExitCode.GenericError, exception.Message));
        }
        catch (Exception exception)
        {
            ProcessError(console, exception);
            return Task.FromResult(Fail(console, ProgramExitCode.GenericError, exception.GetBaseException().Message));
        }
    }

    private static void DisplayResult(ICommandConsole console, string packageFile, ExtensionInstallResult result)
    {
        var manifest = result.Manifest;
        console.DisplayTextLine(Line("Source", Path.GetFileName(packageFile)));
        console.DisplayTextLine(Line("Extension", manifest.Name));
        console.DisplayTextLine(Line("Version", manifest.Version));
        if (result.PreviousVersion != null && result.Outcome == ExtensionInstallOutcome.Replaced)
        {
            console.DisplayTextLine(Line("Previous version", result.PreviousVersion));
        }
        console.DisplayTextLine(Line("Requires console", manifest.RequiresConsole));
        console.DisplayTextLine(Line("Files", manifest.Files.Count));
        console.DisplayTextLine(Line("Folder", result.Directory));

        var resultText = result.DryRun
            ? $"{result.Outcome} (dry run, nothing installed)"
            : result.Outcome.ToString();
        console.DisplaySuccessLine(Line("Result", resultText));
        if (!result.DryRun)
        {
            console.DisplayTextLine(Line("Next", "Extensions"));
        }
    }

    /// <summary>
    /// Display the failure: cause in one line, then the log file
    /// </summary>
    private static int Fail(ICommandConsole console, ProgramExitCode exitCode, string message)
    {
        console.DisplayErrorLine(message);
        if (!string.IsNullOrWhiteSpace(ConsoleLog.CurrentFile))
        {
            console.DisplayTextLine(Line("Log file", ConsoleLog.CurrentFile));
        }
        Log.Error("ExtensionInstall failed ({ExitCode}): {Message}", (int)exitCode, message);
        return (int)exitCode;
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        ExtensionInstallParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- ExtensionInstall");
        console.DisplayTextLine("      Install an extension package into the extensions folder of this console");
        console.DisplayTextLine("      The package is a zip file with the content of the extension folder, extension.json in its root");
        console.DisplayTextLine("      The manifest, the console extension API and all file hashes are checked before the extension is installed");
        console.DisplayTextLine("      The same version with the same files is reported as AlreadyInstalled; another installed version needs /overwrite");
        console.DisplayTextLine("      A failed replacement restores the previous extension. A running console keeps the version it has loaded");
        console.DisplayTextLine("      Exit code 6 if the package is invalid or another version is installed, -1 if the extension folder is in use");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package file or file mask with exactly one match [Source]");
        console.DisplayTextLine("      Toggles:");
        console.DisplayTextLine("          install mode: /new (default) or /overwrite (replace an installed extension)");
        console.DisplayTextLine("          run mode: /execute (default) or /dryrun (check the package, install nothing)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          ExtensionInstall MyExtension.1.0.0.zip");
        console.DisplayTextLine("          ExtensionInstall MyExtension.*.zip /overwrite");
        console.DisplayTextLine("          ExtensionInstall C:\\packages\\MyExtension.1.0.0.zip /dryrun");
    }
}
