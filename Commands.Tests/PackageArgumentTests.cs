using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// The package commands reject unknown switches, unknown named arguments and surplus positional arguments with
/// exit code 5 before they open the package store; the repaired result of an installation; the download folder
/// </summary>
public class PackageArgumentTests
{
    private const string LexId = LexPackageRepo.PackageId;
    private const string McpId = ServerPackageRepo.DefaultPackageId;

    /// <summary>Command name, valid arguments, number of surplus arguments that exceed the positional limit</summary>
    public static TheoryData<string, string[], int> Commands => new()
    {
        { "LexPack", ["2026/lex-package.json"], 1 },
        { "LexInstall", ["pkg.lexpkg"], 1 },
        { "LexPackages", [], 2 },
        { "LexUninstall", [LexId, "2026.1"], 1 },
        { "LexDiff", [LexId, "2026.1", "2026.2"], 1 },
        { "McpInstall", ["pkg.mcppkg"], 1 },
        { "McpServers", [], 2 },
        { "McpConfig", ["read-only"], 1 },
        { "McpUninstall", [McpId, "1.3.1"], 1 }
    };

    private static Task<(int ExitCode, string Output)> Run(string name, params string[] arguments)
    {
        CommandBase command = name switch
        {
            "LexPack" => new LexPackCommand(),
            "LexInstall" => new LexInstallCommand(),
            "LexPackages" => new LexPackagesCommand(),
            "LexUninstall" => new LexUninstallCommand(),
            "LexDiff" => new LexDiffCommand(),
            "McpInstall" => new McpInstallCommand(),
            "McpServers" => new McpServersCommand(),
            "McpConfig" => new McpConfigCommand(),
            "McpUninstall" => new McpUninstallCommand(),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        return CommandHarness.Run(command, name, arguments);
    }

    private static string NewStore() =>
        Path.Combine(Path.GetTempPath(), "pecmd-args-test-" + Guid.NewGuid().ToString("N"), "store");

    // a named argument that points into a temporary folder: Output for LexPack, Store for the others
    private static string[] WithStore(string name, string[] arguments, string store) =>
        [.. arguments, (name == "LexPack" ? "Output:" : "Store:") + store];

    #region Rejected

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task UnknownSwitch_IsInvalidOptions_AndTouchesNoStore(string name, string[] arguments, int surplus)
    {
        Assert.True(surplus > 0);
        var store = NewStore();
        // ReSharper disable once StringLiteralTypo
        var (exitCode, output) = await Run(name, [.. WithStore(name, arguments, store), "/stroe"]);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        // ReSharper disable once StringLiteralTypo
        Assert.Contains("Unknown switch '/stroe'.", output);
        Assert.False(Directory.Exists(Path.GetDirectoryName(store)));
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task UnknownNamedArgument_IsInvalidOptions_AndTouchesNoStore(string name, string[] arguments, int surplus)
    {
        Assert.True(surplus > 0);
        var store = NewStore();
        // ReSharper disable once StringLiteralTypo
        var (exitCode, output) = await Run(name, [.. WithStore(name, arguments, store), "Stroe:" + store]);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        // ReSharper disable once StringLiteralTypo
        Assert.Contains("Unknown argument 'Stroe:'.", output);
        Assert.False(Directory.Exists(Path.GetDirectoryName(store)));
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task SurplusPositionalArgument_IsInvalidOptions_AndTouchesNoStore(string name, string[] arguments, int surplus)
    {
        var store = NewStore();
        var extra = Enumerable.Range(1, surplus).Select(x => "surplus" + x).ToArray();
        var (exitCode, output) = await Run(name, [.. WithStore(name, arguments, store), .. extra]);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Unexpected argument 'surplus" + (surplus == 2 ? "2" : "1") + "'.", output);
        Assert.False(Directory.Exists(Path.GetDirectoryName(store)));
    }

    [Fact]
    public async Task MisspelledStore_DoesNotInstallIntoTheDefaultStore()
    {
        // the misspelled argument would otherwise be ignored and the package installed into the default store
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var (exitCode, output) = await Run("LexInstall", package, "/store", repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Unknown switch '/store'.", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task ToggleOfAnotherCommand_IsUnknown()
    {
        var (exitCode, output) = await Run("LexUninstall", LexId, "/dryrun");
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Unknown switch '/dryrun'.", output);
    }

    #endregion

    #region Accepted

    private static CommandLineParser Parser(string name, params string[] arguments) =>
        new(["pecmd", name, .. arguments]);

    [Theory]
    [InlineData("C:\\packages\\Example.lexpkg")]
    [InlineData("/home/me/packages/Example.lexpkg")]
    [InlineData("https://example.org/packages/Example.lexpkg")]
    [InlineData("Example.*.lexpkg")]
    public void Install_AcceptsPathsAndUrls(string source)
    {
        var parameters = LexInstallParameters.ParserFrom(Parser("LexInstall", source, "Store:C:\\store", "/dryrun"));
        Assert.Null(parameters.ArgumentProblem);
        Assert.Null(parameters.Problem());
        Assert.Equal(source, parameters.Source);
    }

    [Theory]
    [InlineData("/wait")]
    [InlineData("/nowait")]
    [InlineData("/full")]
    [InlineData("/noerrors")]
    [InlineData("-wait")]
    [InlineData("/changepath")]
    public void GlobalToggles_AreAccepted(string toggle)
    {
        Assert.Null(LexInstallParameters.ParserFrom(Parser("LexInstall", "pkg.lexpkg", toggle)).Problem());
        Assert.Null(McpConfigParameters.ParserFrom(Parser("McpConfig", "read-only", toggle)).Problem());
        Assert.Null(LexUninstallParameters.ParserFrom(Parser("LexUninstall", LexId, toggle)).Problem());
    }

    [Fact]
    public void NamedArguments_AreCaseInsensitive_AndMayComeFirst()
    {
        // ReSharper disable once StringLiteralTypo
        var parameters = McpConfigParameters.ParserFrom(Parser("McpConfig", "packageid:" + McpId, "Client:vscode",
            "read-only", "STORE:C:\\store"));
        Assert.Null(parameters.ArgumentProblem);
        Assert.Equal("read-only", parameters.Profile);
    }

    [Fact]
    public void LexDiff_AcceptsTheTwoForms()
    {
        Assert.Null(LexDiffParameters.ParserFrom(Parser("LexDiff", LexId, "2026.1", "2026.2", "Satellite:Data.Tax.2026",
            "Store:C:\\store")).Problem());
        Assert.Null(LexDiffParameters.ParserFrom(Parser("LexDiff", "C:\\a\\one.lexpkg", "/home/me/two.lexpkg")).Problem());
    }

    [Fact]
    public void Pack_AcceptsTheSchemaToggle()
    {
        Assert.Null(LexPackParameters.ParserFrom(Parser("LexPack", "/schema")).Problem());
    }

    #endregion

    #region Repaired

    [Fact]
    public async Task LexInstall_ChangedFile_IsRepaired()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var store = "Store:" + repo.StoreRoot;
        Assert.Equal(0, (await Run("LexInstall", package, store)).ExitCode);

        var installed = Path.Combine(repo.StoreRoot, "lex", LexId, "2026.1");
        var changed = Directory.GetFiles(installed, "*", SearchOption.AllDirectories)
            .First(x => !x.EndsWith("installed.json", StringComparison.Ordinal));
        await File.AppendAllTextAsync(changed, "tampered");
        Assert.Equal((int)ProgramExitCode.InvalidInput, (await Run("LexPackages", store, "/verify")).ExitCode);

        var dry = await Run("LexInstall", package, store, "/dryrun");
        Assert.Equal(0, dry.ExitCode);
        Assert.Contains("Result           Repaired (", dry.Output);
        Assert.Contains(") (dry run, nothing installed)", dry.Output);
        Assert.Contains("tampered", await File.ReadAllTextAsync(changed));

        var (exitCode, output) = await Run("LexInstall", package, store);
        Assert.Equal(0, exitCode);
        Assert.Contains("Result           Repaired (", output);
        Assert.DoesNotContain("tampered", await File.ReadAllTextAsync(changed));
        Assert.Equal(0, (await Run("LexPackages", store, "/verify")).ExitCode);

        var again = await Run("LexInstall", package, store);
        Assert.Contains("Result           AlreadyInstalled", again.Output);
    }

    [Fact]
    public async Task McpInstall_ChangedFile_IsRepaired()
    {
        using var repo = ServerPackageRepo.Create();
        var package = repo.Pack();
        var store = "Store:" + repo.StoreRoot;
        Assert.Equal(0, (await Run("McpInstall", package, store)).ExitCode);

        var program = Path.Combine(repo.InstallDirectory, "server", "Example.Server.exe");
        await File.WriteAllTextAsync(program, "tampered");
        Assert.NotEqual(0, (await Run("McpServers", store, "/verify")).ExitCode);

        var dry = await Run("McpInstall", package, store, "/dryrun");
        Assert.Equal(0, dry.ExitCode);
        Assert.Contains("Result           Repaired (", dry.Output);
        Assert.Contains(") (dry run, nothing installed)", dry.Output);
        Assert.Equal("tampered", await File.ReadAllTextAsync(program));

        var (exitCode, output) = await Run("McpInstall", package, store);
        Assert.Equal(0, exitCode);
        Assert.Contains("Result           Repaired (", output);
        Assert.Contains("Next             McpConfig read-only", output);
        Assert.Equal("invented program", await File.ReadAllTextAsync(program));
        Assert.Equal(0, (await Run("McpServers", store, "/verify")).ExitCode);
    }

    #endregion

    #region Download folder

    [Fact]
    public void DownloadFolder_IsNewAndInTheTemporaryFolder()
    {
        var first = PackageCommandSupport.CreateDownloadFolder();
        var second = PackageCommandSupport.CreateDownloadFolder();
        try
        {
            Assert.True(Directory.Exists(first));
            Assert.True(Directory.Exists(second));
            Assert.NotEqual(first, second);
            Assert.StartsWith(Path.GetTempPath(), first, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (first != null)
            {

                Directory.Delete(first);
            }
            if (second != null)
            {
                Directory.Delete(second);
            }
        }
    }

    [Fact]
    public void DownloadFolder_IsPrivateOnLinuxAndMacOs()
    {
        // the mode applies to Linux and macOS only; on Windows the test has nothing to check
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var folder = PackageCommandSupport.CreateDownloadFolder();
        try
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(folder));
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    #endregion
}
