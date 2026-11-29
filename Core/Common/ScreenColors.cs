#nullable disable
using System;
using Retrotrauma.Emulator;

namespace Retrotrauma.Common
{
    /// <summary>How original Game Boy (DMG) games are coloured.</summary>
    public enum DmgPalette
    {
        /// <summary>The original DMG's green LCD.</summary>
        DmgGreen,

        /// <summary>Game Boy Pocket-style neutral grey.</summary>
        PocketGrey,

        /// <summary>Flat monochrome.</summary>
        Monochrome,

        /// <summary>
        /// What a Game Boy Color does with an original cartridge: a per-game palette from
        /// the colour boot ROM's table (Tetris gets its own), with separate background and
        /// sprite colours.
        /// </summary>
        GbcColourise
    }

    /// <summary>
    /// Turns the core's framebuffers into packed RGBA pixels. Packed as R | G &lt;&lt; 8 |
    /// B &lt;&lt; 16 | A &lt;&lt; 24, which is MonoGame's Color layout, so the host can upload
    /// the array straight into a texture. Free of any game reference so the harness can
    /// test it.
    /// </summary>
    public sealed class ScreenColors
    {
        private static uint[] _rawLut;
        private static uint[] _correctedLut;

        /// <summary>12 colours: background 0-3, OBJ0 4-7, OBJ1 8-11, already packed.</summary>
        private readonly uint[] _dmgColors = new uint[12];

        public DmgPalette Palette { get; }
        public bool ColorCorrection { get; }

        public ScreenColors(DmgPalette palette, bool colorCorrection, Cartridge cartridge)
        {
            Palette = palette;
            ColorCorrection = colorCorrection;

            if (palette == DmgPalette.GbcColourise)
            {
                ushort[] colors = CgbColourise.PaletteFor(cartridge);
                for (int i = 0; i < 12; i++) _dmgColors[i] = FromBgr555(colors[i], colorCorrection);
            }
            else
            {
                uint[] shades = FixedShades(palette);
                for (int i = 0; i < 12; i++) _dmgColors[i] = shades[i & 3];
            }
        }

        /// <summary>Fills <paramref name="destination"/> (160*144) from whichever framebuffer the mode uses.</summary>
        public void Convert(GameBoy gb, uint[] destination)
        {
            int count = Ppu.ScreenWidth * Ppu.ScreenHeight;

            if (gb.Mode == HardwareMode.Cgb)
            {
                uint[] lut = Lut(ColorCorrection);
                ushort[] source = gb.ColorFramebuffer;
                for (int i = 0; i < count; i++) destination[i] = lut[source[i]];
                return;
            }

            byte[] shades = gb.Framebuffer;
            byte[] layers = gb.PaletteLayer;
            for (int i = 0; i < count; i++) destination[i] = _dmgColors[layers[i] * 4 + shades[i]];
        }

        public static uint Pack(byte r, byte g, byte b) => (uint)(r | (g << 8) | (b << 16) | (0xFF << 24));

        public static uint FromBgr555(ushort color, bool correct) => Lut(correct)[color & 0x7FFF];

        private static uint[] Lut(bool correct)
        {
            if (correct) return _correctedLut ??= BuildLut(true);
            return _rawLut ??= BuildLut(false);
        }

        /// <summary>
        /// Raw colours stretch 5 bits to 8. Corrected colours mix the channels the way the
        /// Game Boy Color's LCD bleeds them and cap the brightness, which tames the
        /// oversaturated raw values into what the screen actually looked like. The mix is
        /// the widely used one from Near's higan/bsnes.
        /// </summary>
        private static uint[] BuildLut(bool correct)
        {
            var lut = new uint[0x8000];
            for (int c = 0; c < 0x8000; c++)
            {
                int r = c & 0x1F;
                int g = (c >> 5) & 0x1F;
                int b = (c >> 10) & 0x1F;

                if (correct)
                {
                    int cr = Math.Min(960, r * 26 + g * 4 + b * 2) >> 2;
                    int cg = Math.Min(960, g * 24 + b * 8) >> 2;
                    int cb = Math.Min(960, r * 6 + g * 4 + b * 22) >> 2;
                    lut[c] = Pack((byte)cr, (byte)cg, (byte)cb);
                }
                else
                {
                    lut[c] = Pack((byte)((r << 3) | (r >> 2)), (byte)((g << 3) | (g >> 2)), (byte)((b << 3) | (b >> 2)));
                }
            }
            return lut;
        }

        /// <summary>Shade 0 (lightest) to 3 (darkest) for the fixed DMG palettes.</summary>
        public static uint[] FixedShades(DmgPalette palette)
        {
            switch (palette)
            {
                case DmgPalette.PocketGrey:
                    return new[] { Pack(0xC4, 0xCF, 0xA1), Pack(0x8B, 0x95, 0x6D), Pack(0x4D, 0x53, 0x3C), Pack(0x1F, 0x1F, 0x1F) };
                case DmgPalette.Monochrome:
                    return new[] { Pack(0xFF, 0xFF, 0xFF), Pack(0xAA, 0xAA, 0xAA), Pack(0x55, 0x55, 0x55), Pack(0x00, 0x00, 0x00) };
                default:
                    return new[] { Pack(0x9B, 0xBC, 0x0F), Pack(0x8B, 0xAC, 0x0F), Pack(0x30, 0x62, 0x30), Pack(0x0F, 0x38, 0x0F) };
            }
        }
    }

    /// <summary>
    /// The Game Boy Color boot ROM's automatic colouring of original cartridges. Nintendo
    /// titles are recognised by the sum of their 16 title bytes (plus the 4th letter where
    /// two titles collide); everything else gets the default palette.
    /// </summary>
    public static class CgbColourise
    {
        /// <summary>The table's first entry is the default, used for unrecognised and non-Nintendo games.</summary>
        private const int DefaultEntry = 0;

        /// <summary>Which palette combination the boot ROM would pick for this cartridge.</summary>
        public static int CombinationFor(Cartridge cartridge)
        {
            if (cartridge == null || !IsNintendo(cartridge)) return CgbPaletteData.PalettePerChecksum[DefaultEntry];

            int checksum = 0;
            for (int i = 0; i < 16; i++) checksum += cartridge.HeaderByte(0x134 + i);
            checksum &= 0xFF;

            byte fourth = cartridge.HeaderByte(0x134 + 3);

            byte[] sums = CgbPaletteData.TitleChecksums;
            for (int i = 0; i < sums.Length; i++)
            {
                if (sums[i] != checksum) continue;

                if (i >= CgbPaletteData.FirstChecksumWithDuplicate)
                {
                    char expected = CgbPaletteData.DuplicateFourthLetters[i - CgbPaletteData.FirstChecksumWithDuplicate];
                    if (fourth != expected) continue;
                }

                return CgbPaletteData.PalettePerChecksum[i];
            }

            return CgbPaletteData.PalettePerChecksum[DefaultEntry];
        }

        /// <summary>12 BGR555 colours: background 0-3, OBJ0 4-7, OBJ1 8-11.</summary>
        public static ushort[] PaletteFor(Cartridge cartridge)
        {
            int combination = CombinationFor(cartridge);
            int obj0 = CgbPaletteData.Combinations[combination * 3];
            int obj1 = CgbPaletteData.Combinations[combination * 3 + 1];
            int bg = CgbPaletteData.Combinations[combination * 3 + 2];

            var result = new ushort[12];
            for (int i = 0; i < 4; i++)
            {
                result[i] = CgbPaletteData.Colors[bg + i];
                result[4 + i] = CgbPaletteData.Colors[obj0 + i];
                result[8 + i] = CgbPaletteData.Colors[obj1 + i];
            }
            return result;
        }

        /// <summary>The boot ROM only colourises games Nintendo published.</summary>
        private static bool IsNintendo(Cartridge cartridge)
        {
            byte oldLicensee = cartridge.HeaderByte(0x14B);
            if (oldLicensee == 0x01) return true;
            if (oldLicensee != 0x33) return false;
            return cartridge.HeaderByte(0x144) == (byte)'0' && cartridge.HeaderByte(0x145) == (byte)'1';
        }
    }
}
