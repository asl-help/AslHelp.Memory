using System.Globalization;

namespace AslHelp.Memory.Pe.Errors;

/// <summary>
///     Represents a module whose PE headers or export table couldn't be read.
/// </summary>
internal sealed record PeError : ResultError
{
    private PeError(string message)
    {
        Message = message;
    }

    /// <inheritdoc/>
    public override string Message { get; }

    /// <summary>
    ///     Creates the error for a module that doesn't start with the DOS signature.
    /// </summary>
    public static PeError BadDosSignature(string module)
    {
        return new(SR.FormatPeBadDosSignature(module));
    }

    /// <summary>
    ///     Creates the error for a module whose NT headers don't start with the NT signature.
    /// </summary>
    public static PeError BadNtSignature(string module)
    {
        return new(SR.FormatPeBadNtSignature(module));
    }

    /// <summary>
    ///     Creates the error for a name that the module doesn't export.
    /// </summary>
    public static PeError ExportNotFound(string module, string name)
    {
        return new(SR.FormatPeExportNotFound(module, name));
    }

    /// <summary>
    ///     Creates the error for an export that forwards to a function in another module.
    /// </summary>
    public static PeError ForwardedExport(string module, string name)
    {
        return new(SR.FormatPeForwardedExport(name, module));
    }

    /// <summary>
    ///     Creates the error for an export whose function lies outside the image.
    /// </summary>
    public static PeError FunctionOutsideImage(string module, string name, uint function)
    {
        return new(SR.FormatPeFunctionOutsideImage(name, module, function.ToString("X", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    ///     Creates the error for a module without an export table.
    /// </summary>
    public static PeError NoExportDirectory(string module)
    {
        return new(SR.FormatPeNoExportDirectory(module));
    }

    /// <summary>
    ///     Creates the error for a name whose ordinal points past the function table.
    /// </summary>
    public static PeError OrdinalOutOfRange(string module, string name, ushort ordinal)
    {
        return new(SR.FormatPeOrdinalOutOfRange(name, module, ordinal));
    }

    /// <summary>
    ///     Creates the error for <paramref name="size"/> bytes at <paramref name="rva"/> that reach past the image.
    /// </summary>
    public static PeError OutsideImage(string module, ulong rva, int size)
    {
        return new(SR.FormatPeOutsideImage(size, rva.ToString("X", CultureInfo.InvariantCulture), module));
    }

    /// <summary>
    ///     Creates the error for a name table longer than any real image has.
    /// </summary>
    public static PeError TooManyExportNames(string module, uint count, uint max)
    {
        return new(SR.FormatPeTooManyExportNames(module, count, max));
    }

    /// <summary>
    ///     Creates the error for an optional header magic that isn't PE32 or PE32+.
    /// </summary>
    public static PeError UnknownMagic(string module, ushort magic)
    {
        return new(SR.FormatPeUnknownMagic(module, magic.ToString("X", CultureInfo.InvariantCulture)));
    }
}
