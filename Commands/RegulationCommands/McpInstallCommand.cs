using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Installs a server package (.mcppkg) into the local package store.
/// A thin wrapper over <see cref="ServerPackageStore"/>; the console needs no backend. The source is a file, a
/// file mask with exactly one match or a https URL.
/// </summary>
[Command("McpInstall")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class McpInstallCommand : CommandBase<McpInstallParameters>
{
    private const int LabelWidth = 17;
    private const string ManifestFileName = "mcp-package.json";

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <summary>Message handler of the download (tests)</summary>
    internal HttpMessageHandler DownloadHandler { get; set; }

    /// <inheritdoc />
    protected override async Task<int> Execute(CommandContext context, McpInstallParameters parameters)
    {
        DisplayTitle(context.Console, "Mcp Install");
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

        ServerPackageStore serverStore;
        try
        {
            serverStore = new ServerPackageStore(PackageStoreLocation.OpenForServer(parameters.Store, EnvironmentVariable));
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
                downloadFolder = Path.Combine(Path.GetTempPath(), "pecmd-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(downloadFolder);
                packageFile = await new PackageDownloader(DownloadHandler).DownloadAsync(parameters.Source,
                    EnvironmentVariable(PackageStoreLocation.TokenVariable), downloadFolder,
                    PackageLimits.Server.MaxPackageBytes, fallbackFileName: "package.mcppkg");
            }
            else
            {
                packageFile = LexInstallCommand.ResolveFile(parameters.Source, out var fileProblem);
                if (packageFile == null)
                {
                    return Fail(context, ProgramExitCode.InvalidInput, fileProblem);
                }
            }

            var dryRun = parameters.RunMode == LexPackageRunMode.DryRun;
            var before = new InstalledSnapshot(serverStore, packageFile);
            var outcome = await serverStore.InstallAsync(packageFile, PackageStoreLocation.Tool("McpInstall"),
                isUrl ? "download" : "file", dryRun);

            // the library accepted the package: the manifest is valid
            var manifest = ReadManifest(packageFile);
            DisplayResult(context.Console, serverStore, packageFile, manifest, outcome, before.ExpectedOutcome(manifest));
            Log.Information("McpInstall {Package} {Version}: {Outcome}", manifest.PackageId, manifest.Version, outcome);
            return (int)ProgramExitCode.Ok;
        }
        catch (PackageDownloadException exception)
        {
            return Fail(context, ProgramExitCode.HttpError, exception.Message);
        }
        catch (Exception exception) when (exception is PackageFormatException or InvalidDataException)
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

    /// <summary>
    /// The installed versions before the installation: tells the expected result of a dry run
    /// </summary>
    private sealed class InstalledSnapshot
    {
        private readonly InstalledServerPackage[] installed;

        internal InstalledSnapshot(ServerPackageStore store, string packageFile)
        {
            // the identifier is read only for the dry run; an unreadable package is rejected by the installation
            try
            {
                var manifest = ReadManifest(packageFile);
                installed = store.List(manifest.PackageId).ToArray();
            }
            catch (Exception exception) when (exception is PackageFormatException or InvalidDataException or IOException)
            {
                installed = [];
            }
        }

        internal PackageInstallOutcome ExpectedOutcome(ServerPackageManifest manifest)
        {
            var same = installed.FirstOrDefault(x =>
                string.Equals(x.Version, manifest.Version, StringComparison.OrdinalIgnoreCase) && x.Record != null);
            return same != null ? PackageInstallOutcome.AlreadyInstalled : PackageInstallOutcome.Installed;
        }
    }

    /// <summary>
    /// The manifest of a package file that the library has already checked
    /// </summary>
    private static ServerPackageManifest ReadManifest(string packageFile)
    {
        var limit = PackageLimits.Server.MaxManifestBytes;
        using var archive = ZipFile.OpenRead(packageFile);
        var entry = archive.GetEntry(ManifestFileName) ??
                    throw new PackageFormatException($"Package {Path.GetFileName(packageFile)} has no {ManifestFileName}.");
        if (entry.Length > limit)
        {
            throw new PackageFormatException($"{ManifestFileName} is larger than {limit} bytes.");
        }
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > limit)
            {
                throw new PackageFormatException($"{ManifestFileName} is larger than {limit} bytes.");
            }
            memory.Write(buffer, 0, read);
        }
        return ServerPackageManifest.Parse(memory.ToArray());
    }

    private static void DisplayResult(ICommandConsole console, ServerPackageStore serverStore, string packageFile,
        ServerPackageManifest manifest, PackageInstallOutcome outcome, PackageInstallOutcome expected)
    {
        var installed = serverStore.List(manifest.PackageId).FirstOrDefault(x =>
            string.Equals(x.Version, manifest.Version, StringComparison.OrdinalIgnoreCase));
        var directory = installed?.Directory ?? Path.Combine(serverStore.Store.KindDirectory(PackageKind.McpServer),
            manifest.PackageId, manifest.Version);
        var program = installed?.EntryPointPath ?? Path.GetFullPath(Path.Combine(directory,
            manifest.EntryPoint.Replace('/', Path.DirectorySeparatorChar)));

        console.DisplayTextLine(Line("Source", Path.GetFileName(packageFile)));
        console.DisplayTextLine(Line("Package", manifest.PackageId));
        console.DisplayTextLine(Line("Version", manifest.Version));
        console.DisplayTextLine(Line("Platform", manifest.Platform));
        console.DisplayTextLine(Line("Content hash", manifest.ContentHash));
        console.DisplayTextLine(Line("Store", serverStore.Store.Root));
        console.DisplayTextLine(Line("Install folder", directory));
        console.DisplayTextLine(Line("Program", program));
        console.DisplayTextLine(Line("Profiles", string.Join(", ", manifest.Profiles.Select(x => x.Name))));

        var consoleLine = PackageStoreLocation.ConsolePlatformLine();
        if (consoleLine != null && !string.Equals(manifest.PlatformLine, consoleLine, StringComparison.Ordinal))
        {
            var warning = $"The package belongs to platform line {manifest.PlatformLine}; this console is {consoleLine}.";
            console.DisplayInfoLine(Line("Warning", warning));
            Log.Warning("McpInstall: {Warning}", warning);
        }

        var result = outcome == PackageInstallOutcome.DryRun
            ? $"{expected} (dry run, nothing installed)"
            : outcome.ToString();
        console.DisplaySuccessLine(Line("Result", result));
        if (outcome != PackageInstallOutcome.DryRun)
        {
            console.DisplayTextLine(Line("Next", $"McpConfig {manifest.Profiles[0].Name}"));
        }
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
        Log.Error("McpInstall failed ({ExitCode}): {Message}", (int)exitCode, message);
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
        McpInstallParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- McpInstall");
        console.DisplayTextLine("      Install a server package (.mcppkg) into the local package store.");
        console.DisplayTextLine("      The package must match the platform of this machine; the files are checked completely before the package becomes visible.");
        console.DisplayTextLine("      The same version with other content is rejected. A package of another platform line than this console is installed with a warning.");
        console.DisplayTextLine("      An https download sends the bearer token of the environment variable PAYROLL_ENGINE_PACKAGE_TOKEN, if set.");
        console.DisplayTextLine("      Store folder: argument Store:, else environment variable PAYROLL_ENGINE_PACKAGE_STORE, else the folder of the current user.");
        console.DisplayTextLine("      Server packages contain a program: a network path or a network drive (Windows) is not permitted as store folder.");
        console.DisplayTextLine("      Exit code 6 if the package is invalid, for another platform, or the version exists with other content.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package file, file mask with exactly one match, or https URL [Source]");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Store: package store folder (fully qualified, local)");
        console.DisplayTextLine("      Toggles:");
        console.DisplayTextLine("          run mode: /execute (default) or /dryrun (check the package, install nothing)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          McpInstall Example.Server.1.3.1.win-x64.mcppkg");
        console.DisplayTextLine("          McpInstall Example.Server.*.win-x64.mcppkg /dryrun");
        console.DisplayTextLine("          McpInstall pkg.mcppkg Store:C:\\PayrollEngine\\packages");
        console.DisplayTextLine("          McpInstall https://example.org/packages/Example.Server.1.3.1.win-x64.mcppkg");
    }
}
