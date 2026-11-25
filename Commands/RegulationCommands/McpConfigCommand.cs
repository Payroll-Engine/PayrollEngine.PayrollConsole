using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Writes the entry of an installed server package for the configuration of an MCP client.
/// The files of the version are checked first. The entry never holds a secret: a secret of the profile is a
/// placeholder. The command changes no client configuration.
/// </summary>
[Command("McpConfig")]
// ReSharper disable once UnusedType.Global
// ReSharper disable once UnusedMember.Global
internal sealed class McpConfigCommand : CommandBase<McpConfigParameters>
{
    private const int LabelWidth = 17;

    /// <summary>Value written for each secret of the profile</summary>
    internal const string SecretPlaceholder = "<set from your secret store>";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        // the placeholder contains < and >: no \u003C escapes in the output
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Environment variable reader (tests)</summary>
    internal Func<string, string> EnvironmentVariable { get; set; } = Environment.GetEnvironmentVariable;

    /// <inheritdoc />
    protected override Task<int> Execute(CommandContext context, McpConfigParameters parameters)
    {
        DisplayTitle(context.Console, "Mcp Config");
        if (context.DisplayLevel == DisplayLevel.Full)
        {
            context.Console.DisplayTextLine(Line("Profile", string.IsNullOrWhiteSpace(parameters.Profile) ? "-" : parameters.Profile));
            context.Console.DisplayTextLine(Line("Package id", string.IsNullOrWhiteSpace(parameters.PackageId) ? "-" : parameters.PackageId));
            context.Console.DisplayTextLine(Line("Version", string.IsNullOrWhiteSpace(parameters.Version) ? "default" : parameters.Version));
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
            return Task.FromResult(Write(context, parameters, serverStore));
        }
        catch (PackageFormatException exception)
        {
            return Task.FromResult(Fail(context, ProgramExitCode.InvalidInput, exception.Message));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(Fail(context, ProgramExitCode.GenericError, exception.Message));
        }
        catch (Exception exception)
        {
            ProcessError(context.Console, exception);
            return Task.FromResult(Fail(context, ProgramExitCode.GenericError, exception.GetBaseException().Message));
        }
    }

    private static int Write(CommandContext context, McpConfigParameters parameters, ServerPackageStore serverStore)
    {
        var console = context.Console;
        var packageId = string.IsNullOrWhiteSpace(parameters.PackageId) ? null : parameters.PackageId;
        var version = string.IsNullOrWhiteSpace(parameters.Version) ? null : parameters.Version;

        InstalledServerPackage package;
        try
        {
            package = serverStore.Resolve(packageId, version);
        }
        catch (ArgumentException exception)
        {
            // several server packages are installed and no PackageId is given
            return Fail(context, ProgramExitCode.InvalidOptions, exception.Message);
        }
        if (package == null)
        {
            var what = packageId == null ? "a server package" : version == null ? $"a usable version of {packageId}" : $"Version {version} of {packageId}";
            return Fail(context, ProgramExitCode.InvalidInput,
                $"No such installation: {what} is not installed in store {serverStore.Store.Root}.");
        }

        // all files of the version are checked before anything is written
        var problems = serverStore.Verify(package);
        if (problems.Count > 0)
        {
            foreach (var item in problems.Take(10))
            {
                console.DisplayErrorLine($"    {item}");
            }
            return Fail(context, ProgramExitCode.InvalidInput,
                $"{package.PackageId} {package.Version} is damaged ({problems.Count} finding(s)); run McpServers /verify. No entry written.");
        }

        var manifest = package.Manifest;
        var entry = manifest.Profiles.FirstOrDefault(x => string.Equals(x.Name, parameters.Profile, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            console.DisplayErrorLine($"Unknown profile '{parameters.Profile}'. Profiles of {package.PackageId} {package.Version}:");
            foreach (var profileEntry in manifest.Profiles)
            {
                console.DisplayErrorLine($"    {profileEntry.Name}  {profileEntry.Description}");
            }
            Log.Error("McpConfig: unknown profile '{Profile}'", parameters.Profile);
            return (int)ProgramExitCode.InvalidInput;
        }

        var profile = ServerProfile.Read(Path.Combine(package.Directory, entry.File.Replace('/', Path.DirectorySeparatorChar)));
        var env = profile.ResolveEnv(serverStore.Store.Root, package.Directory, SecretPlaceholder);
        var json = ClientEntry(parameters.Format, profile.ServerName, package.EntryPointPath, env);

        console.DisplayTextLine(Line("Package", package.PackageId));
        console.DisplayTextLine(Line("Version", package.Version));
        console.DisplayTextLine(Line("Profile", $"{profile.Name} ({profile.Description})"));
        console.DisplayTextLine(Line("Client", parameters.Format == McpClientFormat.Vscode ? "vscode" : "mcpServers"));
        console.DisplayTextLine(Line("Program", package.EntryPointPath));
        if (profile.Secrets.Count > 0)
        {
            console.DisplayTextLine(Line("Secrets", string.Join(", ", profile.Secrets) + " (placeholder in the entry)"));
        }

        if (!string.IsNullOrWhiteSpace(parameters.Output))
        {
            var output = Path.GetFullPath(parameters.Output);
            if (File.Exists(output) || Directory.Exists(output))
            {
                return Fail(context, ProgramExitCode.InvalidInput, $"Output '{output}' exists; the file is never overwritten.");
            }
            var folder = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
            }
            console.DisplaySuccessLine(Line("Output", output));
        }
        else
        {
            console.DisplayTextLine("Client entry:");
            foreach (var line in json.Split('\n'))
            {
                console.DisplayTextLine(line.TrimEnd('\r'));
            }
        }
        console.DisplayTextLine(Line("Note", "Values marked as placeholder come from your secret store. The client configuration is not changed."));
        Log.Information("McpConfig {Package} {Version} profile {Profile}", package.PackageId, package.Version, profile.Name);
        return (int)ProgramExitCode.Ok;
    }

    /// <summary>
    /// The entry for the client configuration as indented JSON
    /// </summary>
    internal static string ClientEntry(McpClientFormat format, string serverName, string command,
        IReadOnlyDictionary<string, string> env)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteStartObject(format == McpClientFormat.Vscode ? "servers" : "mcpServers");
            writer.WriteStartObject(serverName);
            if (format == McpClientFormat.Vscode)
            {
                writer.WriteString("type", "stdio");
            }
            writer.WriteString("command", command);
            writer.WriteStartArray("args");
            writer.WriteEndArray();
            writer.WriteStartObject("env");
            foreach (var (name, value) in env)
            {
                writer.WriteString(name, value);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Display the failure in one line
    /// </summary>
    private static int Fail(CommandContext context, ProgramExitCode exitCode, string message)
    {
        context.Console.DisplayErrorLine(message);
        Log.Error("McpConfig failed ({ExitCode}): {Message}", (int)exitCode, message);
        return (int)exitCode;
    }

    private static string Line(string label, object value) =>
        $"{label,-LabelWidth}{value}";

    /// <inheritdoc />
    public override bool BackendCommand => false;

    /// <inheritdoc />
    public override ICommandParameters GetParameters(CommandLineParser parser) =>
        McpConfigParameters.ParserFrom(parser);

    /// <inheritdoc />
    public override void ShowHelp(ICommandConsole console)
    {
        console.DisplayTitleLine("- McpConfig");
        console.DisplayTextLine("      Write the entry of an installed server package for the configuration of an MCP client.");
        console.DisplayTextLine("      Unknown switches and arguments, and surplus positional arguments, are rejected with exit code 5.");
        console.DisplayTextLine("      Every file of the version is checked first; with a finding no entry is written (exit code 6).");
        console.DisplayTextLine("      The entry holds the absolute program path and the environment of the profile. A secret of the profile");
        console.DisplayTextLine("      is a placeholder: the command never writes an API key or another secret and changes no client configuration.");
        console.DisplayTextLine("      Arguments:");
        console.DisplayTextLine("          1. profile name [Profile]");
        console.DisplayTextLine("      Named:");
        console.DisplayTextLine("          PackageId: package identifier (optional when exactly one server package is installed)");
        console.DisplayTextLine("          Version: version (default: the highest version without pre-release suffix)");
        console.DisplayTextLine("          Client: mcpServers (default) or vscode");
        console.DisplayTextLine("          Output: new file for the entry (an existing file is exit code 6)");
        console.DisplayTextLine("          Store: package store folder (default: PAYROLL_ENGINE_PACKAGE_STORE or the folder of the current user)");
        console.DisplayTextLine("      Examples:");
        console.DisplayTextLine("          McpConfig read-only");
        console.DisplayTextLine("          McpConfig read-only PackageId:Example.Server Version:1.3.1 Client:vscode");
        console.DisplayTextLine("          McpConfig read-only Output:C:\\Temp\\example-entry.json");
    }
}
