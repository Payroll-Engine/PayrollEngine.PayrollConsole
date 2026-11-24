using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// McpInstall, McpServers, McpConfig and McpUninstall with an invented server package (Example.Server) and a
/// temporary package store
/// </summary>
public class McpPackageCommandTests
{
    private const string Id = ServerPackageRepo.DefaultPackageId;

    private static Task<(int ExitCode, string Output)> Install(params string[] arguments) =>
        CommandHarness.Run(new McpInstallCommand(), "McpInstall", arguments);

    private static Task<(int ExitCode, string Output)> Servers(params string[] arguments) =>
        CommandHarness.Run(new McpServersCommand(), "McpServers", arguments);

    private static Task<(int ExitCode, string Output)> Config(params string[] arguments) =>
        CommandHarness.Run(new McpConfigCommand(), "McpConfig", arguments);

    private static Task<(int ExitCode, string Output)> Uninstall(params string[] arguments) =>
        CommandHarness.Run(new McpUninstallCommand(), "McpUninstall", arguments);

    /// <summary>Pack and install the invented package; fails the test when rejected</summary>
    private static async Task<string> PackAndInstall(ServerPackageRepo repo)
    {
        var package = repo.Pack();
        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);
        Assert.True(exitCode == 0, output);
        return package;
    }

    #region Parameters

    private static CommandLineParser Parser(string name, params string[] arguments) =>
        new(["pecmd", name, .. arguments]);

    [Theory]
    [InlineData("C:\\packages\\Example.Server.1.3.1.win-x64.mcppkg")]
    [InlineData("/home/me/packages/Example.Server.1.3.1.linux-x64.mcppkg")]
    [InlineData("https://example.org/packages/Example.Server.1.3.1.win-x64.mcppkg")]
    [InlineData("Example.Server.*.win-x64.mcppkg")]
    public void InstallParameters_SourceIsAPathOrUrl(string source)
    {
        var parameters = McpInstallParameters.ParserFrom(Parser("McpInstall", source, "Store:C:\\store", "/dryrun"));
        Assert.Equal(source, parameters.Source);
        Assert.Equal("C:\\store", parameters.Store);
        Assert.Equal(LexPackageRunMode.DryRun, parameters.RunMode);
        Assert.Null(parameters.Problem());
    }

    [Fact]
    public void ServersParameters_Parse()
    {
        var parameters = McpServersParameters.ParserFrom(Parser("McpServers", "Store:C:\\store", Id, "/verify"));
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal(LexPackagesVerifyMode.Verify, parameters.VerifyMode);
        var none = McpServersParameters.ParserFrom(Parser("McpServers"));
        Assert.Null(none.PackageId);
        Assert.Equal(LexPackagesVerifyMode.Quick, none.VerifyMode);
    }

    [Fact]
    public void ConfigParameters_Parse()
    {
        var parameters = McpConfigParameters.ParserFrom(Parser("McpConfig", "read-only", "PackageId:" + Id, "Version:1.3.1",
            "Client:vscode", "Output:entry.json", "Store:C:\\store"));
        Assert.Equal("read-only", parameters.Profile);
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal("1.3.1", parameters.Version);
        Assert.Equal(McpClientFormat.Vscode, parameters.Format);
        Assert.Equal("entry.json", parameters.Output);
        Assert.Equal("C:\\store", parameters.Store);
        Assert.Null(parameters.Problem());
        Assert.Equal(McpClientFormat.McpServers, McpConfigParameters.ParserFrom(Parser("McpConfig", "read-only")).Format);
    }

    [Fact]
    public void ConfigParameters_NamedArgumentsBeforeProfile()
    {
        var parameters = McpConfigParameters.ParserFrom(Parser("McpConfig", "PackageId:" + Id, "read-only"));
        Assert.Equal("read-only", parameters.Profile);
        Assert.Equal(Id, parameters.PackageId);
    }

    [Fact]
    public void UninstallParameters_Parse()
    {
        var parameters = McpUninstallParameters.ParserFrom(Parser("McpUninstall", Id, "1.3.1", "Store:C:\\store"));
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal("1.3.1", parameters.Version);
        Assert.Null(McpUninstallParameters.ParserFrom(Parser("McpUninstall", Id)).Version);
    }

    [Fact]
    public void Commands_AreNoBackendCommands()
    {
        Assert.False(new McpInstallCommand().BackendCommand);
        Assert.False(new McpServersCommand().BackendCommand);
        Assert.False(new McpConfigCommand().BackendCommand);
        Assert.False(new McpUninstallCommand().BackendCommand);
    }

    #endregion

    #region Arguments (exit code 5)

    [Fact]
    public async Task Install_WithoutSource_IsInvalidOptions()
    {
        var (exitCode, output) = await Install();
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing package file", output);
    }

    [Fact]
    public async Task Config_WithoutProfile_IsInvalidOptions()
    {
        var (exitCode, output) = await Config("PackageId:" + Id);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing profile", output);
    }

    [Fact]
    public async Task Config_InvalidClient_IsInvalidOptions()
    {
        var (exitCode, output) = await Config("read-only", "Client:other");
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Invalid Client", output);
    }

    [Fact]
    public async Task Uninstall_WithoutPackageId_IsInvalidOptions()
    {
        var (exitCode, output) = await Uninstall();
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing package identifier", output);
    }

    [Theory]
    [InlineData("relative\\store")]
    [InlineData("..\\store")]
    [InlineData("\\\\server\\share\\packages")]
    [InlineData("//server/share/packages")]
    [InlineData("\\\\?\\C:\\packages")]
    public async Task AllCommands_UnpermittedStore_AreInvalidOptions(string store)
    {
        var results = new[]
        {
            await Install("pkg.mcppkg", "Store:" + store),
            await Servers("Store:" + store),
            await Config("read-only", "Store:" + store),
            await Uninstall(Id, "Store:" + store)
        };
        foreach (var (exitCode, output) in results)
        {
            Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
            Assert.Contains("is not permitted", output);
        }
    }

    [Fact]
    public async Task Install_UnpermittedStore_InstallsNothing()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();
        var (exitCode, _) = await Install(package, "Store:\\\\server\\share\\packages");
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    #endregion

    #region McpInstall

    [Fact]
    public async Task Install_InstallsAndShowsProgramAndProfiles()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Package          " + Id, output);
        Assert.Contains("Version          1.3.1", output);
        Assert.Contains("Platform         " + repo.Platform, output);
        Assert.Contains("Install folder   " + repo.InstallDirectory, output);
        Assert.Contains("Program          " + Path.Combine(repo.InstallDirectory, "server", "Example.Server.exe"), output);
        Assert.Contains("Profiles         read-only, extended", output);
        Assert.Contains("Result           Installed", output);
        Assert.Contains("Next             McpConfig read-only", output);
        Assert.DoesNotContain("Warning", output);
        Assert.True(File.Exists(Path.Combine(repo.InstallDirectory, "server", "Example.Server.exe")));
        // ReSharper disable once MethodHasAsyncOverload
        var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo.InstallDirectory, "installed.json")));
        Assert.Equal("mcp", record.RootElement.GetProperty("kind").GetString());
        Assert.Equal("file", record.RootElement.GetProperty("source").GetString());
        Assert.Equal(repo.Platform, record.RootElement.GetProperty("platform").GetString());
        Assert.StartsWith("pecmd McpInstall ", record.RootElement.GetProperty("tool").GetString());
        Assert.Equal(repo.PackageFileName, record.RootElement.GetProperty("packageFile").GetString());
    }

    [Fact]
    public async Task Install_Again_IsAlreadyInstalled()
    {
        using var repo = ServerPackageRepo.Create();
        var package = await PackAndInstall(repo);

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Result           AlreadyInstalled", output);
    }

    [Fact]
    public async Task Install_DryRun_ChecksAndInstallsNothing()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot, "/dryrun");

        Assert.Equal(0, exitCode);
        Assert.Contains("Installed (dry run", output);
        Assert.DoesNotContain("Next", output);
        Assert.False(Directory.Exists(repo.StoreRoot));

        await Install(package, "Store:" + repo.StoreRoot);
        var again = await Install(package, "Store:" + repo.StoreRoot, "/dryrun");
        Assert.Equal(0, again.ExitCode);
        Assert.Contains("AlreadyInstalled (dry run", again.Output);
    }

    [Fact]
    public async Task Install_SameVersionOtherContent_IsInvalidInput()
    {
        using var first = ServerPackageRepo.Create(about: "# About\n");
        using var second = ServerPackageRepo.Create(about: "# Changed\n");
        await PackAndInstall(first);

        var (exitCode, output) = await Install(second.Pack(), "Store:" + first.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains($"Version 1.3.1 of {Id} is installed with different content.", output);
    }

    [Fact]
    public async Task Install_HashMismatch_IsInvalidInputAndInstallsNothing()
    {
        using var repo = ServerPackageRepo.Create();
#pragma warning disable IDE0230
        var package = repo.Pack(replace: new Dictionary<string, byte[]> { ["context/about.md"] = Encoding.UTF8.GetBytes("# Tampered\n") });
#pragma warning restore IDE0230

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("context/about.md", output);
        Assert.False(Directory.Exists(repo.InstallDirectory));
    }

    [Fact]
    public async Task Install_OtherPlatform_IsInvalidInput()
    {
        using var repo = ServerPackageRepo.Create(platform: ServerPackageRepo.OtherPlatform());
        var package = repo.Pack();

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains($"Package platform {repo.Platform} does not match this machine", output);
        Assert.False(Directory.Exists(repo.InstallDirectory));
    }

    [Fact]
    public async Task Install_OtherPlatformLine_WarnsAndInstalls()
    {
        using var repo = ServerPackageRepo.Create(platformLine: "9.9");
        var package = repo.Pack();

        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Warning", output);
        Assert.Contains("platform line 9.9", output);
        Assert.Contains("Result           Installed", output);
        Assert.True(Directory.Exists(repo.InstallDirectory));
    }

    [Fact]
    public async Task Install_ProfileWithCredential_IsInvalidInput()
    {
        using var repo = ServerPackageRepo.Create();
        // ReSharper disable once MethodHasAsyncOverload
        File.WriteAllText(Path.Combine(repo.BuildDirectory, "config", "extended.json"),
            "{ \"schema\": 1, \"name\": \"extended\", \"description\": \"Extended access\", \"serverName\": \"example-server-ext\", " +
            "\"env\": { \"Example__Url\": \"https://example.org/api?token=abc123\" } }");

        var (exitCode, output) = await Install(repo.Pack(), "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("config/extended.json", output);
        Assert.DoesNotContain("abc123", output);
    }

    [Fact]
    public async Task Install_MissingFileAndInvalidPackage_AreInvalidInput()
    {
        using var repo = ServerPackageRepo.Create();
        var missing = await Install(Path.Combine(repo.Root, "none.mcppkg"), "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, missing.ExitCode);
        Assert.Contains("not found", missing.Output);

        Directory.CreateDirectory(repo.Root);
        var broken = Path.Combine(repo.Root, "broken.mcppkg");
        await File.WriteAllTextAsync(broken, "not a package");
        var invalid = await Install(broken, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, invalid.ExitCode);
    }

    [Fact]
    public async Task Install_Mask_ResolvesSingleMatchAndRejectsSeveral()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();
        var mask = Path.Combine(Path.GetDirectoryName(package)!, Id + ".*.mcppkg");

        var (exitCode, output) = await Install(mask, "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Result           Installed", output);

        using var next = ServerPackageRepo.Create(version: "1.3.2");
        next.Pack(Path.GetDirectoryName(package));
        var ambiguous = await Install(mask, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, ambiguous.ExitCode);
        Assert.Contains("Ambiguous", ambiguous.Output);
    }

    [Fact]
    public async Task Install_StoreFromEnvironment_ArgumentWins()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();
        var environmentStore = Path.Combine(repo.Root, "env-store");
        var argumentStore = Path.Combine(repo.Root, "arg-store");
        string Environment(string name) => name == "PAYROLL_ENGINE_PACKAGE_STORE" ? environmentStore : null;

        var (exitCode, _) = await CommandHarness.Run(new McpInstallCommand { EnvironmentVariable = Environment }, "McpInstall", package);
        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(Path.Combine(environmentStore, "mcp", Id, "1.3.1")));

        (exitCode, _) = await CommandHarness.Run(new McpInstallCommand { EnvironmentVariable = Environment }, "McpInstall",
            package, "Store:" + argumentStore);
        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(Path.Combine(argumentStore, "mcp", Id, "1.3.1")));
    }

    [Fact]
    public async Task Install_HttpUrl_IsRejected()
    {
        using var repo = ServerPackageRepo.Create();
        var (exitCode, output) = await Install("http://example.org/p/Example.Server.1.3.1.win-x64.mcppkg", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("only https", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Install_Download_SendsTokenAndRecordsSource()
    {
        using var repo = ServerPackageRepo.Create();
        var bytes = await File.ReadAllBytesAsync(repo.Pack());
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var command = new McpInstallCommand
        {
            DownloadHandler = handler,
            EnvironmentVariable = name => name == "PAYROLL_ENGINE_PACKAGE_TOKEN" ? "secret-token" : null
        };

        var (exitCode, output) = await CommandHarness.Run(command, "McpInstall",
            "https://example.org/packages/" + repo.PackageFileName + "?sig=hidden", "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "secret-token"), handler.Requests.Single().Headers.Authorization);
        Assert.DoesNotContain("secret-token", output);
        Assert.DoesNotContain("hidden", output);
        // ReSharper disable once MethodHasAsyncOverload
        var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo.InstallDirectory, "installed.json")));
        Assert.Equal("download", record.RootElement.GetProperty("source").GetString());
        Assert.Equal(repo.PackageFileName, record.RootElement.GetProperty("packageFile").GetString());
        Assert.DoesNotContain("example.org", record.RootElement.ToString());
    }

    [Fact]
    public async Task Install_DownloadFailure_IsHttpError()
    {
        using var repo = ServerPackageRepo.Create();
        var command = new McpInstallCommand
        {
            DownloadHandler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)),
            EnvironmentVariable = _ => null
        };

        var (exitCode, output) = await CommandHarness.Run(command, "McpInstall",
            "https://example.org/packages/missing.mcppkg", "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.HttpError, exitCode);
        Assert.Contains("404", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    #endregion

    #region McpServers

    [Fact]
    public async Task Servers_MissingStore_IsEmptyAndCreatesNothing()
    {
        using var repo = ServerPackageRepo.Create();
        var (exitCode, output) = await Servers("Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("No server packages installed", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Servers_ListsVersionsWithDefaultPlatformAndProfiles()
    {
        using var first = ServerPackageRepo.Create();
        await PackAndInstall(first);
        using var second = ServerPackageRepo.Create(version: "1.3.2");
        Assert.Equal(0, (await Install(second.Pack(), "Store:" + first.StoreRoot)).ExitCode);

        var (exitCode, output) = await Servers("Store:" + first.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains(Id, output);
        Assert.Contains("1.3.1 ", output);
        Assert.Contains("1.3.2 *", output);
        Assert.Contains(first.Platform, output);
        Assert.Contains("read-only,extended", output);
        Assert.Contains("Ok", output);
        var filtered = await Servers(Id, "Store:" + first.StoreRoot);
        Assert.Equal(0, filtered.ExitCode);
        var none = await Servers("Example.Other", "Store:" + first.StoreRoot);
        Assert.Equal(0, none.ExitCode);
        Assert.Contains("No version of Example.Other", none.Output);
    }

    [Fact]
    public async Task Servers_Verify_Intact_IsOk()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        var (exitCode, output) = await Servers(Id, "Store:" + repo.StoreRoot, "/verify");
        Assert.Equal(0, exitCode);
        Assert.Contains("0 not ok", output);
    }

    [Fact]
    public async Task Servers_Verify_DetectsChangedFile_QuickDoesNot()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        await File.AppendAllTextAsync(Path.Combine(repo.InstallDirectory, "context", "about.md"), "changed");

        var quick = await Servers(Id, "Store:" + repo.StoreRoot);
        Assert.Equal(0, quick.ExitCode);

        var (exitCode, output) = await Servers(Id, "Store:" + repo.StoreRoot, "/verify");
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Damaged", output);
        Assert.Contains("context/about.md", output);
    }

    [Fact]
    public async Task Servers_Verify_DetectsUnlistedFile()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        await File.WriteAllTextAsync(Path.Combine(repo.InstallDirectory, "context", "extra.md"), "extra");

        var (exitCode, output) = await Servers(Id, "Store:" + repo.StoreRoot, "/verify");

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("context/extra.md", output);
    }

    [Fact]
    public async Task Servers_Incomplete_IsListed()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        File.Delete(Path.Combine(repo.InstallDirectory, "installed.json"));

        var (exitCode, output) = await Servers("Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Incomplete", output);
        Assert.Equal((int)ProgramExitCode.InvalidInput, (await Servers("Store:" + repo.StoreRoot, "/verify")).ExitCode);
    }

    #endregion

    #region McpConfig

    [Fact]
    public async Task Config_WritesEntryWithPathsAndSecretPlaceholder()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        // a secret of the environment must never reach the output
        var command = new McpConfigCommand
        {
            EnvironmentVariable = name => name is "ExampleApiKey" or "PAYROLL_ENGINE_PACKAGE_TOKEN" ? "super-secret-value" : null
        };

        var (exitCode, output) = await CommandHarness.Run(command, "McpConfig", "read-only", "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("super-secret-value", output);
        var entry = ParseEntry(output);
        var server = entry.RootElement.GetProperty("mcpServers").GetProperty("example-server");
        Assert.Equal(Path.Combine(repo.InstallDirectory, "server", "Example.Server.exe"), server.GetProperty("command").GetString());
        Assert.Equal(0, server.GetProperty("args").GetArrayLength());
        var env = server.GetProperty("env");
        Assert.Equal("Read", env.GetProperty("Example__Permissions").GetString());
        Assert.Equal(repo.StoreRoot, env.GetProperty("Example__Store").GetString());
        Assert.Equal(repo.InstallDirectory, env.GetProperty("Example__Home").GetString());
        Assert.Equal("<set from your secret store>", env.GetProperty("ExampleApiKey").GetString());
        Assert.Contains("<set from your secret store>", output);
        Assert.Contains("Secrets          ExampleApiKey", output);
    }

    [Fact]
    public async Task Config_VscodeFormat_UsesServersAndStdio()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        var output = Path.Combine(repo.Root, "entry", "vscode.json");

        var (exitCode, text) = await Config("extended", "Client:vscode", "Output:" + output, "Store:" + repo.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Output           " + output, text);
        Assert.DoesNotContain("Client entry:", text);
        var entry = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        var server = entry.RootElement.GetProperty("servers").GetProperty("example-server-ext");
        Assert.Equal("stdio", server.GetProperty("type").GetString());
        Assert.Equal("Write", server.GetProperty("env").GetProperty("Example__Permissions").GetString());
        Assert.False(entry.RootElement.TryGetProperty("mcpServers", out _));
    }

    [Fact]
    public async Task Config_ExistingOutput_IsInvalidInputAndKeepsFile()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        var output = Path.Combine(repo.Root, "entry.json");
        await File.WriteAllTextAsync(output, "keep");

        var (exitCode, text) = await Config("read-only", "Output:" + output, "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("never overwritten", text);
        Assert.Equal("keep", await File.ReadAllTextAsync(output));
    }

    [Fact]
    public async Task Config_ChangedFile_IsInvalidInputWithoutEntry()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);
        await File.AppendAllTextAsync(Path.Combine(repo.InstallDirectory, "server", "Example.Server.exe"), "changed");
        var output = Path.Combine(repo.Root, "entry.json");

        var (exitCode, text) = await Config("read-only", "Output:" + output, "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("server/Example.Server.exe", text);
        Assert.DoesNotContain("mcpServers", text);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task Config_UnknownProfile_ListsProfiles()
    {
        using var repo = ServerPackageRepo.Create();
        await PackAndInstall(repo);

        var (exitCode, output) = await Config("missing", "Store:" + repo.StoreRoot);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Unknown profile 'missing'", output);
        Assert.Contains("read-only", output);
        Assert.Contains("extended", output);
    }

    [Fact]
    public async Task Config_NothingInstalled_IsInvalidInput()
    {
        using var repo = ServerPackageRepo.Create();
        var (exitCode, output) = await Config("read-only", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is not installed", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Config_SeveralPackagesWithoutPackageId_IsInvalidOptions()
    {
        using var first = ServerPackageRepo.Create();
        await PackAndInstall(first);
        using var second = ServerPackageRepo.Create(packageId: "Example.Other");
        Assert.Equal(0, (await Install(second.Pack(), "Store:" + first.StoreRoot)).ExitCode);

        var (exitCode, output) = await Config("read-only", "Store:" + first.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("give the package identifier", output);

        var selected = await Config("read-only", "PackageId:Example.Other", "Store:" + first.StoreRoot);
        Assert.Equal(0, selected.ExitCode);
    }

    [Fact]
    public async Task Config_Version_SelectsTheVersion()
    {
        using var first = ServerPackageRepo.Create();
        await PackAndInstall(first);
        using var second = ServerPackageRepo.Create(version: "1.3.2");
        Assert.Equal(0, (await Install(second.Pack(), "Store:" + first.StoreRoot)).ExitCode);

        var latest = await Config("read-only", "Store:" + first.StoreRoot);
        Assert.Contains("1.3.2", latest.Output);
        var older = await Config("read-only", "Version:1.3.1", "Store:" + first.StoreRoot);
        Assert.Equal(0, older.ExitCode);
        Assert.Contains("Version          1.3.1", older.Output);
        var missing = await Config("read-only", "Version:9.9.9", "Store:" + first.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, missing.ExitCode);
    }

    /// <summary>The JSON entry of the output: from the first line that is an opening brace</summary>
    private static JsonDocument ParseEntry(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(lines, x => x == "{");
        var end = Array.FindIndex(lines, start, x => x == "}");
        return JsonDocument.Parse(string.Join("\n", lines[start..(end + 1)]));
    }

    #endregion

    #region McpUninstall

    [Fact]
    public async Task Uninstall_NotInstalled_IsInvalidInput()
    {
        using var repo = ServerPackageRepo.Create();
        var (exitCode, output) = await Uninstall(Id, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is not installed", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Uninstall_Version_RemovesOnlyThatVersion()
    {
        using var first = ServerPackageRepo.Create();
        await PackAndInstall(first);
        using var second = ServerPackageRepo.Create(version: "1.3.2");
        Assert.Equal(0, (await Install(second.Pack(), "Store:" + first.StoreRoot)).ExitCode);

        var (exitCode, output) = await Uninstall(Id, "1.3.1", "Store:" + first.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("Removed          " + Id + " 1.3.1", output);
        Assert.Contains("no longer starts", output);
        Assert.False(Directory.Exists(first.InstallDirectory));
        Assert.True(Directory.Exists(second.InstallDirectory.Replace(second.Root, first.Root)));

        var missing = await Uninstall(Id, "1.3.1", "Store:" + first.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, missing.ExitCode);
    }

    [Fact]
    public async Task Uninstall_WithoutVersion_RemovesAllVersions()
    {
        using var first = ServerPackageRepo.Create();
        await PackAndInstall(first);
        using var second = ServerPackageRepo.Create(version: "1.3.2");
        Assert.Equal(0, (await Install(second.Pack(), "Store:" + first.StoreRoot)).ExitCode);

        var (exitCode, output) = await Uninstall(Id, "Store:" + first.StoreRoot);

        Assert.Equal(0, exitCode);
        Assert.Contains("1.3.1", output);
        Assert.Contains("1.3.2", output);
        var list = await Servers("Store:" + first.StoreRoot);
        Assert.Equal(0, list.ExitCode);
        Assert.Contains("No server packages installed", list.Output);
    }

    #endregion
}
