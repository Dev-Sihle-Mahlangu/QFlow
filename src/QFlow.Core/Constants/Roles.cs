namespace QFlow.Core.Constants;

public static class Roles
{
    public const string Customer = "Customer";
    public const string Agent = "ServiceAgent";
    public const string Manager = "BranchManager";
    public const string Admin = "SystemAdministrator";

    public const string AgentOrManager = Agent + "," + Manager;
    public const string ManagerOrAdmin = Manager + "," + Admin;
    public const string AllStaff = Agent + "," + Manager + "," + Admin;

    public static readonly string[] All = { Customer, Agent, Manager, Admin };
    public static readonly string[] StaffRoles = { Agent, Manager, Admin };
}
