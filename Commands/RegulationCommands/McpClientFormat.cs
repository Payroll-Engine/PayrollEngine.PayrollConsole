namespace PayrollEngine.PayrollConsole.Commands.RegulationCommands;

/// <summary>
/// Layout of the client entry written by McpConfig
/// </summary>
public enum McpClientFormat
{
    /// <summary>
    /// Entry below <c>mcpServers</c> (default)
    /// </summary>
    McpServers,

    /// <summary>
    /// Entry below <c>servers</c> with <c>type: stdio</c>
    /// </summary>
    Vscode
}
