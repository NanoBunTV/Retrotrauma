#nullable disable
using System;

namespace Retrotrauma.Emulator
{
    /// <summary>
    /// Picture processing unit for both the original Game Boy and the Game Boy Color.
    /// Renders a whole scanline at once when the line enters HBlank, which is the
    /// standard scanline-accurate approach: it gets every commercial game right,
    /// including mid-frame scroll and palette effects driven from STAT/HBlank interrupts.
    /// </summary>
    public sealed class Ppu
    {
        public const int ScreenWidth = 160;
        public const int ScreenHeight = 144;

        private const int DotsPerLine = 456;
        private const int LinesPerFrame = 154;
        private const int OamScanDots = 80;
        private const int DrawDots = 172;

        /// <summary>Two 8 KiB banks; the original Game Boy only has the first.</summary>
        public readonly byte[] Vram = new byte[0x4000];
        public readonly byte[] Oam = new byte[0xA0];

        /// <summary>DMG: final shades, 0 = lightest .. 3 = darkest, one byte per pixel.</summary>
        public readonly byte[] Framebuffer = new byte[ScreenWidth * ScreenHeight];

        /// <summary>DMG: 0 = background/window, 1 = OBP0 sprite, 2 = OBP1 sprite.</summary>
        public readonly byte[] PaletteLayer = new byte[ScreenWidth * ScreenHeight];

        /// <summary>CGB: raw 15-bit BGR555 colours.</summary>
        public readonly ushort[] ColorFramebuffer = new ushort[ScreenWidth * ScreenHeight];

        /// <summary>Raw (pre-palette) background colour indices for the current line, for sprite priority.</summary>
        private readonly byte[] _bgIndices = new byte[ScreenWidth];

        /// <summary>CGB: the BG map attribute's priority bit for each pixel of the current line.</summary>
        private readonly bool[] _bgPriority = new bool[ScreenWidth];

        private readonly int[] _lineSprites = new int[10];

        public byte Lcdc = 0x91;
        public byte Stat = 0x85;
        public byte Scy, Scx;
        public byte Ly;
        public byte Lyc;
        public byte Bgp = 0xFC;
        public byte Obp0 = 0xFF;
        public byte Obp1 = 0xFF;
        public byte Wy, Wx;

        // ---- Game Boy Color state ------------------------------------------

        /// <summary>VBK: which VRAM bank the CPU sees at 0x8000.</summary>
        public int VramBank;

        /// <summary>OPRI: 0 = sprite priority by OAM index (CGB), 1 = by X coordinate (DMG).</summary>
        public int Opri;

        /// <summary>Eight palettes of four little-endian BGR555 colours each.</summary>
        public readonly byte[] BgPaletteRam = new byte[64];
        public readonly byte[] ObjPaletteRam = new byte[64];

        private byte _bcps;
        private byte _ocps;

        private int _dot;
        private int _mode = 2;
        private int _windowLine;
        private bool _statLine;

        /// <summary>Set when a frame completes so the host knows to present.</summary>
        public bool FrameReady { get; set; }

        private readonly Bus _bus;

        public Ppu(Bus bus)
        {
            _bus = bus;

            // The colour boot ROM leaves the background palettes white.
            for (int i = 0; i < BgPaletteRam.Length; i++) BgPaletteRam[i] = 0xFF;
            for (int i = 1; i < BgPaletteRam.Length; i += 2) BgPaletteRam[i] = 0x7F;
        }

        private bool LcdEnabled => (Lcdc & 0x80) != 0;
        private bool Cgb => _bus.CgbMode;

        /// <summary>True between the end of drawing and the start of the next line.</summary>
        public bool InHBlank => LcdEnabled && _mode == 0 && Ly < ScreenHeight;

        // ---- CPU access ------------------------------------------------------

        public byte ReadVram(ushort addr) => Vram[(Cgb ? VramBank * 0x2000 : 0) + (addr - 0x8000)];

        public void WriteVram(ushort addr, byte value) => Vram[(Cgb ? VramBank * 0x2000 : 0) + (addr - 0x8000)] = value;

        public byte ReadBcps() => (byte)(_bcps | 0x40);
        public byte ReadOcps() => (byte)(_ocps | 0x40);
        public void WriteBcps(byte value) => _bcps = (byte)(value & 0xBF);
        public void WriteOcps(byte value) => _ocps = (byte)(value & 0xBF);
        public byte ReadBcpd() => BgPaletteRam[_bcps & 0x3F];
        public byte ReadOcpd() => ObjPaletteRam[_ocps & 0x3F];

        public void WriteBcpd(byte value)
        {
            BgPaletteRam[_bcps & 0x3F] = value;
            if ((_bcps & 0x80) != 0) _bcps = (byte)(0x80 | ((_bcps + 1) & 0x3F));
        }

        public void WriteOcpd(byte value)
        {
            ObjPaletteRam[_ocps & 0x3F] = value;
            if ((_ocps & 0x80) != 0) _ocps = (byte)(0x80 | ((_ocps + 1) & 0x3F));
        }

        public byte ReadStat()
        {
            // Low three bits are read-only status; bit 7 always reads 1.
            byte lycFlag = (byte)(Ly == Lyc ? 0x04 : 0x00);
            return (byte)((Stat & 0x78) | lycFlag | (_mode & 3) | 0x80);
        }

        public void WriteStat(byte value)
        {
            Stat = (byte)(value & 0x78);
            UpdateStatLine();
        }

        /// <summary>Power-on state, for running a boot ROM: LCD off, palettes clear.</summary>
        public void PowerOn()
        {
            Lcdc = 0x00;
            Stat = 0x80;
            Bgp = Obp0 = Obp1 = 0x00;
            Ly = 0;
            _dot = 0;
            _mode = 0;
            _windowLine = 0;
        }

        public void WriteLcdc(byte value)
        {
            bool wasEnabled = LcdEnabled;
            Lcdc = value;

            if (wasEnabled && !LcdEnabled)
            {
                // Turning the LCD off resets the timing state and blanks the panel.
                Ly = 0;
                _dot = 0;
                _mode = 0;
                _windowLine = 0;
                Array.Clear(Framebuffer, 0, Framebuffer.Length);
                Array.Clear(PaletteLayer, 0, PaletteLayer.Length);
                for (int i = 0; i < ColorFramebuffer.Length; i++) ColorFramebuffer[i] = 0x7FFF;
                FrameReady = true;
            }
            else if (!wasEnabled && LcdEnabled)
            {
                _dot = 0;
                Ly = 0;
                _mode = 2;
                _windowLine = 0;
                UpdateStatLine();
            }
        }

        public void Step(int cycles)
        {
            if (!LcdEnabled) return;

            _dot += cycles;

            while (_dot >= DotsPerLine)
            {
                _dot -= DotsPerLine;
                Ly++;

                if (Ly == LinesPerFrame)
                {
                    Ly = 0;
                    _windowLine = 0;
                }

                if (Ly == ScreenHeight)
                {
                    _bus.RequestInterrupt(Bus.InterruptVBlank);
                    FrameReady = true;
                }

                UpdateStatLine();
            }

            int newMode;
            if (Ly >= ScreenHeight) newMode = 1;
            else if (_dot < OamScanDots) newMode = 2;
            else if (_dot < OamScanDots + DrawDots) newMode = 3;
            else newMode = 0;

            if (newMode != _mode)
            {
                // The line is drawn on the 3 -> 0 edge, so anything the game wrote
                // during OAM scan and drawing is already accounted for.
                bool enteringHBlank = newMode == 0 && Ly < ScreenHeight;
                if (enteringHBlank) RenderScanline();
                _mode = newMode;
                UpdateStatLine();
                if (enteringHBlank) _bus.OnHBlank();
            }
        }

        /// <summary>
        /// STAT raises its interrupt on the rising edge of the OR of all enabled
        /// sources; holding two sources true must not fire twice.
        /// </summary>
        private void UpdateStatLine()
        {
            bool line = false;
            if ((Stat & 0x40) != 0 && Ly == Lyc) line = true;
            if ((Stat & 0x20) != 0 && _mode == 2) line = true;
            if ((Stat & 0x10) != 0 && _mode == 1) line = true;
            if ((Stat & 0x08) != 0 && _mode == 0) line = true;

            if (line && !_statLine) _bus.RequestInterrupt(Bus.InterruptLcdStat);
            _statLine = line;
        }

        private static byte Shade(byte palette, int colorIndex)
        {
            return (byte)((palette >> (colorIndex * 2)) & 0x03);
        }

        private static ushort PaletteColor(byte[] ram, int palette, int colorIndex)
        {
            int offset = palette * 8 + colorIndex * 2;
            return (ushort)((ram[offset] | (ram[offset + 1] << 8)) & 0x7FFF);
        }

        private void RenderScanline()
        {
            if (Cgb)
            {
                RenderScanlineCgb();
                return;
            }

            int rowStart = Ly * ScreenWidth;

            if ((Lcdc & 0x01) == 0)
            {
                // BG/window disabled on DMG means a blank white line.
                for (int x = 0; x < ScreenWidth; x++)
                {
                    _bgIndices[x] = 0;
                    Framebuffer[rowStart + x] = 0;
                    PaletteLayer[rowStart + x] = 0;
                }
            }
            else
            {
                RenderBackground(rowStart);
            }

            if ((Lcdc & 0x02) != 0) RenderSprites(rowStart);
        }

        private void RenderBackground(int rowStart)
        {
            bool windowEnabled = (Lcdc & 0x20) != 0 && Wy <= Ly && Wx <= 166;
            bool windowDrawn = false;

            int bgMapBase = (Lcdc & 0x08) != 0 ? 0x1C00 : 0x1800;
            int winMapBase = (Lcdc & 0x40) != 0 ? 0x1C00 : 0x1800;
            bool unsignedTiles = (Lcdc & 0x10) != 0;

            for (int x = 0; x < ScreenWidth; x++)
            {
                bool inWindow = windowEnabled && x >= Wx - 7;

                int mapBase, texX, texY;
                if (inWindow)
                {
                    windowDrawn = true;
                    texX = x - (Wx - 7);
                    texY = _windowLine;
                    mapBase = winMapBase;
                }
                else
                {
                    texX = (Scx + x) & 0xFF;
                    texY = (Scy + Ly) & 0xFF;
                    mapBase = bgMapBase;
                }

                int tileIndexAddr = mapBase + (texY / 8) * 32 + (texX / 8);
                byte tileId = Vram[tileIndexAddr];

                int tileAddr = unsignedTiles
                    ? tileId * 16
                    : 0x1000 + (sbyte)tileId * 16;

                int lineOffset = (texY % 8) * 2;
                byte lo = Vram[tileAddr + lineOffset];
                byte hi = Vram[tileAddr + lineOffset + 1];

                int bit = 7 - (texX % 8);
                int colorIndex = ((hi >> bit) & 1) << 1 | ((lo >> bit) & 1);

                _bgIndices[x] = (byte)colorIndex;
                Framebuffer[rowStart + x] = Shade(Bgp, colorIndex);
                PaletteLayer[rowStart + x] = 0;
            }

            if (windowDrawn) _windowLine++;
        }

        private int CollectLineSprites(int spriteHeight, bool sortByX)
        {
            // OAM scan keeps at most the first 10 sprites that intersect this line.
            int count = 0;
            for (int i = 0; i < 40 && count < 10; i++)
            {
                int spriteY = Oam[i * 4] - 16;
                if (Ly >= spriteY && Ly < spriteY + spriteHeight)
                    _lineSprites[count++] = i;
            }

            if (!sortByX) return count; // already in OAM order, which is CGB priority

            // On DMG the smaller X wins; equal X falls back to the lower OAM index.
            // Sorting ascending lets the first non-transparent hit win outright.
            for (int i = 1; i < count; i++)
            {
                int current = _lineSprites[i];
                int j = i - 1;
                while (j >= 0 && IsLowerPriority(_lineSprites[j], current))
                {
                    _lineSprites[j + 1] = _lineSprites[j];
                    j--;
                }
                _lineSprites[j + 1] = current;
            }

            return count;
        }

        private void RenderSprites(int rowStart)
        {
            int spriteHeight = (Lcdc & 0x04) != 0 ? 16 : 8;
            int count = CollectLineSprites(spriteHeight, sortByX: true);

            for (int x = 0; x < ScreenWidth; x++)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = _lineSprites[i];
                    int spriteX = Oam[index * 4 + 1] - 8;
                    if (x < spriteX || x >= spriteX + 8) continue;

                    int spriteY = Oam[index * 4] - 16;
                    byte tileId = Oam[index * 4 + 2];
                    byte attr = Oam[index * 4 + 3];

                    bool flipX = (attr & 0x20) != 0;
                    bool flipY = (attr & 0x40) != 0;
                    bool behindBg = (attr & 0x80) != 0;

                    if (spriteHeight == 16) tileId &= 0xFE;

                    int row = Ly - spriteY;
                    if (flipY) row = spriteHeight - 1 - row;

                    int tileAddr = tileId * 16 + row * 2;
                    byte lo = Vram[tileAddr];
                    byte hi = Vram[tileAddr + 1];

                    int column = x - spriteX;
                    int bit = flipX ? column : 7 - column;
                    int colorIndex = ((hi >> bit) & 1) << 1 | ((lo >> bit) & 1);

                    if (colorIndex == 0) continue; // transparent
                    if (behindBg && _bgIndices[x] != 0) continue;

                    bool useObp1 = (attr & 0x10) != 0;
                    Framebuffer[rowStart + x] = Shade(useObp1 ? Obp1 : Obp0, colorIndex);
                    PaletteLayer[rowStart + x] = (byte)(useObp1 ? 2 : 1);
                    break;
                }
            }
        }

        private bool IsLowerPriority(int a, int b)
        {
            int ax = Oam[a * 4 + 1];
            int bx = Oam[b * 4 + 1];
            if (ax != bx) return ax > bx;
            return a > b;
        }

        // ---- Game Boy Color rendering -----------------------------------------

        private void RenderScanlineCgb()
        {
            int rowStart = Ly * ScreenWidth;

            RenderBackgroundCgb(rowStart);
            if ((Lcdc & 0x02) != 0) RenderSpritesCgb(rowStart);
        }

        /// <summary>
        /// Same walk as the DMG background, but every map entry has an attribute byte in
        /// VRAM bank 1: palette, tile bank, flips and a priority bit. LCDC bit 0 no longer
        /// blanks the background on a Game Boy Color; it only takes away its priority.
        /// </summary>
        private void RenderBackgroundCgb(int rowStart)
        {
            bool windowEnabled = (Lcdc & 0x20) != 0 && Wy <= Ly && Wx <= 166;
            bool windowDrawn = false;

            int bgMapBase = (Lcdc & 0x08) != 0 ? 0x1C00 : 0x1800;
            int winMapBase = (Lcdc & 0x40) != 0 ? 0x1C00 : 0x1800;
            bool unsignedTiles = (Lcdc & 0x10) != 0;

            for (int x = 0; x < ScreenWidth; x++)
            {
                bool inWindow = windowEnabled && x >= Wx - 7;

                int mapBase, texX, texY;
                if (inWindow)
                {
                    windowDrawn = true;
                    texX = x - (Wx - 7);
                    texY = _windowLine;
                    mapBase = winMapBase;
                }
                else
                {
                    texX = (Scx + x) & 0xFF;
                    texY = (Scy + Ly) & 0xFF;
                    mapBase = bgMapBase;
                }

                int mapAddr = mapBase + (texY / 8) * 32 + (texX / 8);
                byte tileId = Vram[mapAddr];
                byte attr = Vram[0x2000 + mapAddr];

                int palette = attr & 0x07;
                int bank = (attr & 0x08) != 0 ? 0x2000 : 0;
                bool flipX = (attr & 0x20) != 0;
                bool flipY = (attr & 0x40) != 0;

                int tileAddr = unsignedTiles
                    ? tileId * 16
                    : 0x1000 + (sbyte)tileId * 16;

                int tileRow = texY % 8;
                if (flipY) tileRow = 7 - tileRow;

                byte lo = Vram[bank + tileAddr + tileRow * 2];
                byte hi = Vram[bank + tileAddr + tileRow * 2 + 1];

                int column = texX % 8;
                int bit = flipX ? column : 7 - column;
                int colorIndex = ((hi >> bit) & 1) << 1 | ((lo >> bit) & 1);

                _bgIndices[x] = (byte)colorIndex;
                _bgPriority[x] = (attr & 0x80) != 0;
                ColorFramebuffer[rowStart + x] = PaletteColor(BgPaletteRam, palette, colorIndex);
            }

            if (windowDrawn) _windowLine++;
        }

        private void RenderSpritesCgb(int rowStart)
        {
            int spriteHeight = (Lcdc & 0x04) != 0 ? 16 : 8;
            int count = CollectLineSprites(spriteHeight, sortByX: Opri != 0);

            // LCDC bit 0 clear on a Game Boy Color puts every sprite above the background.
            bool bgMasterPriority = (Lcdc & 0x01) != 0;

            for (int x = 0; x < ScreenWidth; x++)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = _lineSprites[i];
                    int spriteX = Oam[index * 4 + 1] - 8;
                    if (x < spriteX || x >= spriteX + 8) continue;

                    int spriteY = Oam[index * 4] - 16;
                    byte tileId = Oam[index * 4 + 2];
                    byte attr = Oam[index * 4 + 3];

                    bool flipX = (attr & 0x20) != 0;
                    bool flipY = (attr & 0x40) != 0;
                    bool behindBg = (attr & 0x80) != 0;
                    int bank = (attr & 0x08) != 0 ? 0x2000 : 0;
                    int palette = attr & 0x07;

                    if (spriteHeight == 16) tileId &= 0xFE;

                    int row = Ly - spriteY;
                    if (flipY) row = spriteHeight - 1 - row;

                    int tileAddr = bank + tileId * 16 + row * 2;
                    byte lo = Vram[tileAddr];
                    byte hi = Vram[tileAddr + 1];

                    int column = x - spriteX;
                    int bit = flipX ? column : 7 - column;
                    int colorIndex = ((hi >> bit) & 1) << 1 | ((lo >> bit) & 1);

                    if (colorIndex == 0) continue; // transparent

                    // The highest-priority opaque sprite decides the pixel, even if the
                    // background then wins over it -- lower sprites never show through.
                    if (bgMasterPriority && _bgIndices[x] != 0 && (behindBg || _bgPriority[x])) break;

                    ColorFramebuffer[rowStart + x] = PaletteColor(ObjPaletteRam, palette, colorIndex);
                    break;
                }
            }
        }
    }
}
