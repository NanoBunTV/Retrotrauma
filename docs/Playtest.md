# Playtest checklist

Nothing below has been run in the game yet. Install with:

```powershell
.\build.ps1
Copy-Item -Recurse -Force '.\dist\Retrotrauma' 'H:\Programs\Steam Library\steamapps\common\Barotrauma\LocalMods\'
```

Then enable Retrotrauma in the content package list and approve the plugin when asked. Note
the leftover LuaCs files in the game folder (`Lua\`, `LuaCs.Temp\`, `LuaCsSetupConfig.xml`);
if anything misbehaves, check whether they interfere.

## Loading
- [ ] The game loads the plugin without errors (check the debug console, F3).
- [ ] The console prints `[Retrotrauma] ROM folder: ...` and that folder exists.
- [ ] `spawnitem retrotrauma_gameboy inventory` gives a Game Boy with the right icon.
- [ ] The item shows in the fabricator with Plastic + FPGA Circuit + Copper, no skill.
- [ ] It is for sale (~300 marks) at an outpost store in a campaign.

## Holding and opening
- [ ] Held in both hands, it looks right (sprite size, `holdpos` / `handle1` / `handle2`
      in `GameBoy.xml` probably need tuning).
- [ ] Left click opens the window; one held click does not reopen it after closing.
- [ ] With no ROMs: the picker shows the folder path; Open folder opens Explorer there.
- [ ] Copy `rom.gb` in, press Refresh, pick it: Tetris boots.
- [ ] Close and reopen: Tetris carries on; it boots without the picker next session.

## Bundled DOORS
- [ ] On first launch the console logs `Installed bundled ROM doors.gb` / `doors.gbc` and both
      appear in the ROM folder and the picker.
- [ ] The picker path shows on clean lines, and the DOORS GPL-3.0 credit line is under it.
- [ ] DOORS (GBC) plays in colour with music; DOORS (GB) plays in four shades.
- [ ] Knobs/statistics save between runs (a `.sav` appears) and survive a restart.
- [ ] Delete `doors.gb` from the ROM folder, restart: it is not copied back.

## Boot ROMs
- [ ] `ROMs\BIOS\` exists with `dmg_boot.bin` and `cgb_boot.bin` after first launch.
- [ ] DOORS (GBC) and Tetris DX show the SameBoy logo and chime, then the game.
- [ ] Tetris and DOORS (GB) show the scrolling logo and chime, then the game.
- [ ] Turning **Boot animation** off goes straight to the game on the next reset.
- [ ] The DOORS credit line is readable (normal text colour).

## Playing
- [ ] Arrows and WASD both move pieces; Space/L-Ctrl rotate; Enter starts; R-Shift selects.
- [ ] The character does not move, and Tab / C / H / T / number keys do nothing while playing.
- [ ] Esc closes the window and does **not** open the pause menu.
- [ ] `]` resets; the Reset / Change ROM / Close buttons work with the mouse.
- [ ] Clicks on the window never reach the world (no shooting or interacting behind it).
- [ ] Sound plays at a sensible level, follows the SFX volume slider, and stops on close.
- [ ] No crackle or drift over several minutes; check audio latency feels OK.

## Auto-close
- [ ] Taking damage closes it. So do being stunned, dying, dropping or holstering the item,
      switching character, and the round ending.

## High score
- [ ] Finish a Tetris game; the high score under the screen updates.
- [ ] `rom.highscore` appears next to the ROM and survives a restart.
- [ ] A different ROM shows no high-score line.

## Colour
- [ ] Each palette setting changes Tetris live (DMG green, Pocket grey, Monochrome, colourise).
- [ ] **Tetris DX** (`.gbc`) boots in colour, plays, and saves its scores to `.sav`.
- [ ] Colour correction on/off visibly changes Tetris DX.
- [ ] Try one or two other GBC games if available (Pokémon Crystal, Link's Awakening DX).

## Display
- [ ] Shell and screen pixels are crisp and the screen sits exactly in the hole.
- [ ] Size, integer scale, shell on/off and dimming settings all apply.
- [ ] Works at 16:9 and ultrawide; text under the console fits.

## Multiplayer
- [ ] Host and a client both with the mod: each plays independently, nothing synced, no errors.
- [ ] Dedicated server loads the server assembly cleanly.
