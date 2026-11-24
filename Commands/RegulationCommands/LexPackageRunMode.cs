namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Run mode of the lex package commands that write (LexPack, LexInstall)
/// </summary>
public enum LexPackageRunMode
{
    /// <summary>
    /// Normal execution (default)
    /// </summary>
    Execute,

    /// <summary>
    /// Run all checks, write nothing
    /// </summary>
    DryRun
}
