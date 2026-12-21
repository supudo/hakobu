# CLAUDE.md

This file guides Claude Code when it works in this repository.

Hakobu is a Sokoban-style puzzle game written in .NET MAUI for Android and iOS, with Windows as a secondary target and macOS planned later. It rewrites the 2013 iOS game "Sokobania". The legacy code is in `../old/` and is reference material only.

## Solution layout

- `Hakobu.slnx`: the solution.
- `Hakobu.Core/`: game rules, with no MAUI references (net11.0).
  - `Pos.cs`: grid position and direction helpers, and LURD letters.
  - `Level.cs`: an immutable level. It validates the map and flood-fills the floor.
  - `LevelParser.cs`: `.xsb` and `.skbn` parsers. Strict mode throws; lenient mode, with an errors list, skips bad levels.
  - `GameState.cs` and `GameState.Planning.cs`: moves, undo and redo, replay, path finding and push planning.
  - `Deadlocks.cs`, `Hints.cs`, `BoardDescriber.cs`, `MoveQueue.cs`.
- `Hakobu.Core.Tests/`: xUnit tests. `Levels/` holds copies of the legacy packs. The shipped `Microban.skbn` is linked in from the app.
- `Hakobu/`: the MAUI app.
  - `Screens/`: pages, with code-behind and no MVVM. Phase 1 has only `Play`.
  - `Rendering/`: `BoardView` (SkiaSharp board), `SvgCache` and `Motion`.
  - `Controls/`: `PieceButton` and `SvgIcon`.
  - `Animation/HakobuMotion.cs`: durations and easings from the design kit.
  - `Theming/PackThemes.cs`: per-pack art themes from the design kit.
  - `Services/`: static `AppSettings` (over `Preferences`) and `LevelLibrary`.
  - `Resources/Languages/`: `AppLanguages.resx` (English) and `AppLanguages.bg.resx` (Bulgarian). `AppLanguages.Designer.cs` is written by hand: add a property there for each new key.
  - `Resources/Raw/Art/`: SVG art, drawn at run time through Svg.Skia. It is not `MauiImage`.
  - `Resources/Raw/Levels/Microban.skbn`: the shipped pack (levels by David W. Skinner).

## Commands

Run these from this folder.

```sh
dotnet test Hakobu.Core.Tests
dotnet build Hakobu/Hakobu.csproj -f net11.0-android
dotnet build Hakobu/Hakobu.csproj -f net11.0-ios -p:RuntimeIdentifier=ios-arm64   # compile check on Windows
dotnet build Hakobu/Hakobu.csproj -f net11.0-windows10.0.19041.0
```

Never run git operations that change the repository (add, commit, reset, push, and so on). The developer does all git work. Read-only commands such as `git status` and `git diff` are fine.

Fix warnings as well as errors. Do not launch the Windows app or drive it with GUI automation on the developer's desktop, because it takes focus away from their work. Check UI on an Android emulator instead, for example with `adb exec-out screencap -p`.

## Design

The approved design handoff is `../design/Hakobu-handoff/`. Start with its `README.md`. The handoff decides look and motion. The phase prompts in `../documentation/prompt-dev-*.md` decide scope.

## Conventions

Follow the code style of the sister apps (AlphaDraw, Mojiri, Pixelffector in `D:\Projects`):

- File-scoped namespaces, with `using` lines after the namespace.
- K&R braces, and braces on every block.
- Explicit `private`.
- `//` comments, not XML doc comments.
- `.editorconfig` enforces most of this: run `dotnet format` after big edits.
- Put all user-facing text in the resx files.
- Keep game logic in `Hakobu.Core`, not in the UI.

## Level data notes

- No legacy `.skbn` file contains a solution. The shipped `Microban.skbn` differs from the legacy file in one place: level 5 has the solution `LuRllDrdRdrruuLLdlUddlluR` on line 2, so that Hint has data.
- Never edit level data to make a test pass. Tests in `SolutionTests` and `ParserTests` document the known problems:
  - Chuchubi level 32 has 25 boxes and 24 goals.
  - Microban has two different levels numbered 27.
  - Tutorial step 2 has a box and no goal.
