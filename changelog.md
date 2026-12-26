# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/2.0.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.0-preview.4] - 2026-12-26

### Added
- Added `IMemoryPatcher`, which allocates and releases executable memory within a 32-bit displacement of an address and suspends every thread of a target. It derives from `IMemory` and `IMemoryWriter`. `RemoteProcessMemory` implements it.
- Added `IThreadSuspension`, the disposable that `SuspendThreads` returns. `MoveThreads` moves the threads whose instruction pointer is at an address to another address. `IsAnyThreadIn` checks whether the instruction pointer of a thread is in a range. `Dispose` resumes the threads.
- Added `ThreadNotSuspendedError`, returned with the thread ID when a thread can't be suspended.
- Added the package AslHelp.Memory.Patching, which runs code of your own at the start of functions in a running x86 or x64 process.
- Added `PatchSession`. `Install(entry, body)` patches a function so that it runs the code of a body first. `Dispose` puts the original code of every patched function back. `Install` replaces the patches of processes that exited without a call of `Dispose`.
- Added `IStubBody`, which writes that code with a `CodeWriter` and sets the size of its record, the memory each patch has for its data.
- Added `CodeWriter`, which collects machine code and appends integers and absolute and relative addresses to it.
- Added `CodePatch`, which `Install` returns. It has the `Entry` of the function and the address of the `Record`.
- Added `PatchSession.CountCalls(entry)`, which patches a function so that it counts its calls. It returns a `CallCounter`, whose `ReadCount` reads the 64-bit count.
- Added `PatchSession.CaptureCalls(entry, arguments)`, which patches a function so that it copies the arguments of its latest call. It returns a `CallCapture`, whose `ReadCall` returns a `CapturedCall`, or `null` before the first call.
- Added `CallArgument`, which describes where an argument is with `InRegister`, `InFloatRegister` or `OnStack`. `Follow` copies what it points to instead.
- Added `Register`, the general-purpose registers for `CallArgument.InRegister`.
- Added `CapturedCall`, which has the `Number` of a call and reads its arguments with `Read<T>`, `ReadPointer` and `GetBytes`.
- Added `UnencodableArgumentError`, which `CaptureCalls` returns for an argument in a register that the process doesn't have or with more bytes than its register.
- Added `PatchSession.CaptureReturns(entry, value)`, which patches a function so that it copies the return value of its latest finished call. It returns a `ReturnCapture`, whose `ReadReturn` returns a `CapturedReturn`, or `null` before the first return.
- Added `ReturnValue`, which describes where a return value is with `InRegister`, `InFloatRegister` or `OnFloatStack`.
- Added `CapturedReturn`, which has the `Number` and the `Bytes` of a return value and reads it with `Read<T>` or `ReadPointer`.
- Added `UnencodableReturnValueError`, which `CaptureReturns` returns for a size that the register can't have.
- Added `CaptureInProgressError`, which `ReadCall` and `ReadReturn` return when calls kept writing the values during the read.
- Added `UndecodableInstructionError`, `BranchIntoInstructionError`, `FunctionTooShortError` and `TargetOutOfReachError`, which `CaptureCalls`, `CaptureReturns`, `CountCalls` and `Install` return when the first instructions of a function can't be copied.

### Changed
- Made `RemoteProcessMemory.Write` flush the instruction cache after the write.

## [1.0.0-preview.3] - 2026-12-13

### Changed
- Changed AslHelp.Memory to depend on System.Text.Json 10.0.16, the version LiveSplit ships.
- Changed AslHelp.Memory to depend on AslHelp.Results and AslHelp.Logging 1.0.0-preview.2.

## [1.0.0-preview.2] - 2026-12-07

### Added
- Added `MemoryLayout<TPointer>`, a layout with pointers of any size in either byte order. A pointer of 1, 2, 4 or 8 bytes decodes as that number. Any other size up to 8 is put together byte by byte. A larger pointer keeps its 8 low-order bytes.
- Added `ReadPointer`, `ReadPointers`, `Truncate`, `ToHostOrder`, `Read<T>`, `ReadCodeReference` and `PageSize` to `MemoryLayout`, so a derived layout decides how its values decode, such as pointers with tag bits.
- Added `MemoryLayouts.Arm` and `MemoryLayouts.Arm64`, 1 instance each.
- Added `MemoryLayouts.FromArchitecture`, which returns the layout of a processor architecture or a `LayoutNotMappedError`.
- Added `RemoteProcessMemory.Open(process, layout, logger)`, which opens a process with any layout.
- Added `IMemoryBytes`, the interface with the raw `Read` that `IMemory` derives from.
- Added `Read<T>(address, destination)`, which fills a span of values with 1 read.
- Added `ReadPointer(address, index)`, which reads the pointer at an index of a run of pointers.
- Added `PointerPath`, a start address with offsets. `Resolve` follows it as `Deref` does.
- Added `AobScan.Buffer` and `AobScan.Memory`, which run a list of steps over a buffer or over a range or module of a memory and return every result lazily. A `null` step throws `ArgumentException` at the call.
- Added `ScanStep` and `ScanWindow` with the steps `Forward`, `Backward`, `Offset`, `Within(size).Forward`, `Within(size).Backward`, `Export`, `Global`, `Displacement` and `Pointer`. `Forward`, `Backward` and `Export` only run as the first step. `Global` and `Displacement` take `trailing`, the number of bytes of the instruction after its 4-byte operand.
- Added `IScanStep<TSource>` for a custom step. A step that needs a memory doesn't compile in `AobScan.Buffer`.
- Added `ScanArea`, the range or module a step searches.
- Added `IMemoryScanner` for a memory that searches its own bytes. `BufferMemory` implements it.
- Added `FindExport(range, name)`, which finds an export of the image that a range starts at.

### Changed
- Bumped AslHelp.Logging and AslHelp.Results to 1.0.0-preview.1.
- **Breaking:** Made `MemoryLayout` an abstract class that decodes values. `new MemoryLayout(4, ByteOrder.BigEndian)` -> `new MemoryLayout<uint>(ByteOrder.BigEndian)`.
- **Breaking:** Moved `MemoryLayout.X86` and `MemoryLayout.X64` to `MemoryLayouts.X86` and `MemoryLayouts.X64`.
- **Breaking:** Changed `MemoryLayout.PointerSize` from a `byte` to an `int`.
- **Breaking:** Made `ReadRelativeAddress` read a RIP-relative operand only on `MemoryLayouts.X64`, through its `ReadCodeReference`. Any other layout reads an absolute pointer of its own size.
- **Breaking:** Replaced the `instructionRest` parameter of `ReadRelativeAddress` and `ReadDisplacementAddress` with `trailing`, the number of bytes after the 4-byte operand, which defaults to 0. `instructionRest: 6` -> `trailing: 2`, the old value minus 4.
- Made `ReadRelativeAddress` and `ReadDisplacementAddress` throw for a negative `trailing`.
- **Breaking:** Replaced the `size` key of a `read` step in a route document with `trailing`, the old value minus 4. `"size": 5` -> `"trailing": 1`.
- **Breaking:** Renamed `IMemoryReader` to `IMemory`. Its `Read` moved to `IMemoryBytes`.
- **Breaking:** Renamed `IMemoryRegionProvider` to `IMemoryRegions`.
- **Breaking:** Renamed `IMemoryModuleProvider` to `IMemoryModules`.
- **Breaking:** Renamed `MemoryReaderExtensions` to `MemoryReadExtensions`.
- **Breaking:** Renamed `PeReaderExtensions` to `PeReadExtensions`.
- **Breaking:** Renamed `MemoryModuleProviderExtensions` to `MemoryModulesExtensions`.
- **Breaking:** Renamed the `reader` parameter of `MemoryLocator.Locate`, `GlobalPointer` and the memory watchers to `memory`.
- **Breaking:** Made `MemoryWatcher<T>`, `StringWatcher` and `ArrayWatcher<T>` take a `PointerPath` right after the memory instead of an address and offsets at the end. `new StringWatcher(ticks, memory, type, length, address, 0x10)` -> `new StringWatcher(ticks, memory, new PointerPath(address, 0x10), type, length)`.
- Made `Read` and `ReadArray` read an enum in the layout's byte order.
- Made `Deref` and `ReadDisplacementAddress` cut each address to the layout's pointer width.
- Made `ReadString` and a scan that splits a failed read stop at the page borders of `MemoryLayout.PageSize`.
- Made `RemoteProcessMemory.Open` pick the layout from the machine of the process. An Arm or Arm64 process gets its own layout. An x64 process under emulation on Arm64 Windows gets `MemoryLayouts.X64`.
- Made a scan read the range in chunks when the region listing fails, instead of returning the error of the listing.
- Made `within` in a route document take any size.
- Made a `within` of 0 in a route document search an empty window.

### Removed
- **Breaking:** Removed `MemoryLayout.ByteOrder`. A layout decodes values itself.
- **Breaking:** Removed `MemoryScan`. `MemoryScan.ScanRegions(memory, range, pattern)` -> `AobScan.Memory(memory, range, [ScanStep.Forward(pattern)])`, which returns the matches without a `Result`. Drop the `Unwrap`. `MemoryScan.ScanBuffer(bytes, pattern)` -> `AobScan.Buffer(bytes, [ScanStep.Forward(pattern)])`.

## [1.0.0-preview.1] - 2026-11-29

### Added
- `Address.TryToHostPointer` for converting an address to a `nint` without the `OverflowException` of the cast.
- `UnreadableError` and `UnwritableError` in `AslHelp.Memory.Errors`, the errors of a failed read or write, with the error the memory gave as `Reason`. `RemoteProcessMemory` returns them too, with the system message as the reason when Windows gives one.
- `ReadRelativeAddress` and `ReadDisplacementAddress` for reading the address that the operand of an instruction references, such as at a scan match.

### Changed
- **Breaking:** AslHelp.Memory depends on AslHelp.Results and AslHelp.Logging 0.1.0-preview.1, two of the packages AslHelp.Shared was split into, instead of AslHelp.Shared 0.1.0-alpha.2. It references System.Text.Json and System.Memory directly.
- A number in a route document is a 32-bit integer, written as a JSON number without a fraction or an exponent, or as a `0x` or `-0x` hex string, so a hex number can be negative, as in `"-0x10"`.
- **Breaking:** `IMemoryModuleProvider.GetMainModule()` -> the `MainModule` property. `RemoteProcessMemory` keeps the module once it found it and lists the modules again after a failure.
- **Breaking:** the `RemoteProcessMemory` constructor -> `RemoteProcessMemory.Open(process, logger)`, which returns a `Result<RemoteProcessMemory>` instead of throwing `Win32Exception` when Windows refuses the process.
- **Breaking:** `MemoryLayout` is a class and only takes a pointer size of 4 or 8 bytes, so a pointer read doesn't have to check the size.
- **Breaking:** `ReadString(address, length, type)` -> `ReadFixedString(address, type, length)`. `ReadString(address, type, maxLength)` still reads up to the terminator.
- `ReadString` up to a terminator reads up to each page border. After a failed read it goes on unit by unit, so an unreadable address costs 2 reads.
- **Breaking:** `new StringWatcher(ticks, reader, length, type, address, offsets)` -> `new StringWatcher(ticks, reader, type, length, address, offsets)`.
- `StringWatcher` throws `ArgumentOutOfRangeException` for an undefined `StringType` or a length above `int.MaxValue` / 2 when it's created, instead of on each read.
- **Breaking:** the `length` parameter of `ArrayWatcher<T>` -> `count`.
- **Breaking:** the `Watcher<T>` constructor only takes the tick counter. A derived watcher compares 2 reads with the default comparer.
- `MemoryWatcher<T>` and `ArrayWatcher<T>` compare a struct without `IEquatable<T>` by its bytes, so a tick doesn't box it.
- `ArrayWatcher<T>` and `StringWatcher` keep the array or string of the read before when the value didn't change, so the tick allocates nothing.
- **Breaking:** `MergeReadable` is internal.
- A failed read, write or listing of `RemoteProcessMemory` writes the system message after a colon, as in `Couldn't read 4 bytes at 0x10: Access is denied.` Its log lines read `label: value`, as in `read failed: <error>`.
- After Windows refuses `RemoteProcessMemory` a handle with the rights to write, each later write returns that refusal without asking again.
- The log lines of `MemoryLocator.Locate` read `label: value`, as in `route located: release: 0x400008`.
- **Breaking:** `Scan` -> `MemoryScan`, so it doesn't clash with a member named `Scan`.
- **Breaking:** `GetExport` -> `FindExport`.
- **Breaking:** `GlobalPointer.Read` -> `ReadPointer`.
- **Breaking:** writing a `MemoryLocator` to JSON throws `NotSupportedException`. A locator only reads from JSON.
- A failed route step gives its number and its reason, as in `Step 1 failed. '90' isn't in 'game.exe'.`, instead of a description of the step.
- A search of the whole module, a `forward` or `backward` window and `MemoryScan.ScanRegions` read in chunks and skip only the pages of a chunk that can't be read.
- **Breaking:** `within` in a route document takes at most 16 MiB.
- `FindExport` reads the export directory once, so a missing export costs no read for each name.
- `FindExport` fails for a function outside the module.
- `GlobalPointer` throws `ArgumentOutOfRangeException` for a negative `retryAfter`. `TimeSpan.MaxValue` never locates again.
- **Breaking:** `Deref` takes its offsets as a `params ReadOnlySpan<long>` instead of a `params long[]`, so a call with literal offsets doesn't allocate an array.
- The errors for a value of the wrong kind in a route document say what the value has to be, as in `'export' has to be a string.`
- **Breaking:** `MemoryReaderExtensions.DefaultMaxChars` -> `DefaultMaxLength`, because it counts units like the `maxLength` it's the default of, which are bytes for UTF-8.

### Removed
- **Breaking:** everything in `AslHelp.Memory.Patching`, with `RemotePatchWriter` and `RemoteThreadSuspension` in `AslHelp.Memory.Remote`.
- **Breaking:** `FailAction.Throw`. A watcher keeps a failed read in `Error` under `Clear` and `KeepOld`.
- **Breaking:** `MemoryLayout.BigEndian32`, `MinPointerSize` and `MaxPointerSize`. `new MemoryLayout(4, ByteOrder.BigEndian)` makes the big-endian layout.
- **Breaking:** `Address.Parse`, `Address.TryParse`, the explicit conversions between `Address` and `ulong` and the non-generic `IComparable` on `Address`. `new Address(value)` and `Value` convert the number.
- **Breaking:** `MemoryModule.GetFileHash`, `MemoryModule.GetFileVersion` and `ModuleFileVersion`. A module has its name, path and range, so a caller hashes or reads the module file the way it needs.
- **Breaking:** `ScanStep`, `ScanWindow`, `Scan.Create`, `ScanStep.WithResolver` and the scan overloads that take `ScanStep`s. A caller scans for a pattern with `MemoryScan.ScanRegions`.
- **Breaking:** `AddressResolver` with `FromRelative`, `FromDisplacement` and `FromOffset`. `ReadRelativeAddress` and `ReadDisplacementAddress` read the address at a match.
- **Breaking:** `Scan.ScanRange`, `Scan.ScanRanges`, `Scan.ScanRegions` without a range and `Scan.ChunkSize`.
- **Breaking:** `LocatorRoute`, `RouteStep`, `ExportStep`, `SearchStep`, `ReadStep`, `OffsetStep`, `ReadKind`, `MemoryLocator.Routes`, the `MemoryLocator` constructor and `MemoryLocator.ToString`. A locator comes from JSON, which still has every step.
- **Breaking:** `GetDataDirectory`, `PeDirectory` and `PeDataDirectory`.

### Fixed
- `RemoteProcessMemory.GetModules` lists only the 32-bit modules of a 32-bit process on 64-bit Windows, each once, so `GetModule("ntdll.dll")` finds the 32-bit ntdll instead of the 64-bit one.
- `FindExport` returns an error instead of throwing `OverflowException` when the `e_lfanew` of a module is above 0x7FFFFFFF.
- `Deref` on a layout with 4-byte pointers wraps an address that an offset leads below 0 or past 4 GB, as the target computes it.
- A watcher that is disabled in the tick of a change reports no change right away, instead of from the next tick on.
- A route document fails when a step has a key twice or a `read` has a `size` below 4, instead of taking the last key or a size that no instruction has.

## [0.1.0-alpha.2] - 2026-11-21

### Added
- `GetMainModule` on `IMemoryModuleProvider` and `RemoteProcessMemory` for the module of the target's executable.
- `MemoryModule.GetFileHash` for the SHA256 of the module file. Each `MemoryModule` reads the file once.
- `MemoryModule.GetFileVersion` and `ModuleFileVersion` for the file version text and the fixed file version in the version resource of the module file. Each `MemoryModule` reads the file once.
- `Scan.ScanRegions` with a `MemoryRange` for scanning only the readable regions inside it.
- `Scan.ScanBuffer` for the offsets of a pattern in bytes that are already read.
- `Watcher.Error` for the error of the latest read, so a failed read under `FailAction.Clear` or `KeepOld` still shows why it failed. A `Read` that throws sets it to an `ExceptionError`, applies `FailAction` to the values and throws its exception again.
- `Watcher.Current` and `Old` for the values as `object`. An unchanged value keeps its box. `Changed` moved up from `Watcher<T>`.
- `Watcher.Ticks` for the tick counter of a derived watcher.
- Explicit conversions between `Address` and `nint`.
- `CaptureLayout`, `CaptureItem` and `CaptureSource` in `AslHelp.Memory.Patching` for the arguments a patched entry copies out of each call.
- `CodePatch.Adopt`, `ReadCount` and `TryReadCall` for finding a patch at an entry and reading how often it ran and what the last call passed.
- `IPatchInstaller` in `AslHelp.Memory.Patching` for what redirects an entry into a stub and keeps the target still while several watchers ask at once.
- `CodePatch.Install` for writing a planned patch's stub into a `PatchPool` slot and redirecting the entry with 1 aligned 8-byte write while the target's threads are suspended, with `Restore` for putting the displaced bytes back the same way.
- `IPatchWriter` and `IThreadSuspension` in `AslHelp.Memory.Patching` for the writes and thread suspension a `PatchSession` needs from a process, so a package can supply them for its platform.
- `PatchSession` in `AslHelp.Memory.Patching`, the `IPatchInstaller` that keeps the ledger of 1 run. It adopts a patch already at an entry, returns the standing patch for a repeated entry, shares a `PatchPool` between entries in its reach and on `Dispose` puts every entry back before releasing each pool no thread stands in.
- An optional `Logger` for `RemoteProcessMemory`, which logs failed reads and writes at trace level, refused handles and module snapshots at debug level and a page that stays writable after a write as a warning.
- `RemotePatchWriter` in `AslHelp.Memory.Remote`, the `IPatchWriter` for a running Windows process. It reserves memory within a relative jump of an anchor, writes code with each page's own protection put back and suspends the target's threads while a patch is written.
- `StringType.Auto` for `ReadString` and `StringWatcher`. With a length, it reads a string as UTF-16 when the first 2 chars look like Latin text in UTF-16 and as UTF-8 otherwise. Up to a terminator, it reads UTF-8.
- `ScanPattern.Values` and `Masks` for reading the bytes and wildcard nibbles of a pattern without parsing its text.

### Changed
- **Breaking:** `IMemoryModuleProvider` has the new member `GetMainModule`, so an implementation needs it too.
- **Breaking:** The `Watcher<T>` constructor doesn't take an `IMemoryReader` anymore and `Read` doesn't get one, so a derived watcher can read any source. The memory watchers keep their own reader.
- **Breaking:** `StringType.Ascii` is now 1, after `Auto`, which is the default value now.
- **Breaking:** `Scan.For` is now `Scan.Create`.
- **Breaking:** `ScanWindow.For` is now `ScanWindow.Create`.
- **Breaking:** `Scan.Forward` is now `ScanWindow.Forward`.
- **Breaking:** `Scan.Backward` is now `ScanWindow.Backward`.
- **Breaking:** `Scan.Range` is now `Scan.ScanRange`.
- **Breaking:** `Scan.Ranges` is now `Scan.ScanRanges`.
- **Breaking:** `Scan.Regions` is now `Scan.ScanRegions`.
- **Breaking:** `ScanStep.OnFound` is now `ScanStep.WithResolver`.
- **Breaking:** `AddressResolver.Relative` is now `AddressResolver.FromRelative`.
- **Breaking:** `AddressResolver.Displacement` is now `AddressResolver.FromDisplacement`.
- **Breaking:** `AddressResolver.Offset` is now `AddressResolver.FromOffset`.
- **Breaking:** `GlobalSlot` is now `GlobalPointer`.
- **Breaking:** `ReadKind.Branch` is now `Displacement`.
- **Breaking:** A `branch` read in a route document is now `displacement`.
- **Breaking:** `SearchStep.Search` is now `Scan`.
- The errors for a missing scan pattern, pool slot and export table now read `doesn't have a` instead of `has no`.

### Fixed
- A `ScanWindow` step that crosses an unreadable page or the end of readable memory searches the readable pages instead of finding nothing.
- `ScanWindow.Forward` and `Backward` with a negative size give an empty window that finds nothing instead of throwing.
- `ReadString` up to a terminator cuts a string without a terminator within `maxLength` after `maxLength` units instead of failing.
- `Read` and `ReadArray` read `nint` and `nuint` as pointers of the layout's pointer size instead of failing, which makes `MemoryWatcher<nint>` work.
- `RemoteProcessMemory` opens a process with the rights to read only and asks for the rights to write on the 1st write. A process that refuses writes can still be read.
- `RemoteProcessMemory` returns an error after `Dispose` instead of throwing `ObjectDisposedException`. A watcher that reads while the game exits gets that error.
- `RemoteProcessMemory.GetRegions` fails when Windows refuses a region query instead of returning the regions up to that address.
- `RemoteProcessMemory.GetModules` gives a 32-bit process the SysWOW64 paths of its system modules, which are the files `GetFileHash` and `GetFileVersion` need to read.
- `RemoteProcessMemory.GetMainModule`, and `GetModules` when Windows refuses the module snapshot, take the name of a module from its path when Windows refuses its base name, instead of leaving the module out.
- `RemoteProcessMemory.Write` makes a read-only or code page writable when Windows refuses the write and puts its protection back after it. A write Windows still refuses keeps the system message in its error.
- A failed read of `RemoteProcessMemory` keeps the system message and the number of bytes Windows read in its error. `Watcher.Error` shows both.
- `MergeReadable` and `Scan.ScanRegions` count an execute-only `PAGE_EXECUTE` region as readable.

## [0.1.0-alpha.1] - 2026-10-25

### Added
- `Address` for an address in a target's memory, with offset arithmetic, distances, comparison, `0x` hex formatting and parsing.
- `MemoryRange` for a contiguous range of bytes with its `End` and a `Contains` check.
- `MemoryLayout` and `ByteOrder` for a target's pointer size from 1 to 8 bytes and its byte order, with the `X86`, `X64` and `BigEndian32` presets.
- `IMemoryReader` and `IMemoryWriter` for reading and writing raw bytes of a target's memory.
- `Read`, `ReadArray`, `ReadPointer` and `Deref` for reading values, pointers and pointer chains in the target's layout.
- `ReadString` for reading ASCII, UTF-8 and UTF-16 strings of a given length or up to their null terminator, with `StringType`.
- `IMemoryRegionProvider`, `MemoryRegion` and `MemoryProtection` for listing the committed regions of a target's memory with their access.
- `IMemoryModuleProvider` and `MemoryModule` for listing the modules loaded in a target, with `GetModule` for finding a module by name in any case.
- `BufferMemory` for reading and writing a byte array mapped at a base address, with `Range` for the bytes it covers.
- `ScanPattern` for parsing byte signatures such as `48 8B 05 ????????` with wildcard nibbles, with `Parse`, `TryParse`, `Length` and `ToString`.
- `Scan.Range`, `Scan.Ranges` and `Scan.Regions` for scanning ranges or every readable region for a pattern in chunks, skipping chunks that can't be read.
- `Scan.For`, `Scan.Forward`, `Scan.Backward`, `ScanStep` and `ScanWindow` for chained scans that search around the previous step's match.
- `AddressResolver` with `Relative`, `Displacement` and `Offset` for turning a match into the address an instruction references.
- `MergeReadable` for joining adjacent readable `MemoryRegion`s into contiguous `MemoryRange`s.
- `PeDirectory`, `PeDataDirectory` and `GetDataDirectory` in `AslHelp.Memory.Pe` for reading a loaded module's PE data directory through any `IMemoryReader`.
- `GetExport` for finding the address of a module's named export with a binary search over its sorted name table.
- `MemoryLocator` and `LocatorRoute` in `AslHelp.Memory.Locating` for named routes from a module's base to an address, tried until 1 of them locates it, with a JSON form. `Routes` looks a route up by name.
- `ExportStep`, `SearchStep`, `ReadStep` with `ReadKind` and `OffsetStep` for the steps of a route, each with an offset.
- `GlobalSlot` for reading the pointer in a located slot on each access, with a timed retry after a failed locate.
- `MemoryWatcher<T>`, `StringWatcher` and `ArrayWatcher<T>` in `AslHelp.Memory.Watching` for a value at the end of a pointer path, read at most once per tick of an `ITickCounter` and only when accessed, with `Old`, `Current`, `Changed`, `ChangedTo`, `ChangedFrom` and `Check`.
- `FailAction` for what a watcher does when a read fails: clear its values, keep them or throw with the error of the read.
- `RemoteProcessMemory` in the new `AslHelp.Memory.Remote` package for reading, writing, regions and modules of another Windows process.

[Unreleased]: https://github.com/asl-help/AslHelp.Memory/compare/1.0.0-preview.4...HEAD
[1.0.0-preview.4]: https://github.com/asl-help/AslHelp.Memory/compare/1.0.0-preview.3...1.0.0-preview.4
[1.0.0-preview.3]: https://github.com/asl-help/AslHelp.Memory/compare/1.0.0-preview.2...1.0.0-preview.3
[1.0.0-preview.2]: https://github.com/asl-help/AslHelp.Memory/compare/1.0.0-preview.1...1.0.0-preview.2
[1.0.0-preview.1]: https://github.com/asl-help/AslHelp.Memory/compare/0.1.0-alpha.2...1.0.0-preview.1
[0.1.0-alpha.2]: https://github.com/asl-help/AslHelp.Memory/compare/0.1.0-alpha.1...0.1.0-alpha.2
[0.1.0-alpha.1]: https://github.com/asl-help/AslHelp.Memory/releases/tag/0.1.0-alpha.1
