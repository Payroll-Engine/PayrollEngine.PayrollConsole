namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Result of an extension installation
/// </summary>
internal sealed class ExtensionInstallResult
{
    /// <summary>
    /// Manifest of the package
    /// </summary>
    internal ExtensionManifest Manifest { get; init; }

    /// <summary>
    /// Extension folder
    /// </summary>
    internal string Directory { get; init; }

    /// <summary>
    /// Version of the replaced extension, null without a previous installation
    /// </summary>
    internal string PreviousVersion { get; init; }

    /// <summary>
    /// Installation outcome
    /// </summary>
    internal ExtensionInstallOutcome Outcome { get; init; }

    /// <summary>
    /// Checked only, nothing installed
    /// </summary>
    internal bool DryRun { get; init; }
}
