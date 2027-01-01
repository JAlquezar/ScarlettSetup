# Contributing

Thank you for helping. For a small fix, open a pull request. For something big, open an issue first, so that nobody works for nothing.

## Build and test

You need the .NET 8 SDK. The window only builds on Windows; the rest and its tests also run on Linux. You do not need the game.

```powershell
dotnet build ScarlettSetup.sln -c Release
dotnet test tests/ScarlettSetup.Tests/ScarlettSetup.Tests.csproj -c Release
powershell -ExecutionPolicy Bypass -File tools/check-repo.ps1
```

## Rules

- No C# file over 400 lines, tests aside.
- Text that people see goes in every file of `src/ScarlettSetup.Core/locales`, with the same keys and the same gaps (`{0}`). A test checks it. For a new language, add its file and its line in `SetupLocalization.Languages`.
- `catalog/ports.json` is a copy of the one in [ScarlettLauncher](https://github.com/JAlquezar/ScarlettLauncher). Propose a new port there.
- Setup never deletes saves, shaders or mods, and checks what it installs.
- Write your own code. If you take an idea, a value or a library from somewhere, add a line to `NOTICE.md`.
- Security problems do not go in a pull request: see [SECURITY.md](SECURITY.md).

Your contribution is published under the license of this repository, [Apache-2.0](LICENSE).
