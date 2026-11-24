using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// LexPack, LexInstall, LexPackages and LexUninstall with invented satellites (Data.Tax.2026) and a
/// temporary package store
/// </summary>
public class LexPackageCommandTests
{
    private const string Id = LexPackageRepo.PackageId;

    private static Task<(int ExitCode, string Output)> Pack(params string[] arguments) =>
        CommandHarness.Run(new LexPackCommand(), "LexPack", arguments);

    private static Task<(int ExitCode, string Output)> Install(params string[] arguments) =>
        CommandHarness.Run(new LexInstallCommand(), "LexInstall", arguments);

    private static Task<(int ExitCode, string Output)> Packages(params string[] arguments) =>
        CommandHarness.Run(new LexPackagesCommand(), "LexPackages", arguments);

    private static Task<(int ExitCode, string Output)> Uninstall(params string[] arguments) =>
        CommandHarness.Run(new LexUninstallCommand(), "LexUninstall", arguments);

    #region Parameters

    private static CommandLineParser Parser(string name, params string[] arguments) =>
        new(["pecmd", name, .. arguments]);

    [Fact]
    public void PackParameters_Parse()
    {
        var parameters = LexPackParameters.ParserFrom(Parser("LexPack", "2026/lex-package.json", "Output:out", "Evidence:evidence", "/dryrun"));
        Assert.Equal("2026/lex-package.json", parameters.Declaration);
        Assert.Equal("out", parameters.Output);
        Assert.Equal(LexEvidenceLevelOf("evidence"), parameters.EvidenceLevel);
        Assert.Equal(LexPackageRunMode.DryRun, parameters.RunMode);
        Assert.Null(parameters.Problem());
    }

    private static Lex.Packaging.LexEvidenceLevel LexEvidenceLevelOf(string text) =>
        Enum.Parse<Lex.Packaging.LexEvidenceLevel>(text, true);

    [Fact]
    public void PackParameters_SchemaNeedsNoDeclaration()
    {
        var parameters = LexPackParameters.ParserFrom(Parser("LexPack", "/schema"));
        Assert.Equal(LexSchemaMode.Schema, parameters.SchemaMode);
        Assert.Null(parameters.Problem());
    }

    [Theory]
    [InlineData("Missing declaration", "Output:out")]
    [InlineData("Invalid Evidence", "lex-package.json", "Evidence:full")]
    public void PackParameters_AreValidated(string expected, params string[] arguments) =>
        Assert.StartsWith(expected, LexPackParameters.ParserFrom(Parser("LexPack", arguments)).Problem());

    [Theory]
    [InlineData("C:\\packages\\Example.Regulation.XX.Lex.2026.1.lexpkg")]
    [InlineData("/home/me/packages/Example.Regulation.XX.Lex.2026.1.lexpkg")]
    [InlineData("https://example.org/packages/Example.Regulation.XX.Lex.2026.1.lexpkg")]
    [InlineData("Example.Regulation.XX.Lex.*.lexpkg")]
    public void InstallParameters_SourceIsAPathOrUrl(string source)
    {
        var parameters = LexInstallParameters.ParserFrom(Parser("LexInstall", source, "Store:C:\\store", "/dryrun"));
        Assert.Equal(source, parameters.Source);
        Assert.Equal("C:\\store", parameters.Store);
        Assert.Equal(LexPackageRunMode.DryRun, parameters.RunMode);
    }

    [Fact]
    public void InstallParameters_StoreBeforeSource()
    {
        var parameters = LexInstallParameters.ParserFrom(Parser("LexInstall", "Store:C:\\store", "pkg.lexpkg"));
        Assert.Equal("pkg.lexpkg", parameters.Source);
        Assert.Equal("C:\\store", parameters.Store);
    }

    [Fact]
    public void PackagesParameters_Parse()
    {
        var parameters = LexPackagesParameters.ParserFrom(Parser("LexPackages", "Store:C:\\store", Id, "/verify"));
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal(LexPackagesVerifyMode.Verify, parameters.VerifyMode);
        var none = LexPackagesParameters.ParserFrom(Parser("LexPackages"));
        Assert.Null(none.PackageId);
        Assert.Equal(LexPackagesVerifyMode.Quick, none.VerifyMode);
    }

    [Fact]
    public void UninstallParameters_Parse()
    {
        var parameters = LexUninstallParameters.ParserFrom(Parser("LexUninstall", Id, "2026.1", "Store:C:\\store"));
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal("2026.1", parameters.Version);
        Assert.Null(LexUninstallParameters.ParserFrom(Parser("LexUninstall", Id)).Version);
    }

    [Fact]
    public void Commands_AreNoBackendCommands()
    {
        Assert.False(new LexPackCommand().BackendCommand);
        Assert.False(new LexInstallCommand().BackendCommand);
        Assert.False(new LexPackagesCommand().BackendCommand);
        Assert.False(new LexUninstallCommand().BackendCommand);
    }

    #endregion

    #region LexPack

    [Fact]
    public async Task Pack_Schema_PrintsSchemaAndExits()
    {
        var (exitCode, output) = await Pack("/schema");
        Assert.Equal(0, exitCode);
        Assert.Contains("packageId", output);
        Assert.DoesNotContain("=== Lex Pack ===", output);
    }

    [Fact]
    public async Task Pack_WithoutDeclaration_IsInvalidOptions()
    {
        var (exitCode, output) = await Pack();
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing declaration", output);
    }

    [Fact]
    public async Task Pack_InvalidEvidence_IsInvalidOptions()
    {
        var (exitCode, _) = await Pack("lex-package.json", "Evidence:full");
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
    }

    [Fact]
    public async Task Pack_MissingDeclarationFile_IsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(), "pecmd-no-such-" + Guid.NewGuid().ToString("N"), "lex-package.json");
        var (exitCode, output) = await Pack(path);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Rejected", output);
        Assert.Contains("Declaration", output);
        Assert.Contains("LexPack rejected the declaration: 1 finding(s).", output);
    }

    [Fact]
    public async Task Pack_DryRun_ChecksAndWritesNothing()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Pack(repo.DeclarationPath, "Output:" + repo.OutputDirectory, "/dryrun");
        Assert.Equal(0, exitCode);
        Assert.Contains("Package          " + Id, output);
        Assert.Contains("Satellite        Data.Tax.2026", output);
        Assert.Contains("entries 1", output);
        Assert.Contains("Dry run", output);
        Assert.False(Directory.Exists(repo.OutputDirectory));
    }

    [Fact]
    public async Task Pack_WritesPackage_AndNeverOverwrites()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Pack(repo.DeclarationPath, "Output:" + repo.OutputDirectory);
        Assert.Equal(0, exitCode);
        var packageFile = Path.Combine(repo.OutputDirectory, Id + ".2026.1.lexpkg");
        Assert.True(File.Exists(packageFile));
        Assert.Contains("Version          2026.1", output);
        Assert.Contains("Evidence         snapshot", output);
        Assert.Contains("Content hash     sha256:", output);
        Assert.Contains("Package SHA-256", output);
        Assert.Contains("Package size", output);

        var again = await Pack(repo.DeclarationPath, "Output:" + repo.OutputDirectory);
        Assert.Equal((int)ProgramExitCode.InvalidInput, again.ExitCode);
        Assert.Contains("VersionExists", again.Output);
    }

    [Fact]
    public async Task Pack_EvidenceArgument_OverridesDeclaration()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Pack(repo.DeclarationPath, "Output:" + repo.OutputDirectory, "Evidence:evidence", "/dryrun");
        Assert.Equal(0, exitCode);
        Assert.Contains("Evidence         evidence", output);
    }

    #endregion

    #region LexInstall

    [Fact]
    public async Task Install_WithoutSource_IsInvalidOptions()
    {
        var (exitCode, output) = await Install();
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing package file", output);
    }

    [Theory]
    [InlineData("pkg.lexpkg")]
    [InlineData("..\\store")]
    [InlineData("\\\\server\\share\\packages")]
    [InlineData("//server/share/packages")]
    public async Task Install_UnpermittedStore_IsInvalidOptions(string store)
    {
        var (exitCode, output) = await Install("pkg.lexpkg", "Store:" + store);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("is not permitted", output);
    }

    [Fact]
    public async Task Install_HttpUrl_IsRejected()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Install("http://example.org/p/pkg.lexpkg", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("only https", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Install_OtherScheme_IsRejected()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, _) = await Install("ftp://example.org/p/pkg.lexpkg", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
    }

    [Fact]
    public async Task Install_MissingFile_IsInvalidInput()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Install(Path.Combine(repo.Root, "none.lexpkg"), "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("not found", output);
    }

    [Fact]
    public async Task Install_AmbiguousMask_IsInvalidInput()
    {
        using var repo = await LexPackageRepo.Create();
        var first = await repo.Pack();
        repo.WriteDeclaration("2026.2", "Data.Tax.2026");
        await repo.Pack();
        var mask = Path.Combine(Path.GetDirectoryName(first)!, Id + ".*.lexpkg");
        var (exitCode, output) = await Install(mask, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Ambiguous", output);
    }

    [Fact]
    public async Task Install_InvalidPackage_IsInvalidInput()
    {
        using var repo = await LexPackageRepo.Create();
        var file = Path.Combine(repo.Root, "broken.lexpkg");
        await File.WriteAllTextAsync(file, "not a package");
        var (exitCode, _) = await Install(file, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
    }

    [Fact]
    public async Task Install_DryRun_ChecksAndInstallsNothing()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot, "/dryrun");
        Assert.Equal(0, exitCode);
        Assert.Contains("Installed (dry run", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Install_InstallsThenReportsAlreadyInstalled()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var (exitCode, output) = await Install(package, "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Package          " + Id, output);
        Assert.Contains("Satellites       Data.Tax.2026", output);
        Assert.Contains("Store            " + repo.StoreRoot, output);
        Assert.Contains("Result           Installed", output);
        // ReSharper disable once MethodHasAsyncOverload
        var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo.StoreRoot, "lex", Id, "2026.1", "installed.json")));
        Assert.Equal("file", record.RootElement.GetProperty("source").GetString());
        Assert.StartsWith("pecmd LexInstall ", record.RootElement.GetProperty("tool").GetString());
        Assert.Equal(Id + ".2026.1.lexpkg", record.RootElement.GetProperty("packageFile").GetString());

        var again = await Install(package, "Store:" + repo.StoreRoot);
        Assert.Equal(0, again.ExitCode);
        Assert.Contains("Result           AlreadyInstalled", again.Output);
    }

    [Fact]
    public async Task Install_SameContentOtherEvidenceLevel_Replaces()
    {
        using var repo = await LexPackageRepo.Create();
        var snapshotPackage = await repo.Pack(Path.Combine(repo.Root, "out-snapshot"));
        var evidencePackage = await repo.Pack(Path.Combine(repo.Root, "out-evidence"), "Evidence:evidence");
        Assert.Equal(0, (await Install(snapshotPackage, "Store:" + repo.StoreRoot)).ExitCode);
        var (exitCode, output) = await Install(evidencePackage, "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Result           Replaced", output);
    }

    [Fact]
    public async Task Install_SameVersionOtherContent_IsInvalidInput()
    {
        using var first = await LexPackageRepo.Create(rate: "7.5");
        using var second = await LexPackageRepo.Create(rate: "8.5");
        var firstPackage = await first.Pack();
        var secondPackage = await second.Pack();
        Assert.Equal(0, (await Install(firstPackage, "Store:" + first.StoreRoot)).ExitCode);
        var (exitCode, output) = await Install(secondPackage, "Store:" + first.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is installed with different content", output);
    }

    [Fact]
    public async Task Install_Mask_ResolvesSingleMatch()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var mask = Path.Combine(Path.GetDirectoryName(package)!, Id + ".*.lexpkg");
        var (exitCode, output) = await Install(mask, "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Result           Installed", output);
    }

    [Fact]
    public async Task Install_StoreFromEnvironment_ArgumentWins()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var environmentStore = Path.Combine(repo.Root, "env-store");
        var argumentStore = Path.Combine(repo.Root, "arg-store");
        string Environment(string name) => name == "PAYROLL_ENGINE_PACKAGE_STORE" ? environmentStore : null;

        var (exitCode, _) = await CommandHarness.Run(new LexInstallCommand { EnvironmentVariable = Environment }, "LexInstall", package);
        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(Path.Combine(environmentStore, "lex", Id, "2026.1")));

        (exitCode, _) = await CommandHarness.Run(new LexInstallCommand { EnvironmentVariable = Environment }, "LexInstall",
            package, "Store:" + argumentStore);
        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(Path.Combine(argumentStore, "lex", Id, "2026.1")));
    }

    [Fact]
    public async Task Install_Download_SendsTokenAndRecordsSource()
    {
        using var repo = await LexPackageRepo.Create();
        var package = await repo.Pack();
        var bytes = await File.ReadAllBytesAsync(package);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var command = new LexInstallCommand
        {
            DownloadHandler = handler,
            EnvironmentVariable = name => name == "PAYROLL_ENGINE_PACKAGE_TOKEN" ? "secret-token" : null
        };

        var (exitCode, output) = await CommandHarness.Run(command, "LexInstall",
            "https://example.org/packages/" + Id + ".2026.1.lexpkg?sig=hidden", "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "secret-token"), handler.Requests.Single().Headers.Authorization);
        Assert.DoesNotContain("secret-token", output);
        Assert.DoesNotContain("hidden", output);
        // ReSharper disable once MethodHasAsyncOverload
        var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo.StoreRoot, "lex", Id, "2026.1", "installed.json")));
        Assert.Equal("download", record.RootElement.GetProperty("source").GetString());
        Assert.Equal(Id + ".2026.1.lexpkg", record.RootElement.GetProperty("packageFile").GetString());
        Assert.DoesNotContain("example.org", record.RootElement.ToString());
    }

    [Fact]
    public async Task Install_DownloadFailure_IsHttpError()
    {
        using var repo = await LexPackageRepo.Create();
        var command = new LexInstallCommand
        {
            DownloadHandler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)),
            EnvironmentVariable = _ => null
        };
        var (exitCode, output) = await CommandHarness.Run(command, "LexInstall",
            "https://example.org/packages/missing.lexpkg", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.HttpError, exitCode);
        Assert.Contains("404", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    #endregion

    #region LexPackages

    [Fact]
    public async Task Packages_MissingStore_IsEmptyAndCreatesNothing()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Packages("Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("No lex packages installed", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Packages_UnpermittedStore_IsInvalidOptions()
    {
        var (exitCode, _) = await Packages("Store:relative\\store");
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
    }

    [Fact]
    public async Task Packages_ListsInstalledVersionsWithDefault()
    {
        using var repo = await LexPackageRepo.Create();
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);
        repo.WriteDeclaration("2026.2", "Data.Tax.2026");
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);

        var (exitCode, output) = await Packages("Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains(Id, output);
        Assert.Contains("2026.1 ", output);
        Assert.Contains("2026.2 *", output);
        Assert.Contains("snapshot", output);
        Assert.Contains("Ok", output);

        var filtered = await Packages(Id, "Store:" + repo.StoreRoot);
        Assert.Equal(0, filtered.ExitCode);
        var none = await Packages("Example.Other", "Store:" + repo.StoreRoot);
        Assert.Equal(0, none.ExitCode);
        Assert.Contains("No version of Example.Other", none.Output);
    }

    [Fact]
    public async Task Packages_Verify_DetectsChangedFile_QuickDoesNot()
    {
        using var repo = await LexPackageRepo.Create();
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);
        var good = await Packages(Id, "Store:" + repo.StoreRoot, "/verify");
        Assert.Equal(0, good.ExitCode);

        var evidence = Directory.GetFiles(Path.Combine(repo.StoreRoot, "lex", Id, "2026.1"), "*", SearchOption.AllDirectories)
            .Single(x => x.EndsWith("snapshot.json", StringComparison.Ordinal));
        await File.AppendAllTextAsync(evidence, " ");

        var quick = await Packages(Id, "Store:" + repo.StoreRoot);
        Assert.Equal(0, quick.ExitCode);

        var (exitCode, output) = await Packages(Id, "Store:" + repo.StoreRoot, "/verify");
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Damaged", output);
        Assert.Contains("Reason:", output);
    }

    [Fact]
    public async Task Packages_Incomplete_IsListed()
    {
        using var repo = await LexPackageRepo.Create();
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);
        File.Delete(Path.Combine(repo.StoreRoot, "lex", Id, "2026.1", "installed.json"));
        var (exitCode, output) = await Packages("Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Incomplete", output);
        var verify = await Packages("Store:" + repo.StoreRoot, "/verify");
        Assert.Equal((int)ProgramExitCode.InvalidInput, verify.ExitCode);
    }

    #endregion

    #region LexUninstall

    [Fact]
    public async Task Uninstall_WithoutPackageId_IsInvalidOptions()
    {
        var (exitCode, _) = await Uninstall();
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
    }

    [Fact]
    public async Task Uninstall_NotInstalled_IsInvalidInput()
    {
        using var repo = await LexPackageRepo.Create();
        var (exitCode, output) = await Uninstall(Id, "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is not installed", output);
        Assert.False(Directory.Exists(repo.StoreRoot));
    }

    [Fact]
    public async Task Uninstall_Version_RemovesOnlyThatVersion()
    {
        using var repo = await LexPackageRepo.Create();
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);
        repo.WriteDeclaration("2026.2", "Data.Tax.2026");
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);

        var (exitCode, output) = await Uninstall(Id, "2026.1", "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("Removed          " + Id + " 2026.1", output);
        Assert.False(Directory.Exists(Path.Combine(repo.StoreRoot, "lex", Id, "2026.1")));
        Assert.True(Directory.Exists(Path.Combine(repo.StoreRoot, "lex", Id, "2026.2")));

        var missing = await Uninstall(Id, "2026.1", "Store:" + repo.StoreRoot);
        Assert.Equal((int)ProgramExitCode.InvalidInput, missing.ExitCode);
    }

    [Fact]
    public async Task Uninstall_WithoutVersion_RemovesAllVersions()
    {
        using var repo = await LexPackageRepo.Create();
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);
        repo.WriteDeclaration("2026.2", "Data.Tax.2026");
        await Install(await repo.Pack(), "Store:" + repo.StoreRoot);

        var (exitCode, output) = await Uninstall(Id, "Store:" + repo.StoreRoot);
        Assert.Equal(0, exitCode);
        Assert.Contains("2026.1", output);
        Assert.Contains("2026.2", output);
        Assert.Equal(0, (await Packages("Store:" + repo.StoreRoot)).ExitCode);
        var packageDirectory = Path.Combine(repo.StoreRoot, "lex", Id);
        Assert.True(!Directory.Exists(packageDirectory) || Directory.GetDirectories(packageDirectory).Length == 0);
    }

    #endregion
}
