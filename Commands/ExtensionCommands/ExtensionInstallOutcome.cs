namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Outcome of an extension installation
/// </summary>
public enum ExtensionInstallOutcome
{
    /// <summary>
    /// The extension was not installed before
    /// </summary>
    Installed,

    /// <summary>
    /// An installed extension was replaced
    /// </summary>
    Replaced,

    /// <summary>
    /// The same version with the same files is installed, nothing changed
    /// </summary>
    AlreadyInstalled
}
