using AslHelp.Memory.Errors;
using System;

namespace AslHelp.Memory;

/// <summary>
///     Provides module lookups over an <see cref="IMemoryModules"/>.
/// </summary>
public static class MemoryModulesExtensions
{
    extension(IMemoryModules modules)
    {
        /// <summary>
        ///     Finds the loaded module whose name matches <paramref name="name"/>, ignoring case.
        /// </summary>
        /// <remarks>
        ///     Each call lists every module, because <see cref="IMemoryModules.GetModules"/> returns the whole
        ///     list. Keep the module for repeated use instead of finding it again.
        /// </remarks>
        /// <param name="name">The file name of the module, such as <c>kernel32.dll</c>.</param>
        /// <returns>
        ///     The first matching module, or the error of the listing or of a missing module.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The modules or <paramref name="name"/> is <see langword="null"/>.
        /// </exception>
        public Result<MemoryModule> GetModule(string name)
        {
            ArgumentNullException.ThrowIfNull(modules);
            ArgumentNullException.ThrowIfNull(name);

            var listing = modules.GetModules();
            if (!listing.TryUnwrap(out var list, out var error))
            {
                return error;
            }

            foreach (var module in list)
            {
                if (string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return module;
                }
            }

            return new ModuleNotFoundError(name);
        }
    }
}
