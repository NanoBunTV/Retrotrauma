# Technical Architecture

## Layout

```
Retrotrauma/
  BuildData.props            mod name, ModDeployDir = dist\ (D21)
  UserBuildData.props        optional, git-ignored, per-machine overrides (see .example)
  References.props, CopyOtherFiles.props   from the BaseBaroPlugin template
  build.ps1                  tests, then all six builds into dist\Retrotrauma
  Retrotrauma.slnx           Windows client/server, content builder, test harness
  Core/                      no game references; compiled into the client and the harness
    Emulator/                Cpu, Bus, Ppu, Apu, Timer (+ Joypad), Cartridge, GameBoy
    Common/                  BorderGeometry, TetrisHighScore, ScreenColors (+ CgbColourise),
                             CgbPaletteData (generated), RomLibrary, BundledRoms
  SharedProject/SharedSource Plugin.cs (entry point), RetroHandheld.cs (item component)
  ClientProject/ClientSource PluginClient.cs (hooks), ConsoleWindow, ConsoleSession,
                             GameBoyAudio, InputLock, RetroSettings
  ServerProject/ServerSource PluginServer.cs (empty)
  ContentPackageBuilder/     filelist.xml, PluginInfo.xml, Content/ (item XML, art, border)
  tests/CoreHarness/         net8.0 headless tests and ROM runner
  TestRoms/                  git-ignored; rom.gb (original Tetris) enables the ROM tests
```

## The plugin system (Barotrauma 1.15.33.2)

Barotrauma's Companion Update (2026-11-26) added vanilla C# plugins. LuaCs is not used (D2).

- **Template:** FakeFish's BaseBaroPlugin. One shared project compiled into a client and a
  server assembly per platform (`CLIENT` / `SERVER` defines), referencing the
  `Barotrauma.ReferenceAssemblies.Vanilla` NuGet package and HarmonyX 2.16.0.
- **Declaration:** `filelist.xml` has `<PluginInfo file="%ModDir%/PluginInfo.xml" />`;
  `PluginInfo.xml` lists `<MainAssemblyInfo assemblypath=... platforms=... targets=... />`.
  `notsyncedinmultiplayer="false"`: everyone on a server needs the mod (it adds an item).
- **Entry:** `Plugin : IBarotraumaPlugin` (`Init`, `OnContentLoaded`, `Dispose`). Services
  come from `PluginServiceProvider.GetService<T>()`.
- **Services used:** `IItemComponentRegistrar` (the `RetroHandheld` component),
  `ISimpleHookService`, `ISettingsService`, `IHarmonyProvider`, `IDebugConsole`.
- **Hooks used (client):** `PluginOnPreUpdateDelegate` (emulation and input, fixed 60 Hz
  step, runs before the game reads input), `PluginGameModeAddToGUIUpdateListDelegate`
  (adds the window to the GUI each frame during a round), `PluginHandleEscapeKeyDelegate`,
  `PluginRoundEndedDelegate`.
- **Players** must approve the plugin when enabling it; code mods install from the Workshop only.

## Item → window

`RetroHandheld.Use` runs every frame the use button is held on a held item. On the client,
for the controlled character, it calls `ConsoleWindow.OnHandheldUsed`; it always returns
false, so no OnUse effects, sounds or network events happen. A 0.4 s guard after closing
stops one held click reopening it.

## ConsoleWindow (client)

- **Overlay:** a full-screen transparent `GUIFrame` (swallows clicks) holding a
  `GUICustomComponent` that draws, plus `GUIButton`s (Reset / Change ROM / Close) or the
  ROM picker. Rebuilt whenever resolution or a layout setting changes.
- **Drawing:** dim rectangle, then the sprite batch is restarted with `SamplerState.PointClamp`
  to draw the 160×144 screen texture and `border.png` over it, then restored to the GUI's
  state for text. The screen hole is found by `BorderGeometry` (flood-fill of transparency
  from the edges), so the shell art can be swapped without code changes.
- **Frames:** `ScreenColors.Convert` packs RGBA (MonoGame `Color` layout) into a `uint[]`,
  uploaded with `Texture2D.SetData` only when a new frame exists.
- **Auto-close:** see D33. Esc: the window closes on the raw key, and the escape hook also
  swallows Esc for 0.2 s after closing so the same press cannot open the pause menu.

## Bundled ROMs

`Content/ROMs/` ships the DOORS homebrew (GPL-3.0) with `COPYING` and `README.txt`. At plugin
init `BundledRoms.Install` copies each ROM into the player's ROM folder and records
`name|sha256` in `bundled-roms.txt`: missing-but-recorded means the player deleted it (skip);
an existing file is replaced only if it still matches what was recorded (an untouched old
copy); a same-named file the player put there themselves is never touched.

## Boot ROMs

`GameBoy(..., bootRom)` accepts a boot ROM matching the mode (256 bytes DMG, 2304 bytes CGB;
anything else is ignored). `Bus.AttachBootRom` maps it at 0x0000-0x00FF (and 0x0200-0x08FF for
CGB, keeping the cartridge header visible) and puts the timer, PPU and IF in power-on state;
`Cpu.Reset` then starts at 0x0000 with zeroed registers. Any non-zero write to FF50 unmaps it.
KEY0 (FF4C) writes are ignored, since the mode is fixed from the header. The host loads
`ROMs\BIOS\dmg_boot.bin` / `cgb_boot.bin` (`BundledRoms.LoadBootRom`) when **Boot animation**
is on; the shipped ones are SameBoy's, installed like the bundled ROMs.

## UI text and backslashes

Every plain string shown through Barotrauma's GUI becomes a `LocalizedString` (`RawLString`),
which runs `TextPack.PerformXmlSymbolReplacements`: a literal `\n` becomes a line break and
`&amp;`-style entities are decoded. Anything that may contain a file path must be drawn with
`GUIFont.DrawString(..., string ...)` instead (`ConsoleWindow.DrawPath`).

## ConsoleSession (client)

One instance for the whole game run (D9), replaced only by picking another ROM. Advances by
the real frame time (70224 / 4194304 s), drops hitches over four frames, and nudges one frame
either way to keep queued audio between ~33 ms and ~200 ms. Flushes the battery save and
high score on close, reset, ROM change, unload, and every 30 s while playing.

The Tetris high score is exactly Playable Tetriz's: SHA-256 gate, BCD score at `0xC0A0`,
peak tracking, `.highscore` next to the ROM (D26).

## Audio

`GameBoyAudio` subclasses Barotrauma's `Sound` as a stream (like `VideoSound`) and plays a
non-positional `SoundChannel` in the `default` category, so the game's sound-effects volume
applies, times the mod's volume setting (D14). Barotrauma's streaming thread calls
`FillStreamBuffer`; it hands over only what the APU has buffered (max 2048 frames), or a
256-frame decaying tail when starved, so latency stays low. Returning -1 ends the stream.
48 kHz stereo.

## Input lock

See D32 and `InputLock.cs`. The emulator reads `Keyboard.GetState()` directly, untouched by
the lock. Each Harmony patch is applied separately and failures are logged by name.
Caveat: if the JIT inlined a patched `PlayerInput` method into a caller, that caller is not
affected; the other two layers still cover movement and most hotkeys.

## Settings

`ISettingsService` with `ShowInUI` settings in Barotrauma's settings menu; saved to
`ModData\Retrotrauma\RetrotraumaSettings.xml`. Built-in types (bool, float) plus two of ours:
`ChoiceSetting` (dropdown) for the palette and `KeySetting` (text) for keys (D30). All
`NoSync`. `lastrom` (hidden) remembers the cartridge.

## Emulator

Ported from Playable Tetriz (instruction-stepped SM83, scanline PPU, chunked APU, edge-based
timer, MBC1/2/3/5). Added for the Game Boy Color:

- **Mode:** `GameBoy.PickMode` — header byte 0x143 bit 7 → CGB, else DMG. CGB post-boot
  registers (`A = 0x11`).
- **Bus:** 8 WRAM banks (SVBK), KEY1 + STOP speed switch, HDMA1–5 (general and HBlank),
  palette ports BCPS/BCPD/OCPS/OCPD with auto-increment, OPRI, VBK. All gated off in DMG mode.
  `Bus.Step` returns normal-speed cycles: in double speed the timer gets full CPU cycles while
  the PPU and APU get half.
- **PPU:** 16 KiB VRAM; CGB background attributes (palette, bank, flips, priority), LCDC bit 0
  as master priority, CGB sprite palettes/banks and OAM-order priority (OPRI). Outputs
  `ColorFramebuffer` (BGR555) in CGB mode; in DMG mode `Framebuffer` (shades) plus
  `PaletteLayer` (BG / OBP0 / OBP1) for colourising.
- **Colour:** `ScreenColors` — fixed DMG palettes, GBC colourise (D29), and a 32768-entry
  lookup for raw or corrected CGB colours (D20).

Not emulated: link cable, boot ROMs, mid-scanline effects, OAM DMA timing, CGB-only quirks
such as VRAM/palette access blocking during mode 3.

## Tests

`dotnet run --project tests\CoreHarness` — 142 checks: the 100 from Playable Tetriz plus CGB
mode selection, WRAM/VRAM banking, palette ports, double speed, GDMA and HBlank DMA, the CGB
background renderer, colour correction, colourise lookup and an end-to-end colourised Tetris
frame. `--rom <path> --frames N --script ... --dump ...` boots any ROM headlessly.
