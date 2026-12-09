# SE2ToolbarStates

Space Engineers 2 prototype plugin: action bar slots show the live state of what they control, and
tanks/batteries get a Toggle Mode action.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world and put blocks or groups on the action bar (tanks, batteries,
   anything with Toggle/Set actions). Each slot shows its state on the button.

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2ToolbarStates.dll"`

## What it does

- **State label on every slot**: a small label over each action bar button shows the current value
  of what its action changes, whether the slot is selected or not:
  - on/off actions (Toggle/Set Enabled, Show on HUD, ...): `ON` / `OFF`; a group that disagrees
    shows `MIX 2/4` (2 of 4 on)
  - modes: `AUTO` / `CHG` / `DIS` (or the value's short name); `MIX` when a group disagrees
  - numbers: the value (average for a group)
  - tanks and batteries also show their fill, e.g. `CHG 73%`; a group shows the average
- **Toggle Mode** action for hydrogen tanks, oxygen tanks and batteries (next to Set Mode): each
  press cycles Auto -> Charge -> Discharge. A group moves together to the next mode of its first
  block.

## Keys

None. Everything goes through the game's own action bar keys.

## Known limits

- Prototype: single player only unless stated otherwise.
- Built against Space Engineers 2 4.1.1.84 (Steam). A game update can break it.
- **Toggle Mode slots are saved with the world.** Loaded without the plugin, pressing one throws an
  error in the game - remove those slots first if you go back to playing without it.
- Toolbar changes only persist when the world is saved (as in the stock game).
- Labels refresh their state twice a second and their position five times a second.
- Actions with no state (fire weapon, buttons) get no label.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\ToolbarStates\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

## Build from source

`run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game.
`package.ps1` makes the shareable zip in `dist\`.
