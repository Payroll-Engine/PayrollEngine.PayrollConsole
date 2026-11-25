using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Lists the installed server packages with their state.
/// A thin wrapper over <see cref="ServerPackageStore"/>; the console needs no backend and creates nothing.
/// </summary>
[Command("McpServers")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class McpServersCommand : CommandBase<McpServersParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, McpServersParameters parameters)
    {
        DisplayTitle(context.Console, "Mcp Servers");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            context.Console.DisplayTextLine(Line("Package id", string.IsNullOrWhiteSpace(parameters.PackageId) ? "-" : parameters.PackageId));
            context.Console.DisplayTextLine(Line("Store folder",
                PackageStoreLocation.Resolve(parameters.Store, EnvironmentVariable)));
            context.Console.DisplayTextLine(Line("Verify mode", parameters.VerifyMode));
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
            var verify = parameters.VerifyMode == LexPackagesVerifyMode.Verify;
            var packages = serverStore.List(string.IsNullOrWhiteSpace(parameters.PackageId) ? null : parameters.PackageId);
            if (packages.Count == 0)
            {
                var scope = string.IsNullOrWhiteSpace(parameters.PackageId) ? "No server packages" : $"No version of {parameters.PackageId}";
                context.Console.DisplayTextLine($"{scope} installed in store {serverStore.Store.Root}.");
                return Task.FromResult((int)ProgramExitCode.Ok);
            }

            var rows = packages.Select(x => Row(serverStore, x, verify)).ToList();
            DisplayTable(context.Console, rows);

            var damaged = rows.Count(x => x.State != InstalledPackageState.Ok);
            context.Console.DisplayNewLine();
            context.Console.DisplayTextLine(Line("Store", serverStore.Store.Root));
            context.Console.DisplayTextLine(Line("Versions", $"{rows.Count} ({damaged} not ok)"));
            if (verify && damaged > 0)
            {
                Log.Error("McpServers /verify: {Count} version(s) not ok", damaged);
                return Task.FromResult((int)ProgramExitCode.InvalidInput);
            }
            return Task.FromResult((int)ProgramExitCode.Ok);
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            context.Console.DisplayErrorLine(exception.GetBaseException().Message);
            return Task.FromResult((int)ProgramExitCode.GenericError);
        }
    }

    private sealed record PackageRow(string PackageId, string Version, bool IsDefault, string Platform, string Profiles,
        string Installed, InstalledPackageState State, string Reason);

    private static PackageRow Row(ServerPackageStore store, InstalledServerPackage package, bool verify)
    {
        var state = package.State;
        var reason = package.Reason;
        if (verify && state == InstalledPackageState.Ok)
        {
            var problems = store.Verify(package);
            if (problems.Count > 0)
            {
                state = InstalledPackageState.Damaged;
                reason = problems[0];
            }
        }
        var platform = package.Manifest?.Platform ?? package.Record?.Platform ?? "-";
        var profiles = package.Manifest != null ? string.Join(",", package.Manifest.Profiles.Select(x => x.Name)) : "-";
        return new PackageRow(package.PackageId, package.Version, package.IsDefault, platform, profiles,
            package.Record?.Installed ?? "-", state, reason);
    }

    private static void DisplayTable(ICommandConsole console, IReadOnlyCollection<PackageRow> rows)
    {
        var idWidth = Math.Max("Package".Length, rows.Max(x => x.PackageId.Length)) + 2;
        var versionWidth = Math.Max("Version".Length, rows.Max(x => x.Version.Length + 2)) + 2;
        var platformWidth = Math.Max("Platform".Length, rows.Max(x => x.Platform.Length)) + 2;
        var profileWidth = Math.Max("Profiles".Length, rows.Max(x => x.Profiles.Length)) + 2;
        const int installedWidth = 22;

        console.DisplayTextLine(
            "Package".PadRight(idWidth) + "Version".PadRight(versionWidth) + "Platform".PadRight(platformWidth) +
            "Profiles".PadRight(profileWidth) + "Installed".PadRight(installedWidth) + "State");
        foreach (var row in rows)
        {
            var line = row.PackageId.PadRight(idWidth) + (row.Version + (row.IsDefault ? " *" : string.Empty)).PadRight(versionWidth) +
                       row.Platform.PadRight(platformWidth) + row.Profiles.PadRight(profileWidth) +
                       row.Installed.PadRight(installedWidth) + row.State;
            if (row.State == InstalledPackageState.Ok)
            {
                console.DisplayTextLine(line);
            }
            else
            {
                console.DisplayErrorLine(line);
                console.DisplayErrorLine($"    Reason: {row.Reason}");
            }
        }
        console.DisplayTextLine("(* default version)");
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        McpServersParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- McpServers");
        console.DisplayTextLine("      List the installed server packages with version, platform, profiles and state.");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      The default version (*) is the highest version without pre-release suffix.");
        console.DisplayTextLine("      States: Ok, Incomplete (no installation record), Unreadable (manifest), Damaged (content differs).");
        console.DisplayTextLine("      Without /verify the content hash of the manifest is checked; with /verify every installed file");
        console.DisplayTextLine("      is compared with the manifest, and unlisted files and links are reported.");
        console.DisplayTextLine("      A missing or empty store is an empty list. Exit code 6 with /verify if a version is not ok.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. package identifier [PackageId] (optional filter)");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          Store: package store folder (default: PAYROLL_ENGINE_PACKAGE_STORE or the folder of the current user)");
        console.DisplayTextLine("      Toggles:");
        console.DisplayTextLine("          check depth: /quick (default) or /verify");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          McpServers");
        console.DisplayTextLine("          McpServers Example.Server /verify");
        console.DisplayTextLine("          McpServers Store:C:\\PayrollEngine\\packages");
    }
}
