# Moon Access

Moon Access is a mod that makes To the Moon by Freebird Games, and its two Sigmund Minisodes, playable without sight. It reads every menu, conversation and sign, tells you what is around you and how to get there, describes the scenes, pictures and people, and gives every puzzle, enemy scene and minigame a way to be played by ear.

It works with the remaster by Serenity Forge and with the original 2011 version. It speaks through NVDA, JAWS and other Windows screen readers, and falls back to Windows' built-in voices if no screen reader is running.

- Join the Discord to chat, get help or report problems: <https://discord.gg/KNDXhztGGK>
- Support shaysters on Patreon: <https://patreon.com/ShayMods626>

All six games can be played from start to finish. The mod is new, and so far it has mostly been tested by Claude in silent runs, so if something goes wrong or sounds odd, please say so on the Discord. It hasn't been tried with a real controller, and no native speaker has checked the translations yet.

## Requirements

- To the Moon for Windows. The Steam version holds all six games: <https://store.steampowered.com/app/206440/>.
- 64-bit Windows 10 or 11.
- A screen reader such as NVDA or JAWS (optional; without one, the mod uses Windows' built-in speech).

Copies from other stores should work, too, when the files are the same. Only the Steam versions have been tested.

## Installing

1. Close the games if they're running.
2. Download **MoonAccessInstaller.exe** from the [latest release](https://github.com/shaysters/moon-access/releases/latest).
3. Run it. It finds the games by itself, from Steam, the itch app, Epic, GOG, the Xbox app or another store, and also if you unpacked them in your Downloads, Desktop or Documents folder or in a folder called Games. If it doesn't find your copy, use the Browse button next to the game folder and choose the folder that has the game's program in it. Each such folder needs its own install.
4. Choose **Install**, and answer two questions:
   - **Which games do you want to play with the mod?** Both versions, only the remaster, or only the 2011 version. The Minisodes come with their version.
   - **Which keyboard do you have?** Full, or compact for keyboards without Page Up, Page Down, Home and End.
5. Start the game. You hear "Moon Access is running" in the remaster. The 2011 games start with a description of their first picture.

If the installer won't start and mentions `VCRUNTIME140.dll`, install the [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe) and try again.

### Starting each game

If Steam doesn't start the version you want, open its program yourself. In Steam, choose "Browse local files" for To the Moon, and then:

| Game | Program |
|---|---|
| Remaster | `To the Moon (SerenityForge)\To the Moon.exe` |
| Remaster, Minisode 1 | `Minisode_1 (SerenityForge)\To the Moon - Sigmund Minisode 1.exe` |
| Remaster, Minisode 2 | `Minisode_2 (SerenityForge)\To the Moon - Sigmund Minisode 2.exe` |
| 2011 version | `To the Moon\To the Moon.exe` |
| 2011 version, Minisode 1 | `Minisode_1\Sigmund Holiday Special 1\Siggy - Holiday Special.exe` |
| 2011 version, Minisode 2 | `Minisode_2\Sigmund Holiday Special 2\SigCorp Minisode 2.exe` |

If you're new to the story, start with the main game. The Minisodes play after it. The remaster and the 2011 version tell the same story, and each has its own saves.

### Updating and uninstalling

When a new version is out, the mod says so as soon as you open a game. Close the game, run the installer you already have, and choose **Update**. It always gets the newest version by itself, so you never need to download the installer again. Keep it somewhere you can find it. Your saves and the mod's settings stay as they are.

To uninstall, run the installer and choose **Uninstall**. The 2011 games' own start files are put back as they were.

If Steam updates or repairs the games and a 2011 game is silent afterwards, run the installer again and choose **Repair**.

## Playing

You walk square by square with the arrow keys and use things with Enter. A soft footstep means you moved; if something is in the way, you hear what it is.

- **Find something:**
  - Page Down: the next thing on this map, with its direction and the number of steps.
  - Page Up: the previous thing.
  - End: the next group: Everything, People, Exits, Things or Story triggers.
  - Home: the previous group.
- **Get there:** both ways only use ways the game allows, and both wait for a safe moment where enemies walk.
  - g: the guide tells you where to walk, turn by turn.
  - f: the mod walks you there.
- **Stuck in the story?** Press End until you hear "Story triggers". These are the spots that start the next scene. They're kept out of the other groups so nothing is given away by accident.
- **Conversations** are read as they appear. During a scene, Page Down and Page Up tell you who is on the screen.

The [player manual](https://github.com/shaysters/moon-access/blob/main/PlayerManual.md) explains the memento puzzles, whac-a-mole, the enemy scenes, Neil's arcade game and everything else. The installer also puts it into the game folder, as `MoonAccess-MANUAL.md`.

## Keys

| Key | Compact keyboard | What it does |
|---|---|---|
| Arrow keys | | Walk, and move in menus |
| Enter, Space or Control | | Talk, use, go on, choose |
| Escape or x | | The game's pause menu |
| Page Down | period | Next item on this map |
| Page Up | comma | Previous item on this map |
| End | right square bracket | Next group |
| Home | left square bracket | Previous group |
| n | | The whole way to the item, or a puzzle hint if hints are on |
| g | | Guide me there, or stop |
| f | | Walk me there, or stop |
| k | | Say it again |
| c | | Where am I, or the whole board in a puzzle |
| o | | Wall tones on or off |
| m | | The mod's settings |

The letters are the ones on your own keyboard, wherever they are. The mouse is never needed.

### Controller

A controller is optional. In the remaster, with Xbox names:

| Button | What it does |
|---|---|
| Left stick or D-pad | Walk, and move in menus |
| A | Talk, use, go on, choose |
| B | Back |
| Start | The game's pause menu |
| Right stick right | Next item |
| Right stick left | Previous item |
| Right stick down | Next group |
| Right stick up | Previous group |
| X | Guide me there |
| Right trigger | Walk me there |
| Left trigger | The whole way, or a puzzle hint |
| Y | Say it again |
| Right stick pressed | Where am I |
| Select | The mod's settings |

The 2011 games have fewer free buttons; the manual lists them.

## Settings

Press m while you can walk to open the settings. The game waits meanwhile.

- Up: previous setting.
- Down: next setting.
- Left: previous value.
- Right: next value.
- m or Escape: close the list.

- **Sounds:** footsteps, wall tones, danger sounds, and the volume of the mod's sounds. The sound glossary plays each sound and says what it means.
- **Descriptions:** place names, pictures, scenes, and the signs over people's heads.
- **Directions:** up, down, left and right; north, south, east and west; or a clock face.
- **Easier parts, off at first:** puzzle hints, skipping puzzles, slower action parts, and not losing hearts in Neil's arcade game.
- **Fairer parts, on at first:** people wait when you're guided to them, and the mod holds back a shot or a zombie where nobody could get past by ear.
- **Keyboard layout:** full or compact. The full keys always work.
- **Language of the mod**, and **Announce updates**.

Achievements are read when you get them, and in the remaster the last line of the settings lists them.

## Languages

The mod speaks English, German, Spanish, French, Italian, Korean, Polish, Brazilian Portuguese, Russian, Slovak, Turkish, Chinese, Ukrainian and Japanese. It follows the language chosen in the game, or the one you pick in the mod's settings. The game's own text stays in the game's language.

The translations were written with AI. Corrections are very welcome, on the Discord or on GitHub.

## Troubleshooting

- **No speech at all:** run the installer again and choose **Repair**. Make sure you're starting a version you chose in the installer.
- **The 2011 game's first start asks for a language:** its list starts on Deutsch. English is one line up.
- **The mod talks over something, or a line is missing:** press k to hear it again, and tell us where it happened.

The mod writes a log that helps with problems. Please include it when you report one. Look in the folder of the game you played:

- Remaster: `BepInEx\LogOutput.log`
- 2011 version: `moonaccess\log.txt`

To report a problem or suggest something, ask on the Discord or open an issue on the [GitHub page](https://github.com/shaysters/moon-access/issues).

## Credits

This project was developed by [Shaysters](https://github.com/shaysters) with Claude Code, Anthropic's AI coding assistant, which wrote the code, the descriptions and the translations.

- Speech is provided by [Prism](https://github.com/ethindp/prism) by Ethin Probst, under the MPL-2.0 license.
- The remaster's mod is loaded by [BepInEx](https://github.com/BepInEx/BepInEx), under the LGPL-2.1 license. It comes with the mod, unchanged. If you already have BepInEx in the game, yours is kept.
- The installer is built with [Loadstone](https://github.com/bradjrenshaw/loadstone) by [Bradley Renshaw](https://github.com/bradjrenshaw).

The license files are installed with the mod, in `BepInEx\plugins\MoonAccess-licenses` and `moonaccess\licenses`.

To the Moon is made by Freebird Games. The remaster is published by Serenity Forge. This mod isn't affiliated with or endorsed by them, and contains none of the games' files.

The mod is under the [MIT license](https://github.com/shaysters/moon-access/blob/main/LICENSE): you may use, change and share it, as long as the copyright notice and the license stay with it. Parts made by other people, such as Prism, keep their own licenses.

## For developers

How the mod works and how to build it is in [DEVELOPING.md](https://github.com/shaysters/moon-access/blob/main/DEVELOPING.md).
