namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Extension install mode
/// </summary>
public enum ExtensionInstallMode
{
    /// <summary>
    /// Fail if another version or other content of the extension is installed (default)
    /// </summary>
    New,

    /// <summary>
    /// Replace an installed extension
    /// </summary>
    Overwrite
}
