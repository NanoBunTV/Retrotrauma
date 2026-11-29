#nullable disable
using System;

namespace Retrotrauma.Emulator
{
    /// <summary>Memory map, I/O registers and component clocking.</summary>
    public sealed class Bus
    {
        public const int InterruptVBlank = 0;
        public const int InterruptLcdStat = 1;
        public const int InterruptTimer = 2;
        public const int InterruptSerial = 3;
        public const int InterruptJoypad = 4;

        // Eight 4 KiB banks on the Game Boy Color; the original only ever uses the first two.
        private readonly byte[] _wram = new byte[0x8000];
        private readonly byte[] _hram = new byte[0x7F];

        public readonly Cartridge Cartridge;
        public readonly Ppu Ppu;
        public readonly GameBoyTimer Timer;
        public readonly Joypad Joypad;
        public readonly Apu Apu;
        public readonly HardwareMode Mode;

        public byte IE;
        public byte IF = 0xE1;

        /// <summary>Everything the ROM pushes out of the link port. Test ROMs report here.</summary>
        public readonly System.Text.StringBuilder SerialLog = new System.Text.StringBuilder();

        private byte _serialData;
        private byte _serialControl;
        private byte _dmaSource;

        // ---- Game Boy Color registers -------------------------------------

        private int _wramBank = 1;      // SVBK, 1..7 at 0xD000
        private bool _doubleSpeed;      // KEY1 bit 7
        private bool _speedSwitchArmed; // KEY1 bit 0

        private int _hdmaSource;
        private int _hdmaDest;
        private bool _hdmaActive;       // an HBlank DMA is in progress
        private int _hdmaBlocksLeft;    // 16-byte blocks still to copy

        // ---- Boot ROM ------------------------------------------------------

        private byte[] _bootRom;

        /// <summary>True until the boot ROM writes FF50 and hands over to the cartridge.</summary>
        public bool BootRomActive { get; private set; }

        public bool CgbMode => Mode == HardwareMode.Cgb;
        public bool DoubleSpeed => _doubleSpeed;

        public Bus(Cartridge cartridge, int audioSampleRate, HardwareMode mode = HardwareMode.Dmg)
        {
            Cartridge = cartridge;
            Mode = mode;
            Ppu = new Ppu(this);
            Timer = new GameBoyTimer(this);
            Joypad = new Joypad(this);
            Apu = new Apu(audioSampleRate);
        }

        /// <summary>
        /// Maps a boot ROM over the cartridge and puts the hardware in its power-on state
        /// rather than the post-boot one, so the boot ROM can do its own setup. Call before
        /// the CPU is created. DMG boot ROMs are 256 bytes (0x0000-0x00FF); CGB ones are
        /// 2304 bytes and also cover 0x0200-0x08FF, leaving the cartridge header visible.
        /// </summary>
        public void AttachBootRom(byte[] bootRom)
        {
            _bootRom = bootRom;
            BootRomActive = true;
            IF = 0xE0;
            Timer.PowerOn();
            Ppu.PowerOn();
        }

        public void RequestInterrupt(int index)
        {
            IF |= (byte)(1 << index);
        }

        /// <summary>
        /// Advances everything by one instruction's worth of CPU cycles and returns how much
        /// emulated time that was at normal speed. In double speed the CPU and timer run at
        /// twice the rate while the PPU and APU keep their normal clock, so they get half.
        /// </summary>
        public int Step(int cycles)
        {
            Timer.Step(cycles);

            int normal = _doubleSpeed ? cycles >> 1 : cycles;
            Ppu.Step(normal);
            Apu.Step(normal);
            return normal;
        }

        /// <summary>
        /// The STOP instruction. On a Game Boy Color with KEY1 armed it toggles double speed;
        /// otherwise it is treated as a no-op, as every commercial game only uses it for that.
        /// </summary>
        public void Stop()
        {
            if (!CgbMode || !_speedSwitchArmed) return;
            _doubleSpeed = !_doubleSpeed;
            _speedSwitchArmed = false;
        }

        public byte Read(ushort addr)
        {
            if (BootRomActive && (addr < 0x100 || (addr >= 0x200 && addr < _bootRom.Length))) return _bootRom[addr];
            if (addr < 0x8000) return Cartridge.ReadRom(addr);
            if (addr < 0xA000) return Ppu.ReadVram(addr);
            if (addr < 0xC000) return Cartridge.ReadRam(addr);
            if (addr < 0xD000) return _wram[addr - 0xC000];
            if (addr < 0xE000) return _wram[WramBankOffset + addr - 0xD000];
            if (addr < 0xF000) return _wram[addr - 0xE000]; // echo RAM
            if (addr < 0xFE00) return _wram[WramBankOffset + addr - 0xF000];
            if (addr < 0xFEA0) return Ppu.Oam[addr - 0xFE00];
            if (addr < 0xFF00) return 0x00;                 // unusable region
            if (addr < 0xFF80) return ReadIo(addr);
            if (addr < 0xFFFF) return _hram[addr - 0xFF80];
            return IE;
        }

        public void Write(ushort addr, byte value)
        {
            if (addr < 0x8000) { Cartridge.WriteRom(addr, value); return; }
            if (addr < 0xA000) { Ppu.WriteVram(addr, value); return; }
            if (addr < 0xC000) { Cartridge.WriteRam(addr, value); return; }
            if (addr < 0xD000) { _wram[addr - 0xC000] = value; return; }
            if (addr < 0xE000) { _wram[WramBankOffset + addr - 0xD000] = value; return; }
            if (addr < 0xF000) { _wram[addr - 0xE000] = value; return; }
            if (addr < 0xFE00) { _wram[WramBankOffset + addr - 0xF000] = value; return; }
            if (addr < 0xFEA0) { Ppu.Oam[addr - 0xFE00] = value; return; }
            if (addr < 0xFF00) return;
            if (addr < 0xFF80) { WriteIo(addr, value); return; }
            if (addr < 0xFFFF) { _hram[addr - 0xFF80] = value; return; }
            IE = value;
        }

        private int WramBankOffset => (CgbMode ? _wramBank : 1) * 0x1000;

        private byte ReadIo(ushort addr)
        {
            switch (addr)
            {
                case 0xFF00: return Joypad.Read();
                case 0xFF01: return _serialData;
                case 0xFF02: return (byte)(_serialControl | 0x7E);
                case 0xFF04: return Timer.Div;
                case 0xFF05: return Timer.Tima;
                case 0xFF06: return Timer.Tma;
                case 0xFF07: return Timer.Tac;
                case 0xFF0F: return (byte)(IF | 0xE0);

                case 0xFF40: return Ppu.Lcdc;
                case 0xFF41: return Ppu.ReadStat();
                case 0xFF42: return Ppu.Scy;
                case 0xFF43: return Ppu.Scx;
                case 0xFF44: return Ppu.Ly;
                case 0xFF45: return Ppu.Lyc;
                case 0xFF46: return _dmaSource;
                case 0xFF47: return Ppu.Bgp;
                case 0xFF48: return Ppu.Obp0;
                case 0xFF49: return Ppu.Obp1;
                case 0xFF4A: return Ppu.Wy;
                case 0xFF4B: return Ppu.Wx;
            }

            if (CgbMode)
            {
                switch (addr)
                {
                    case 0xFF4D: return (byte)((_doubleSpeed ? 0x80 : 0x00) | (_speedSwitchArmed ? 0x01 : 0x00) | 0x7E);
                    case 0xFF4F: return (byte)(Ppu.VramBank | 0xFE);
                    case 0xFF55: return _hdmaActive ? (byte)((_hdmaBlocksLeft - 1) & 0x7F) : (byte)0xFF;
                    case 0xFF68: return Ppu.ReadBcps();
                    case 0xFF69: return Ppu.ReadBcpd();
                    case 0xFF6A: return Ppu.ReadOcps();
                    case 0xFF6B: return Ppu.ReadOcpd();
                    case 0xFF6C: return (byte)(Ppu.Opri | 0xFE);
                    case 0xFF70: return (byte)(_wramBank | 0xF8);
                    case 0xFF76: return 0x00; // PCM12
                    case 0xFF77: return 0x00; // PCM34
                }
            }

            if (addr >= 0xFF10 && addr <= 0xFF3F) return Apu.ReadRegister(addr);
            return 0xFF;
        }

        private void WriteIo(ushort addr, byte value)
        {
            switch (addr)
            {
                case 0xFF00: Joypad.Write(value); return;
                case 0xFF01: _serialData = value; return;
                case 0xFF02:
                    _serialControl = value;
                    // No link cable: a transfer request completes instantly against
                    // open bus so games that poll for it do not hang. The outgoing byte
                    // is logged because test ROMs report their results over the link port.
                    if ((value & 0x81) == 0x81)
                    {
                        SerialLog.Append((char)_serialData);
                        _serialData = 0xFF;
                        _serialControl &= 0x7F;
                        RequestInterrupt(InterruptSerial);
                    }
                    return;
                case 0xFF04: Timer.WriteDiv(); return;
                case 0xFF05: Timer.Tima = value; return;
                case 0xFF06: Timer.Tma = value; return;
                case 0xFF07: Timer.WriteTac(value); return;
                case 0xFF0F: IF = (byte)(value & 0x1F); return;
                case 0xFF50:
                    // Any non-zero write unmaps the boot ROM for good.
                    if (value != 0) BootRomActive = false;
                    return;

                case 0xFF40: Ppu.WriteLcdc(value); return;
                case 0xFF41: Ppu.WriteStat(value); return;
                case 0xFF42: Ppu.Scy = value; return;
                case 0xFF43: Ppu.Scx = value; return;
                case 0xFF44: return; // LY is read-only
                case 0xFF45: Ppu.Lyc = value; return;
                case 0xFF46: DoOamDma(value); return;
                case 0xFF47: Ppu.Bgp = value; return;
                case 0xFF48: Ppu.Obp0 = value; return;
                case 0xFF49: Ppu.Obp1 = value; return;
                case 0xFF4A: Ppu.Wy = value; return;
                case 0xFF4B: Ppu.Wx = value; return;
            }

            if (CgbMode)
            {
                switch (addr)
                {
                    case 0xFF4D: _speedSwitchArmed = (value & 0x01) != 0; return;
                    case 0xFF4F: Ppu.VramBank = value & 0x01; return;
                    case 0xFF51: _hdmaSource = (_hdmaSource & 0x00FF) | (value << 8); return;
                    case 0xFF52: _hdmaSource = (_hdmaSource & 0xFF00) | (value & 0xF0); return;
                    case 0xFF53: _hdmaDest = (_hdmaDest & 0x00FF) | ((value & 0x1F) << 8); return;
                    case 0xFF54: _hdmaDest = (_hdmaDest & 0xFF00) | (value & 0xF0); return;
                    case 0xFF55: WriteHdma(value); return;
                    case 0xFF68: Ppu.WriteBcps(value); return;
                    case 0xFF69: Ppu.WriteBcpd(value); return;
                    case 0xFF6A: Ppu.WriteOcps(value); return;
                    case 0xFF6B: Ppu.WriteOcpd(value); return;
                    case 0xFF6C: Ppu.Opri = value & 0x01; return;
                    case 0xFF70:
                        _wramBank = value & 0x07;
                        if (_wramBank == 0) _wramBank = 1;
                        return;
                }
            }

            if (addr >= 0xFF10 && addr <= 0xFF3F) Apu.WriteRegister(addr, value);
        }

        /// <summary>
        /// OAM DMA, performed instantly. Real hardware takes 160 M-cycles during which
        /// only HRAM is accessible, but games always park in an HRAM wait loop for
        /// exactly that long, so completing early is indistinguishable.
        /// </summary>
        private void DoOamDma(byte value)
        {
            _dmaSource = value;
            ushort source = (ushort)(value << 8);
            for (int i = 0; i < 0xA0; i++)
                Ppu.Oam[i] = Read((ushort)(source + i));
        }

        // ---- VRAM DMA (Game Boy Color) -------------------------------------

        /// <summary>
        /// HDMA5. Bit 7 clear starts a general-purpose transfer that completes at once (or,
        /// while an HBlank transfer is running, cancels it); bit 7 set starts an HBlank
        /// transfer that moves 16 bytes at the start of each HBlank.
        /// </summary>
        private void WriteHdma(byte value)
        {
            int blocks = (value & 0x7F) + 1;

            if ((value & 0x80) == 0)
            {
                if (_hdmaActive)
                {
                    _hdmaActive = false;
                    return;
                }

                for (int i = 0; i < blocks; i++) CopyHdmaBlock();
                return;
            }

            _hdmaActive = true;
            _hdmaBlocksLeft = blocks;

            // Started during HBlank, the first block goes straight away.
            if (Ppu.InHBlank) OnHBlank();
        }

        /// <summary>Called by the PPU as each visible line enters HBlank.</summary>
        internal void OnHBlank()
        {
            if (!_hdmaActive) return;

            CopyHdmaBlock();
            _hdmaBlocksLeft--;
            if (_hdmaBlocksLeft <= 0) _hdmaActive = false;
        }

        private void CopyHdmaBlock()
        {
            for (int i = 0; i < 16; i++)
            {
                byte b = Read((ushort)(_hdmaSource + i));
                Ppu.WriteVram((ushort)(0x8000 + ((_hdmaDest + i) & 0x1FFF)), b);
            }

            _hdmaSource = (_hdmaSource + 16) & 0xFFFF;
            _hdmaDest = (_hdmaDest + 16) & 0x1FFF;
        }
    }
}
