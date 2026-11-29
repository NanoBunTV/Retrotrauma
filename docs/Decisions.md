# Decisions

Append-only log of design decisions made with the user. **Source of truth when other docs disagree.** Never edit or
delete an entry; to change one, add a new entry that says "supersedes Dxx".

## 2026-11-29 — Kickoff

Context: Barotrauma's Companion Update (26 Nov 2026) added a vanilla C# plugin system (`IBarotraumaPlugin`,
BaseBaroPlugin template, HarmonyX, Workshop-only code mods). LuaCsForBarotrauma's GitHub repo was archived the same
day. The reference implementation is the SPT mod *Playable Tetriz* (`F:\My SPT Mods\SPT Playable Tetriz Mod`).

| # | Topic | Decision | Notes |
|---|-------|----------|-------|
| D1 | Mod | **Retrotrauma**: a handheld item that opens an on-screen Game Boy window running a real GB/GBC ROM, modelled on Playable Tetriz | By NanoBunTV |
| D2 | Mod system | **Vanilla plugin system** (`IBarotraumaPlugin`), not LuaCs | LuaCs archived 2026-11-26 |
| D3 | Emulator | **Port the Playable Tetriz C# core and add CGB support** (VRAM/WRAM banking, colour palettes, BG attributes, double speed, HDMA). No native code | `.gbc`/CGB-flagged carts run in CGB mode, others in DMG mode |
| D4 | Multiplayer | **Local only.** Each player's game runs on their own PC; nothing is synced | |
| D5 | Obtaining | **Fabricator recipe** and **outpost store** | |
| D6 | Opening | **Use item (LMB)** while held | |
| D7 | Input lock | **Full keyboard lock** while open; the window **auto-closes on damage, stun, or dropping the item** | |
| D8 | Placement | **Centered, large** (~85% of screen height), size configurable | |
| D9 | Persistence | **Memory only:** one shared console, never torn down; the game carries over between opens; restart starts fresh | Battery saves still go to disk |
| D10 | ROM folder | A **Retrotrauma folder in Barotrauma's user data area** (survives Workshop updates). No ROMs ship | |
| D11 | ROM choice | **In-game picker** listing found ROMs; choice remembered, changeable from the window | |
| D12 | Save files | `.sav` and `.highscore` **next to the ROM** | |
| D13 | Border | `border.png` from `_temp` **kept as is** (logos included), used for both GB and GBC | |
| D14 | Audio | **Local, non-positional**, scaled by Barotrauma's SFX volume times a mod volume setting | |
| D15 | Controls | **Arrows and WASD both** drive the D-pad; Space A, Left Ctrl B, Enter Start, Right Shift Select, `]` reset, Esc close. All rebindable | |
| D16 | Item name | **Game Boy** | |
| D17 | Docs | **Both:** a player-facing `README.md` and a Cartridge-style `docs/` folder | |
| D18 | Item sprite | `_temp\item.png` (1200×1970), **downscaled** for the game | |
| D19 | DMG palette | **One setting** covering DMG green (default), Pocket grey, monochrome, and **GBC colourise** (DMG games in CGB compatibility mode with boot palettes) | |
| D20 | GBC colours | **LCD colour correction toggle, on by default** | |
| D21 | Build | `build.ps1` **stages into `dist\`**; never touches the game install | Game at `H:\Programs\Steam Library\steamapps\common\Barotrauma` |
| D22 | Recipe | **Cheap electronics** (e.g. Plastic + FPGA Circuit + Copper), no skill requirement | |
| D23 | Price | **~300 marks** at outpost stores | |
| D24 | Settings | **In Barotrauma's settings menu** via the plugin settings service; XML file in user data as fallback | |
| D25 | Tests | **Port and extend** the net8.0 headless harness: the 100 micro-tests, the Tetris score test, plus CGB tests | |
| D26 | High score | Built in for **original Tetris (DMG) only**, SHA-256 gated (`0D6535AE…15C3`), score at `0xC0A0`, as Playable Tetriz | Tetris DX has its own battery save. The Workshop description recommends both, with pros and cons |
| D27 | Git | **Claude never commits or pushes;** the user does all git in GitHub Desktop | Repo initialised 2026-11-29 |

## 2026-11-29 — First build: details settled while building

Not asked of the user; recorded so they can be changed. Each follows from an answer above.

| # | Topic | Decision | Notes |
|---|-------|----------|-------|
| D28 | ROM folder path | `<Barotrauma user data>\ModData\Retrotrauma\ROMs\`, i.e. the plugin settings service's `SaveFolder` plus `ROMs` | Implements D10. On Windows: `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\ModData\Retrotrauma\ROMs` |
| D29 | GBC colourise | DMG games still run as a DMG; the host maps (palette layer, shade) to the 12 colours the CGB boot ROM's table picks for that title (data from SameBoy, MIT) | Implements D19 without CGB-compatibility-mode emulation. Tetris gets white/yellow/red/black |
| D30 | Key settings | Plain text boxes of comma-separated MonoGame key names; unparseable text falls back to the default | The settings service has no key-binding type. A capture-style UI is a possible later improvement |
| D31 | Background | The world behind the console is dimmed, 35% by default, configurable to 0 | Implements D8's "centered, large" |
| D32 | Input lock layers | `Character.DisableControls` each frame, a keyboard subscriber (as a focused text box), and Harmony prefixes on `PlayerInput` keybind queries | Implements D7 |
| D33 | Auto-close | Closes on any vitality drop, stun, death/incapacitation, losing control, the item leaving the hands, or the round ending | Implements D7 |

## 2026-11-29 — Bundled homebrew and the ROM path fix

| # | Topic | Decision | Notes |
|---|-------|----------|-------|
| D34 | Bundled ROMs | Ship **`doors.gb` and `doors.gbc`** (Roblox DOORS: Game Boy Edition, the user's own homebrew, GPL-3.0) in `Content/ROMs/`, with the GPL text (`COPYING`) and a README | The user's request. Credit https://nanobuntv.itch.io/gameboy-doors in the README and docs; source at https://github.com/NanoBunTV/Gameboy-Doors |
| D35 | Picker credit | Under the ROM folder path the picker says: "Roblox DOORS: Game Boy Edition ROMs are provided by NanoBunTV for your enjoyment, licensed under GNU GPL-3.0." | The user's wording |
| D36 | Installing bundled ROMs | On startup the plugin copies bundled ROMs into the ROM folder (saves go next to the ROM, and the mod folder is replaced on update). A ledger (`bundled-roms.txt`) means a deleted ROM stays deleted, an untouched copy is updated when the mod ships a new one, and a player's own same-named file is never overwritten | Claude's call, following D10/D12 |
| D37 | Path display | The ROM folder path is drawn with the font directly, wrapping at separators | Barotrauma turns every UI string into a LocalizedString, which converts a literal `\n` (as in `C:\Users\natha`) into a line break |
| D38 | DOORS saves | `doors.gb` and `doors.gbc` **share one `doors.sav`** (same base name, same save layout) | The user's call. Keep the two file names matching |

## 2026-11-29 — Boot ROMs

| # | Topic | Decision | Notes |
|---|-------|----------|-------|
| D39 | Picker credit colour | The DOORS credit line uses the normal text colour; the path is indented to line up with the label | The user's call: the dim colour was hard to read |
| D40 | BIOS folder | A **`BIOS` folder inside the ROM folder**, filled on startup with the user's provided **`dmg_boot.bin` and `cgb_boot.bin`** (SameBoy's open-source boot ROMs, MIT, not Nintendo's) | The user's request. Players may overwrite them with real boot ROMs; deliberately not documented (niche) |
| D41 | Running boot ROMs | The emulator now runs the boot ROM for the cartridge's mode (DMG 256 bytes / CGB 2304 bytes) from power-on, unmapped by FF50; a missing or wrong-size file skips straight to the game as before | Claude's call, the point of D40. Installed with the same ledger as D36, so real BIOS files a player drops in are never overwritten |
| D42 | Boot animation setting | **On** by default; off skips the boot ROM | Claude's call; resets otherwise always replay the logo |

| # | Topic | Decision | Notes |
|---|-------|----------|-------|
| D43 | Licence | Retrotrauma is **GPL-3.0** (`LICENSE.md`, added by the user), bundled in `dist\Retrotrauma` and mentioned in the README | The user's call (2026-11-29); no linking exception |
