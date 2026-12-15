using System.Text.Json;

namespace ManagedCode.MCPGateway;

public sealed record McpGatewayInvokeRequest(
    string? ToolId = null,
    string? ToolName = null,
    string? SourceId = null,
    IReadOnlyDictionary<string, JsonElement>? Arguments = null,
    string? Query = null,
    IReadOnlyDictionary<string, JsonElement>? Context = null,
    string? ContextSummary = null
)
{
    public McpGatewayResponseOptions? ResponseOptions { get; init; }

    /// <summary>
    /// Set by model-facing gateway tools that run without a user approval step, so the runtime refuses
    /// tools that require approval instead of executing them. Host calls keep the default.
    /// </summary>
    internal bool RejectsApprovalRequiredTool { get; init; }
}
