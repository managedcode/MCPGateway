using System.Text.Json;
using ManagedCode.MCPGateway.Abstractions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace ManagedCode.MCPGateway.Tests;

public sealed class McpGatewayApprovalRequiredToolTests
{
    private const string ApprovalRequiredErrorCode = "approval_required";

    [TUnit.Core.Test]
    public async Task InvokeMetaTool_RefusesApprovalRequiredToolAndRunsOrdinaryTool_WhileHostCallsStillRunIt()
    {
        var catalog = new ApprovalTestCatalog();
        await using var provider = GatewayTestServiceProviderFactory.Create(catalog.Register);
        var gateway = provider.GetRequiredService<IMcpGateway>();
        var invokeTool = GetFunction(gateway.CreateMetaTools(), McpGatewayToolSet.DefaultInvokeToolName);
        var toolSetInvokeTool = GetFunction(
            provider.GetRequiredService<McpGatewayToolSet>().CreateTools(),
            McpGatewayToolSet.DefaultInvokeToolName
        );

        var refused = ReadInvokeResult(
            await invokeTool.InvokeAsync(CreateInvokeToolArguments(ApprovalTestCatalog.DeleteToolName))
        );
        var refusedThroughToolSet = ReadInvokeResult(
            await toolSetInvokeTool.InvokeAsync(CreateInvokeToolArguments(ApprovalTestCatalog.DeleteToolName))
        );
        var ordinary = ReadInvokeResult(
            await toolSetInvokeTool.InvokeAsync(CreateInvokeToolArguments(ApprovalTestCatalog.ReadToolName))
        );

        await Assert.That(catalog.Deletes).IsEqualTo(0);
        await Assert.That(refusedThroughToolSet.ErrorCode).IsEqualTo(ApprovalRequiredErrorCode);
        await Assert.That(ordinary.IsSuccess).IsTrue();
        await Assert.That(ordinary.ErrorCode).IsNull();
        await Assert.That(((JsonElement)ordinary.Output!).GetString()).IsEqualTo(ApprovalTestCatalog.ProfileOutput);
        await Assert.That(catalog.Reads).IsEqualTo(1);
        await Assert.That(refused.IsSuccess).IsFalse();
        await Assert.That(refused.ErrorCode).IsEqualTo(ApprovalRequiredErrorCode);
        await Assert.That(refused.Outcome).IsEqualTo(McpGatewayInvocationOutcome.Denied);
        await Assert.That(refused.ToolId).IsEqualTo(ApprovalTestCatalog.DeleteToolName);
        await Assert.That(refused.Output).IsNull();
        await Assert.That(refused.Error).Contains(ApprovalTestCatalog.DeleteToolName);
        await Assert.That(refused.Error).Contains("approve");

        var hostResult = await gateway.InvokeAsync(
            new McpGatewayInvokeRequest(
                ToolId: ApprovalTestCatalog.DeleteToolName,
                Arguments: CreateToolArgumentMap()
            )
        );

        await Assert.That(hostResult.IsSuccess).IsTrue();
        await Assert.That(hostResult.Output).IsEqualTo(ApprovalTestCatalog.DeletedOutput);
        await Assert.That(catalog.Deletes).IsEqualTo(1);
    }

    [TUnit.Core.Test]
    public async Task CreateDiscoveredTools_WrapsOnlyApprovalRequiredMatchesAndApprovedProxyRunsTool()
    {
        var catalog = new ApprovalTestCatalog();
        await using var provider = GatewayTestServiceProviderFactory.Create(catalog.Register);
        var gateway = provider.GetRequiredService<IMcpGateway>();
        var toolSet = provider.GetRequiredService<McpGatewayToolSet>();

        var deleteMatch = await FindMatchAsync(gateway, ApprovalTestCatalog.DeleteQuery, ApprovalTestCatalog.DeleteToolName);
        var readMatch = await FindMatchAsync(gateway, ApprovalTestCatalog.ReadQuery, ApprovalTestCatalog.ReadToolName);
        var discoveredTools = toolSet.CreateDiscoveredTools([deleteMatch, readMatch]);
        var deleteProxy = discoveredTools.Single(tool => tool.Name == ApprovalTestCatalog.DeleteToolName);
        var readProxy = discoveredTools.Single(tool => tool.Name == ApprovalTestCatalog.ReadToolName);

        await Assert.That(deleteMatch.RequiresApproval).IsTrue();
        await Assert.That(readMatch.RequiresApproval).IsFalse();
        await Assert.That(deleteProxy).IsTypeOf<ApprovalRequiredAIFunction>();
        await Assert.That(readProxy.GetService<ApprovalRequiredAIFunction>()).IsNull();
        await Assert
            .That(((AIFunction)deleteProxy).AdditionalProperties[McpGatewayToolSet.DiscoveredToolIdPropertyName])
            .IsEqualTo(ApprovalTestCatalog.DeleteToolName);

        // FunctionInvokingChatClient invokes the approval wrapper only after the user approved the call.
        var approved = ReadInvokeResult(
            await ((AIFunction)deleteProxy).InvokeAsync(CreateProxyArguments())
        );

        await Assert.That(approved.IsSuccess).IsTrue();
        await Assert.That(catalog.Deletes).IsEqualTo(1);
    }

    [TUnit.Core.Test]
    public async Task CreateDiscoveredTools_UnwrappedProxyForApprovalRequiredToolFailsClosed()
    {
        var catalog = new ApprovalTestCatalog();
        await using var provider = GatewayTestServiceProviderFactory.Create(catalog.Register);
        var toolSet = provider.GetRequiredService<McpGatewayToolSet>();
        var staleMatch = new McpGatewaySearchMatch(
            ToolId: ApprovalTestCatalog.DeleteToolName,
            SourceId: ApprovalTestCatalog.SourceId,
            SourceKind: McpGatewaySourceKind.Local,
            ToolName: ApprovalTestCatalog.DeleteToolName,
            DisplayName: null,
            Description: "Match metadata that omits the approval requirement.",
            RequiredArguments: [ApprovalTestCatalog.AccountIdArgumentName],
            InputSchema: null,
            Score: 1d
        );

        var proxy = toolSet.CreateDiscoveredTools([staleMatch]).Single();
        var result = ReadInvokeResult(await ((AIFunction)proxy).InvokeAsync(CreateProxyArguments()));

        await Assert.That(proxy.GetService<ApprovalRequiredAIFunction>()).IsNull();
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.ErrorCode).IsEqualTo(ApprovalRequiredErrorCode);
        await Assert.That(catalog.Deletes).IsEqualTo(0);
    }

    [TUnit.Core.Test]
    public async Task CreateSchemaFaithfulTools_WrapsOnlyApprovalRequiredTools()
    {
        var catalog = new ApprovalTestCatalog();
        await using var provider = GatewayTestServiceProviderFactory.Create(catalog.Register);
        var discoveryToolSet = provider.GetRequiredService<McpGatewayDiscoveryToolSet>();

        var tools = await discoveryToolSet.CreateSchemaFaithfulToolsAsync(
            [ApprovalTestCatalog.DeleteToolName, ApprovalTestCatalog.ReadToolName]
        );
        var arguments = new AIFunctionArguments
        {
            [ApprovalTestCatalog.AccountIdArgumentName] = ApprovalTestCatalog.AccountId,
        };

        await Assert.That(tools[0]).IsTypeOf<ApprovalRequiredAIFunction>();
        await Assert.That(tools[0].Name).IsEqualTo(ApprovalTestCatalog.DeleteToolName);
        await Assert.That(tools[1].GetService<ApprovalRequiredAIFunction>()).IsNull();

        var approved = (JsonElement)(await ((AIFunction)tools[0]).InvokeAsync(arguments))!;
        var read = (JsonElement)(await ((AIFunction)tools[1]).InvokeAsync(arguments))!;

        await Assert.That(approved.GetProperty("isSuccess").GetBoolean()).IsTrue();
        await Assert.That(read.GetProperty("isSuccess").GetBoolean()).IsTrue();
        await Assert.That(catalog.Deletes).IsEqualTo(1);
        await Assert.That(catalog.Reads).IsEqualTo(1);
    }

    [TUnit.Core.Test]
    public async Task DiscoveryOnlyMcpExport_InvokeToolRefusesApprovalRequiredTool()
    {
        var catalog = new ApprovalTestCatalog();
        await using var host = await GatewayMcpServerHost.StartAsync(
            catalog.Register,
            services => services.Configure<McpGatewayMcpServerExportOptions>(options =>
                options.Mode = McpGatewayMcpServerExportMode.DiscoveryOnly
            )
        );

        var refused = await host.Client.CallToolAsync(
            McpGatewayToolSet.DefaultInvokeToolName,
            new Dictionary<string, object?>
            {
                ["toolId"] = ApprovalTestCatalog.DeleteToolName,
                ["arguments"] = ApprovalTestCatalog.CreateToolArguments(),
            }
        );
        var allowed = await host.Client.CallToolAsync(
            McpGatewayToolSet.DefaultInvokeToolName,
            new Dictionary<string, object?>
            {
                ["toolId"] = ApprovalTestCatalog.ReadToolName,
                ["arguments"] = ApprovalTestCatalog.CreateToolArguments(),
            }
        );

        await Assert.That(((TextContentBlock)refused.Content[0]).Text).Contains(ApprovalRequiredErrorCode);
        await Assert.That(((TextContentBlock)allowed.Content[0]).Text).Contains(ApprovalTestCatalog.ProfileOutput);
        await Assert.That(catalog.Deletes).IsEqualTo(0);
        await Assert.That(catalog.Reads).IsEqualTo(1);
    }

    private static async Task<McpGatewaySearchMatch> FindMatchAsync(IMcpGateway gateway, string query, string toolId)
    {
        var search = await gateway.SearchAsync(query, maxResults: 5);
        return search.Matches.Concat(search.RelatedMatches).Concat(search.NextStepMatches)
            .First(match => match.ToolId == toolId);
    }

    private static AIFunctionArguments CreateInvokeToolArguments(string toolId) =>
        new(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["toolId"] = toolId,
                ["arguments"] = ApprovalTestCatalog.CreateToolArguments(),
            },
            StringComparer.OrdinalIgnoreCase
        );

    private static AIFunctionArguments CreateProxyArguments() =>
        new(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arguments"] = ApprovalTestCatalog.CreateToolArguments(),
            },
            StringComparer.OrdinalIgnoreCase
        );

    private static Dictionary<string, JsonElement> CreateToolArgumentMap() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [ApprovalTestCatalog.AccountIdArgumentName] = JsonSerializer.SerializeToElement(
                ApprovalTestCatalog.AccountId
            ),
        };

    private static McpGatewayInvokeResult ReadInvokeResult(object? value) =>
        ((JsonElement)value!).Deserialize<McpGatewayInvokeResult>(McpGatewayJsonSerializer.Options)
        ?? throw new InvalidOperationException("The invocation result is missing.");

    private static AIFunction GetFunction(IReadOnlyList<AITool> tools, string toolName) =>
        tools.Single(tool => tool.Name == toolName) as AIFunction
        ?? throw new InvalidOperationException($"Tool '{toolName}' is not an AIFunction.");
}
