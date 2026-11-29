#nullable disable
using System;
using System.IO;

namespace Retrotrauma.Emulator
{
    public enum MbcKind
    {
        None,
        Mbc1,
        Mbc2,
        Mbc3,
        Mbc5
    }

    /// <summary>
    /// Cartridge ROM/RAM plus the memory bank controller. Battery-backed carts persist
    /// their RAM next to the ROM as a .sav file, in the same layout every other emulator
    /// uses, so saves are portable in and out of this mod.
    /// </summary>
    public sealed class Cartridge
    {
        private readonly byte[] _rom;
        private readonly byte[] _ram;
        private readonly MbcKind _kind;
        private readonly bool _hasBattery;
        private readonly bool _hasRtc;
        private readonly int _romBanks;
        private readonly int _ramBanks;

        private int _romBank = 1;
        private int _ramBank;
        private bool _ramEnabled;
        private bool _advancedBanking; // MBC1 mode select (0x6000-0x7FFF)

        // MBC3 real-time clock. Held as a running offset from wall clock so the
        // in-game clock keeps ticking across sessions like the real hardware.
        private readonly byte[] _rtc = new byte[5];
        private readonly byte[] _rtcLatched = new byte[5];
        private int _rtcRegister = -1;
        private byte _lastLatchWrite = 0xFF;
        private DateTime _rtcBase = DateTime.UtcNow;

        public string Title { get; }
        public string SavePath { get; private set; }
        public bool HasBattery => _hasBattery;

        /// <summary>Header byte 0x143: 0x80 = Game Boy Color enhanced, 0xC0 = Game Boy Color only.</summary>
        public byte CgbFlag => _rom[0x143];

        /// <summary>True for cartridges that run in colour on a Game Boy Color.</summary>
        public bool SupportsCgb => (CgbFlag & 0x80) != 0;

        /// <summary>Raw header access, for things like the colourise palette lookup.</summary>
        public byte HeaderByte(int address) => _rom[address];

        public Cartridge(byte[] rom, string savePath = null)
        {
            if (rom == null) throw new ArgumentNullException(nameof(rom));
            if (rom.Length < 0x150)
                throw new InvalidDataException($"ROM is only {rom.Length} bytes; not a Game Boy ROM.");

            _rom = rom;
            SavePath = savePath;

            var title = new char[16];
            int titleLen = 0;
            for (int i = 0; i < 16; i++)
            {
                byte b = rom[0x134 + i];
                if (b == 0) break;
                if (b < 0x20 || b > 0x7E) break;
                title[titleLen++] = (char)b;
            }
            Title = new string(title, 0, titleLen).Trim();

            byte cartType = rom[0x147];
            switch (cartType)
            {
                case 0x00:
                case 0x08:
                case 0x09:
                    _kind = MbcKind.None;
                    break;
                case 0x01:
                case 0x02:
                case 0x03:
                    _kind = MbcKind.Mbc1;
                    break;
                case 0x05:
                case 0x06:
                    _kind = MbcKind.Mbc2;
                    break;
                case 0x0F:
                case 0x10:
                case 0x11:
                case 0x12:
                case 0x13:
                    _kind = MbcKind.Mbc3;
                    break;
                case 0x19:
                case 0x1A:
                case 0x1B:
                case 0x1C:
                case 0x1D:
                case 0x1E:
                    _kind = MbcKind.Mbc5;
                    break;
                default:
                    throw new NotSupportedException(
                        $"Cartridge type 0x{cartType:X2} is not supported (supported: ROM only, MBC1, MBC2, MBC3, MBC5).");
            }

            _hasBattery = cartType == 0x03 || cartType == 0x06 || cartType == 0x09
                          || cartType == 0x0F || cartType == 0x10 || cartType == 0x13
                          || cartType == 0x1B || cartType == 0x1E;
            _hasRtc = cartType == 0x0F || cartType == 0x10;

            _romBanks = 2 << rom[0x148];

            if (_kind == MbcKind.Mbc2)
            {
                // MBC2 has 512 x 4 bits of RAM built into the controller.
                _ramBanks = 1;
                _ram = new byte[512];
            }
            else
            {
                switch (rom[0x149])
                {
                    case 0x02: _ramBanks = 1; break;
                    case 0x03: _ramBanks = 4; break;
                    case 0x04: _ramBanks = 16; break;
                    case 0x05: _ramBanks = 8; break;
                    default: _ramBanks = 0; break;
                }
                _ram = new byte[Math.Max(1, _ramBanks) * 0x2000];
            }

            LoadBatteryRam();
        }

        public static Cartridge FromFile(string romPath, string saveDirectory = null)
        {
            byte[] rom = File.ReadAllBytes(romPath);
            string dir = string.IsNullOrEmpty(saveDirectory)
                ? Path.GetDirectoryName(Path.GetFullPath(romPath))
                : saveDirectory;
            string save = Path.Combine(dir, Path.GetFileNameWithoutExtension(romPath) + ".sav");
            return new Cartridge(rom, save);
        }

        // ---- ROM ---------------------------------------------------------

        public byte ReadRom(ushort addr)
        {
            int bank;
            if (addr < 0x4000)
            {
                // MBC1 in advanced mode maps the high bank bits over the low region too.
                bank = (_kind == MbcKind.Mbc1 && _advancedBanking) ? (_ramBank << 5) : 0;
            }
            else
            {
                bank = _romBank;
            }

            bank &= _romBanks - 1;
            int offset = bank * 0x4000 + (addr & 0x3FFF);
            return offset < _rom.Length ? _rom[offset] : (byte)0xFF;
        }

        public void WriteRom(ushort addr, byte value)
        {
            switch (_kind)
            {
                case MbcKind.None:
                    break;

                case MbcKind.Mbc1:
                    if (addr < 0x2000)
                    {
                        _ramEnabled = (value & 0x0F) == 0x0A;
                    }
                    else if (addr < 0x4000)
                    {
                        int low = value & 0x1F;
                        if (low == 0) low = 1; // bank 0 is not selectable, it aliases to 1
                        _romBank = (_romBank & 0x60) | low;
                    }
                    else if (addr < 0x6000)
                    {
                        _ramBank = value & 0x03;
                        _romBank = (_romBank & 0x1F) | (_ramBank << 5);
                    }
                    else
                    {
                        _advancedBanking = (value & 1) != 0;
                    }
                    break;

                case MbcKind.Mbc2:
                    // Bit 8 of the address selects between RAM enable and ROM bank.
                    if (addr < 0x4000)
                    {
                        if ((addr & 0x0100) == 0)
                        {
                            _ramEnabled = (value & 0x0F) == 0x0A;
                        }
                        else
                        {
                            int bank = value & 0x0F;
                            _romBank = bank == 0 ? 1 : bank;
                        }
                    }
                    break;

                case MbcKind.Mbc3:
                    if (addr < 0x2000)
                    {
                        _ramEnabled = (value & 0x0F) == 0x0A;
                    }
                    else if (addr < 0x4000)
                    {
                        int bank = value & 0x7F;
                        _romBank = bank == 0 ? 1 : bank;
                    }
                    else if (addr < 0x6000)
                    {
                        if (value <= 0x03)
                        {
                            _ramBank = value;
                            _rtcRegister = -1;
                        }
                        else if (value >= 0x08 && value <= 0x0C)
                        {
                            _rtcRegister = value - 0x08;
                        }
                    }
                    else
                    {
                        // 0 -> 1 latches the current time into the readable registers.
                        if (_lastLatchWrite == 0x00 && value == 0x01) LatchRtc();
                        _lastLatchWrite = value;
                    }
                    break;

                case MbcKind.Mbc5:
                    if (addr < 0x2000)
                    {
                        _ramEnabled = (value & 0x0F) == 0x0A;
                    }
                    else if (addr < 0x3000)
                    {
                        _romBank = (_romBank & 0x100) | value;
                    }
                    else if (addr < 0x4000)
                    {
                        _romBank = (_romBank & 0xFF) | ((value & 1) << 8);
                    }
                    else if (addr < 0x6000)
                    {
                        _ramBank = value & 0x0F;
                    }
                    break;
            }
        }

        // ---- Cartridge RAM -----------------------------------------------

        public byte ReadRam(ushort addr)
        {
            if (!_ramEnabled) return 0xFF;

            if (_kind == MbcKind.Mbc3 && _rtcRegister >= 0)
                return _rtcLatched[_rtcRegister];

            if (_kind == MbcKind.Mbc2)
            {
                // Only the low nibble exists; the high nibble reads back as 1s.
                return (byte)(_ram[addr & 0x01FF] | 0xF0);
            }

            if (_ramBanks == 0) return 0xFF;
            int offset = EffectiveRamBank() * 0x2000 + (addr & 0x1FFF);
            return offset < _ram.Length ? _ram[offset] : (byte)0xFF;
        }

        public void WriteRam(ushort addr, byte value)
        {
            if (!_ramEnabled) return;

            if (_kind == MbcKind.Mbc3 && _rtcRegister >= 0)
            {
                _rtc[_rtcRegister] = value;
                _rtcLatched[_rtcRegister] = value;
                return;
            }

            if (_kind == MbcKind.Mbc2)
            {
                _ram[addr & 0x01FF] = (byte)(value & 0x0F);
                return;
            }

            if (_ramBanks == 0) return;
            int offset = EffectiveRamBank() * 0x2000 + (addr & 0x1FFF);
            if (offset < _ram.Length) _ram[offset] = value;
        }

        private int EffectiveRamBank()
        {
            if (_kind == MbcKind.Mbc1 && !_advancedBanking) return 0;
            return _ramBanks == 0 ? 0 : _ramBank & (_ramBanks - 1);
        }

        // ---- RTC ---------------------------------------------------------

        private void LatchRtc()
        {
            if (!_hasRtc)
            {
                Array.Copy(_rtc, _rtcLatched, 5);
                return;
            }

            TimeSpan elapsed = DateTime.UtcNow - _rtcBase;
            long totalSeconds = (long)elapsed.TotalSeconds;

            _rtcLatched[0] = (byte)(totalSeconds % 60);
            _rtcLatched[1] = (byte)(totalSeconds / 60 % 60);
            _rtcLatched[2] = (byte)(totalSeconds / 3600 % 24);
            long days = totalSeconds / 86400;
            _rtcLatched[3] = (byte)(days & 0xFF);
            // Bit 0 is day counter bit 8; bit 7 is the overflow flag past 511 days.
            int dayHigh = (int)((days >> 8) & 0x01);
            if (days > 511) dayHigh |= 0x80;
            _rtcLatched[4] = (byte)dayHigh;
        }

        // ---- Battery save ------------------------------------------------

        public void LoadBatteryRam()
        {
            if (!_hasBattery || string.IsNullOrEmpty(SavePath)) return;
            try
            {
                if (!File.Exists(SavePath)) return;
                byte[] data = File.ReadAllBytes(SavePath);
                Array.Copy(data, _ram, Math.Min(data.Length, _ram.Length));
                if (_hasRtc && data.Length >= _ram.Length + 8)
                {
                    long unix = BitConverter.ToInt64(data, _ram.Length);
                    _rtcBase = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix);
                }
            }
            catch (Exception)
            {
                // A corrupt or unreadable .sav must not stop the game from booting.
            }
        }

        public void SaveBatteryRam()
        {
            if (!_hasBattery || string.IsNullOrEmpty(SavePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(SavePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                if (_hasRtc)
                {
                    var buffer = new byte[_ram.Length + 8];
                    Array.Copy(_ram, buffer, _ram.Length);
                    long unix = (long)(_rtcBase - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    Array.Copy(BitConverter.GetBytes(unix), 0, buffer, _ram.Length, 8);
                    File.WriteAllBytes(SavePath, buffer);
                }
                else
                {
                    File.WriteAllBytes(SavePath, _ram);
                }
            }
            catch (Exception)
            {
                // Losing a save is bad but crashing the raid is worse.
            }
        }
    }
}
