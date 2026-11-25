using System.IO.Compression;
using PayrollEngine.Client.Command;
using PayrollEngine.PayrollConsole.Commands.ExtensionCommands;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// ExtensionInstall and ExtensionUninstall with invented extension packages and a temporary extensions folder
/// </summary>
public class ExtensionInstallTests
{
    private const string Name = "MyExtension";

    private static Task<(int ExitCode, string Output)> Install(string extensionsPath, params string[] arguments) =>
        Install(extensionsPath, [], arguments);

    private static Task<(int ExitCode, string Output)> Install(string extensionsPath, string[] loadedPaths,
        params string[] arguments) =>
        CommandHarness.Run(new ExtensionInstallCommand { ExtensionsPath = extensionsPath, LoadedPaths = loadedPaths },
            "ExtensionInstall", arguments);

    private static Task<(int ExitCode, string Output)> Uninstall(string extensionsPath, string[] loadedPaths,
        params string[] arguments) =>
        CommandHarness.Run(new ExtensionUninstallCommand { ExtensionsPath = extensionsPath, LoadedPaths = loadedPaths },
            "ExtensionUninstall", arguments);

    /// <summary>
    /// Build an extension folder with a command assembly and a manifest, and zip its content into a package
    /// </summary>
    private static string BuildPackage(TestExtensions extensions, string version = "1.0.0", string name = Name,
        string requiresConsole = null, Action<string> change = null)
    {
        var folder = Path.Combine(extensions.BuildPath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        TestExtensions.Compile(folder, Name, TestExtensions.CommandSource(Name, ["MyCommand"]));
        ExtensionManifestBuilder.Build(new()
        {
            Path = folder,
            Name = name,
            Version = version,
            RequiresConsole = requiresConsole,
            Assemblies = [$"{Name}.dll"]
        }).Save(Path.Combine(folder, ExtensionManifest.FileName));
        change?.Invoke(folder);

        var package = Path.Combine(extensions.BuildPath, $"{Name}.{version}.{Guid.NewGuid():N}.zip");
        ZipFile.CreateFromDirectory(folder, package);
        return package;
    }

    private static string[] DotFolders(string extensionsPath) =>
        Directory.GetDirectories(extensionsPath).Where(x => Path.GetFileName(x).StartsWith('.')).ToArray();

    #region Parameters

    private static CommandLineParser Parser(string name, params string[] arguments) =>
        new(["pecmd", name, .. arguments]);

    [Fact]
    public void InstallParameters_Parse()
    {
        var parameters = ExtensionInstallParameters.ParserFrom(Parser("ExtensionInstall", "C:\\packages\\MyExtension.zip",
            "/overwrite", "/dryrun"));
        Assert.Equal("C:\\packages\\MyExtension.zip", parameters.Source);
        Assert.Equal(ExtensionInstallMode.Overwrite, parameters.InstallMode);
        Assert.Equal(LexPackageRunMode.DryRun, parameters.RunMode);
        Assert.Null(parameters.Problem());

        var defaults = ExtensionInstallParameters.ParserFrom(Parser("ExtensionInstall", "/home/me/MyExtension.zip"));
        Assert.Equal("/home/me/MyExtension.zip", defaults.Source);
        Assert.Equal(ExtensionInstallMode.New, defaults.InstallMode);
        Assert.Equal(LexPackageRunMode.Execute, defaults.RunMode);
    }

    [Fact]
    public void Commands_AreNoBackendCommands()
    {
        Assert.False(new ExtensionInstallCommand().BackendCommand);
        Assert.False(new ExtensionUninstallCommand().BackendCommand);
    }

    [Fact]
    public void MaintenanceCommands_AreTheInstallCommands()
    {
        // ReSharper disable once StringLiteralTypo
        Assert.Contains("extensioninstall", ExtensionLoader.MaintenanceCommands);
        Assert.Contains("ExtensionUninstall", ExtensionLoader.MaintenanceCommands);
        Assert.DoesNotContain("Extensions", ExtensionLoader.MaintenanceCommands);
    }

    [Theory]
    [InlineData(new string[0], "Missing extension package file")]
    // ReSharper disable StringLiteralTypo
    [InlineData(new[] { "pkg.zip", "/overwrtie" }, "Unknown switch '/overwrtie'.")]
    // ReSharper restore StringLiteralTypo
    [InlineData(new[] { "pkg.zip", "Store:C:\\store" }, "Unknown argument 'Store:'.")]
    [InlineData(new[] { "pkg.zip", "other.zip" }, "Unexpected argument 'other.zip'.")]
    [InlineData(new[] { "https://example.org/MyExtension.zip" }, "download the package first")]
    public async Task Install_InvalidArguments_AreInvalidOptions(string[] arguments, string message)
    {
        using var extensions = new TestExtensions();
        var target = Path.Combine(extensions.BuildPath, "console", "extensions");

        var (exitCode, output) = await Install(target, arguments);

        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains(message, output);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Uninstall_WithoutName_IsInvalidOptions()
    {
        using var extensions = new TestExtensions();
        var (exitCode, output) = await Uninstall(extensions.ExtensionsPath, []);
        Assert.Equal((int)ProgramExitCode.InvalidOptions, exitCode);
        Assert.Contains("Missing extension name", output);
    }

    #endregion

    #region Install

    [Fact]
    public async Task Install_NewExtension_IsInstalledAndLoads()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.True(exitCode == 0, output);
        Assert.Contains("Extension        MyExtension", output);
        Assert.Contains("Version          1.0.0", output);
        Assert.Contains("Result           Installed", output);
        Assert.Contains("Next             Extensions", output);
        Assert.Empty(DotFolders(extensions.ExtensionsPath));

        var info = Assert.Single(new ExtensionLoader(TestExtensions.NewCommandManager()).Load(extensions.ExtensionsPath));
        Assert.Equal(ExtensionStatus.Loaded, info.Status);
        Assert.Equal(["MyCommand"], info.Commands);
    }

    [Fact]
    public async Task Install_MissingExtensionsFolder_IsCreated()
    {
        using var extensions = new TestExtensions();
        var target = Path.Combine(extensions.BuildPath, "console", "extensions");

        var (exitCode, output) = await Install(target, BuildPackage(extensions));

        Assert.True(exitCode == 0, output);
        Assert.True(File.Exists(Path.Combine(target, Name, ExtensionManifest.FileName)));
    }

    [Fact]
    public async Task Install_Mask_ResolvesSingleMatch()
    {
        using var extensions = new TestExtensions();
        BuildPackage(extensions);
        var mask = Path.Combine(extensions.BuildPath, $"{Name}.1.0.0.*.zip");

        var (exitCode, output) = await Install(extensions.ExtensionsPath, mask);

        Assert.True(exitCode == 0, output);
        Assert.Contains("Result           Installed", output);
    }

    [Fact]
    public async Task Install_Again_IsAlreadyInstalled()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions);
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, package)).ExitCode);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal(0, exitCode);
        Assert.Contains("Result           AlreadyInstalled", output);
    }

    [Fact]
    public async Task Install_OtherVersion_WithoutOverwrite_IsInvalidInputAndKeepsInstalled()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);
        var manifestFile = Path.Combine(extensions.ExtensionPath(Name), ExtensionManifest.FileName);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, BuildPackage(extensions, "2.0.0"));

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Extension MyExtension 1.0.0 is installed", output);
        Assert.Contains("Use /overwrite to replace it with version 2.0.0.", output);
        Assert.Equal("1.0.0", ExtensionManifest.Load(manifestFile).Version);
        Assert.Empty(DotFolders(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_OtherVersion_Overwrite_Replaces()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);
        var staleFile = Path.Combine(extensions.ExtensionPath(Name), "stale.txt");
        await File.WriteAllTextAsync(staleFile, "stale");

        var (exitCode, output) = await Install(extensions.ExtensionsPath, BuildPackage(extensions, "2.0.0"), "/overwrite");

        Assert.True(exitCode == 0, output);
        Assert.Contains("Version          2.0.0", output);
        Assert.Contains("Previous version 1.0.0", output);
        Assert.Contains("Result           Replaced", output);
        var manifest = ExtensionManifest.Load(Path.Combine(extensions.ExtensionPath(Name), ExtensionManifest.FileName));
        Assert.Equal("2.0.0", manifest.Version);
        Assert.Null(manifest.VerifyFiles(extensions.ExtensionPath(Name)));
        Assert.False(File.Exists(staleFile));
        Assert.Empty(DotFolders(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_ChangedInstalledFile_NeedsOverwrite()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions);
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, package)).ExitCode);
        await File.AppendAllTextAsync(Path.Combine(extensions.ExtensionPath(Name), $"{Name}.dll"), "x");

        var rejected = await Install(extensions.ExtensionsPath, package);
        Assert.Equal((int)ProgramExitCode.InvalidInput, rejected.ExitCode);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package, "/overwrite");
        Assert.True(exitCode == 0, output);
        Assert.Contains("Result           Replaced", output);
        var manifest = ExtensionManifest.Load(Path.Combine(extensions.ExtensionPath(Name), ExtensionManifest.FileName));
        Assert.Null(manifest.VerifyFiles(extensions.ExtensionPath(Name)));
    }

    [Fact]
    public async Task Install_DeletesRemovedFoldersOfEarlierRuns()
    {
        using var extensions = new TestExtensions();
        var backup = Directory.CreateDirectory(Path.Combine(extensions.ExtensionsPath, ".backup-0123")).FullName;
        var removal = Directory.CreateDirectory(Path.Combine(extensions.ExtensionsPath, ".remove-4567")).FullName;
        await File.WriteAllTextAsync(Path.Combine(backup, $"{Name}.dll"), "old");

        var dryRun = await Install(extensions.ExtensionsPath, BuildPackage(extensions), "/dryrun");
        Assert.Equal(0, dryRun.ExitCode);
        Assert.True(Directory.Exists(backup));

        var (exitCode, output) = await Install(extensions.ExtensionsPath, BuildPackage(extensions));
        Assert.True(exitCode == 0, output);
        Assert.False(Directory.Exists(backup));
        Assert.False(Directory.Exists(removal));
        Assert.Empty(DotFolders(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_DryRun_ChecksAndInstallsNothing()
    {
        using var extensions = new TestExtensions();
        var target = Path.Combine(extensions.BuildPath, "console", "extensions");

        var (exitCode, output) = await Install(target, BuildPackage(extensions), "/dryrun");

        Assert.True(exitCode == 0, output);
        Assert.Contains("Result           Installed (dry run, nothing installed)", output);
        Assert.DoesNotContain("Next", output);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Install_DryRun_OtherVersion_IsInvalidInput()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);

        var (exitCode, _) = await Install(extensions.ExtensionsPath, BuildPackage(extensions, "2.0.0"), "/dryrun");
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);

        var overwrite = await Install(extensions.ExtensionsPath, BuildPackage(extensions, "2.0.0"), "/dryrun", "/overwrite");
        Assert.Equal(0, overwrite.ExitCode);
        Assert.Contains("Replaced (dry run, nothing installed)", overwrite.Output);
        var manifest = ExtensionManifest.Load(Path.Combine(extensions.ExtensionPath(Name), ExtensionManifest.FileName));
        Assert.Equal("1.0.0", manifest.Version);
    }

    [Fact]
    public async Task Install_LoadedExtension_IsGenericErrorAndKeepsInstalled()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, [extensions.ExtensionPath(Name)],
            BuildPackage(extensions, "2.0.0"), "/overwrite");

        Assert.Equal((int)ProgramExitCode.GenericError, exitCode);
        Assert.Contains("is loaded by this console", output);
        var manifest = ExtensionManifest.Load(Path.Combine(extensions.ExtensionPath(Name), ExtensionManifest.FileName));
        Assert.Equal("1.0.0", manifest.Version);
    }

    [Fact]
    public async Task Install_ChangedPackageFile_IsInvalidInputAndInstallsNothing()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions,
            change: folder => File.AppendAllText(Path.Combine(folder, $"{Name}.dll"), "x"));

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Hash mismatch of file MyExtension.dll", output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_UndeclaredPackageFile_IsInvalidInput()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions,
            change: folder => File.WriteAllText(Path.Combine(folder, "Other.dll"), "x"));

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Undeclared file(s) Other.dll", output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_MissingManifest_IsInvalidInput()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions,
            change: folder => File.Delete(Path.Combine(folder, ExtensionManifest.FileName)));

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Missing manifest extension.json in the root of the extension package", output);
    }

    [Fact]
    public async Task Install_ManifestInSubfolder_IsInvalidInput()
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions);
        var nested = Path.Combine(extensions.BuildPath, "nested.zip");
        await using (var archive = await ZipFile.OpenAsync(nested, ZipArchiveMode.Create))
        {
            await using var source = await ZipFile.OpenReadAsync(package);
            foreach (var entry in source.Entries)
            {
                var copy = archive.CreateEntry($"{Name}/{entry.FullName}");
                await using var from = await entry.OpenAsync();
                await using var to = await copy.OpenAsync();
                await from.CopyToAsync(to);
            }
        }

        var (exitCode, output) = await Install(extensions.ExtensionsPath, nested);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Missing manifest extension.json in the root", output);
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("..\\evil.dll")]
    [InlineData("sub/../../evil.dll")]
    public async Task Install_EntryOutsideOfTheFolder_IsInvalidInput(string entryName)
    {
        using var extensions = new TestExtensions();
        var package = Path.Combine(extensions.BuildPath, "evil.zip");
        await using (var archive = await ZipFile.OpenAsync(package, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry(entryName);
            await using var stream = await entry.OpenAsync();
            await stream.WriteAsync(new byte[] { 1 });
        }

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is outside of the extension folder", output);
        Assert.False(File.Exists(Path.Combine(extensions.BuildPath, "..", "evil.dll")));
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Theory]
    [InlineData(".hidden")]
    [InlineData("a/b")]
    public async Task Install_NameIsNoFolderName_IsInvalidInput(string name)
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions, name: name);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("is not a folder name", output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Theory]
    [InlineData("1.99")]
    [InlineData("2.0")]
    public async Task Install_UnsupportedExtensionApi_IsInvalidInput(string requiresConsole)
    {
        using var extensions = new TestExtensions();
        var package = BuildPackage(extensions, requiresConsole: requiresConsole);

        var (exitCode, output) = await Install(extensions.ExtensionsPath, package);

        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains($"requires console extension API {requiresConsole}", output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Install_MissingAndInvalidPackage_AreInvalidInput()
    {
        using var extensions = new TestExtensions();
        var missing = await Install(extensions.ExtensionsPath, Path.Combine(extensions.BuildPath, "none.zip"));
        Assert.Equal((int)ProgramExitCode.InvalidInput, missing.ExitCode);
        Assert.Contains("not found", missing.Output);

        var broken = Path.Combine(extensions.BuildPath, "broken.zip");
        await File.WriteAllTextAsync(broken, "not a package");
        var invalid = await Install(extensions.ExtensionsPath, broken);
        Assert.Equal((int)ProgramExitCode.InvalidInput, invalid.ExitCode);
        Assert.Contains("Invalid extension package", invalid.Output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    #endregion

    #region Uninstall

    [Fact]
    public async Task Uninstall_RemovesTheExtension()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);

        // ReSharper disable once StringLiteralTypo
        var (exitCode, output) = await Uninstall(extensions.ExtensionsPath, [], "myextension");

        Assert.True(exitCode == 0, output);
        Assert.Contains("Removed          MyExtension 1.0.0", output);
        Assert.Empty(Directory.GetDirectories(extensions.ExtensionsPath));
    }

    [Fact]
    public async Task Uninstall_NotInstalled_IsInvalidInput()
    {
        using var extensions = new TestExtensions();
        var (exitCode, output) = await Uninstall(extensions.ExtensionsPath, [], Name);
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Extension MyExtension is not installed", output);
    }

    [Fact]
    public async Task Uninstall_LoadedExtension_IsGenericErrorAndKeepsInstalled()
    {
        using var extensions = new TestExtensions();
        Assert.Equal(0, (await Install(extensions.ExtensionsPath, BuildPackage(extensions))).ExitCode);

        var (exitCode, output) = await Uninstall(extensions.ExtensionsPath, [extensions.ExtensionPath(Name)], Name);

        Assert.Equal((int)ProgramExitCode.GenericError, exitCode);
        Assert.Contains("is loaded by this console", output);
        Assert.True(Directory.Exists(extensions.ExtensionPath(Name)));
    }

    #endregion

    #region Loader

    [Fact]
    public void Loader_IgnoresDotFolders()
    {
        using var extensions = new TestExtensions();
        extensions.AddExtension(Name, ["MyCommand"]);
        Directory.CreateDirectory(Path.Combine(extensions.ExtensionsPath, ".install-0123"));
        Directory.CreateDirectory(Path.Combine(extensions.ExtensionsPath, ".backup-4567"));

        var result = new ExtensionLoader(TestExtensions.NewCommandManager()).Load(extensions.ExtensionsPath);

        var info = Assert.Single(result);
        Assert.Equal(Name, info.Name);
        Assert.Equal(ExtensionStatus.Loaded, info.Status);
    }

    #endregion
}
