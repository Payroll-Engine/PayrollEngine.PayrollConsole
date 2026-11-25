using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// LexDiff with invented satellites (Data.Tax.2026) and a temporary package store
/// </summary>
public class LexDiffCommandTests
{
    private const string Id = LexPackageRepo.PackageId;

    private static Task<(int ExitCode, string Output)> Diff(params string[] arguments) =>
        CommandHarness.Run(new LexDiffCommand(), "LexDiff", arguments);

    private static Task<(int ExitCode, string Output)> Install(string package, string store) =>
        CommandHarness.Run(new LexInstallCommand(), "LexInstall", package, "Store:" + store);

    private static CommandLineParser Parser(params string[] arguments) =>
        new(["pecmd", "LexDiff", .. arguments]);

    /// <summary>
    /// Two versions of the package in a store: 2026.1 with Data.Tax.2026, 2026.2 with another rate and the
    /// additional satellite Data.Tax.2025
    /// </summary>
    private sealed class Versions : IDisposable
    {
        private readonly LexPackageRepo first;
        private readonly LexPackageRepo second;

        private Versions(LexPackageRepo first, LexPackageRepo second, string packageA, string packageB)
        {
            this.first = first;
            this.second = second;
            PackageA = packageA;
            PackageB = packageB;
        }

        internal string PackageA { get; }
        internal string PackageB { get; }
        internal string Store => first.StoreRoot;
        internal string Root => first.Root;

        internal static async Task<Versions> Create(bool install = true)
        {
            var first = await LexPackageRepo.Create("2026.1", "7.5", "Data.Tax.2026");
            var second = await LexPackageRepo.Create("2026.2", "8.5", "Data.Tax.2026", "Data.Tax.2025");
            var versions = new Versions(first, second, await first.Pack(), await second.Pack());
            if (install)
            {
                Assert.Equal(0, (await Install(versions.PackageA, versions.Store)).ExitCode);
                Assert.Equal(0, (await Install(versions.PackageB, versions.Store)).ExitCode);
            }
            return versions;
        }

        public void Dispose()
        {
            first.Dispose();
            second.Dispose();
        }
    }

    #region Parameters

    [Fact]
    public void Parameters_PackageForm()
    {
        var parameters = LexDiffParameters.ParserFrom(Parser(Id, "2026.1", "2026.2", "Store:C:\\store", "Satellite:Data.Tax.2026"));
        Assert.False(parameters.IsFileForm);
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal("2026.1", parameters.VersionA);
        Assert.Equal("2026.2", parameters.VersionB);
        Assert.Equal("C:\\store", parameters.Store);
        Assert.Equal("Data.Tax.2026", parameters.Satellite);
        Assert.Null(parameters.Problem());
    }

    [Fact]
    public void Parameters_FileForm()
    {
        var parameters = LexDiffParameters.ParserFrom(Parser("C:\\p\\a.lexpkg", "/home/me/b.lexpkg", "Satellite:Data.Tax.2026"));
        Assert.True(parameters.IsFileForm);
        Assert.Equal("C:\\p\\a.lexpkg", parameters.FileA);
        Assert.Equal("/home/me/b.lexpkg", parameters.FileB);
        Assert.Null(parameters.PackageId);
        Assert.Null(parameters.Problem());
    }

    [Fact]
    public void Parameters_NamedBeforePositional()
    {
        var parameters = LexDiffParameters.ParserFrom(Parser("Store:C:\\store", Id, "Satellite:Data.Tax.2026", "2026.1", "2026.2"));
        Assert.Equal(Id, parameters.PackageId);
        Assert.Equal("2026.2", parameters.VersionB);
        Assert.Equal("C:\\store", parameters.Store);
    }

    [Theory]
    [InlineData("Expected", new string[0])]
    [InlineData("Expected", new[] { "Example.Regulation.XX.Lex" })]
    [InlineData("Unexpected argument '2026.3'", new[] { "Example.Regulation.XX.Lex", "2026.1", "2026.2", "2026.3" })]
    [InlineData("Store applies", new[] { "a.lexpkg", "b.lexpkg", "Store:C:\\store" })]
    public void Parameters_AreValidated(string expected, string[] arguments) =>
        Assert.StartsWith(expected, LexDiffParameters.ParserFrom(Parser(arguments)).Problem());

    [Fact]
    public void Command_IsNoBackendCommand() =>
        Assert.False(new LexDiffCommand().BackendCommand);

    #endregion

    #region Package form

    [Fact]
    public async Task Diff_InstalledVersions_PrintsDifferences()
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store);

        Assert.Equal(0, exitCode);
        Assert.Contains("Package          " + Id, output);
        Assert.Contains("Versions         2026.1 -> 2026.2", output);
        Assert.Contains("Satellite        Data.Tax.2025    added (1 entries)", output);
        Assert.Contains("Satellite        Data.Tax.2026    changed", output);
        Assert.Contains("  ~ TaxRates.A                    content", output);
        Assert.Contains("Summary          satellites +1 -0 ~1; entries +0 -0 ~1; sources +0 -0 ~0", output);
        Assert.True(output.IndexOf("Data.Tax.2025", StringComparison.Ordinal) < output.IndexOf("Data.Tax.2026    changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Diff_ReverseOrder_ShowsRemoved()
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, "2026.2", "2026.1", "Store:" + versions.Store);

        Assert.Equal(0, exitCode);
        Assert.Contains("Satellite        Data.Tax.2025    removed (1 entries)", output);
        Assert.Contains("Summary          satellites +0 -1 ~1; entries +0 -0 ~1; sources +0 -0 ~0", output);
    }

    [Fact]
    public async Task Diff_SameVersion_IsUnchanged()
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.01", "Store:" + versions.Store);

        Assert.Equal(0, exitCode);
        Assert.Contains("Satellite        Data.Tax.2026    unchanged", output);
        Assert.Contains("Summary          satellites +0 -0 ~0; entries +0 -0 ~0; sources +0 -0 ~0", output);
    }

    [Fact]
    public async Task Diff_SatelliteFilter_LimitsTheComparison()
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store, "Satellite:Data.Tax.2025");

        Assert.Equal(0, exitCode);
        Assert.Contains("Data.Tax.2025", output);
        Assert.DoesNotContain("Data.Tax.2026    ", output);
        Assert.Contains("Summary          satellites +1 -0 ~0", output);
    }

    [Fact]
    public async Task Diff_UnknownSatellite_IsInvalidInput()
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store, "Satellite:Data.Tax.1999");

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Unknown satellite 'Data.Tax.1999'", output);
    }

    [Fact]
    public async Task Diff_UnknownPackage_IsInvalidInputAndCreatesNothing()
    {
        using var versions = await Versions.Create(install: false);

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains($"Version 2026.1 of {Id} is not installed", output);
        Assert.False(Directory.Exists(versions.Store));
    }

    [Theory]
    [InlineData("2026.1", "2026.9", "Version 2026.9 of")]
    [InlineData("2025.9", "2026.2", "Version 2025.9 of")]
    public async Task Diff_UnknownVersion_IsInvalidInput(string a, string b, string expected)
    {
        using var versions = await Versions.Create();

        var (exitCode, output) = await Diff(Id, a, b, "Store:" + versions.Store);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains(expected, output);
        Assert.Contains("is not installed", output);
    }

    [Fact]
    public async Task Diff_DamagedVersion_IsInvalidInput()
    {
        using var versions = await Versions.Create();
        File.Delete(Path.Combine(versions.Store, "lex", Id, "2026.2", "installed.json"));

        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Version 2026.2", output);
        Assert.Contains("not usable", output);
    }

    [Fact]
    public async Task Diff_ChangesNothingInTheStore()
    {
        using var versions = await Versions.Create();
        var before = Directory.GetFiles(versions.Store, "*", SearchOption.AllDirectories).Order().ToList();

        await Diff(Id, "2026.1", "2026.2", "Store:" + versions.Store);

        Assert.Equal(before, Directory.GetFiles(versions.Store, "*", SearchOption.AllDirectories).Order().ToList());
    }

    [Fact]
    public async Task Diff_StoreFromEnvironment()
    {
        using var versions = await Versions.Create();
        var store = versions.Store;
        string Environment(string name) => name == "PAYROLL_ENGINE_PACKAGE_STORE" ? store : null;

        var (exitCode, output) = await CommandHarness.Run(new LexDiffCommand { EnvironmentVariable = Environment }, "LexDiff",
            Id, "2026.1", "2026.2");

        Assert.Equal(0, exitCode);
        Assert.Contains("Satellite        Data.Tax.2026    changed", output);
    }

    #endregion

    #region File form

    [Fact]
    public async Task Diff_PackageFiles_NeedNoInstallation()
    {
        using var versions = await Versions.Create(install: false);

        var (exitCode, output) = await Diff(versions.PackageA, versions.PackageB);

        Assert.Equal(0, exitCode);
        Assert.Contains("Versions         2026.1 -> 2026.2", output);
        Assert.Contains("Satellite        Data.Tax.2025    added (1 entries)", output);
        Assert.Contains("  ~ TaxRates.A                    content", output);
        Assert.False(Directory.Exists(versions.Store));
    }

    [Fact]
    public async Task Diff_PackageFiles_SatelliteFilter()
    {
        using var versions = await Versions.Create(install: false);

        var (exitCode, output) = await Diff(versions.PackageA, versions.PackageB, "Satellite:Data.Tax.2026");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Data.Tax.2025", output);
        Assert.Contains("Summary          satellites +0 -0 ~1; entries +0 -0 ~1", output);
    }

    [Fact]
    public async Task Diff_PackageFilesAtOtherEvidenceLevel_AreEqual()
    {
        using var repo = await LexPackageRepo.Create();
        var snapshotLevel = await repo.Pack(Path.Combine(repo.Root, "out-snapshot"));
        var evidenceLevel = await repo.Pack(Path.Combine(repo.Root, "out-evidence"), "Evidence:evidence");

        var (exitCode, output) = await Diff(snapshotLevel, evidenceLevel);

        Assert.Equal(0, exitCode);
        Assert.Contains("Satellite        Data.Tax.2026    unchanged", output);
    }

    [Fact]
    public async Task Diff_MissingFile_IsInvalidInput()
    {
        using var versions = await Versions.Create(install: false);

        var (exitCode, output) = await Diff(versions.PackageA, Path.Combine(versions.Root, "none.lexpkg"));

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("not found", output);
    }

    [Fact]
    public async Task Diff_InvalidFile_IsInvalidInput()
    {
        using var versions = await Versions.Create(install: false);
        var broken = Path.Combine(versions.Root, "broken.lexpkg");
        await File.WriteAllTextAsync(broken, "not a package");

        var (exitCode, _) = await Diff(versions.PackageA, broken);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
    }

    #endregion

    #region Invalid arguments

    [Theory]
    [InlineData]
    [InlineData("Example.Regulation.XX.Lex")]
    public async Task Diff_WrongNumberOfArguments_IsInvalidOptions(params string[] arguments)
    {
        var (exitCode, output) = await Diff(arguments);

        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Expected", output);
    }

    [Fact]
    public async Task Diff_SurplusArgument_IsInvalidOptions()
    {
        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "2026.3");

        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Unexpected argument '2026.3'.", output);
    }

    [Fact]
    public async Task Diff_StoreWithFiles_IsInvalidOptions()
    {
        var (exitCode, output) = await Diff("a.lexpkg", "b.lexpkg", "Store:" + Path.Combine(Path.GetTempPath(), "pecmd-unused-store"));

        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Store applies", output);
    }

    [Theory]
    [InlineData("relative\\store")]
    [InlineData("\\\\server\\share\\packages")]
    public async Task Diff_UnpermittedStore_IsInvalidOptions(string store)
    {
        var (exitCode, output) = await Diff(Id, "2026.1", "2026.2", "Store:" + store);

        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("is not permitted", output);
    }

    #endregion
}
