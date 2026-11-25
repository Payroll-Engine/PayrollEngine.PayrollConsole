using System;
using System.IO;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Removes installed server package versions from the local package store.
/// A thin wrapper over <see cref="ServerPackageStore"/>; the console needs no backend.
/// </summary>
[Command("McpUninstall")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class McpUninstallCommand : CommandBase<McpUninstallParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, McpUninstallParameters parameters)
    {
        DisplayTitle(context.Console, "Mcp Uninstall");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            context.Console.DisplayTextLine(Line("Package id", string.IsNullOrWhiteSpace(parameters.PackageId) ? "-" : parameters.PackageId));
            context.Console.DisplayTextLine(Line("Version", string.IsNullOrWhiteSpace(parameters.Version) ? "all" : parameters.Version));
            context.Console.DisplayTextLine(Line("Store folder",
                PackageStoreLocation.Resolve(parameters.Store, EnvironmentVariable)));
        }
        context.Console.DisplayNewLine();

        var problem = parameters.Problem();
        if (problem != null)
        {
            context.Console.DisplayErrorLine(problem);
            return Task.FromResult((int)ProgramExitCode.InvalidOptions);
        }

        ServerPackageStore serverStore;
        try
        {
            serverStore = new ServerPackageStore(PackageStoreLocation.OpenForServer(parameters.Store, EnvironmentVariable));
        }
        catch (PackageStoreException exception)
        {
            context.Console.DisplayErrorLine(exception.Message);
            return Task.FromResult((int)ProgramExitCode.InvalidOptions);
        }

        try
        {
            var version = string.IsNullOrWhiteSpace(parameters.Version) ? null : parameters.Version;
            var removed = serverStore.Uninstall(parameters.PackageId, version);
            if (removed.Count == 0)
            {
                var what = version == null ? parameters.PackageId : $"Version {version} of {parameters.PackageId}";
                var message = $"{what} is not installed in store {serverStore.Store.Root}.";
                context.Console.DisplayErrorLine(message);
                Log.Error("McpUninstall: {Message}", message);
                return Task.FromResult((int)ProgramExitCode.InvalidInput);
            }

            foreach (var removedVersion in removed)
            {
                context.Console.DisplaySuccessLine(Line("Removed", $"{parameters.PackageId} {removedVersion}"));
            }
            context.Console.DisplayTextLine(Line("Store", serverStore.Store.Root));
            context.Console.DisplayTextLine(Line("Note", "A client entry that points to a removed version no longer starts."));
            Log.Information("McpUninstall removed {Package}: {Versions}", parameters.PackageId, string.Join(", ", removed));
            return Task.FromResult((int)ProgramExitCode.Ok);
        }
        catch (Exception exception) when (exception is PackageStoreException or IOException or UnauthorizedAccessException)
        {
            // store locked or a file in use (a running server)
            context.Console.DisplayErrorLine(exception.Message);
            Log.Error(exception, "McpUninstall failed");
            return Task.FromResult((int)ProgramExitCode.GenericError);
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            context.Console.DisplayErrorLine(exception.GetBaseException().Message);
            return Task.FromResult((int)ProgramExitCode.GenericError);
        }
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        McpUninstallParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- McpUninstall");
        console.DisplayTextLine("      Remove installed server package versions from the local package store.");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      Without a version all versions of the package are removed.");
        console.DisplayTextLine("      A client entry that points to a removed version no longer starts.");
        console.DisplayTextLine("      Exit code 6 if the package or version is not installed; a version in use (running server) stays and is exit code -1.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package identifier [PackageId]");
        console.DisplayTextLine("          2. version [Version] (optional)");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Store: package store folder (default: PAYROLL_ENGINE_PACKAGE_STORE or the folder of the current user)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          McpUninstall Example.Server");
        console.DisplayTextLine("          McpUninstall Example.Server 1.3.1");
    }
}
