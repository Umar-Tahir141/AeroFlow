namespace AeroFlow.Domain
{
    public static class Roles
    {
        public const string Customer = "Customer";
        public const string Clerk = "Clerk";
        public const string Admin = "Admin";
        /// <summary>Roles allowed into the staff interface.</summary>
        public const string Staff = "Clerk,Admin";
    }
    public static class Policies
    {
        public const string StaffOnly = "StaffOnly";
        public const string AdminOnly = "AdminOnly";
    }
}
