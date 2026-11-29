# Changelog

## 2026-11-29 — Boot ROMs, credit colour

- The emulator can start from a boot ROM (power-on state, boot ROM mapped until FF50). SameBoy's
  open-source `dmg_boot.bin` / `cgb_boot.bin` ship in `Content/ROMs/BIOS/` (MIT) and are copied
  to `ROMs\BIOS\` on startup; real BIOS files dropped there are kept. New **Boot animation**
  setting, on by default. Verified headlessly: Tetris, Tetris DX and both DOORS builds boot
  through the logo into the game.
- The DOORS credit line in the picker uses the normal text colour; the path lines up with the label.
- Harness: `--boot <file>` runs a ROM through a boot ROM. 166 tests.

## 2026-11-29 — Bundled DOORS, path fix

- Ships NanoBunTV's **Roblox DOORS: Game Boy Edition** (`doors.gb`, `doors.gbc`, GPL-3.0) in
  `Content/ROMs/` with the GPL text and a README; copied into the ROM folder on startup
  (`BundledRoms`, with a ledger so deleted ROMs stay deleted). Credited in the README,
  notices, Workshop text and the ROM picker.
- Fixed the ROM folder path breaking across lines in the picker: Barotrauma converted the
  `\n` in `C:\Users\natha...` into a line break. The path is now drawn directly.
- The harness writes colour (`.ppm`) frame dumps for Game Boy Color games.
- First real colour games verified headlessly: Tetris DX and DOORS (GBC) boot to their title
  screens and into play in colour; DOORS (GB) runs as an original Game Boy. 157 tests.

## 2026-11-29 — First build (unreleased, not yet run in game)

- Project scaffolded from FakeFish's BaseBaroPlugin template for Barotrauma's vanilla plugin
  system (1.15.33.2). Builds stage into `dist\` via `build.ps1`.
- Emulator core ported from Playable Tetriz and extended with Game Boy Color support: WRAM and
  VRAM banking, colour palettes, background attributes, CGB sprite priority, HDMA, double
  speed, CGB boot register state. Mode chosen from the cartridge header.
- GBC colourise for original games (SameBoy's boot ROM palette table), DMG green / Pocket grey
  / monochrome palettes, and Game Boy Color LCD colour correction.
- Game Boy item (`retrotrauma_gameboy`): sprite and icon from the supplied art, fabricator
  recipe (Plastic + FPGA Circuit + Copper), ~300 marks at outpost and city stores.
- On-screen console using the supplied `border.png`, centered at 85% height, with the world
  dimmed behind; ROM picker with Open folder / Refresh; Reset / Change ROM / Close buttons.
- ROMs read from `ModData\Retrotrauma\ROMs`; battery saves and the Tetris high score beside them.
- Audio streamed through Barotrauma's sound system, following the SFX volume.
- Keyboard lock while playing; auto-close on damage, stun, death or losing the item.
- Settings in Barotrauma's settings menu: palette, colour correction, size, integer scale,
  shell, dimming, sound, volume, keys.
- Headless harness extended to 142 tests.
