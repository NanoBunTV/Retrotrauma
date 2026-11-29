# Retrotrauma

**by NanoBunTV**

A working **Game Boy** for Barotrauma. Hold it, press the use button, and a real Game Boy
appears on screen running your own `.gb` or `.gbc` cartridge — original Game Boy games in
four shades (or colourised), Game Boy Color games in full colour.

Built for **Barotrauma 1.15.33.2** (the Companion Update) on the game's own **plugin system**.
It does **not** need Lua for Barotrauma or LuaCs.

The emulator runs inside the game. There is no external emulator to install. One game comes
with it, **Roblox DOORS: Game Boy Edition** (see below); for anything else, supply your own
cartridge dumps.

---

## Getting a Game Boy

- **Fabricator:** 1 Plastic + 1 FPGA Circuit + 1 Copper. No skill needed.
- **Outposts:** about 300 marks at outpost and city stores.
- Or spawn one: `spawnitem retrotrauma_gameboy inventory`.

## Included: Roblox DOORS: Game Boy Edition

Two open-source homebrew ROMs by NanoBunTV ship with the mod, ready to play:

- `doors.gbc` for the Game Boy Color (full colour)
- `doors.gb` for the original Game Boy

A fan demake of the Roblox horror game DOORS: the whole Hotel from reception to Door 100.
It saves your Knobs and statistics to its battery save between runs. Both versions share the same save (`doors.sav`), so you can switch between them.

Provided by NanoBunTV for your enjoyment, licensed under the **GNU GPL-3.0**.
Game page: https://nanobuntv.itch.io/gameboy-doors · Source: https://github.com/NanoBunTV/Gameboy-Doors

Retrotrauma copies both into your ROM folder (below) the first time it runs. Delete them
there and they stay deleted. The licence text is in the mod's `Content/ROMs/COPYING`.

## Adding cartridges

ROMs go in a **Retrotrauma\ROMs** folder in Barotrauma's user data, not in the mod folder
(Workshop updates replace the mod folder):

```
%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\ModData\Retrotrauma\ROMs\
```

The first time you open the Game Boy it shows that exact path and an **Open folder** button.
Copy your `.gb` / `.gbc` files in and press **Refresh**. Pick one from the list; it is
remembered and boots straight away next time. **Change ROM** under the console switches games.

Battery saves (`.sav`) and the Tetris high score (`.highscore`) are written next to the ROM.
The `.sav` files are standard and work in other emulators too.

## Which Tetris?

**Tetris** (the 1989 original, `.gb`) is the recommended cartridge, but **Tetris DX**
(`.gbc`) works well too. Pick the one you prefer:

| | Tetris (original) | Tetris DX (Game Boy Color) |
|---|---|---|
| Colour | Four shades, or colourised (see Settings) | Full colour |
| High score | **Kept by Retrotrauma.** The cartridge has no save battery, so the game itself forgets its scores when switched off. Retrotrauma reads your score while you play and keeps your best, shown under the screen | **Kept by the game.** The cartridge has a save battery, so its own top-score table and names are saved to the `.sav` file |
| Extras | The classic | Extra modes (Ultra, 40 Lines, VS CPU), the score table with names |

The high-score tracking only switches on for the exact original Tetris ROM it was verified
against (checked by its SHA-256). Any other cartridge leaves the high-score line out, rather
than show a number read from the wrong place.

## Playing

Hold the Game Boy in your hands and press the **use button** (left mouse by default). It
boots straight into the cartridge.

| Button | Default keys |
|---|---|
| D-pad | Arrow keys **and** W A S D |
| A | Space |
| B | Left Ctrl **and** Left Shift |
| Start | Enter |
| Select | Right Shift |
| Reset (power-cycle) | `]` |
| Close | Esc |

The layout is always printed under the console. **Reset**, **Change ROM** and **Close** are
also buttons you can click.

- **One console, always running.** Closing the window pauses the game. Open it again, even
  from a different Game Boy, and you carry on where you left off. Restarting Barotrauma
  starts fresh (battery saves and the high score are kept on disk).
- **You can't move while playing.** The keyboard goes to the Game Boy only: your character
  stands still and the game's hotkeys are off until you close it.
- **It closes itself** if you take any damage, get stunned, die, drop the Game Boy or put it
  away.
- **Multiplayer:** each player's Game Boy runs on their own PC. Nothing is sent to the server
  or other players; they just see you holding it. Everyone on the server needs the mod, as
  with any mod that adds items.

## Settings

Everything is in Barotrauma's own **Settings** menu, under the mod's section:

| Setting | Default | |
|---|---|---|
| Original Game Boy colours | DMG green | DMG green, Pocket grey, Monochrome, or **Game Boy Color colourise** (the colours a Game Boy Color picks for that game; Tetris gets its own) |
| Game Boy Color screen correction | On | Softens colours like the real Game Boy Color screen. Off shows the raw, more saturated colours |
| Console size | 85% | Height of the console on screen |
| Whole-number pixel scale | Off | Perfectly even pixels, slightly smaller |
| Show the Game Boy shell | On | Off draws only the screen |
| Background dimming | 35% | How far the world behind is darkened |
| Game Boy sound | On | |
| Game Boy volume | 50% | Also follows the game's sound effects volume. Only you hear it |
| Boot animation | On | The start-up logo and chime when a cartridge is switched on or reset |
| Keys | see above | Comma-separated key names, e.g. `Up,W` |

## What it emulates

The original Game Boy (DMG) and the Game Boy Color (CGB):

- **CPU:** the full SM83 instruction set, including `DAA`, the `HALT` bug and the `EI` delay.
  The same core passes Blargg's `cpu_instrs` and `instr_timing` test ROMs.
- **Graphics:** background, window, 8×8 and 8×16 sprites, the 10-sprites-per-line limit,
  STAT/LYC interrupts. Game Boy Color: VRAM banking, colour palettes, background attributes
  (palette, bank, flips, priority), CGB sprite priority, HDMA.
- **Sound:** all four channels, played through Barotrauma's sound system.
- **Game Boy Color:** double-speed mode and banked work RAM.
- **Cartridges:** ROM-only, MBC1, MBC2, MBC3 (with clock), MBC5, with battery saves.

Colour cartridges run as a Game Boy Color; everything else runs as an original Game Boy.

Switching a cartridge on plays the start-up logo and chime, using SameBoy's open-source boot
ROMs (not Nintendo's), which come with the mod. Turn **Boot animation** off in the settings to
go straight to the game.

**Known limits:** no link cable; timing is per instruction, not per memory cycle, which is
right for commercial games but not for timing torture tests.

---

## Licence

Retrotrauma is free software, licensed under the **GNU General Public License v3.0**. See
[`LICENSE.md`](LICENSE.md). The bundled third-party pieces keep their own licences (the DOORS
ROMs are GPL-3.0, SameBoy's boot ROMs and palette data are MIT); see `THIRD-PARTY-NOTICES.md`.

---

Mod by **NanoBunTV**. Game Boy emulation written from scratch for this mod; no emulator
binaries or Nintendo boot ROMs are included. The only bundled games are NanoBunTV's own
[Roblox DOORS: Game Boy Edition](https://nanobuntv.itch.io/gameboy-doors) ROMs (GPL-3.0).
