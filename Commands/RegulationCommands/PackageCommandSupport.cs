using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PayrollEngine.Lex.Packaging;

namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Shared parts of the package installation commands
/// </summary>
internal static class PackageCommandSupport
{
    /// <summary>
    /// Create the temporary folder of a download. On Linux and macOS only the current user can enter it (mode 700),
    /// so no other user can replace the package between download and installation.
    /// </summary>
    internal static string CreateDownloadFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pecmd-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return folder;
    }

    /// <summary>
    /// The text of the result line and the warnings that remain to be shown. A dry run names the expected outcome.
    /// For <see cref="PackageInstallOutcome.Repaired"/> the first warning is the first difference of the installed
    /// files; it becomes part of the result line.
    /// </summary>
    internal static string ResultText(PackageInstallOutcome outcome, PackageInstallOutcome? expected,
        IReadOnlyList<string> warnings, out IReadOnlyList<string> otherWarnings)
    {
        var dryRun = outcome == PackageInstallOutcome.DryRun;
        var effective = dryRun && expected != null ? expected.Value : outcome;
        var text = effective.ToString();
        otherWarnings = warnings;
        if (effective == PackageInstallOutcome.Repaired && warnings.Count > 0)
        {
            text += $" ({warnings[0]})";
            otherWarnings = warnings.Skip(1).ToList();
        }
        return dryRun ? $"{text} (dry run, nothing installed)" : text;
    }
}
