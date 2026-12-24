# AslHelp.Memory

[![AslHelp.Memory on NuGet](https://img.shields.io/nuget/vpre/AslHelp.Memory?label=AslHelp.Memory)](https://www.nuget.org/packages/AslHelp.Memory)
[![AslHelp.Memory.Remote on NuGet](https://img.shields.io/nuget/vpre/AslHelp.Memory.Remote?label=AslHelp.Memory.Remote)](https://www.nuget.org/packages/AslHelp.Memory.Remote)
[![AslHelp.Memory.Patching on NuGet](https://img.shields.io/nuget/vpre/AslHelp.Memory.Patching?label=AslHelp.Memory.Patching)](https://www.nuget.org/packages/AslHelp.Memory.Patching)

AslHelp.Memory is a .NET library that reads another process's memory, with pointers of any size in either byte order. The `AslHelp.Memory.Remote` package reads a running Windows process. The `AslHelp.Memory.Patching` package counts the calls of functions in it, reads their arguments and return values and runs your own code at their start.

## Install

```
dotnet add package AslHelp.Memory
dotnet add package AslHelp.Memory.Remote
dotnet add package AslHelp.Memory.Patching
```

## Usage

### Reading

`RemoteProcessMemory.Open` opens a process. Opening and every read return a `Result` or `Result<T>` from `AslHelp.Results`, so a failure doesn't throw:

```cs
if (!RemoteProcessMemory.Open(process).TryUnwrap(out var memory, out var error))
{
    return error;
}

using (memory)
{
    var module = memory.MainModule.Unwrap();

    var level = memory.Read<int>(module.Range.Start + 0x1234);
    var name = memory.ReadString(module.Range.Start + 0x2000, StringType.Utf8, 32);
    var player = memory.Deref(module.Range.Start + 0x3000, 0x10, 0x8);
    var samePlayer = new PointerPath(module.Range.Start + 0x3000, 0x10, 0x8).Resolve(memory);
}
```

| Method | Reads |
|---|---|
| `Read<T>(address)` | 1 value in the layout's byte order |
| `Read<T>(address, destination)` | values until the span is full, in 1 read |
| `ReadArray<T>(address, count)` | `count` values into a new array |
| `ReadString(address, type, maxLength)` | a string up to its terminator, with at most `maxLength` units before it, 512 by default |
| `ReadFixedString(address, type, length)` | a string of `length` units, cut at its terminator |
| `ReadPointer(address)` | 1 pointer in the layout's pointer size |
| `ReadPointer(address, index)` | the pointer at `index` of a run of pointers |
| `Deref(address, offsets)` | the end of a pointer path: at each step, the pointer it reads plus the next offset |
| `PointerPath.Resolve(memory)` | the end of the path, as `Deref` reads it |
| `ReadRelativeAddress(operand, trailing)` | the global the operand of an instruction refers to: RIP-relative on `MemoryLayouts.X64`, an absolute pointer on any other layout |
| `ReadDisplacementAddress(operand, trailing)` | the target of the near call or jump that the operand belongs to |

`StringType` is `Auto`, `Ascii`, `Utf8` or `Utf16`. A failed read returns the error of the read. `Deref` and `Resolve` return the error of the first read that failed.

`Open` picks the layout from the machine of the process: `MemoryLayouts.X86`, `X64`, `Arm` or `Arm64`. `Open(process, layout)` takes any other layout, such as `new MemoryLayout<uint>(ByteOrder.BigEndian)`.

The reads are extension members of `IMemory`, which `dynamic` can't call.

`GetModule` finds a module by name. A `MemoryModule` has the name, the path and the address range of the module.

### Scanning

```cs
// Every offset of a signature in bytes you already have.
IEnumerable<int> offsets = AobScan.Buffer(bytes, [ScanStep.Forward("48 8B 05 ????????")]);

// The global that each mov rax, [rip+x] of the module refers to.
var globals = AobScan.Memory(memory, module,
[
    ScanStep.Forward("48 8B 05 ????????", 3),
    ScanStep.Global(),
]);

// The target of the first call after an export.
var target = AobScan.Memory(memory, module,
[
    ScanStep.Export("mono_get_root_domain"),
    ScanStep.Within(0x100).Forward("E8 ????????", 1),
    ScanStep.Displacement(),
]).FirstOrDefault();
```

| Step | Reaches |
|---|---|
| `Forward(signature, offset)` | every match in the area, lowest first |
| `Backward(signature, offset)` | every match in the area, highest first |
| `Within(size).Forward(signature, offset)` | the first match in the `size` bytes from the position |
| `Within(size).Backward(signature, offset)` | the last match in the `size` bytes before the position |
| `Offset(offset)` | the position plus `offset` |
| `Export(name, offset)` | the export of the image the area starts at, in `AobScan.Memory` only |
| `Global(offset, trailing)` | the global the operand at the position refers to, as `ReadRelativeAddress` reads it, in `AobScan.Memory` only |
| `Displacement(offset, trailing)` | the target of the call or jump at the position, as `ReadDisplacementAddress` reads it, in `AobScan.Memory` only |
| `Pointer(offset)` | the pointer at the position, as `ReadPointer` reads it, in `AobScan.Memory` only |

`??` matches any byte and `?` any digit. A scan starts at the start of the range or module. It returns results lazily and skips a match whose later step fails. `Forward`, `Backward` and `Export` search the whole area, so they only run as the first step. `trailing` is the number of bytes of the instruction after its 4-byte operand, 0 by default: 0 for `mov rax, [rip+x]` and 1 for `cmp byte ptr [rip+x], 0`.

| Custom class | Runs in |
|---|---|
| implements `IScanStep<IMemoryBytes>` | `AobScan.Buffer` and `AobScan.Memory` |
| implements `IScanStep<IMemory>` | `AobScan.Memory`, also for any other instruction form |

### Exports

`FindExport` finds a function that a module exports by name:

```cs
var getDomain = memory.FindExport(module, "mono_get_root_domain");
```

### Locating

A `MemoryLocator` finds an address in a module through named routes, one for each build of a game. `Locate` tries them in order until one of them works. A locator reads from JSON:

```jsonc
{
  "SceneManager_Get_Custom_PropSceneCount": [
    { "forward": [
        "48 8B 05 ????????",  // mov rax, [sceneManager]
        "8B 40 18",           // mov eax, [rax+0x18]
        "C3"                  // ret
      ], "offset": 3 },
    { "read": "global" }
  ]
}
```

```cs
var options = new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip };
var locator = JsonSerializer.Deserialize<MemoryLocator>(json, options);
var sceneManager = locator.Locate(memory, module);
```

`GlobalPointer` locates a global once and reads the pointer in it on each `ReadPointer`.

### Watching a value

A watcher reads a value at the end of a pointer path and keeps the read before it. It reads at most once per tick of an `ITickCounter` and only when one of its values is used:

```cs
var ticks = new Ticks();
var level = new MemoryWatcher<int>(ticks, memory, new PointerPath(module.Range.Start + 0x1234, 0x10, 0x8));

while (true)
{
    ticks.Value++;

    if (level.Changed)
    {
        Console.WriteLine($"Level went from {level.Old} to {level.Current}.");
    }

    Thread.Sleep(15);
}

sealed class Ticks : ITickCounter
{
    public long Value { get; set; }
}
```

The first read only fills the values, so `Changed` can only be `true` from the second read on. `StringWatcher` and `ArrayWatcher<T>` work the same way for a string and for a fixed number of values. When the value didn't change, they keep the string or array of the read before, so the tick allocates nothing.

When a read fails, `FailAction.Clear` resets the values and `FailAction.KeepOld` keeps them. `Error` has the error of the latest read either way.

Derive from `Watcher<T>` and override `Read` to watch a value that doesn't come from memory:

```cs
sealed class DoubledWatcher(ITickCounter ticks, Watcher<int> source) : Watcher<int>(ticks)
{
    protected override Result<int> Read()
    {
        int value = source.Current;
        return source.Error is { } error ? error : value * 2;
    }
}
```

### Counting the calls of a function

`CountCalls` patches the function whose first instruction is at `entry`, in an x86 or x64 process:

```cs
using var session = new PatchSession(memory);

if (!session.CountCalls(entry).TryUnwrap(out var counter, out var error))
{
    return error;
}

ulong calls = counter.ReadCount().Unwrap();
```

`CountCalls` returns an error when the function can't be patched, for example because it's shorter than the 5 bytes of the patch. `Dispose` puts the original code of every function back and releases the memory of the patches. If your tool exits without a call of `Dispose`, the next patch of the same function replaces the old patch. Pass a `Logger` to the session to log what it has to leave in the process, such as memory that a thread still runs in.

### Reading the arguments of a function

`CaptureCalls` patches a function so that it copies its arguments on every call:

```cs
var capture = session
    .CaptureCalls(
        entry,
        CallArgument.InRegister(Register.Rcx, 8),              // the pointer in rcx
        CallArgument.InFloatRegister(1, 4),                    // the float in xmm1
        CallArgument.InRegister(Register.Rcx, 4).Follow(0x18)) // the 4 bytes at rcx + 0x18
    .Unwrap();

if (capture.ReadCall().Unwrap() is { } call)
{
    Address player = call.ReadPointer(0);
    float damage = call.Read<float>(1);
    int health = call.Read<int>(2);
}
```

`ReadCall` returns the latest call, or `null` if there was none yet. `CallArgument.OnStack` takes the index of an argument on the stack, counted in slots of a pointer's size after the return address.

### Reading the return value of a function

`CaptureReturns` patches a function so that it copies its return value every time it returns:

```cs
var capture = session.CaptureReturns(entry, ReturnValue.InRegister(4)).Unwrap(); // the int in eax

if (capture.ReadReturn().Unwrap() is { } result)
{
    int health = result.Read<int>();
}
```

`ReadReturn` returns the value of the latest finished call, or `null` if there was none yet. Use `ReturnValue.InFloatRegister` for a `float` or `double` in an x64 process and `ReturnValue.OnFloatStack` for most functions of an x86 process.

Don't capture the return value of a function that throws to its caller. The exception probably crashes an x64 process.

### Running code at the start of a function

An `IStubBody` writes the machine code to run. Each patch has a record, `RecordSize` bytes of memory for its data. `CopyBody` copies an `int` there on every call:

```cs
sealed class CopyBody(Address source) : IStubBody
{
    public int RecordSize => sizeof(int);

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        Action<Address> emitOperand = is64Bit ? writer.EmitRelative : writer.EmitAbsolute;

        writer.Emit(0x50);       // push rax
        writer.Emit(0x8B, 0x05); // mov eax, [source]
        emitOperand(source);
        writer.Emit(0x89, 0x05); // mov [record], eax
        emitOperand(record);
        writer.Emit(0x58);       // pop rax
    }
}
```

In an x64 process, `source` has to be within 2 GB of the patch, for example a global in the module of the function. `Install` patches the function:

```cs
var patch = session.Install(entry, new CopyBody(source)).Unwrap();
int value = memory.Read<int>(patch.Record).Unwrap();
```

## Contributing

You need the .NET SDK version from `global.json` and [just](https://github.com/casey/just). `just check` runs the checks CI runs: the encoding check, the format check, the build and the tests.

```
just check
```

The `net4.8.1` tests only run on Windows.

## License

[0BSD](license.md)
