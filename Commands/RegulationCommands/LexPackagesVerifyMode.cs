namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Check depth of the LexPackages command
/// </summary>
public enum LexPackagesVerifyMode
{
    /// <summary>
    /// Read manifests and installation records, check the content hash only (default)
    /// </summary>
    Quick,

    /// <summary>
    /// Check every installed file, including evidence documents
    /// </summary>
    Verify
}
