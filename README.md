# Class of 09 PS – After School Special

This Windows x64 BepInEx plugin adds a four-choice multiplayer menu to an existing Steam installation. Local Versus, Private Code and Official Ranked use the Steam game. Room Browser opens the separate After School Special Windows client. Existing builds still display Showdown Plus in the menu.

## Install

1. Close the game. In Steam, open Manage → Browse local files.
2. Install [BepInEx 5.4.23.6 for Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) beside the executable if it is missing. Launch once and close the game.
3. Extract the patch ZIP into the game folder. Check that BepInEx/plugins/ShowdownMenu.dll exists. Keep your other plugins and configuration.
4. To enable Room Browser, create BepInEx/config/ShowdownClient.txt with the full path to your trusted mod client on one line, without quotes. For example, D:\Games\Class09-Windows\Class of 09 Puzzle Showdown.exe
5. Launch through Steam and open Multiplayer. Use matching mod builds for rooms.

## Compatibility

Packaged for Steam build 27470740. The separate client provides Battle Mode, Character Creator, custom characters, profiles and online rooms. The plugin alone does not install these features. This package contains no game files, custom assets, loader or credentials. Avoid combining it with the old preview patcher.

To uninstall, close both games and move ShowdownMenu.dll out of BepInEx/plugins. Remove the optional path file if you no longer need it.

Plugin SHA-256: 62B5A3F53C70E8056FF5A82A70AF73041DE09CBFEA3410712D4DC87D233A48CD

