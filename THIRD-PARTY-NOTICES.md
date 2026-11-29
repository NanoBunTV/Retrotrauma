# Third-party notices

Retrotrauma's Game Boy emulator is written from scratch and ships no emulator binaries
and no Nintendo BIOS or boot ROMs.

## SameBoy boot ROMs (bundled)

`Content/ROMs/BIOS/dmg_boot.bin` and `Content/ROMs/BIOS/cgb_boot.bin` are SameBoy's
open-source boot ROMs (https://github.com/LIJI32/SameBoy), Expat (MIT) License, copyright
(c) 2015-2026 Lior Halphon. The licence text ships next to them as `LICENSE.txt` and is
reproduced below.

## Roblox DOORS: Game Boy Edition (bundled ROMs)

`Content/ROMs/doors.gb` and `Content/ROMs/doors.gbc` are NanoBunTV's homebrew game
**Roblox DOORS: Game Boy Edition**, licensed under the GNU General Public License v3.0
(full text in `Content/ROMs/COPYING`). They are shipped unmodified alongside Retrotrauma
as separate programs.

- Game page: https://nanobuntv.itch.io/gameboy-doors
- Source code: https://github.com/NanoBunTV/Gameboy-Doors

Two small pieces of data in the emulator come from elsewhere:

## SameBoy: Game Boy Color colourise palettes

`Core/Common/CgbPaletteData.cs` is generated from the palette tables in SameBoy's
open-source Game Boy Color boot ROM (`BootROMs/cgb_boot.asm`,
https://github.com/LIJI32/SameBoy). Only the data tables are used; no SameBoy code is
included.

```
Expat License

Copyright (c) 2015-2026 Lior Halphon

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Game Boy Color screen colour correction

The colour-correction mix in `Core/Common/ScreenColors.cs` is the widely used one from
Near's higan/bsnes (ISC License).

## Barotrauma plugin template

The project layout comes from FakeFish's BaseBaroPlugin template
(https://github.com/FakeFishGames/BaseBaroPlugin).
