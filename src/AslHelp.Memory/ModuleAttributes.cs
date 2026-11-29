using System.Runtime.CompilerServices;

// Skip zeroing stack buffers, because every read fills its buffer before it looks at a byte.
[module: SkipLocalsInit]
