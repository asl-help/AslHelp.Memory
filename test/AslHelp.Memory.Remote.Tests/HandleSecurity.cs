using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Represents the access rules of a process or a thread, read through a handle to it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class HandleSecurity : NativeObjectSecurity
{
    private HandleSecurity(SafeHandle handle)
        : base(false, ResourceType.KernelObject, handle, AccessControlSections.Access)
    {
    }

    public override Type AccessRightType => typeof(int);

    public override Type AccessRuleType => typeof(HandleAccessRule);

    public override Type AuditRuleType => typeof(HandleAuditRule);

    /// <summary>
    ///     Adds a deny entry, which Windows checks before every allow entry.
    /// </summary>
    /// <param name="handle">The process or thread, opened with the rights to read and change its access rules.</param>
    /// <param name="rights">The denied rights.</param>
    public static void DenyToEveryone(SafeHandle handle, int rights)
    {
        HandleSecurity security = new(handle);
        SecurityIdentifier everyone = new(WellKnownSidType.WorldSid, null);

        security.AddAccessRule(new HandleAccessRule(everyone, rights, AccessControlType.Deny));
        security.Persist(handle, AccessControlSections.Access);
    }

    public override AccessRule AccessRuleFactory(
        IdentityReference identityReference,
        int accessMask,
        bool isInherited,
        InheritanceFlags inheritanceFlags,
        PropagationFlags propagationFlags,
        AccessControlType type)
    {
        return new HandleAccessRule(identityReference, accessMask, type);
    }

    public override AuditRule AuditRuleFactory(
        IdentityReference identityReference,
        int accessMask,
        bool isInherited,
        InheritanceFlags inheritanceFlags,
        PropagationFlags propagationFlags,
        AuditFlags flags)
    {
        return new HandleAuditRule(identityReference, accessMask, flags);
    }
}

[SupportedOSPlatform("windows")]
file sealed class HandleAccessRule(
    IdentityReference identity,
    int rights,
    AccessControlType type)
    : AccessRule(identity, rights, false, InheritanceFlags.None, PropagationFlags.None, type);

[SupportedOSPlatform("windows")]
file sealed class HandleAuditRule(
    IdentityReference identity,
    int rights,
    AuditFlags flags)
    : AuditRule(identity, rights, false, InheritanceFlags.None, PropagationFlags.None, flags);
