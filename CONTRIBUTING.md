# Contributing

Thanks for your interest! Issues and pull requests are welcome. Please write them in English.

## Principles

1. **Minimal.** No NuGet packages, extra DLLs or files next to the exe. If a feature needs a library, write just the part you use, or open an issue to discuss it first.
2. **Portable.** The exe runs on the .NET Framework 4.x that ships with Windows. Do not use APIs that only exist in .NET Core / .NET 5+.
3. **Faithful to Postman.** A collection Dove saves must open in Postman with nothing lost. Unknown fields are preserved.
4. **No surprises.** Whatever Dove does not support is shown to the user (Console, a warning). It never fails silently.

## Setup

- Windows with .NET Framework 4.5 or newer (built into Windows 8/10/11).
- Run `build.cmd`. It uses the `csc.exe` that ships with Windows, which supports **C# 5**: no `$"..."`, `?.`, `nameof`, expression-bodied members or `out var`.

## Testing

`samples\` contains a collection and an environment that call https://httpbin.org. Quick check from the command line:

```
dist\Dove.exe run samples\sample.postman_collection.json -e samples\sample.postman_environment.json > result.txt
```

Every test must pass (exit code 0). CI runs the same check on every push.

## Pull requests

- One topic per PR, describing what changed and how you tested it.
- UI changes need a screenshot and must work at 100%, 125% and 150% display scaling (sizes go through `L.S()`).
- Keep the existing style: everything (UI text, comments, docs, commit messages) is in English, and colors come from `Theme`.
