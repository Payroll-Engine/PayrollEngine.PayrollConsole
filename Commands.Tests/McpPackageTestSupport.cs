using System.IO.Compression;
using PayrollEngine.Lex.Packaging;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// Temporary build folder and package file of an invented server package (Example.Server) with two profiles.
/// The package is created with the library (<see cref="ServerPackageManifest.Create"/>) and a ZIP writer; the
/// package store is a folder below the same temporary root, never the user profile.
/// </summary>
internal sealed class ServerPackageRepo : IDisposable
{
    internal const string DefaultPackageId = "Example.Server";
    internal const string EntryPoint = "server/Example.Server.exe";
    internal const string ManifestEntry = "mcp-package.json";

    internal string PackageId { get; }
    internal string Version { get; }
    internal string Platform { get; }
    internal string PlatformLine { get; }
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "pecmd-mcppkg-test-" + Guid.NewGuid().ToString("N"));
    internal string BuildDirectory => Path.Combine(Root, "build");
    internal string StoreRoot => Path.Combine(Root, "store");
    internal string OutputDirectory => Path.Combine(Root, "out");

    private ServerPackageRepo(string packageId, string version, string platform, string platformLine, string about)
    {
        PackageId = packageId;
        Version = version;
        Platform = platform;
        PlatformLine = platformLine;

        Directory.CreateDirectory(Path.Combine(BuildDirectory, "server"));
        Directory.CreateDirectory(Path.Combine(BuildDirectory, "config"));
        Directory.CreateDirectory(Path.Combine(BuildDirectory, "context"));
        File.WriteAllText(Path.Combine(BuildDirectory, "server", "Example.Server.exe"), "invented program");
        File.WriteAllText(Path.Combine(BuildDirectory, "context", "about.md"), about);
        File.WriteAllText(Path.Combine(BuildDirectory, "LICENSE.txt"), "MIT License\n");
        File.WriteAllText(Path.Combine(BuildDirectory, "config", "read-only.json"),
            "{ \"schema\": 1, \"name\": \"read-only\", \"description\": \"Read access\", \"serverName\": \"example-server\", " +
            "\"env\": { \"Example__Permissions\": \"Read\", \"Example__Store\": \"${packageStore}\", " +
            "\"Example__Home\": \"${installDirectory}\" }, \"secrets\": [ \"ExampleApiKey\" ] }");
        File.WriteAllText(Path.Combine(BuildDirectory, "config", "extended.json"),
            "{ \"schema\": 1, \"name\": \"extended\", \"description\": \"Extended access\", \"serverName\": \"example-server-ext\", " +
            "\"env\": { \"Example__Permissions\": \"Write\" } }");
    }

    /// <summary>
    /// A package for this machine (the platform line of the console) unless given
    /// </summary>
    internal static ServerPackageRepo Create(string packageId = DefaultPackageId, string version = "1.3.1",
        string platform = null, string platformLine = null, string about = "# About\n") =>
        new(packageId, version, platform ?? CurrentPlatform(), platformLine ?? PackageStoreLocation.ConsolePlatformLine() ?? "1.3", about);

    /// <summary>The runtime identifier of this machine</summary>
    internal static string CurrentPlatform() => ServerPackageManifest.CurrentPlatform() ?? "win-x64";

    /// <summary>A runtime identifier that is not the one of this machine</summary>
    internal static string OtherPlatform() =>
        new[] { "win-x64", "linux-x64", "osx-arm64" }.First(x => x != CurrentPlatform());

    internal string PackageFileName => $"{PackageId}.{Version}.{Platform}.mcppkg";

    /// <summary>The manifest of the build folder</summary>
    internal ServerPackageManifest Manifest() =>
        ServerPackageManifest.Create(BuildDirectory, PackageId, Version, Platform, PlatformLine, EntryPoint,
        [
            new ServerPackageProfile { Name = "read-only", File = "config/read-only.json", Description = "Read access" },
            new ServerPackageProfile { Name = "extended", File = "config/extended.json", Description = "Extended access" }
        ],
        new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));

    /// <summary>
    /// Write the package file; <paramref name="replace"/> swaps the content of entries after the manifest was
    /// created (the manifest then no longer matches)
    /// </summary>
    internal string Pack(string output = null, IDictionary<string, byte[]> replace = null)
    {
        output ??= OutputDirectory;
        Directory.CreateDirectory(output);
        var manifest = Manifest();
        var path = Path.Combine(output, PackageFileName);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        Add(archive, ManifestEntry, manifest.ToBytes());
        foreach (var file in manifest.Files)
        {
            var bytes = replace != null && replace.TryGetValue(file.Path, out var changed)
                ? changed
                : File.ReadAllBytes(Path.Combine(BuildDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            Add(archive, file.Path, bytes);
        }
        return path;
    }

    private static void Add(ZipArchive archive, string name, byte[] bytes)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var target = entry.Open();
        target.Write(bytes);
    }

    /// <summary>The version folder in the store</summary>
    internal string InstallDirectory => Path.Combine(StoreRoot, "mcp", PackageId, Version);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }
}
