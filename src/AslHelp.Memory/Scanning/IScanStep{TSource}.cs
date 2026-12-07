using System.Collections.Generic;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Defines 1 step of a scan, which turns the position the step before it reached into the next positions.
/// </summary>
/// <remarks>
///     <typeparamref name="TSource"/> is contravariant, as in <see cref="IComparer{T}"/>. A step that only needs
///     <see cref="IMemoryBytes"/> converts to <c>IScanStep&lt;IMemory&gt;</c> and runs in a memory scan too. A step that
///     needs <see cref="IMemory"/> doesn't convert back, which is why the compiler rejects it in <see cref="AobScan.Buffer"/>.
///     A step has to be a class, because variance only converts reference types.
/// </remarks>
/// <typeparam name="TSource">The least the step needs to read from, which is bytes or a memory with its layout.</typeparam>
public interface IScanStep<in TSource>
    where TSource : IMemoryBytes
{
    /// <summary>
    ///     Resolves the positions the step reaches from <paramref name="position"/>.
    /// </summary>
    /// <param name="source">The bytes or the memory to read from.</param>
    /// <param name="area">The area the scan searches.</param>
    /// <param name="position">The position the step before reached, or the start of the area for the first step.</param>
    /// <returns>
    ///     The positions the step reaches with its offset added, or the reason it didn't reach one.
    /// </returns>
    Result<IEnumerable<Address>> Resolve(TSource source, ScanArea area, Address position);
}
