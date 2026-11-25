namespace PayrollEngine.PayrollConsole.Commands.ExtensionCommands;

/// <summary>
/// Extension installation failure with the program exit code of the command
/// </summary>
/// <param name="message">Failure message</param>
/// <param name="exitCode">Program exit code</param>
internal sealed class ExtensionInstallException(string message, ProgramExitCode exitCode = ProgramExitCode.InvalidInput) :
    PayrollException(message)
{
    /// <summary>
    /// Program exit code
    /// </summary>
    internal ProgramExitCode ExitCode { get; } = exitCode;
}
