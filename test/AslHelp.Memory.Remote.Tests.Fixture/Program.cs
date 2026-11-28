using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AslHelp.Memory.Remote.Tests.Fixture;

internal static class Program
{
    private static ulong _ticks;

    private static void Main()
    {
        Console.WriteLine("ready");

        // Exits once stdin closes, so a child the test host left behind ends with the host.
        _ = Console.In.ReadLine();
    }

    [UnmanagedCallersOnly(EntryPoint = "Tick")]
    internal static void Tick()
    {
        // Counts through Interlocked, so the compiler keeps the store and the export keeps a body to read and write.
        _ = Interlocked.Increment(ref _ticks);
    }
}
