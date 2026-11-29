# agents.md

## Commands

```
just build
just test
just format
just encoding
just check
```

`just check` runs the encoding check, the format check, the build and the tests, as CI does. Run it before a commit.

The `net4.8.1` tests only run on Windows.

## Rules

- Text files are UTF-8 without a BOM. Git stores them with LF line endings.
- `readme.md`, `changelog.md` and this file change in the same commit as the code they describe.
- Commit subjects are lowercase and imperative, with no body and no trailers.
- `System.Memory` and `System.Text.Json` stay at the versions the master branch of LiveSplit ships, because a plugin in LiveSplit gets the copies LiveSplit loaded. Dependabot skips both, so raise them by hand when LiveSplit does.
- Exception messages, `ResultError` messages and log lines sit in the `SR.resx` of their project, with entries sorted by key. `Microsoft.CodeAnalysis.ResxSourceGenerator` generates the `SR` class, with a property for each message and a `Format` method for each message with placeholders, such as `SR.FormatUnreadable(size, address)`. The generator counts only plain placeholders, so a message writes `0x{0}` with the digits as text or `{0}` with an `Address`, never `{0:X}`.
- A log call interpolates its message, as in `logger.Log(LogLevel.Debug, $"{SR.FormatLogRouteLocated(name, address)}")`, so nothing loads when the level is off.
- An error from a failed read is a record that keeps its values and formats on `Message`, because reads run per tick and fail often. A resource lookup costs about 100 ns, so a read path never formats a message it doesn't need.
- A `<param>` or `<typeparam>` can stay on one line while that line fits in the maximum line length of `.editorconfig`. Every other doc comment tag, such as `<summary>`, `<remarks>`, `<returns>`, `<value>` and `<exception>`, puts its opening tag, its text and its closing tag on lines of their own, however short the text is. The text is indented by 4 spaces after `///`.

## Fixture

`test/AslHelp.Memory.Remote.Tests.Fixture` is a small console app the live Remote tests start as a child. It exports `Tick`, prints `ready`, then waits until its stdin closes. On Windows, the `net11.0` build of the Remote tests restores it and publishes it with NativeAOT to `artifacts/fixture/win-x64/` and `artifacts/fixture/win-x86/`. The 32-bit exe is linked without large address support, so its user space ends at 2 GB. The tests read both paths from the test assembly's metadata and end as inconclusive when an exe is missing. Each child is tied to the test host, so it ends when the host dies. The first publish needs the VC++ build tools (`link.exe`) with the x64 and x86 libraries and takes about a minute.
