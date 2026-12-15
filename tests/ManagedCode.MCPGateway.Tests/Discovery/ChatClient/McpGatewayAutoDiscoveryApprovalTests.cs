using ManagedCode.MCPGateway.Abstractions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace ManagedCode.MCPGateway.Tests;

public sealed class McpGatewayAutoDiscoveryApprovalTests
{
    private const string SearchCallId = "search-1";
    private const string DeleteCallId = "delete-1";
    private const string FinalResponse = "Account deleted.";

    [TUnit.Core.Test]
    public async Task AutoDiscovery_RequestsApprovalForDiscoveredApprovalRequiredTool_AndRunsItOnlyAfterApproval()
    {
        var catalog = new ApprovalTestCatalog();
        await using var provider = GatewayTestServiceProviderFactory.Create(catalog.Register);
        await provider.GetRequiredService<IMcpGateway>().BuildIndexAsync();
        var modelClient = new TestChatClient(new TestChatClientOptions { Scenarios = CreateScenarios() });
        using var chatClient = modelClient.UseMcpGatewayAutoDiscovery(provider);
        List<ChatMessage> history = [new(ChatRole.User, "Delete customer account acct-42.")];

        var firstResponse = await chatClient.GetResponseAsync(history);
        var approvalRequest = firstResponse
            .Messages.SelectMany(static message => message.Contents)
            .OfType<ToolApprovalRequestContent>()
            .Single();
        var requestedCall = (FunctionCallContent)approvalRequest.ToolCall;

        await Assert.That(requestedCall.Name).IsEqualTo(ApprovalTestCatalog.DeleteToolName);
        await Assert.That(requestedCall.CallId).IsEqualTo(DeleteCallId);
        await Assert.That(catalog.Deletes).IsEqualTo(0);
        await Assert.That(modelClient.Invocations.Count).IsEqualTo(2);
        await Assert.That(modelClient.Invocations[1].ToolNames).Contains(ApprovalTestCatalog.DeleteToolName);

        history.AddRange(firstResponse.Messages);
        history.Add(new ChatMessage(ChatRole.User, [approvalRequest.CreateResponse(approved: true)]));
        var secondResponse = await chatClient.GetResponseAsync(history);

        await Assert.That(secondResponse.Text).IsEqualTo(FinalResponse);
        await Assert.That(catalog.Deletes).IsEqualTo(1);
        await Assert
            .That(modelClient.Invocations[^1].ReadLatestFunctionResultElement(ApprovalTestCatalog.DeleteToolName)!.Value.GetProperty("output").GetString())
            .IsEqualTo(ApprovalTestCatalog.DeletedOutput);
    }

    private static TestChatClientScenario[] CreateScenarios() =>
    [
        new(
            "finish after the approved deletion",
            static invocation => invocation.FindLatestFunctionResult(ApprovalTestCatalog.DeleteToolName) is not null,
            static _ => TestChatClientScenario.Text(FinalResponse)
        ),
        new(
            "call the discovered deletion proxy",
            static invocation => invocation.FindLatestFunctionResult(McpGatewayToolSet.DefaultSearchToolName) is not null,
            static _ => TestChatClientScenario.FunctionCall(
                DeleteCallId,
                ApprovalTestCatalog.DeleteToolName,
                new Dictionary<string, object?> { ["arguments"] = ApprovalTestCatalog.CreateToolArguments() }
            )
        ),
        new(
            "search for the deletion tool",
            static _ => true,
            static _ => TestChatClientScenario.FunctionCall(
                SearchCallId,
                McpGatewayToolSet.DefaultSearchToolName,
                new Dictionary<string, object?> { ["query"] = ApprovalTestCatalog.DeleteQuery }
            )
        ),
    ];
}
