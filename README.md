# Class of 09 PS – After School Special

This mod is here to fulfil the role that I felt was missing from the original. I love Class of 09, and I’m glad Maxy Boy is branching out from the visual novels to even more games that are… actual games. That said, multiplayer being code (M hyphen dash) based was a huge loss. And now the ranked mode being the only thing that auto-connects is also a terrible choice. This game was never going to have hundreds of concurrent players constantly. So I set it up so you can host lobbies for people to join, with a small win/loss counter, icons, and a few customization options. There’s also a battle mode. You can just battle against the CPU using custom characters.

## After School Special 1.0

[Download the Windows x64 mod ZIP](https://github.com/ClubVixen/Class-of-09-PS-After-School-Special/releases/download/v1.0/After-School-Special-1.0-win64.zip) · [Release notes](https://github.com/ClubVixen/Class-of-09-PS-After-School-Special/releases/tag/v1.0)

**Requires the Steam version of Class of '09 Puzzle Showdown, build 27531178, and BepInEx 5.4.23.6 for Windows x64.** Everything runs inside the Steam game. You don't need a development build, a second executable, or Unity.

The download is about 366 KB because the patcher uses the game files already installed by Steam. It applies the changes in memory and leaves the original game assembly on disk untouched.

## Install

1. Close the game. In your Steam library, right-click the game and choose **Manage → Browse local files**.
2. If you don't already have BepInEx 5, extract [BepInEx 5.4.23.6 for Windows x64](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip) into the folder containing the game executable.
3. **Upgrading from the old launcher?** Move `BepInEx/plugins/ShowdownMenu.dll` and `BepInEx/config/ShowdownClient.txt` outside the game folder. Keep your other plugins and settings.
4. Extract **After-School-Special-1.0-win64.zip** into the same game folder. Merge the BepInEx folders. The only mod file you need is `BepInEx/patchers/ShowdownPlus/ShowdownPlus.dll`. It belongs under **patchers**.
5. Launch through Steam. Look for **Battle** and **Creator** on the main map and **Room Browser** under Multiplayer.

## Playing

- **Online rooms** — Host, join, or spectate. Hosts can assign CPU seats, rematch, or return to the lobby to change players. Steam and Windows development players can share a room when the version IDs at the bottom of the room browser match.
- **Battle and Creator** — The mod creates `CustomCharacters` beside the game executable on first launch. To import a fighter, copy the entire folder, including art and audio. The finished path should look like `CustomCharacters/MyFighter/character.json`.
- **Official Ranked** — Choose **Close for Ranked**, launch the game again through Steam, and select ranked in the original menu. The mod returns on the following launch.

## Updates and removal

If a Steam update changes the supported game assembly, the patcher disables itself. Check `BepInEx/LogOutput.log` for details. To update, close the game and replace the patcher DLL with a compatible version.

To disable the mod temporarily, add `-showdown-vanilla` to Steam launch options. To uninstall, move the patcher DLL outside BepInEx. Your custom characters remain in place. Mod progress uses `showdown-plus.dat` separately from the original `savefile.dat`. Some preferences are shared.

## File verification

| File | SHA-256 |
| --- | --- |
| After-School-Special-1.0-win64.zip | `3CED0420C9203931BC6A3CCBD6F23F9CB36D2E289E727BFB5C57FD3550293480` |
| ShowdownPlus.dll | `971597499A057C5CF69F7BE140BDBD4B3345D941A7FF7F4789280AC6D8263D58` |
