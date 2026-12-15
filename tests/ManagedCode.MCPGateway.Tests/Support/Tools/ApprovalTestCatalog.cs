using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ManagedCode.MCPGateway.Tests;

/// <summary>
/// A local catalog with one approval-required tool and one ordinary tool that count their real executions.
/// </summary>
internal sealed class ApprovalTestCatalog
{
    public const string SourceId = "crm";
    public const string DeleteToolName = "customer_account_delete";
    public const string ReadToolName = "customer_profile_read";
    public const string DeleteQuery = "permanently delete customer account";
    public const string ReadQuery = "read customer profile";
    public const string AccountId = "acct-42";
    public const string AccountIdArgumentName = "accountId";
    public const string DeletedOutput = "deleted:" + AccountId;
    public const string ProfileOutput = "profile:" + AccountId;

    private int _deletes;
    private int _reads;

    public int Deletes => Volatile.Read(ref _deletes);

    public int Reads => Volatile.Read(ref _reads);

    public void Register(McpGatewayOptions options)
    {
        options.AddTool(
            SourceId,
            new ApprovalRequiredAIFunction(
                AIFunctionFactory.Create(
                    DeleteAccount,
                    new AIFunctionFactoryOptions
                    {
                        Name = DeleteToolName,
                        Description = "Permanently delete a customer account by account id.",
                    }
                )
            )
        );
        options.AddTool(
            SourceId,
            AIFunctionFactory.Create(
                ReadProfile,
                new AIFunctionFactoryOptions
                {
                    Name = ReadToolName,
                    Description = "Read a customer profile by account id.",
                }
            )
        );
    }

    public static JsonElement CreateToolArguments() =>
        JsonSerializer.SerializeToElement(
            new Dictionary<string, string> { [AccountIdArgumentName] = AccountId }
        );

    private string DeleteAccount([Description("Customer account identifier.")] string accountId)
    {
        Interlocked.Increment(ref _deletes);
        return "deleted:" + accountId;
    }

    private string ReadProfile([Description("Customer account identifier.")] string accountId)
    {
        Interlocked.Increment(ref _reads);
        return "profile:" + accountId;
    }
}
