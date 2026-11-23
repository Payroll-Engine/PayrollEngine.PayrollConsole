using System;
using System.Threading.Tasks;
using PayrollEngine.Client.Command;

namespace PayrollEngine.PayrollConsole.Commands;

/// <summary>
/// Runs the command execution of the console and maps failures to an exit code
/// </summary>
public static class CommandRunner
{
    /// <summary>
    /// Execute the command and return the program exit code. A command exception (e.g. an unknown
    /// command or command file) or any other exception is reported and results in
    /// <see cref="ProgramExitCode.GenericError"/>.
    /// </summary>
    /// <param name="execute">The command execution, returning the command exit code</param>
    /// <param name="console">The console to display errors</param>
    /// <returns>The program exit code</returns>
    public static async Task<int> ExecuteAsync(Func<Task<int>> execute, ICommandConsole console)
    {
        try
        {
            return await execute();
        }
        catch (CommandException exception)
        {
            Log.Error(exception, $"Command error: {exception.GetBaseException().Message}");
            console.DisplayErrorLine($"Command error: {exception.GetBaseException().Message}");
            return (int)ProgramExitCode.GenericError;
        }
        catch (Exception exception)
        {
            Log.Critical(exception, exception.GetBaseException().Message);
            console.DisplayErrorLine(exception.GetBaseException().Message);
            return (int)ProgramExitCode.GenericError;
        }
    }
}
