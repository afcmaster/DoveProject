# Contributing

Thanks for your interest! Issues and pull requests are welcome. Please write them in English.

**Security problems are not reported in issues.** Use the private **Report a vulnerability** form in the Security tab, as described in [SECURITY.md](SECURITY.md).

## Principles

1. **Minimal.** No NuGet packages, extra DLLs or files next to the exe. If a feature needs a library, write just the part you use, or open an issue to discuss it first.
2. **Portable.** The exe runs on the .NET Framework 4.x that ships with Windows. Do not use APIs that only exist in .NET Core / .NET 5+.
3. **Faithful to Postman.** A collection Dove saves must open in Postman with nothing lost. Unknown fields are preserved.
4. **No surprises.** Whatever Dove does not support is shown to the user (Console, a warning). It never fails silently.
5. **Private by design.** Dove must never collect or send data. No telemetry, analytics, crash reporting, automatic update checks or any network call other than the requests the user runs. The only exception is **Help → Check for updates**, which runs only when the user clicks it. Pull requests that add any of these will not be accepted. See [TERMS.md](TERMS.md).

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
- Keep the existing style: code, comments, docs and commit messages are in English, and colors come from `Theme`.
- Every new UI text goes through `L.T("English text")` so it can be translated. Translations live only in language packs. The English text must not contain " = " (space, equals, space), which separates the text from its translation in a pack.

## Adding a language

1. Copy `languages/pt-BR.lang` to `languages/<code>.lang`, using a language tag such as `es`, `fr` or `zh-CN`.
2. Set `@code` and `@name` (the name as people write it in that language, for example `Español`).
3. Replace the text after ` = ` on each line with your translation. Keep the English text on the left exactly as it is.
4. Escapes: `\n` newline, `\t` tab, `\\` backslash. A space at the very start or end of a text is written as `\s`.
5. Test it: put the file in a `languages` folder next to `Dove.exe`, pick it in **Settings → Language** and restart Dove.
6. Run `tools/check-languages.ps1` to list texts your pack is still missing, then open a pull request.

Every pack in `languages/` is embedded into the exe at build time, so a merged translation ships with the next release.
When you add a UI text, you do not need to translate it into every language: missing entries fall back to English, and CI lists them.
