using Microsoft.Extensions.AI;

namespace ErpChatbot.Agent.Tools;

public interface IErpTool
{
    AIFunction Function { get; }
    string Permission { get; }
    Func<ApprovalContext, ApprovalDecision>? Approval { get; }

    // Tên các tham số là mã định danh (SP-001, KH-001...): giá trị phải xuất hiện trong lời người dùng
    // hoặc kết quả tool trước đó, nếu không coi là model tự bịa. Mặc định không có (tool cũ không phải sửa).
    IReadOnlyList<string> GroundedArguments => [];

    // Tham số nhận "tên HOẶC mã": chỉ kiểm bịa khi giá trị trông như mã, vì tên thường được viết gọn lại.
    IReadOnlyList<string> NameOrCodeArguments => [];
}
