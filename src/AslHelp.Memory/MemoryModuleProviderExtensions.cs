using AslHelp.Memory.Errors;
using System;

namespace AslHelp.Memory;

/// <summary>
///     Provides module lookups over an <see cref="IMemoryModuleProvider"/>.
/// </summary>
public static class MemoryModuleProviderExtensions
{
    extension(IMemoryModuleProvider provider)
    {
        /// <summary>
        ///     Finds the loaded module whose name matches <paramref name="name"/>, ignoring case.
        /// </summary>
        /// <remarks>
        ///     Each call lists every module, because <see cref="IMemoryModuleProvider.GetModules"/> returns the whole
        ///     list. Keep the module for repeated use instead of finding it again.
        /// </remarks>
        /// <param name="name">The file name of the module, such as <c>kernel32.dll</c>.</param>
        /// <returns>
        ///     The first matching module, or the error of the listing or of a missing module.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The provider or <paramref name="name"/> is <see langword="null"/>.
        /// </exception>
        public Result<MemoryModule> GetModule(string name)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentNullException.ThrowIfNull(name);

            var modules = provider.GetModules();
            if (!modules.TryUnwrap(out var list, out var error))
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
