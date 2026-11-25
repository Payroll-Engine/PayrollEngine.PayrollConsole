using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Removes an extension from the extensions folder of the console
/// </summary>
[Command("ExtensionUninstall")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class ExtensionUninstallCommand : CommandBase<ExtensionUninstallParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Extensions folder, default: the extensions folder of the running console (tests)</summary>
    internal string ExtensionsPath { get; set; }

    /// <summary>Extension folders loaded by the console, default: the loaded extensions of the running console (tests)</summary>
    internal IEnumerable<string> LoadedPaths { get; set; }

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, ExtensionUninstallParameters parameters)
    {
        var console = context.Console;
        var extensionsPath = ExtensionsPath ?? ExtensionCatalog.ExtensionsPath;
        DisplayTitle(console, "Extension uninstall");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            console.DisplayTextLine(Line("Extension", parameters.Name ?? "-"));
            console.DisplayTextLine(Line("Extensions", extensionsPath ?? "-"));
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

        try
        {
            var loadedPaths = LoadedPaths ?? ExtensionCatalog.Extensions
                .Where(x => x.Status == ExtensionStatus.Loaded)
                .Select(x => x.Path);
            var folder = new ExtensionInstaller(extensionsPath, loadedPaths).Uninstall(parameters.Name, out var version);
            var title = version == null ? Path.GetFileName(folder) : $"{Path.GetFileName(folder)} {version}";
            console.DisplaySuccessLine(Line("Removed", title));
            console.DisplayTextLine(Line("Folder", folder));
            Log.Information("ExtensionUninstall {Extension} {Version}: removed", parameters.Name, version);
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

    private static int Fail(ICommandConsole console, ProgramExitCode exitCode, string message)
    {
        console.DisplayErrorLine(message);
        Log.Error("ExtensionUninstall failed ({ExitCode}): {Message}", (int)exitCode, message);
        return (int)exitCode;
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        ExtensionUninstallParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- ExtensionUninstall");
        console.DisplayTextLine("      Remove an extension from the extensions folder of this console");
        console.DisplayTextLine("      A running console keeps the extension until it ends");
        console.DisplayTextLine("      Exit code 6 if the extension is not installed, -1 if the extension folder is in use");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. extension name [Name]");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          ExtensionUninstall MyExtension");
    }
}
