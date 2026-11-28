using System;

namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents a pointer that doesn't fit the host-sized type it was read into.
/// </summary>
/// <remarks>
///     The message is formatted on access, because a failed read is normal, can run every tick and is rarely shown.
/// </remarks>
/// <param name="Type">The host-sized type.</param>
/// <param name="Pointer">The pointer that doesn't fit.</param>
internal sealed record HostSizedTypeError(
    Type Type,
    Address Pointer) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatHostSizedType(Pointer, Type.Name);
}
