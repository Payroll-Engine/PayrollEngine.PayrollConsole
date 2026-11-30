using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Configuration;
using PayrollEngine.PayrollConsole.Commands.RegulationCommands;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// Default location of the console log. The tests of one class run one after the other:
/// <see cref="ConsoleLog.CurrentFile"/> is static.
/// </summary>
public class ConsoleLogTests : IDisposable
{
    private const string FileKey = "Serilog:WriteTo:0:Args:configure:0:Args:path";

    private readonly string root = Path.Combine(Path.GetTempPath(), "pecmd-log-test-" + Guid.NewGuid().ToString("N"));

    public ConsoleLogTests() =>
        Directory.CreateDirectory(root);

    public void Dispose()
    {
        ConsoleLog.CurrentFile = null;
        Directory.Delete(root, true);
    }

    private static IConfiguration Configure(string json) =>
        new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

    /// <summary>Like the shipped appsettings.json: an async file sink and a console sink; the file sink gets a path on demand</summary>
    private static string Sinks(string path = null) =>
        "{ \"Serilog\": { \"WriteTo\": [ " +
        "{ \"Name\": \"Async\", \"Args\": { \"configure\": [ { \"Name\": \"File\", \"Args\": { " +
        (path != null ? "\"path\": \"" + path + "\", " : string.Empty) +
        "\"rollingInterval\": \"Day\" } } ] } }, " +
        "{ \"Name\": \"Console\", \"Args\": { \"outputTemplate\": \"{Message}\" } } ] } }";

    [Fact]
    public void DefaultPath_IsInTheUserFolder()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "PayrollEngine", "Console", "logs", "log-.log");
        Assert.Equal(expected, ConsoleLog.DefaultPath());
    }

    [Fact]
    public void FileSinkWithoutPath_GetsTheDefaultPath()
    {
        var defaultPath = Path.Combine(root, "default", "logs", "log-.log");
        var result = ConsoleLog.WithDefaultPath(Configure(Sinks()), new StringWriter(), defaultPath);

        Assert.Equal(defaultPath, result[FileKey]);
        Assert.True(Directory.Exists(Path.GetDirectoryName(defaultPath)));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(defaultPath)!, "log-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log"),
            ConsoleLog.CurrentFile);
        // the other settings stay
        Assert.Equal("Day", result["Serilog:WriteTo:0:Args:configure:0:Args:rollingInterval"]);
        Assert.Equal("Console", result["Serilog:WriteTo:1:Name"]);
    }

    [Fact]
    public void ConfiguredPath_StillApplies()
    {
        var defaultPath = Path.Combine(root, "default", "log-.log");
        var result = ConsoleLog.WithDefaultPath(Configure(Sinks("logs/custom-.log")), new StringWriter(), defaultPath);

        Assert.Equal("logs/custom-.log", result[FileKey]);
        Assert.False(Directory.Exists(Path.GetDirectoryName(defaultPath)));
        // a relative path is relative to the working directory, as before
        Assert.Equal(Path.GetFullPath(Path.Combine("logs", "custom-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log")),
            ConsoleLog.CurrentFile);
    }

    [Fact]
    public void FolderThatCannotBeCreated_WarnsAndDropsTheFileSink()
    {
        var blocker = Path.Combine(root, "blocker");
        File.WriteAllText(blocker, "a file where a folder is needed");
        var warnings = new StringWriter();

        var result = ConsoleLog.WithDefaultPath(Configure(Sinks()), warnings, Path.Combine(blocker, "logs", "log-.log"));

        Assert.Contains("Warning", warnings.ToString());
        Assert.Contains("without log file", warnings.ToString());
        Assert.Null(ConsoleLog.CurrentFile);
        // the console sink moves up to the first position
        Assert.Equal("Console", result["Serilog:WriteTo:0:Name"]);
        Assert.Null(result["Serilog:WriteTo:1:Name"]);
        Assert.Null(result[FileKey]);
    }

    [Fact]
    public void ConfigurationWithoutFileSink_IsKept()
    {
        var json = "{ \"Serilog\": { \"WriteTo\": [ { \"Name\": \"Console\" } ] } }";
        var result = ConsoleLog.WithDefaultPath(Configure(json), new StringWriter(), Path.Combine(root, "x", "log-.log"));
        Assert.Equal("Console", result["Serilog:WriteTo:0:Name"]);
        Assert.Null(ConsoleLog.CurrentFile);
        Assert.False(Directory.Exists(Path.Combine(root, "x")));
    }

    [Theory]
    [InlineData("Day", "log-20261124.log")]
    [InlineData(null, "log-20261124.log")]
    [InlineData("Month", "log-202611.log")]
    [InlineData("Hour", "log-2026112409.log")]
    [InlineData("Infinite", "log-.log")]
    public void LogFile_InsertsTheRollingDate(string interval, string expected)
    {
        var file = ConsoleLog.LogFile(Path.Combine(root, "log-.log"), interval, new DateTime(2026, 11, 24, 9, 30, 0));
        Assert.Equal(Path.Combine(root, expected), file);
    }

    [Fact]
    public void LogFile_ResolvesEnvironmentVariables()
    {
        const string variable = "PE_CONSOLE_LOG_TEST_FOLDER";
        Environment.SetEnvironmentVariable(variable, root);
        try
        {
            var file = ConsoleLog.LogFile("%" + variable + "%" + Path.DirectorySeparatorChar + "log-.log", "Day",
                new DateTime(2026, 11, 24, 9, 30, 0));
            Assert.Equal(Path.Combine(root, "log-20261124.log"), file);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public void LogFile_KeepsAnUnknownVariableAsWritten()
    {
        var file = ConsoleLog.LogFile("%PE_CONSOLE_LOG_UNKNOWN%" + Path.DirectorySeparatorChar + "log-.log", "Day",
            new DateTime(2026, 11, 24, 9, 30, 0));
        Assert.Contains("%PE_CONSOLE_LOG_UNKNOWN%", file);
        Assert.EndsWith("log-20261124.log", file);
    }

    [Fact]
    public void ShippedAppSettings_HaveNoLogPath()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile(AppSettingsPath(), optional: false).Build();
        var keys = configuration.AsEnumerable().Select(x => x.Key).ToList();
        Assert.Contains("Serilog:WriteTo:0:Args:configure:0:Args:rollingInterval", keys);
        Assert.DoesNotContain(keys, x => x.EndsWith(":path", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(keys, x => x.EndsWith(":pathWindows", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShippedAppSettings_GetTheDefaultPath()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile(AppSettingsPath(), optional: false).Build();
        var defaultPath = Path.Combine(root, "logs", "log-.log");
        var result = ConsoleLog.WithDefaultPath(configuration, new StringWriter(), defaultPath);
        Assert.Equal(defaultPath, result[FileKey]);
    }

    [Fact]
    public async Task InstallFailure_NamesTheLogFile()
    {
        ConsoleLog.CurrentFile = Path.Combine(root, "log-20261124.log");
        var (exitCode, output) = await CommandHarness.Run(new LexInstallCommand(), "LexInstall",
            Path.Combine(root, "none.lexpkg"), "Store:" + Path.Combine(root, "store"));
        Assert.Equal((int)ProgramExitCode.InvalidInput, exitCode);
        Assert.Contains("Log file         " + ConsoleLog.CurrentFile, output);
    }

    [Fact]
    public async Task InstallFailure_WithoutFileLog_NamesNoLogFile()
    {
        ConsoleLog.CurrentFile = null;
        var (_, output) = await CommandHarness.Run(new LexInstallCommand(), "LexInstall",
            Path.Combine(root, "none.lexpkg"), "Store:" + Path.Combine(root, "store"));
        Assert.DoesNotContain("Log file", output);
    }

    private static string AppSettingsPath([CallerFilePath] string testFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile)!, "..", "PayrollConsole", "appsettings.json"));
}
