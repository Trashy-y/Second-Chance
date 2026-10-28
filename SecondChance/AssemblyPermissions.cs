using System.Security;
using System.Security.Permissions;

// Recommended by the Risk of Thunder assembly-reference guide for RoR2 mod projects.
#pragma warning disable CS0618
[assembly: SecurityPermission(SecurityAction.RequestMinimum, SkipVerification = true)]
#pragma warning restore CS0618
