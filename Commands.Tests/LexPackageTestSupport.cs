using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PayrollEngine.Client.Command;
using PayrollEngine.Lex;
using Xunit;

namespace PayrollEngine.PayrollConsole.Commands.Tests;

/// <summary>
/// Console that records the output
/// </summary>
internal sealed class TestConsole : ICommandConsole
{
    private readonly StringBuilder text = new();

    public DisplayLevel DisplayLevel { get; set; } = DisplayLevel.Full;
    public ErrorMode ErrorMode { get; set; }
    public WaitMode WaitMode { get; set; }

    /// <summary>All output lines</summary>
    internal string Text => text.ToString();

    public void DisplaySuccessLine(string value) => text.AppendLine(value);
    public void DisplayTitleLine(string value) => text.AppendLine(value);
    public void DisplayInfo(string value) => text.Append(value);
    public void DisplayInfoLine(string value) => text.AppendLine(value);
    public void DisplayErrorLine(string value = null) => text.AppendLine(value);
    public void DisplayText(string value) => text.Append(value);
    public void DisplayNewLine() => text.AppendLine();
    public void DisplayTextLine(string value) => text.AppendLine(value);
    public void WriteErrorLine(string value) => text.AppendLine(value);
}

/// <summary>
/// Message handler that answers from a function and records the requests (the headers are copied: the request is disposed)
/// </summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    internal List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri);
        copy.Headers.Authorization = request.Headers.Authorization;
        Requests.Add(copy);
        return Task.FromResult(respond(request));
    }
}

/// <summary>
/// Runs a command with a recording console
/// </summary>
internal static class CommandHarness
{
    /// <summary>Parse the arguments, execute the command and return exit code and output</summary>
    internal static async Task<(int ExitCode, string Output)> Run(CommandBase command, string name, params string[] arguments)
    {
        var console = new TestConsole();
        var context = new CommandContext(new CommandManager(console), console);
        var parser = new CommandLineParser(["pecmd", name, .. arguments]);
        var exitCode = await command.ExecuteAsync(context, command.GetParameters(parser));
        return (exitCode, console.Text);
    }
}

/// <summary>
/// Temporary repository layout of invented data: a base regulation folder with the declaration lex-package.json
/// and data satellites (Data.Tax.2026, optional Data.Tax.2025) with a Regulation folder, lex.json, an evidence
/// document and a snapshot. The package store is a folder below the same temporary root, never the user profile.
/// </summary>
internal sealed class LexPackageRepo : IDisposable
{
    internal const string PackageId = "Example.Regulation.XX.Lex";
    internal const string EvidenceFileName = "guide.pdf";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "pecmd-lexpkg-test-" + Guid.NewGuid().ToString("N"));
    internal string BaseDirectory => Path.Combine(Root, "Example.Regulation.XX");
    internal string DeclarationPath => Path.Combine(BaseDirectory, "lex-package.json");
    internal string StoreRoot => Path.Combine(Root, "store");
    internal string OutputDirectory => Path.Combine(Root, "out");

    internal string LexDirectory(string satellite) => Path.Combine(Root, satellite, ".lex");

    private LexPackageRepo()
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(Path.Combine(BaseDirectory, "regulation-package.json"),
            "{ \"packageId\": \"Example.Regulation.XX\", \"regulationName\": \"XX.Regulation\" }");
        File.WriteAllText(Path.Combine(BaseDirectory, "LICENSE.txt"), "MIT License\n");
    }

    /// <summary>A repository with the satellites and a declaration of the given version</summary>
    internal static async Task<LexPackageRepo> Create(string version = "2026.1", string rate = "7.5",
        params string[] satellites)
    {
        satellites = satellites.Length == 0 ? ["Data.Tax.2026"] : satellites;
        var repo = new LexPackageRepo();
        foreach (var satellite in satellites)
        {
            await repo.AddSatellite(satellite, rate);
        }
        repo.WriteDeclaration(version, satellites);
        return repo;
    }

    private async Task AddSatellite(string satellite, string rate)
    {
        var directory = Path.Combine(Root, satellite);
        // the year at the end of the satellite name is the cycle: Data.Tax.2025 is valid from 2025-01-01
        var validFrom = satellite.Length > 4 && int.TryParse(satellite[^4..], out var year) ? $"{year}-01-01" : "2026-01-01";
        Directory.CreateDirectory(Path.Combine(directory, "Regulation"));
        Directory.CreateDirectory(LexDirectory(satellite));
        await File.WriteAllTextAsync(Path.Combine(directory, "regulation-package.json"),
            $"{{ \"packageId\": \"Example.{satellite}\", \"regulationName\": \"{satellite}\" }}");
        await File.WriteAllTextAsync(Path.Combine(directory, "Regulation", "Tax.json"),
            "{ \"tenants\": [ { \"regulations\": [ { \"name\": \"" + satellite + "\", \"namespace\": \"XX\", " +
            "\"validFrom\": \"" + validFrom + "T00:00:00Z\", \"lookups\": [ { \"name\": \"TaxRates\", \"values\": [ " +
            "{ \"key\": \"A\", \"value\": \"" + rate + "\" } ] } ] } ] } ] }");
        File.WriteAllBytes(Path.Combine(LexDirectory(satellite), EvidenceFileName), [1, 2, 3, 4]);
        var manifest = new Manifest
        {
            Authority = "XX",
            Regulation = "Data.Tax",
            ValidFrom = validFrom,
            Provider = "Example Tax Authority",
            Sources = [new Source { Url = "https://example.org/tax-guide", Description = "Tax guide" }],
            Values =
            [
                new Entry
                {
                    Key = "TaxRates.A", Content = rate, SourceUrls = ["https://example.org/tax-guide"],
                    SourceLocation = "p. 1", LegalReference = "Tax Act s. 1",
                    Verification = new Verification { Mode = "auto", VerifiedOn = "2026-01-10", Method = "Test 1.0" }
                }
            ],
            Files = [new EvidenceFile { FileName = EvidenceFileName }]
        };
        var lexPath = Path.Combine(LexDirectory(satellite), "lex.json");
        await File.WriteAllTextAsync(lexPath, JsonSerializer.Serialize(manifest, WriteOptions));
        var result = await SnapshotOperation.RunAsync(lexPath);
        Assert.Equal(SnapshotStatus.Created, result.Status);
    }

    internal void WriteDeclaration(string version, params string[] satellites) =>
        File.WriteAllText(DeclarationPath,
            "{ \"schema\": 1, \"packageId\": \"" + PackageId + "\", \"version\": \"" + version + "\", " +
            "\"satellites\": [ " + string.Join(", ", satellites.Select(x => "\"" + x + "\"")) + " ], " +
            "\"license\": \"LICENSE.txt\" }");

    /// <summary>Pack with the console command and return the package file; fails the test when rejected</summary>
    internal async Task<string> Pack(string output = null, params string[] extra)
    {
        output ??= OutputDirectory;
        var (exitCode, text) = await CommandHarness.Run(new RegulationCommands.LexPackCommand(), "LexPack",
            [DeclarationPath, "Output:" + output, .. extra]);
        Assert.True(exitCode == 0, text);
        return Path.Combine(output, PackageId + "." + ReadVersion() + ".lexpkg");
    }

    private string ReadVersion() =>
        JsonDocument.Parse(File.ReadAllText(DeclarationPath)).RootElement.GetProperty("version").GetString();

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }
}
