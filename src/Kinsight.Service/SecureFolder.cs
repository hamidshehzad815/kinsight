using System.Security.AccessControl;
using System.Security.Principal;
using Kinsight.Core;

namespace Kinsight.Service;

internal static class SecureFolder
{
    /// <summary>
    /// Creates C:\ProgramData\Kinsight readable only by SYSTEM and Administrators,
    /// so a standard (child) account cannot open, edit or delete the activity data.
    /// </summary>
    public static void Ensure()
    {
        var dir = Directory.CreateDirectory(AppPaths.DataDir);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        }
        dir.SetAccessControl(security);
    }
}
