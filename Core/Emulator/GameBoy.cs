#nullable disable
using System;
using System.IO;

namespace Retrotrauma.Emulator
{
    /// <summary>Which console the core behaves as.</summary>
    public enum HardwareMode
    {
        /// <summary>The original Game Boy: four shades, one VRAM and one WRAM bank.</summary>
        Dmg,

        /// <summary>The Game Boy Color running a colour cartridge.</summary>
        Cgb
    }

    /// <summary>
    /// Front end for the emulated console: load a ROM, push input, pull frames.
    /// Deliberately free of any Barotrauma reference so the core can be compiled and
    /// exercised headlessly outside the game.
    /// </summary>
    public sealed class GameBoy
    {
        /// <summary>T-cycles in one full 154-line frame (~59.7 fps), at normal speed.</summary>
        public const int CyclesPerFrame = 70224;

        private readonly Bus _bus;
        private readonly Cpu _cpu;

        public Cartridge Cartridge => _bus.Cartridge;
        public Apu Apu => _bus.Apu;
        public HardwareMode Mode => _bus.Mode;

        /// <summary>Exposed for the headless test harness; the game never touches these.</summary>
        public Cpu Cpu => _cpu;
        public Bus Bus => _bus;

        /// <summary>DMG mode: 160x144 shades, 0 = lightest .. 3 = darkest.</summary>
        public byte[] Framebuffer => _bus.Ppu.Framebuffer;

        /// <summary>
        /// DMG mode: which palette each pixel came from (0 = background/window, 1 = OBP0,
        /// 2 = OBP1). Lets the host colourise original Game Boy games the way a Game Boy
        /// Color does, without the core having to know anything about colour.
        /// </summary>
        public byte[] PaletteLayer => _bus.Ppu.PaletteLayer;

        /// <summary>CGB mode: 160x144 raw 15-bit BGR555 colours, straight out of palette RAM.</summary>
        public ushort[] ColorFramebuffer => _bus.Ppu.ColorFramebuffer;

        /// <summary>True when this machine started from a boot ROM (logo and chime) rather than skipping it.</summary>
        public bool BootedFromBootRom { get; }

        /// <param name="mode">Null picks automatically from the cartridge header.</param>
        /// <param name="bootRom">
        /// Optional boot ROM for the chosen mode: 256 bytes for DMG, 2304 for CGB. Anything
        /// else (or null) skips straight to the cartridge with post-boot register values.
        /// </param>
        public GameBoy(Cartridge cartridge, int audioSampleRate = 48000, HardwareMode? mode = null, byte[] bootRom = null)
        {
            HardwareMode resolved = mode ?? PickMode(cartridge);
            _bus = new Bus(cartridge, audioSampleRate, resolved);

            if (IsValidBootRom(bootRom, resolved))
            {
                _bus.AttachBootRom(bootRom);
                BootedFromBootRom = true;
            }

            _cpu = new Cpu(_bus);
        }

        public const int DmgBootRomSize = 0x100;
        public const int CgbBootRomSize = 0x900;

        /// <summary>A boot ROM is only usable by the console it was made for.</summary>
        public static bool IsValidBootRom(byte[] bootRom, HardwareMode mode)
        {
            if (bootRom == null) return false;
            return mode == HardwareMode.Cgb ? bootRom.Length == CgbBootRomSize : bootRom.Length == DmgBootRomSize;
        }

        /// <summary>Colour cartridges run as a Game Boy Color; everything else as the original.</summary>
        public static HardwareMode PickMode(Cartridge cartridge)
        {
            return cartridge != null && cartridge.SupportsCgb ? HardwareMode.Cgb : HardwareMode.Dmg;
        }

        public static GameBoy FromFile(string romPath, string saveDirectory = null, int audioSampleRate = 48000)
        {
            return new GameBoy(Cartridge.FromFile(romPath, saveDirectory), audioSampleRate);
        }

        public void SetInput(JoypadButton buttons)
        {
            _bus.Joypad.SetState(buttons);
        }

        /// <summary>Runs until the PPU finishes a frame, with a hard cycle ceiling as a backstop.</summary>
        public void RunFrame()
        {
            _bus.Ppu.FrameReady = false;

            // Counted in PPU (normal-speed) cycles, so double speed costs twice the
            // instructions for the same amount of emulated time.
            int budget = CyclesPerFrame * 2;
            int spent = 0;

            while (!_bus.Ppu.FrameReady && spent < budget)
            {
                int cycles = _cpu.Step();
                spent += _bus.Step(cycles);
            }

            // With the LCD switched off no frame ever completes, so burn one frame's
            // worth of time to keep the emulated clock advancing at the right rate.
            if (!_bus.Ppu.FrameReady)
            {
                while (spent < CyclesPerFrame)
                {
                    int cycles = _cpu.Step();
                    spent += _bus.Step(cycles);
                }
            }
        }

        public void SaveBatteryRam() => _bus.Cartridge.SaveBatteryRam();

        /// <summary>Power-cycles the console: CPU registers back to their post-boot state.</summary>
        public void Reset()
        {
            _cpu.Reset();
        }
    }
}
