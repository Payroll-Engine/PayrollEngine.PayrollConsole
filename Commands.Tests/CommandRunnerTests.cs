using PayrollEngine.Client.Command;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

public class CommandRunnerTests
{
    [Fact]
    public async Task UnknownCommand_ReturnsGenericError()
    {
        // the unknown command is reported as command exception by the command manager
        var exitCode = await CommandRunner.ExecuteAsync(
            () => throw new CommandException("Unknown command or command file NoSuchCommand"),
            new CommandConsole());

        Assert.NotEqual(0, exitCode);
        Assert.Equal((int)ProgramExitCode.GenericError, exitCode);
    }

    [Fact]
    public async Task UnexpectedException_ReturnsGenericError()
    {
        var exitCode = await CommandRunner.ExecuteAsync(
            () => throw new InvalidOperationException("failure"),
            new CommandConsole());

        Assert.Equal((int)ProgramExitCode.GenericError, exitCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData((int)ProgramExitCode.FailedTest)]
    public async Task CommandResult_IsPassedThrough(int commandExitCode)
    {
        var exitCode = await CommandRunner.ExecuteAsync(
            () => Task.FromResult(commandExitCode),
            new CommandConsole());

        Assert.Equal(commandExitCode, exitCode);
    }
}
