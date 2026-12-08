using ErpChatbot.Core.Interfaces;
using ErpChatbot.Core.Models.Rbac;

namespace ErpChatbot.Tests.Agent.TestSupport;

// Người dùng không có quyền nào, dùng để kiểm tra nhánh từ chối quyền.
public sealed class DenyAllUserContext : IUserContext
{
    public User CurrentUser { get; } = new UserContext("sales_user").CurrentUser;
    public void SwitchUser(string username) { }
    public bool HasPermission(string permission) => false;
}
