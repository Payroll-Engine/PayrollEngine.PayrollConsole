using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Installs a lex package (.lexpkg) into the local package store.
/// A thin wrapper over <see cref="LexPackageStore"/>; the console needs no backend. The source is a file, a file
/// mask with exactly one match or a https URL.
/// </summary>
[Command("LexInstall")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class LexInstallCommand : CommandBase<LexInstallParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <summary>Message handler of the download (tests)</summary>
    internal HttpMessageHandler DownloadHandler { get; set; }

    /// <inheritdoc />
    protected override async Task<int> Execute(CommandContext context, LexInstallParameters parameters)
    {
        DisplayTitle(context.Console, "Lex Install");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            context.Console.DisplayTextLine(Line("Package source", DisplaySource(parameters.Source)));
            context.Console.DisplayTextLine(Line("Store folder",
                PackageStoreLocation.Resolve(parameters.Store, EnvironmentVariable)));
            context.Console.DisplayTextLine(Line("Run mode", parameters.RunMode));
        }
        context.Console.DisplayNewLine();

        var problem = parameters.Problem();
        if (problem != null)
        {
            context.Console.DisplayErrorLine(problem);
            return (int)ProgramExitCode.InvalidOptions;
        }

        var isUrl = IsUrl(parameters.Source);
        if (isUrl)
        {
            var urlProblem = PackageDownloader.Problem(parameters.Source);
            if (urlProblem != null)
            {
                return Fail(context, ProgramExitCode.InvalidOptions, $"Download rejected: {urlProblem}.");
            }
        }

        PackageStore store;
        try
        {
            store = PackageStoreLocation.Open(parameters.Store, EnvironmentVariable);
        }
        catch (PackageStoreException exception)
        {
            return Fail(context, ProgramExitCode.InvalidOptions, exception.Message);
        }

        string downloadFolder = null;
        try
        {
            string packageFile;
            if (isUrl)
            {
                downloadFolder = PackageCommandSupport.CreateDownloadFolder();
                packageFile = await new PackageDownloader(DownloadHandler).DownloadAsync(parameters.Source,
                    EnvironmentVariable(PackageStoreLocation.TokenVariable), downloadFolder,
                    PackageLimits.Lex.MaxPackageBytes);
            }
            else
            {
                packageFile = ResolveFile(parameters.Source, out var fileProblem);
                if (packageFile == null)
                {
                    return Fail(context, ProgramExitCode.InvalidInput, fileProblem);
                }
            }

            var dryRun = parameters.RunMode == LexPackageRunMode.DryRun;
            var result = await new LexPackageStore(store).InstallAsync(packageFile,
                PackageStoreLocation.Tool("LexInstall"), isUrl ? "download" : "file", dryRun);

            DisplayResult(context.Console, packageFile, store, result);
            Log.Information("LexInstall {Package} {Version}: {Outcome}",
                result.Manifest.PackageId, result.Manifest.Version, result.Outcome);
            return (int)ProgramExitCode.Ok;
        }
        catch (PackageDownloadException exception)
        {
            return Fail(context, ProgramExitCode.HttpError, exception.Message);
        }
        catch (PackageFormatException exception)
        {
            return Fail(context, ProgramExitCode.InvalidInput, exception.Message);
        }
        catch (PackageStoreException exception)
        {
            return Fail(context, ProgramExitCode.GenericError, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return Fail(context, ProgramExitCode.GenericError, exception.Message);
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            return Fail(context, ProgramExitCode.GenericError, exception.GetBaseException().Message);
        }
        finally
        {
            DeleteFolder(downloadFolder);
        }
    }

    private static void DisplayResult(ICommandConsole console, string packageFile, PackageStore store,
        LexInstallResult result)
    {
        var manifest = result.Manifest;
        console.DisplayTextLine(Line("Source", Path.GetFileName(packageFile)));
        console.DisplayTextLine(Line("Package", manifest.PackageId));
        console.DisplayTextLine(Line("Version", manifest.Version));
        console.DisplayTextLine(Line("Evidence", manifest.Evidence.ToString().ToLowerInvariant()));
        console.DisplayTextLine(Line("Satellites", string.Join(", ", manifest.Satellites.Select(x => x.Name))));
        console.DisplayTextLine(Line("Content hash", manifest.ContentHash));
        console.DisplayTextLine(Line("Store", store.Root));
        var outcome = PackageCommandSupport.ResultText(result.Outcome, result.ExpectedOutcome, result.Warnings,
            out var otherWarnings);
        foreach (var warning in otherWarnings)
        {
            console.DisplayInfoLine(Line("Warning", warning));
        }
        console.DisplaySuccessLine(Line("Result", outcome));
    }

    /// <summary>
    /// Display the failure: cause in one line, then the log file
    /// </summary>
    private static int Fail(CommandContext context, ProgramExitCode exitCode, string message)
    {
        context.Console.DisplayErrorLine(message);
        if (!string.IsNullOrWhiteSpace(ConsoleLog.CurrentFile))
        {
            context.Console.DisplayTextLine(Line("Log file", ConsoleLog.CurrentFile));
        }
        Log.Error("LexInstall failed ({ExitCode}): {Message}", (int)exitCode, message);
        return (int)exitCode;
    }

    /// <summary>
    /// A source with a scheme is a URL, otherwise a file or file mask
    /// </summary>
    private static bool IsUrl(string source) =>
        source != null && source.Contains("://", StringComparison.Ordinal);

    /// <summary>
    /// The source for output: a URL without user information, query and fragment
    /// </summary>
    private static string DisplaySource(string source) =>
        string.IsNullOrWhiteSpace(source) ? "-" : IsUrl(source) ? PackageDownloader.Display(source) : source;

    /// <summary>
    /// An existing file, or the single match of a file mask; null with the reason otherwise
    /// </summary>
    internal static string ResolveFile(string source, out string problem)
    {
        // the arguments are validated before (LexInstallParameters.Problem); this states the contract
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        problem = null;
        if (File.Exists(source))
        {
            return source;
        }
        try
        {
            var info = new FileInfo(source);
            var directory = info.DirectoryName ?? Directory.GetCurrentDirectory();
            var matches = Directory.Exists(directory) ? Directory.GetFiles(directory, info.Name) : [];
            switch (matches.Length)
            {
                case 0:
                    problem = $"Package file not found: {source}";
                    return null;
                case 1:
                    return matches[0];
                default:
                    problem = $"Ambiguous package path '{source}' matches {matches.Length} files. " +
                              "Specify the exact file name.";
                    return null;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            problem = $"Invalid package path '{source}': {exception.Message}";
            return null;
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (folder == null)
        {
            return;
        }
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort: the folder is in the temporary folder of the user
        }
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        LexInstallParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- LexInstall");
        console.DisplayTextLine("      Install a lex package (.lexpkg) into the local package store.");
        console.DisplayTextLine("      The package is checked completely before it becomes visible; the same version with other content is rejected.");
        console.DisplayTextLine("      An installed version whose files differ from the package is replaced (result Repaired).");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      An https download sends the bearer token of the environment variable PAYROLL_ENGINE_PACKAGE_TOKEN, if set.");
        console.DisplayTextLine("      Store folder: argument Store:, else environment variable PAYROLL_ENGINE_PACKAGE_STORE, else the folder of the current user.");
        console.DisplayTextLine("      Exit code 6 if the package is invalid or the version exists with other content.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package file, file mask with exactly one match, or https URL [Source]");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Store: package store folder (fully qualified, no network path)");
        console.DisplayTextLine("      Toggles:");
        console.DisplayTextLine("          run mode: /execute (default) or /dryrun (check the package, install nothing)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          LexInstall Example.Regulation.XX.Lex.2026.1.lexpkg");
        console.DisplayTextLine("          LexInstall Example.Regulation.XX.Lex.*.lexpkg /dryrun");
        console.DisplayTextLine("          LexInstall pkg.lexpkg Store:C:\\PayrollEngine\\packages");
        console.DisplayTextLine("          LexInstall https://example.org/packages/Example.Regulation.XX.Lex.2026.1.lexpkg");
    }
}
