# Developing Moon Access

There are two mods, one for each version of the games. They share their names, descriptions and translations.

## The remaster: `src/MoonAccess`

The remaster and its Minisodes run on Unity 2022.3 (Mono, 64-bit). The mod is a [BepInEx](https://github.com/BepInEx/BepInEx) 5 plugin in C#; one DLL serves all three games.

- `Plugin.cs` starts everything; `Probes/TickProbe.cs` runs each part once a frame.
- `World/`: the map. `MapModel` reads which steps the game allows, `Routes` finds the way, `Scanner` is the list, `Guide` and `AutoWalk` lead there, `Dangers` and `Throwers` know the enemies' rounds.
- `Describe/`: conversations, menus, pictures, scenes, puzzles, whac-a-mole, credits.
- `Speech/`: `SpeechRouter` decides what may cut off what; `PrismSpeech` passes text to `prism.dll` ([Prism](https://github.com/ethindp/prism)); `Lang` translates.
- `Names/`: names of places, people and things, and descriptions, by map and event number or picture name.
- `Lang/`: one file for each language, `English = translation` on each line.
- `NoTests.cs` stands in for our test tools, which are not part of this repo.

## The 2011 games: `original`

The main game runs on mkxp (Ruby 2.1) and the Minisodes on RPG Maker XP (Ruby 1.8.1), so the scripts have to work in both.

- `mod/`: the mod in Ruby. mkxp loads `boot.rb` through `preloadScript` in `mkxp.conf`.
- `xpstart/`: a small DLL that the Minisodes load instead of `RGSS104E.dll` (the `Library` line in the game's `.ini`). It passes everything on to the game's own library and starts `boot.rb`.
- `voice/`: a small program that the mod sends its text to. It speaks through Prism and looks for updates.
- `sounds/`: the mod's own sounds. `names/`: descriptions that only fit the 2011 pictures.

## Building

You need the games, the .NET SDK, Python 3, and for `xpstart` the Visual Studio 2022 Build Tools with C++.

1. Put BepInEx 5.4.23.5 (x64) into the remaster's folder. The build takes its references from there; give another folder with `-p:GameDir=...`.
2. `dotnet build src/MoonAccess -c Release` builds the remaster's mod and copies it into the games. `-p:SkipDeploy=true` leaves out the copying.
3. `original/xpstart/build.bat` builds the Minisodes' start DLL.
4. Put `BepInEx_win_x64_5.4.23.5.zip` into `third_party`. Then `sh scripts/package.sh` builds everything and packs `dist/MoonAccess.zip`.

The installer's steps in `loadstone-packages` are written by `scripts/manifest.py`; change them there. The format is [Loadstone](https://github.com/bradjrenshaw/loadstone)'s.

## Releasing

Set the version in `src/MoonAccess/Plugin.cs` and `original/mod/core.rb`, update `CHANGELOG.md` and `changes-latest.md`, and follow the steps at the top of `.github/workflows/release.yml`.
