# Retrotrauma — Documentation Index

**Retrotrauma** is a Barotrauma code mod that adds a **Game Boy** item. Hold it, press use,
and an on-screen Game Boy runs the player's own `.gb` / `.gbc` ROM. It is a port of the SPT
mod *Playable Tetriz* (`F:\My SPT Mods\SPT Playable Tetriz Mod`) to Barotrauma's vanilla
plugin system, with Game Boy Color support added to the emulator.

The player-facing description is the repository's [README.md](../README.md).

## For future chats / contributors — read in this order
1. [Decisions.md](Decisions.md) — every design decision with its id. **Source of truth when docs disagree.**
2. [TechnicalArchitecture.md](TechnicalArchitecture.md) — layout, the plugin, the emulator, how each game API is used.
3. [Changelog.md](Changelog.md) — what has been built, newest first.
4. [Playtest.md](Playtest.md) — the in-game checklist.
5. [OpenQuestions.md](OpenQuestions.md) — undecided things. Ask the user before assuming.
6. [WorkshopDescription.md](WorkshopDescription.md) — the Steam Workshop page text.

## Current state (2026-11-29, second pass)
- **Built:** the emulator core with Game Boy Color support, the plugin (item component,
  window, ROM picker, audio, settings, input lock), the item (sprite, recipe, store price),
  `build.ps1`, and these docs.
- **Builds:** all six plugin builds (Windows/Linux/Mac × client/server) compile against
  Barotrauma 1.15.33.2.
- **Bundled:** NanoBunTV's Roblox DOORS: Game Boy Edition (`doors.gb` / `doors.gbc`, GPL-3.0,
  https://nanobuntv.itch.io/gameboy-doors), copied to the ROM folder on startup (D34–D36).
- **Verified in game (by the user):** the mod loads and plays. The picker path wrap bug they
  found is fixed (D37) but the fix is not yet seen in game.
- **Verified headlessly:** 157 tests, including Tetris DX and DOORS (GBC) booting in colour
  and DOORS (GB) in DMG mode.

## Doc rules
- Docs describe the **current code**. Planned work is marked as such.
- After shipping anything, update Changelog, the topic doc and this Current state. Log new
  user decisions in Decisions (append-only).
- Ask the user before deciding anything user-visible; never silently pick.
- **Claude never commits or pushes** (D27). The user does all git in GitHub Desktop.
