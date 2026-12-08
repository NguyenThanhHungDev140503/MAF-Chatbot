using ErpChatbot.Agent.Tools;
using ErpChatbot.Core.Models;
using FluentAssertions;

namespace ErpChatbot.Tests.Agent;

public class PurchaseRequestApprovalTests
{
    private static ApprovalContext Ctx(int qty, int turn = 0, int threshold = 50) =>
        new("create_purchase_request", new Dictionary<string, object?> { ["quantity"] = qty }, turn, threshold);

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    public void Evaluate_NonPositiveQuantity_Denies(int qty)
    {
        var decision = PurchaseRequestApproval.Evaluate(Ctx(qty));

        decision.Should().BeOfType<ApprovalDecision.Deny>()
            .Which.Reason.Should().Contain("số nguyên dương");
    }

    [Fact]
    public void Evaluate_MissingOrUnparsableQuantity_Denies()
    {
        var missing = new ApprovalContext("create_purchase_request", new Dictionary<string, object?>(), 0, 50);
        var unparsable = new ApprovalContext("create_purchase_request", new Dictionary<string, object?> { ["quantity"] = "abc" }, 0, 50);

        PurchaseRequestApproval.Evaluate(missing).Should().BeOfType<ApprovalDecision.Deny>();
        PurchaseRequestApproval.Evaluate(unparsable).Should().BeOfType<ApprovalDecision.Deny>();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Evaluate_DefaultThresholdZero_AlwaysAsks(int qty)
    {
        var decision = PurchaseRequestApproval.Evaluate(Ctx(qty, threshold: ErpOptions.DefaultAutoApproveQuantityThreshold));

        decision.Should().BeOfType<ApprovalDecision.Ask>();
    }

    [Theory]
    [InlineData(10, typeof(ApprovalDecision.Auto))]
    [InlineData(50, typeof(ApprovalDecision.Auto))]
    [InlineData(51, typeof(ApprovalDecision.Ask))]
    [InlineData(100, typeof(ApprovalDecision.Ask))]
    public void Evaluate_Threshold50_Boundaries(int qty, Type expected)
    {
        PurchaseRequestApproval.Evaluate(Ctx(qty, threshold: 50)).Should().BeOfType(expected);
    }

    [Theory]
    [InlineData(10, typeof(ApprovalDecision.Auto))]
    [InlineData(11, typeof(ApprovalDecision.Ask))]
    public void Evaluate_Threshold10_Boundaries(int qty, Type expected)
    {
        PurchaseRequestApproval.Evaluate(Ctx(qty, threshold: 10)).Should().BeOfType(expected);
    }

    [Fact]
    public void Evaluate_CumulativeTurnQuantity()
    {
        PurchaseRequestApproval.Evaluate(Ctx(30, turn: 0)).Should().BeOfType<ApprovalDecision.Auto>();

        var decision = PurchaseRequestApproval.Evaluate(Ctx(25, turn: 30));

        decision.Should().BeOfType<ApprovalDecision.Ask>()
            .Which.Message.Should().Contain("cộng dồn lượt: 55");
    }
}
