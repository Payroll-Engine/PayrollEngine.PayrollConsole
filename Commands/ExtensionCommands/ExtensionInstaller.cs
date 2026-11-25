using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Installs and removes extensions in the extensions folder of a console.
/// An extension package is a zip file with the content of the extension folder, extension.json in the root.
/// The package is extracted into a staging folder and checked completely (manifest, console extension API,
/// file hashes) before it replaces an installed extension; a failed replacement restores the previous folder.
/// Staging, backup and removal folders start with a dot and are ignored by the <see cref="ExtensionLoader"/>.
/// A folder is replaced by moving it: a console that runs keeps the assemblies it has loaded, its next start loads the
/// installed version.
/// </summary>
/// <param name="extensionsPath">Extensions folder of the console</param>
/// <param name="loadedPaths">Extension folders loaded by the running console</param>
internal sealed class ExtensionInstaller(string extensionsPath, IEnumerable<string> loadedPaths = null)
{
    /// <summary>
    /// Highest total size of the extracted package
    /// </summary>
    internal const long MaxPackageBytes = 512L * 1024 * 1024;

    /// <summary>
    /// Highest number of package entries
    /// </summary>
    internal const int MaxPackageEntries = 10000;

    private string ExtensionsPath { get; } = Path.GetFullPath(extensionsPath ??
                                                              throw new ArgumentNullException(nameof(extensionsPath)));

    private HashSet<string> LoadedPaths { get; } = new((loadedPaths ?? []).Select(Path.GetFullPath),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Install an extension package
    /// </summary>
    /// <param name="packageFile">Package file</param>
    /// <param name="mode">Install mode</param>
    /// <param name="dryRun">Check the package only, install nothing</param>
    internal ExtensionInstallResult Install(string packageFile, ExtensionInstallMode mode, bool dryRun)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageFile);
        if (!dryRun)
        {
            DeleteRemovedFolders();
        }

        // a dry run writes nothing into the console folder; an installation stages on the volume of the target
        var stagingRoot = dryRun ? Path.GetTempPath() : ExtensionsPath;
        Directory.CreateDirectory(stagingRoot);
        var staging = Path.Combine(stagingRoot, $".install-{Guid.NewGuid():N}");
        try
        {
            Extract(packageFile, staging);
            var manifest = CheckPackage(staging);

            var existingPath = FindExtension(manifest.Name);
            var previous = existingPath == null ? null : TryLoadManifest(existingPath);
            ExtensionInstallOutcome outcome;
            if (existingPath == null)
            {
                outcome = ExtensionInstallOutcome.Installed;
            }
            else if (IsSame(previous, manifest, existingPath))
            {
                outcome = ExtensionInstallOutcome.AlreadyInstalled;
            }
            else if (mode != ExtensionInstallMode.Overwrite)
            {
                throw new ExtensionInstallException(
                    $"Extension {Path.GetFileName(existingPath)} {previous?.Version ?? "(unknown version)"} is installed " +
                    $"in {existingPath}. Use /overwrite to replace it with version {manifest.Version}.");
            }
            else
            {
                outcome = ExtensionInstallOutcome.Replaced;
            }

            var targetPath = Path.Combine(ExtensionsPath, manifest.Name);
            if (outcome != ExtensionInstallOutcome.AlreadyInstalled)
            {
                if (existingPath != null)
                {
                    EnsureNotLoaded(existingPath);
                }
                if (!dryRun)
                {
                    Replace(staging, existingPath, targetPath);
                }
            }

            return new()
            {
                Manifest = manifest,
                Directory = outcome == ExtensionInstallOutcome.AlreadyInstalled ? existingPath : targetPath,
                PreviousVersion = previous?.Version,
                Outcome = outcome,
                DryRun = dryRun
            };
        }
        finally
        {
            DeleteFolder(staging);
        }
    }

    /// <summary>
    /// Remove an installed extension
    /// </summary>
    /// <param name="name">Extension name</param>
    /// <param name="version">Version of the removed extension, null when unknown</param>
    /// <returns>The removed extension folder</returns>
    internal string Uninstall(string name, out string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        DeleteRemovedFolders();
        var existingPath = FindExtension(name) ??
                           throw new ExtensionInstallException($"Extension {name} is not installed in {ExtensionsPath}.");
        EnsureNotLoaded(existingPath);
        version = TryLoadManifest(existingPath)?.Version;

        // move first: the extension disappears at once, a file in use stops the removal before anything is deleted
        var removal = Path.Combine(ExtensionsPath, $".remove-{Guid.NewGuid():N}");
        MoveFolder(existingPath, removal);
        DeleteFolder(removal);
        return existingPath;
    }

    private static void Extract(string packageFile, string staging)
    {
        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(packageFile);
        }
        catch (InvalidDataException exception)
        {
            throw new ExtensionInstallException($"Invalid extension package {packageFile}: {exception.Message}");
        }

        using (archive)
        {
            if (archive.Entries.Count > MaxPackageEntries)
            {
                throw new ExtensionInstallException(
                    $"Extension package with {archive.Entries.Count} entries exceeds the limit of {MaxPackageEntries}.");
            }

            Directory.CreateDirectory(staging);
            long totalBytes = 0;
            foreach (var entry in archive.Entries)
            {
                var entryName = entry.FullName.Replace('\\', '/');
                if (entryName.EndsWith('/'))
                {
                    // folder entry
                    continue;
                }
                totalBytes += entry.Length;
                if (totalBytes > MaxPackageBytes)
                {
                    throw new ExtensionInstallException(
                        $"Extension package exceeds the size limit of {MaxPackageBytes / (1024 * 1024)} MB.");
                }
                var target = ExtensionManifest.GetFullPath(staging, entryName) ??
                             throw new ExtensionInstallException(
                                 $"Package entry {entry.FullName} is outside of the extension folder.");
                if (File.Exists(target))
                {
                    throw new ExtensionInstallException($"Duplicate package entry {entry.FullName}.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                try
                {
                    entry.ExtractToFile(target);
                }
                catch (InvalidDataException exception)
                {
                    throw new ExtensionInstallException($"Invalid package entry {entry.FullName}: {exception.Message}");
                }
            }
        }
    }

    private static ExtensionManifest CheckPackage(string staging)
    {
        var manifestFile = Path.Combine(staging, ExtensionManifest.FileName);
        if (!File.Exists(manifestFile))
        {
            throw new ExtensionInstallException(
                $"Missing manifest {ExtensionManifest.FileName} in the root of the extension package.");
        }

        ExtensionManifest manifest;
        try
        {
            manifest = ExtensionManifest.Load(manifestFile);
        }
        catch (Exception exception) when (exception is JsonException or PayrollException)
        {
            throw new ExtensionInstallException($"Invalid manifest: {exception.Message}");
        }

        var error = manifest.Validate(staging);
        if (error != null)
        {
            throw new ExtensionInstallException($"Invalid manifest: {error}");
        }
        if (!IsFolderName(manifest.Name))
        {
            throw new ExtensionInstallException($"Invalid manifest: extension name {manifest.Name} is not a folder name.");
        }
        if (!CommandManager.IsExtensionApiSupported(manifest.GetRequiredConsoleVersion()))
        {
            throw new ExtensionInstallException(
                $"Extension {manifest.Name} {manifest.Version} requires console extension API {manifest.RequiresConsole}, " +
                $"the console provides {ExtensionManifest.ConsoleApiVersion}.");
        }
        error = manifest.VerifyFiles(staging);
        if (error != null)
        {
            throw new ExtensionInstallException($"Invalid extension package: {error}");
        }
        return manifest;
    }

    private static bool IsFolderName(string name) =>
        !name.StartsWith('.') &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        name.IndexOfAny(['/', '\\', ':']) < 0;

    /// <summary>
    /// The same version with the same files is installed and intact
    /// </summary>
    private static bool IsSame(ExtensionManifest installed, ExtensionManifest package, string installedPath)
    {
        if (installed == null ||
            !string.Equals(installed.Version, package.Version, StringComparison.Ordinal) ||
            !string.Equals(installed.Name, package.Name, StringComparison.Ordinal) ||
            !installed.Assemblies.SequenceEqual(package.Assemblies, StringComparer.Ordinal) ||
            installed.VerifyFiles(installedPath) != null)
        {
            return false;
        }
        return FileSet(installed).SetEquals(FileSet(package));
    }

    private static HashSet<string> FileSet(ExtensionManifest manifest) =>
        manifest.Files.Select(x => $"{x.Path.Replace('\\', '/')}|{x.Sha256.ToLowerInvariant()}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private string FindExtension(string name) =>
        Directory.Exists(ExtensionsPath)
            ? Directory.GetDirectories(ExtensionsPath)
                .FirstOrDefault(x => string.Equals(Path.GetFileName(x), name, StringComparison.OrdinalIgnoreCase))
            : null;

    private static ExtensionManifest TryLoadManifest(string extensionPath)
    {
        var manifestFile = Path.Combine(extensionPath, ExtensionManifest.FileName);
        if (!File.Exists(manifestFile))
        {
            return null;
        }
        try
        {
            return ExtensionManifest.Load(manifestFile);
        }
        catch (Exception exception) when (exception is JsonException or PayrollException or IOException)
        {
            return null;
        }
    }

    private void EnsureNotLoaded(string extensionPath)
    {
        if (LoadedPaths.Contains(Path.GetFullPath(extensionPath)))
        {
            throw new ExtensionInstallException(
                $"Extension {Path.GetFileName(extensionPath)} is loaded by this console. " +
                "Run the command on its own, not within a command file.", ProgramExitCode.GenericError);
        }
    }

    private void Replace(string staging, string existingPath, string targetPath)
    {
        string backup = null;
        if (existingPath != null)
        {
            backup = Path.Combine(ExtensionsPath, $".backup-{Guid.NewGuid():N}");
            MoveFolder(existingPath, backup);
        }
        try
        {
            Directory.Move(staging, targetPath);
        }
        catch
        {
            if (backup != null)
            {
                Directory.Move(backup, existingPath);
            }
            throw;
        }
        DeleteFolder(backup);
    }

    private static void MoveFolder(string source, string target)
    {
        try
        {
            Directory.Move(source, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ExtensionInstallException(
                $"Extension folder {source} is in use, close the programs that hold its files open: {exception.Message}",
                ProgramExitCode.GenericError);
        }
    }

    /// <summary>
    /// Delete replaced and removed extensions of earlier runs. A console that still runs keeps
    /// the assemblies of such a folder open; the folder stays until a later run.
    /// </summary>
    private void DeleteRemovedFolders()
    {
        if (!Directory.Exists(ExtensionsPath))
        {
            return;
        }
        foreach (var folder in Directory.GetDirectories(ExtensionsPath, ".backup-*")
                     .Concat(Directory.GetDirectories(ExtensionsPath, ".remove-*")))
        {
            DeleteFolder(folder);
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (folder == null || !Directory.Exists(folder))
        {
            return;
        }
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort: a remaining dot folder is ignored by the extension loader
        }
    }
}
