using Retrotrauma.Common;
using Retrotrauma.Emulator;

namespace CoreHarness;

/// <summary>
/// Headless exercise of the emulator core. Two modes:
///   (no args)      run the built-in micro-tests
///   --rom &lt;path&gt;   boot a real ROM, run frames, print link-port output and a frame dump
/// The second mode is how test ROMs (which report over the link port) get verified.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--audio")
            return AudioProfile(args[1], args.Length >= 3 && int.TryParse(args[2], out int af) ? af : 1200);

        if (args.Length >= 2 && args[0] == "--rom")
            return RunRom(args);

        CpuTests();
        PpuTests();
        TimerTests();
        CartridgeTests();
        BorderGeometryTests();
        HighScoreTests();
        CgbTests();
        ColorTests();
        RealRomTests();
        BundledRomTests();
        BootRomTests();

        Console.WriteLine();
        Console.WriteLine($"passed {_passed}, failed {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    // ---- Assertions ------------------------------------------------------

    private static void Check(string name, bool condition, string detail = "")
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  ok   {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL {name} {detail}");
        }
    }

    private static void CheckEqual(string name, int expected, int actual)
    {
        Check(name, expected == actual, $"(expected 0x{expected:X}, got 0x{actual:X})");
    }

    // ---- Test scaffolding -------------------------------------------------

    /// <summary>Builds a minimal 32 KiB ROM-only cartridge with <paramref name="code"/> at 0x0100.</summary>
    private static GameBoy Machine(params byte[] code)
    {
        var rom = new byte[0x8000];
        rom[0x147] = 0x00; // ROM only
        rom[0x148] = 0x00; // 32 KiB
        rom[0x149] = 0x00; // no RAM
        Array.Copy(code, 0, rom, 0x100, code.Length);
        return new GameBoy(new Cartridge(rom));
    }

    private static void Run(GameBoy gb, int instructions)
    {
        for (int i = 0; i < instructions; i++)
        {
            int cycles = gb.Cpu.Step();
            gb.Bus.Step(cycles);
        }
    }

    private static bool Flag(GameBoy gb, byte mask) => (gb.Cpu.F & mask) != 0;

    private const byte FZ = 0x80, FN = 0x40, FH = 0x20, FC = 0x10;

    // ---- CPU --------------------------------------------------------------

    private static void CpuTests()
    {
        Console.WriteLine("CPU");

        // DAA after a BCD addition that carries out of the low nibble.
        var gb = Machine(0x3E, 0x05, 0xC6, 0x05, 0x27); // LD A,5 / ADD A,5 / DAA
        Run(gb, 3);
        CheckEqual("DAA 05+05 = 10", 0x10, gb.Cpu.A);
        Check("DAA 05+05 clears C", !Flag(gb, FC));

        // 99 + 01 in BCD must wrap to 00 with carry set.
        gb = Machine(0x3E, 0x99, 0xC6, 0x01, 0x27);
        Run(gb, 3);
        CheckEqual("DAA 99+01 = 00", 0x00, gb.Cpu.A);
        Check("DAA 99+01 sets C", Flag(gb, FC));
        Check("DAA 99+01 sets Z", Flag(gb, FZ));

        // DAA after a subtraction takes the N path.
        gb = Machine(0x3E, 0x10, 0xD6, 0x01, 0x27); // LD A,0x10 / SUB 1 / DAA
        Run(gb, 3);
        CheckEqual("DAA 10-01 = 09", 0x09, gb.Cpu.A);

        // LD HL,SP+e8 flags come from the low byte, and Z is always cleared.
        gb = Machine(0x31, 0xF8, 0xFF, 0xF8, 0x08); // LD SP,0xFFF8 / LD HL,SP+8
        Run(gb, 2);
        CheckEqual("LD HL,SP+8 result", 0x0000, (gb.Cpu.H << 8) | gb.Cpu.L);
        Check("LD HL,SP+8 sets H", Flag(gb, FH));
        Check("LD HL,SP+8 sets C", Flag(gb, FC));
        Check("LD HL,SP+8 clears Z", !Flag(gb, FZ));

        // ADD HL,rr half-carries out of bit 11 and leaves Z alone.
        gb = Machine(0x21, 0xFF, 0x0F, 0x01, 0x01, 0x00, 0x09); // LD HL,0x0FFF / LD BC,1 / ADD HL,BC
        Run(gb, 3);
        CheckEqual("ADD HL,BC result", 0x1000, (gb.Cpu.H << 8) | gb.Cpu.L);
        Check("ADD HL,BC sets H", Flag(gb, FH));
        Check("ADD HL,BC clears C", !Flag(gb, FC));

        // INC must not disturb the carry flag.
        gb = Machine(0x37, 0x3E, 0xFF, 0x3C); // SCF / LD A,0xFF / INC A
        Run(gb, 3);
        CheckEqual("INC A wraps", 0x00, gb.Cpu.A);
        Check("INC A keeps C", Flag(gb, FC));
        Check("INC A sets H", Flag(gb, FH));
        Check("INC A sets Z", Flag(gb, FZ));

        // RLCA always clears Z, even when the result is zero.
        gb = Machine(0xAF, 0x07); // XOR A / RLCA
        Run(gb, 2);
        Check("RLCA clears Z on zero result", !Flag(gb, FZ));

        // CB SWAP
        gb = Machine(0x3E, 0xAB, 0xCB, 0x37); // LD A,0xAB / SWAP A
        Run(gb, 2);
        CheckEqual("SWAP A", 0xBA, gb.Cpu.A);

        // CB BIT sets H and leaves C untouched.
        gb = Machine(0x37, 0x3E, 0x01, 0xCB, 0x47); // SCF / LD A,1 / BIT 0,A
        Run(gb, 3);
        Check("BIT 0,A clears Z when bit set", !Flag(gb, FZ));
        Check("BIT sets H", Flag(gb, FH));
        Check("BIT keeps C", Flag(gb, FC));

        // SBC with carry in.
        gb = Machine(0x37, 0x3E, 0x10, 0xDE, 0x01); // SCF / LD A,0x10 / SBC A,1
        Run(gb, 3);
        CheckEqual("SBC A,1 with carry", 0x0E, gb.Cpu.A);
        Check("SBC sets N", Flag(gb, FN));

        // The HALT bug: with IME clear and an interrupt already pending, the byte after
        // HALT is fetched twice, so INC A runs twice.
        gb = Machine(
            0xF3,             // DI
            0x3E, 0x01,       // LD A,1
            0xE0, 0xFF,       // LDH (0xFFFF),A  -> IE = 1
            0xE0, 0x0F,       // LDH (0xFF0F),A  -> IF = 1
            0xAF,             // XOR A
            0x76,             // HALT
            0x3C);            // INC A
        Run(gb, 8);
        CheckEqual("HALT bug double-executes next opcode", 0x02, gb.Cpu.A);

        // EI is delayed by one instruction, then the interrupt vectors to 0x40.
        gb = Machine(
            0x3E, 0x01,       // LD A,1
            0xE0, 0xFF,       // IE = 1
            0xE0, 0x0F,       // IF = 1
            0xFB,             // EI
            0x00);            // NOP
        Run(gb, 5);
        Check("EI does not fire immediately", gb.Cpu.PC != 0x0040);
        Run(gb, 1);
        CheckEqual("VBlank vectors to 0x40", 0x0040, gb.Cpu.PC);
        Check("interrupt dispatch clears IME", !gb.Cpu.Ime);
        CheckEqual("interrupt dispatch clears IF bit", 0x00, gb.Bus.IF & 0x01);

        // CALL then RET round-trips through the stack.
        gb = Machine(0x31, 0xFE, 0xFF, 0xCD, 0x0A, 0x01); // LD SP,0xFFFE / CALL 0x010A
        Run(gb, 2);
        CheckEqual("CALL jumps", 0x010A, gb.Cpu.PC);
        CheckEqual("CALL pushes return address", 0x0106, (gb.Bus.Read((ushort)(gb.Cpu.SP + 1)) << 8) | gb.Bus.Read(gb.Cpu.SP));

        // Conditional jump not taken must still consume the operand bytes.
        gb = Machine(0xAF, 0xC2, 0x00, 0x20); // XOR A (sets Z) / JP NZ,0x2000
        Run(gb, 2);
        CheckEqual("untaken JP NZ falls through", 0x0104, gb.Cpu.PC);

        // PUSH/POP AF must mask off the low nibble of F.
        gb = Machine(0x01, 0xFF, 0xFF, 0x31, 0xFE, 0xFF, 0xC5, 0xF1); // LD BC,0xFFFF / LD SP / PUSH BC / POP AF
        Run(gb, 4);
        CheckEqual("POP AF masks unused flag bits", 0xF0, gb.Cpu.F);
    }

    // ---- PPU --------------------------------------------------------------

    private static void PpuTests()
    {
        Console.WriteLine("PPU");

        // The ROM just spins; the display is driven entirely by direct register pokes.
        var gb = Machine(0x18, 0xFE); // JR -2

        // Tile 1 = solid colour 3.
        for (int i = 0; i < 16; i++)
            gb.Bus.Write((ushort)(0x8010 + i), 0xFF);

        // Tile 2 = solid colour 1 (low bitplane only).
        for (int i = 0; i < 16; i += 2)
        {
            gb.Bus.Write((ushort)(0x8020 + i), 0xFF);
            gb.Bus.Write((ushort)(0x8020 + i + 1), 0x00);
        }

        gb.Bus.Write(0x9800, 1); // top-left tile -> tile 1
        gb.Bus.Write(0x9801, 2); // next tile across -> tile 2

        gb.Bus.Write(0xFF47, 0xE4); // BGP: identity mapping 0,1,2,3
        gb.Bus.Write(0xFF42, 0);    // SCY
        gb.Bus.Write(0xFF43, 0);    // SCX
        gb.Bus.Write(0xFF40, 0x91); // LCD on, BG on, tile data at 0x8000

        gb.RunFrame();

        CheckEqual("BG tile 1 renders shade 3", 3, gb.Framebuffer[0]);
        CheckEqual("BG tile 2 renders shade 1", 1, gb.Framebuffer[8]);

        // A non-identity palette must remap the shades.
        gb.Bus.Write(0xFF47, 0x1B); // colour 3 -> 0, colour 1 -> 2
        gb.RunFrame();
        CheckEqual("BGP remaps colour 3", 0, gb.Framebuffer[0]);
        CheckEqual("BGP remaps colour 1", 2, gb.Framebuffer[8]);

        // Scrolling by one tile should bring the second tile to the left edge.
        gb.Bus.Write(0xFF47, 0xE4);
        gb.Bus.Write(0xFF43, 8);
        gb.RunFrame();
        CheckEqual("SCX scrolls the background", 1, gb.Framebuffer[0]);

        // A sprite drawn over the background.
        gb.Bus.Write(0xFF43, 0);
        gb.Bus.Write(0xFE00, 16 + 0); // Y = screen line 0
        gb.Bus.Write(0xFE01, 8 + 0);  // X = screen column 0
        gb.Bus.Write(0xFE02, 1);      // tile 1 (solid colour 3)
        gb.Bus.Write(0xFE03, 0x00);   // OBP0, in front of BG
        gb.Bus.Write(0xFF48, 0x1B);   // OBP0 maps colour 3 -> 0
        gb.Bus.Write(0xFF40, 0x93);   // + OBJ enable
        gb.RunFrame();
        CheckEqual("sprite draws over background", 0, gb.Framebuffer[0]);

        // With the priority bit set the sprite hides behind non-zero BG pixels.
        gb.Bus.Write(0xFE03, 0x80);
        gb.RunFrame();
        CheckEqual("sprite priority bit puts it behind BG", 3, gb.Framebuffer[0]);

        // LY should advance and a frame should complete.
        Check("frame completes", gb.Framebuffer.Length == 160 * 144);

        // Turning the LCD off blanks the panel.
        gb.Bus.Write(0xFF40, 0x13);
        gb.RunFrame();
        CheckEqual("LCD off blanks the screen", 0, gb.Framebuffer[0]);
    }

    // ---- Timer ------------------------------------------------------------

    private static void TimerTests()
    {
        Console.WriteLine("Timer");

        var gb = Machine(0x18, 0xFE); // JR -2
        gb.Bus.Write(0xFF06, 0x00);   // TMA
        gb.Bus.Write(0xFF05, 0x00);   // TIMA
        gb.Bus.Write(0xFF07, 0x05);   // TAC: enabled, 262144 Hz -> every 16 T-cycles

        gb.Bus.Write(0xFF04, 0x00);   // reset DIV so the phase is known
        gb.Bus.Timer.Step(16 * 10);
        CheckEqual("TIMA ticks every 16 cycles at 262 kHz", 10, gb.Bus.Timer.Tima);

        // Slowest rate: 4096 Hz is one tick per 1024 cycles. Measured as a delta because
        // the DIV write below can legitimately produce a tick of its own (see next test).
        gb = Machine(0x18, 0xFE);
        gb.Bus.Write(0xFF07, 0x04);
        gb.Bus.Write(0xFF04, 0x00);
        byte before = gb.Bus.Timer.Tima;
        gb.Bus.Timer.Step(1024 * 3);
        CheckEqual("TIMA ticks every 1024 cycles at 4 kHz", 3, gb.Bus.Timer.Tima - before);

        // Writing DIV resets the shared counter, and if the selected bit was high that
        // counts as a falling edge -- so the write itself ticks TIMA. Real hardware does
        // this and a few games depend on it.
        gb = Machine(0x18, 0xFE);
        gb.Bus.Write(0xFF05, 0x00);
        gb.Bus.Write(0xFF07, 0x04); // 4 kHz -> watches counter bit 9
        gb.Bus.Write(0xFF04, 0x00); // known phase: counter = 0
        gb.Bus.Timer.Step(512);     // counter = 512, so bit 9 is now high
        byte beforeReset = gb.Bus.Timer.Tima;
        gb.Bus.Write(0xFF04, 0x00); // reset DIV -> bit 9 falls
        CheckEqual("writing DIV with the selected bit high ticks TIMA", 1, gb.Bus.Timer.Tima - beforeReset);

        // Overflow reloads from TMA and raises the timer interrupt.
        gb = Machine(0x18, 0xFE);
        gb.Bus.Write(0xFF06, 0xF0);
        gb.Bus.Write(0xFF05, 0xFF);
        gb.Bus.Write(0xFF07, 0x05);
        gb.Bus.Write(0xFF04, 0x00);
        gb.Bus.IF = 0;
        gb.Bus.Timer.Step(16);
        CheckEqual("TIMA reloads from TMA", 0xF0, gb.Bus.Timer.Tima);
        CheckEqual("timer overflow raises IF bit 2", 0x04, gb.Bus.IF & 0x04);

        // A disabled timer must not advance.
        gb = Machine(0x18, 0xFE);
        gb.Bus.Write(0xFF07, 0x00);
        gb.Bus.Write(0xFF05, 0x00);
        gb.Bus.Timer.Step(100000);
        CheckEqual("disabled timer does not tick", 0, gb.Bus.Timer.Tima);
    }

    // ---- Cartridge --------------------------------------------------------

    private static void CartridgeTests()
    {
        Console.WriteLine("Cartridge");

        // 128 KiB MBC1 cart where byte 0 of every bank is that bank's number.
        var rom = new byte[0x20000];
        rom[0x147] = 0x01; // MBC1
        rom[0x148] = 0x03; // 128 KiB -> 8 banks
        rom[0x149] = 0x00;
        for (int bank = 0; bank < 8; bank++)
            rom[bank * 0x4000] = (byte)(0xA0 + bank);
        rom[0x100] = 0x18; rom[0x101] = 0xFE;

        var cart = new Cartridge(rom);
        CheckEqual("MBC1 defaults to bank 1", 0xA1, cart.ReadRom(0x4000));

        cart.WriteRom(0x2000, 3);
        CheckEqual("MBC1 switches to bank 3", 0xA3, cart.ReadRom(0x4000));

        cart.WriteRom(0x2000, 0); // bank 0 is not selectable, it aliases to 1
        CheckEqual("MBC1 bank 0 aliases to 1", 0xA1, cart.ReadRom(0x4000));

        CheckEqual("MBC1 bank 0 region is fixed", 0xA0, cart.ReadRom(0x0000));

        // Cartridge RAM is inaccessible until it is explicitly enabled.
        var ramRom = new byte[0x8000];
        ramRom[0x147] = 0x03; // MBC1 + RAM + battery
        ramRom[0x148] = 0x00;
        ramRom[0x149] = 0x02; // 8 KiB
        var ramCart = new Cartridge(ramRom);

        ramCart.WriteRam(0xA000, 0x42);
        CheckEqual("cart RAM reads 0xFF while disabled", 0xFF, ramCart.ReadRam(0xA000));

        ramCart.WriteRom(0x0000, 0x0A); // enable RAM
        ramCart.WriteRam(0xA000, 0x42);
        CheckEqual("cart RAM round-trips once enabled", 0x42, ramCart.ReadRam(0xA000));

        // MBC5 uses a 9-bit ROM bank split across two registers.
        var big = new byte[0x80000];
        big[0x147] = 0x19; // MBC5
        big[0x148] = 0x05; // 512 KiB -> 32 banks
        for (int bank = 0; bank < 32; bank++)
            big[bank * 0x4000] = (byte)bank;
        var mbc5 = new Cartridge(big);
        mbc5.WriteRom(0x2000, 20);
        CheckEqual("MBC5 selects bank 20", 20, mbc5.ReadRom(0x4000));
        mbc5.WriteRom(0x2000, 0);
        CheckEqual("MBC5 can select bank 0", 0, mbc5.ReadRom(0x4000));

        BatterySaveTests();
    }

    /// <summary>
    /// With no save directory given, a battery cart must put its .sav right next to the
    /// ROM -- that is what keeps the deployed mod folder self-contained.
    /// </summary>
    private static void BatterySaveTests()
    {
        string workDir = Path.Combine(Path.GetTempPath(), "RetrotraumaTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);

        try
        {
            var rom = new byte[0x8000];
            rom[0x147] = 0x03; // MBC1 + RAM + battery
            rom[0x148] = 0x00;
            rom[0x149] = 0x02; // 8 KiB
            rom[0x100] = 0x18; rom[0x101] = 0xFE;

            string romPath = Path.Combine(workDir, "battery.gb");
            File.WriteAllBytes(romPath, rom);

            // No save directory -> alongside the ROM.
            var cart = Cartridge.FromFile(romPath, null);
            string expected = Path.Combine(workDir, "battery.sav");
            Check("save path defaults next to the ROM",
                string.Equals(cart.SavePath, expected, StringComparison.OrdinalIgnoreCase),
                $"(expected {expected}, got {cart.SavePath})");

            cart.WriteRom(0x0000, 0x0A); // enable RAM
            cart.WriteRam(0xA000, 0x5A);
            cart.WriteRam(0xA001, 0xC3);
            cart.SaveBatteryRam();

            Check("save file is written", File.Exists(expected));

            var reloaded = Cartridge.FromFile(romPath, null);
            reloaded.WriteRom(0x0000, 0x0A);
            CheckEqual("battery RAM survives a reload", 0x5A, reloaded.ReadRam(0xA000));
            CheckEqual("battery RAM survives a reload (2)", 0xC3, reloaded.ReadRam(0xA001));

            // An explicit directory must win over the default.
            string elsewhere = Path.Combine(workDir, "saves");
            Directory.CreateDirectory(elsewhere);
            var redirected = Cartridge.FromFile(romPath, elsewhere);
            Check("explicit save directory is honoured",
                string.Equals(redirected.SavePath, Path.Combine(elsewhere, "battery.sav"),
                    StringComparison.OrdinalIgnoreCase),
                $"(got {redirected.SavePath})");
        }
        finally
        {
            try { Directory.Delete(workDir, true); } catch { /* temp dir, best effort */ }
        }
    }

    // ---- Border geometry --------------------------------------------------

    // ---- Game Boy Color -----------------------------------------------------

    /// <summary>As <see cref="Machine"/>, but the header asks for a Game Boy Color.</summary>
    private static GameBoy CgbMachine(params byte[] code)
    {
        var rom = new byte[0x8000];
        rom[0x143] = 0x80; // CGB enhanced
        Array.Copy(code, 0, rom, 0x100, code.Length);
        return new GameBoy(new Cartridge(rom));
    }

    /// <summary>Advances the bus in instruction-sized steps, as the CPU would.</summary>
    private static void Tick(Bus bus, int cycles)
    {
        for (int done = 0; done < cycles; done += 4) bus.Step(4);
    }

    private static void CgbTests()
    {
        Console.WriteLine("Game Boy Color");

        var dmg = Machine(0x00);
        var cgb = CgbMachine(0x00);
        Check("plain cartridge runs as DMG", dmg.Mode == HardwareMode.Dmg);
        Check("CGB-flagged cartridge runs as CGB", cgb.Mode == HardwareMode.Cgb);

        var cgbOnly = new byte[0x8000];
        cgbOnly[0x143] = 0xC0;
        Check("CGB-only cartridge runs as CGB", new GameBoy(new Cartridge(cgbOnly)).Mode == HardwareMode.Cgb);

        CheckEqual("CGB boots with A = 0x11", 0x11, cgb.Cpu.A);
        CheckEqual("DMG boots with A = 0x01", 0x01, dmg.Cpu.A);

        // WRAM banking: 0xD000 is a different byte in banks 2 and 3, bank 0 maps to 1.
        var bus = cgb.Bus;
        bus.Write(0xFF70, 2); bus.Write(0xD000, 0xAA);
        bus.Write(0xFF70, 3); bus.Write(0xD000, 0xBB);
        CheckEqual("WRAM bank 3 holds its own byte", 0xBB, bus.Read(0xD000));
        bus.Write(0xFF70, 2);
        CheckEqual("WRAM bank 2 kept its byte", 0xAA, bus.Read(0xD000));
        CheckEqual("echo RAM follows the banked half", 0xAA, bus.Read(0xF000));
        bus.Write(0xFF70, 0);
        CheckEqual("SVBK 0 selects bank 1", 0xF9, bus.Read(0xFF70));

        // VRAM banking.
        bus.Write(0xFF4F, 1); bus.Write(0x8000, 0x5A);
        bus.Write(0xFF4F, 0);
        CheckEqual("VRAM bank 0 untouched by a bank 1 write", 0x00, bus.Read(0x8000));
        bus.Write(0xFF4F, 1);
        CheckEqual("VRAM bank 1 reads back", 0x5A, bus.Read(0x8000));
        CheckEqual("VBK reads back with high bits set", 0xFF, bus.Read(0xFF4F));
        bus.Write(0xFF4F, 0);

        // DMG ignores the colour registers.
        CheckEqual("DMG has no SVBK", 0xFF, dmg.Bus.Read(0xFF70));
        CheckEqual("DMG has no KEY1", 0xFF, dmg.Bus.Read(0xFF4D));

        // Palette RAM with auto-increment.
        bus.Write(0xFF68, 0x80 | 0x08); // palette 1, colour 0, auto-increment
        bus.Write(0xFF69, 0x1F);        // pure red, low byte
        bus.Write(0xFF69, 0x00);
        CheckEqual("BCPS auto-increments", 0x80 | 0x0A | 0x40, bus.Read(0xFF68));
        CheckEqual("palette RAM holds the low byte", 0x1F, bus.Ppu.BgPaletteRam[8]);
        bus.Write(0xFF68, 0x08);
        CheckEqual("BCPD reads back", 0x1F, bus.Read(0xFF69));
        bus.Write(0xFF6A, 0x3F | 0x80);
        bus.Write(0xFF6B, 0x12);
        CheckEqual("OCPS wraps at 64", 0x80 | 0x40, bus.Read(0xFF6A));

        // Double speed: arm KEY1, STOP, and the CPU now gets two cycles per PPU cycle.
        var fast = CgbMachine(0x3E, 0x01, 0xE0, 0x4D, 0x10, 0x00); // LD A,1 / LDH (4D),A / STOP
        Run(fast, 3);
        Check("STOP with KEY1 armed enters double speed", fast.Bus.DoubleSpeed);
        CheckEqual("KEY1 reports double speed and disarms", 0xFE, fast.Bus.Read(0xFF4D));
        CheckEqual("double speed halves PPU time", 4, fast.Bus.Step(8));

        var slow = CgbMachine(0x10, 0x00); // STOP without arming
        Run(slow, 1);
        Check("STOP without KEY1 keeps normal speed", !slow.Bus.DoubleSpeed);

        // General-purpose DMA: 2 blocks from 0xC100 to VRAM 0x8800.
        var dma = CgbMachine(0x00);
        for (int i = 0; i < 32; i++) dma.Bus.Write((ushort)(0xC100 + i), (byte)(i + 1));
        dma.Bus.Write(0xFF51, 0xC1); dma.Bus.Write(0xFF52, 0x00);
        dma.Bus.Write(0xFF53, 0x08); dma.Bus.Write(0xFF54, 0x00);
        dma.Bus.Write(0xFF55, 0x01);
        Check("GDMA copies every byte",
            dma.Bus.Ppu.Vram[0x0800] == 1 && dma.Bus.Ppu.Vram[0x081F] == 32 && dma.Bus.Ppu.Vram[0x0820] == 0);
        CheckEqual("HDMA5 reads 0xFF when idle", 0xFF, dma.Bus.Read(0xFF55));

        // HBlank DMA: one 16-byte block per visible line.
        var hdma = CgbMachine(0x00);
        for (int i = 0; i < 48; i++) hdma.Bus.Write((ushort)(0xC200 + i), 0x77);
        hdma.Bus.Write(0xFF51, 0xC2); hdma.Bus.Write(0xFF52, 0x00);
        hdma.Bus.Write(0xFF53, 0x10); hdma.Bus.Write(0xFF54, 0x00);
        hdma.Bus.Write(0xFF55, 0x82); // 3 blocks, HBlank mode
        CheckEqual("HBlank DMA waits for HBlank", 0x00, hdma.Bus.Ppu.Vram[0x1000]);
        Tick(hdma.Bus, 456); // one full line passes one HBlank
        Check("one block per HBlank", hdma.Bus.Ppu.Vram[0x100F] == 0x77 && hdma.Bus.Ppu.Vram[0x1010] == 0x00);
        CheckEqual("HDMA5 counts remaining blocks", 0x01, hdma.Bus.Read(0xFF55));
        Tick(hdma.Bus, 456 * 2);
        CheckEqual("HBlank DMA finishes", 0xFF, hdma.Bus.Read(0xFF55));
        CheckEqual("last block lands", 0x77, hdma.Bus.Ppu.Vram[0x102F]);

        CgbRenderTests();
    }

    /// <summary>Draws one background tile through the CGB attribute path and checks the colours.</summary>
    private static void CgbRenderTests()
    {
        var gb = CgbMachine(0x00);
        var bus = gb.Bus;
        var ppu = bus.Ppu;

        // Tile 1 in VRAM bank 1: top row is colour 1 on the left half, colour 3 on the right.
        ppu.Vram[0x2000 + 16] = 0b1111_1111;
        ppu.Vram[0x2000 + 17] = 0b0000_1111;

        // Map entry (0,0): tile 1, attribute = palette 2, bank 1.
        ppu.Vram[0x1800] = 1;
        ppu.Vram[0x2000 + 0x1800] = 0x02 | 0x08;

        void SetColor(int palette, int index, ushort c)
        {
            ppu.BgPaletteRam[palette * 8 + index * 2] = (byte)c;
            ppu.BgPaletteRam[palette * 8 + index * 2 + 1] = (byte)(c >> 8);
        }
        SetColor(2, 1, 0x001F);
        SetColor(2, 3, 0x7C00);

        // Restart the LCD so line 0 is drawn from a known point.
        bus.Write(0xFF40, 0x00);
        bus.Write(0xFF40, 0x91); // LCD on, BG on, unsigned tiles
        Tick(bus, 456);

        CheckEqual("CGB BG uses the attribute palette (left)", 0x001F, gb.ColorFramebuffer[0]);
        CheckEqual("CGB BG uses the attribute palette (right)", 0x7C00, gb.ColorFramebuffer[7]);

        // Horizontal flip swaps the halves.
        ppu.Vram[0x2000 + 0x1800] = 0x02 | 0x08 | 0x20;
        Tick(bus, 456 * 154);
        CheckEqual("CGB BG horizontal flip", 0x7C00, gb.ColorFramebuffer[0]);

        // LCDC bit 0 off does not blank the background on CGB.
        bus.Write(0xFF40, 0x90);
        Tick(bus, 456 * 154);
        CheckEqual("CGB keeps the BG with LCDC bit 0 clear", 0x7C00, gb.ColorFramebuffer[0]);
    }

    private static void ColorTests()
    {
        Console.WriteLine("Colour");

        uint white = ScreenColors.FromBgr555(0x7FFF, false);
        uint whiteCorrected = ScreenColors.FromBgr555(0x7FFF, true);
        Check("raw white is full brightness", white == ScreenColors.Pack(255, 255, 255));
        Check("corrected white is capped", whiteCorrected == ScreenColors.Pack(240, 240, 240));
        uint red = ScreenColors.FromBgr555(0x001F, true);
        Check("correction bleeds red into blue", ((red >> 16) & 0xFF) > 0 && (red & 0xFF) > ((red >> 16) & 0xFF));

        // Colourise: a non-Nintendo cartridge gets the default combination.
        var blank = new byte[0x8000];
        CheckEqual("non-Nintendo games get the default palette", 0, CgbColourise.CombinationFor(new Cartridge(blank)));

        string romPath = Path.Combine(RepositoryRoot(), "TestRoms", "rom.gb");
        if (File.Exists(romPath))
        {
            var tetris = new Cartridge(File.ReadAllBytes(romPath));
            CheckEqual("Tetris gets its own colourise combination", 3, CgbColourise.CombinationFor(tetris));

            ushort[] p = CgbColourise.PaletteFor(tetris);
            Check("Tetris colourise is white/yellow/red/black",
                p[0] == 0x7FFF && p[1] == 0x03FF && p[2] == 0x001F && p[3] == 0x0000);

            // End to end: the real Tetris boots and colourises through the host converter.
            var gb = new GameBoy(tetris);
            for (int i = 0; i < 300; i++) gb.RunFrame();
            var colors = new ScreenColors(DmgPalette.GbcColourise, false, tetris);
            var pixels = new uint[160 * 144];
            colors.Convert(gb, pixels);
            var allowed = new HashSet<uint>(p.Select(c => ScreenColors.FromBgr555(c, false)));
            var distinct = new HashSet<uint>(pixels);
            Check("colourised Tetris frame only uses its GBC palettes", distinct.All(allowed.Contains),
                $"({distinct.Count} colours)");
            Check("colourised Tetris frame is not blank", distinct.Count > 1);
        }
        else
        {
            Console.WriteLine("  skip Tetris colourise checks (TestRoms/rom.gb not found)");
        }

        // Fixed DMG palettes map shade -> colour regardless of layer.
        var green = new ScreenColors(DmgPalette.DmgGreen, true, new Cartridge(new byte[0x8000]));
        var dmgMachine = Machine(0x00);
        var outPixels = new uint[160 * 144];
        green.Convert(dmgMachine, outPixels);
        Check("DMG green shade 0", outPixels[0] == ScreenColors.FixedShades(DmgPalette.DmgGreen)[0]);
    }

    // ---- Real cartridges and bundling ---------------------------------------------

    /// <summary>Boots a ROM for a few seconds and counts the distinct colours on screen.</summary>
    private static (GameBoy Gb, int Colors) BootAndCount(string path, int frames, int pressStartAt = -1)
    {
        var gb = new GameBoy(new Cartridge(File.ReadAllBytes(path)));
        for (int i = 0; i < frames; i++)
        {
            gb.SetInput(i >= pressStartAt && i < pressStartAt + 15 ? JoypadButton.Start : JoypadButton.None);
            gb.RunFrame();
        }

        int colors = gb.Mode == HardwareMode.Cgb
            ? gb.ColorFramebuffer.Distinct().Count()
            : gb.Framebuffer.Distinct().Count();
        return (gb, colors);
    }

    private static void RealRomTests()
    {
        Console.WriteLine("Real cartridges");

        string bundled = Path.Combine(RepositoryRoot(), "ContentPackageBuilder", "Content", "ROMs");

        string doorsGbc = Path.Combine(bundled, "doors.gbc");
        if (File.Exists(doorsGbc))
        {
            var (gb, colors) = BootAndCount(doorsGbc, 300);
            Check("DOORS (GBC) runs as a Game Boy Color", gb.Mode == HardwareMode.Cgb);
            Check("DOORS (GBC) title screen is drawn in colour", colors >= 3, $"({colors} colours)");
            Check("DOORS has a battery save", gb.Cartridge.HasBattery);
        }
        else Console.WriteLine("  skip DOORS (GBC) (not found)");

        string doorsGb = Path.Combine(bundled, "doors.gb");
        if (File.Exists(doorsGb))
        {
            var (gb, shades) = BootAndCount(doorsGb, 300);
            Check("DOORS (GB) runs as an original Game Boy", gb.Mode == HardwareMode.Dmg);
            Check("DOORS (GB) title screen is drawn", shades >= 2, $"({shades} shades)");
        }
        else Console.WriteLine("  skip DOORS (GB) (not found)");

        string tetrisDx = Path.Combine(RepositoryRoot(), "TestRoms", "tetrisdx.gbc");
        if (File.Exists(tetrisDx))
        {
            var (gb, colors) = BootAndCount(tetrisDx, 600, pressStartAt: 400); // past the copyright screen
            Check("Tetris DX runs as a Game Boy Color", gb.Mode == HardwareMode.Cgb);
            Check("Tetris DX title screen is drawn in colour", colors >= 8, $"({colors} colours)");
            Check("Tetris DX is not high-score tracked (it has its own battery)", !TetrisHighScore.IsSupportedRom(File.ReadAllBytes(tetrisDx)));
        }
        else Console.WriteLine("  skip Tetris DX (TestRoms/tetrisdx.gbc not found)");
    }

    private static void BundledRomTests()
    {
        Console.WriteLine("Bundled ROMs");

        string root = Path.Combine(Path.GetTempPath(), "RetrotraumaBundle_" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "mod");
        string roms = Path.Combine(root, "roms");
        Directory.CreateDirectory(source);

        try
        {
            byte[] v1 = { 1, 2, 3 };
            byte[] v2 = { 4, 5, 6 };
            File.WriteAllBytes(Path.Combine(source, "game.gb"), v1);
            File.WriteAllBytes(Path.Combine(source, "notes.txt"), v1);

            var first = BundledRoms.Install(source, roms);
            Check("first run copies the ROM", first.Count == 1 && File.Exists(Path.Combine(roms, "game.gb")));
            Check("non-ROM files are not copied", !File.Exists(Path.Combine(roms, "notes.txt")));
            Check("second run copies nothing", BundledRoms.Install(source, roms).Count == 0);

            // The mod ships a new version: an untouched copy is updated.
            File.WriteAllBytes(Path.Combine(source, "game.gb"), v2);
            Check("an untouched copy is updated", BundledRoms.Install(source, roms).Count == 1 &&
                File.ReadAllBytes(Path.Combine(roms, "game.gb")).SequenceEqual(v2));

            // The player deletes it: it stays deleted.
            File.Delete(Path.Combine(roms, "game.gb"));
            BundledRoms.Install(source, roms);
            Check("a deleted ROM is not put back", !File.Exists(Path.Combine(roms, "game.gb")));

            // A player's own file with the same name is never overwritten.
            string roms2 = Path.Combine(root, "roms2");
            Directory.CreateDirectory(roms2);
            File.WriteAllBytes(Path.Combine(roms2, "game.gb"), v1);
            BundledRoms.Install(source, roms2);
            Check("a player's own file is kept", File.ReadAllBytes(Path.Combine(roms2, "game.gb")).SequenceEqual(v1));

            Check("a missing source folder is harmless", BundledRoms.Install(Path.Combine(root, "nope"), roms).Count == 0);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* temp dir, best effort */ }
        }
    }

    private static void BootRomTests()
    {
        Console.WriteLine("Boot ROMs");

        // Wrong-size boot ROMs are ignored and the machine skips straight to the cartridge.
        var rom = new byte[0x8000];
        var skipped = new GameBoy(new Cartridge(rom), bootRom: new byte[0x900]);
        Check("a CGB-sized boot ROM is rejected for a DMG cartridge", !skipped.BootedFromBootRom && skipped.Cpu.PC == 0x0100);

        // A tiny hand-made boot ROM: unmap itself, then the cartridge takes over at 0x0100.
        var boot = new byte[0x100];
        byte[] program = { 0x3E, 0x01, 0xE0, 0x50, 0xC3, 0x00, 0x01 }; // LD A,1 / LDH (50),A / JP 0x0100
        Array.Copy(program, boot, program.Length);
        rom[0x0000] = 0xAA; // what the cartridge has under the boot ROM
        var gb = new GameBoy(new Cartridge(rom), bootRom: boot);
        Check("boot ROM starts at 0x0000 from power-on", gb.BootedFromBootRom && gb.Cpu.PC == 0x0000 && gb.Cpu.A == 0);
        CheckEqual("boot ROM is mapped over the cartridge", 0x3E, gb.Bus.Read(0x0000));
        CheckEqual("the LCD is off at power-on", 0x00, gb.Bus.Read(0xFF40));
        Run(gb, 2);
        CheckEqual("writing FF50 unmaps the boot ROM", 0xAA, gb.Bus.Read(0x0000));
        CheckEqual("execution carries on in cartridge space", 0x0004, gb.Cpu.PC);

        // The shipped SameBoy boot ROMs hand over to the real games.
        string bios = Path.Combine(RepositoryRoot(), "ContentPackageBuilder", "Content", "ROMs", "BIOS");
        string roms = Path.Combine(RepositoryRoot(), "ContentPackageBuilder", "Content", "ROMs");
        foreach (var (romName, mode) in new[] { ("doors.gb", HardwareMode.Dmg), ("doors.gbc", HardwareMode.Cgb) })
        {
            string romPath = Path.Combine(roms, romName);
            byte[] bootRom = BundledRoms.LoadBootRom(Path.Combine(bios, ".."), mode);
            if (!File.Exists(romPath) || bootRom == null)
            {
                Console.WriteLine($"  skip boot ROM handover for {romName} (files not found)");
                continue;
            }

            var machine = new GameBoy(new Cartridge(File.ReadAllBytes(romPath)), bootRom: bootRom);
            long steps = 0;
            while (machine.Bus.BootRomActive && steps < 20_000_000)
            {
                machine.Bus.Step(machine.Cpu.Step());
                steps++;
            }
            Check($"SameBoy {mode} boot ROM hands over to {romName}", !machine.Bus.BootRomActive, $"(still booting after {steps} instructions)");
            if (mode == HardwareMode.Cgb) CheckEqual($"CGB boot ROM leaves A = 0x11 for {romName}", 0x11, machine.Cpu.A);
        }
    }

    private static void BorderGeometryTests()
    {
        Console.WriteLine("Border geometry");

        // Mirrors the real border.png: a 248x222 shell with transparent rounded corners
        // on the outside and a 160x144 screen cut-out at (44,37).
        const int w = 248, h = 222;
        var mask = new bool[w * h];

        void SetHole(int x0, int y0, int hw, int hh)
        {
            for (int y = y0; y < y0 + hh; y++)
                for (int x = x0; x < x0 + hw; x++)
                    mask[y * w + x] = true;
        }

        // Outer corner transparency, touching the image edge.
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 6 - y; x++)
            {
                mask[y * w + x] = true;
                mask[y * w + (w - 1 - x)] = true;
                mask[(h - 1 - y) * w + x] = true;
                mask[(h - 1 - y) * w + (w - 1 - x)] = true;
            }

        SetHole(44, 37, 160, 144);

        bool found = BorderGeometry.TryFindScreenHole(mask, w, h,
            out int hx, out int hy, out int hw2, out int hh2);

        Check("screen hole is found", found);
        CheckEqual("hole x", 44, hx);
        CheckEqual("hole y", 37, hy);
        CheckEqual("hole width", 160, hw2);
        CheckEqual("hole height", 144, hh2);
        Check("hole matches the Game Boy aspect", hw2 * 144 == hh2 * 160);

        // A shell with no cut-out at all must report failure rather than guess.
        var solid = new bool[w * h];
        Check("no hole reports failure",
            !BorderGeometry.TryFindScreenHole(solid, w, h, out _, out _, out _, out _));

        // Fully transparent image: everything reaches the edge, so there is no interior.
        var empty = new bool[w * h];
        for (int i = 0; i < empty.Length; i++) empty[i] = true;
        Check("edge-connected transparency is not mistaken for a screen",
            !BorderGeometry.TryFindScreenHole(empty, w, h, out _, out _, out _, out _));

        // A hole touching the edge is the silhouette, not a screen.
        var edgeHole = new bool[w * h];
        for (int y = 0; y < 50; y++)
            for (int x = 0; x < 50; x++)
                edgeHole[y * w + x] = true;
        Check("edge-touching region is excluded",
            !BorderGeometry.TryFindScreenHole(edgeHole, w, h, out _, out _, out _, out _));
    }

    // ---- High score -------------------------------------------------------

    private static void HighScoreTests()
    {
        Console.WriteLine("High score");

        // Packed BCD, least significant pair first: 0x33,0x00,0x00 is 33, which is the
        // exact pairing observed on screen while the panel read SCORE 33.
        Check("BCD 33 decodes", TetrisHighScore.TryDecodeScore(0x33, 0x00, 0x00, out int s33) && s33 == 33);
        Check("BCD 12 decodes", TetrisHighScore.TryDecodeScore(0x12, 0x00, 0x00, out int s12) && s12 == 12);
        Check("BCD 0 decodes", TetrisHighScore.TryDecodeScore(0x00, 0x00, 0x00, out int s0) && s0 == 0);

        Check("BCD carries into the middle byte",
            TetrisHighScore.TryDecodeScore(0x45, 0x23, 0x01, out int big) && big == 12345,
            "(expected 12345)");

        Check("BCD reaches the six-digit maximum",
            TetrisHighScore.TryDecodeScore(0x99, 0x99, 0x99, out int max) && max == 999999);

        // Any nibble above 9 is not a score; rejecting these is what stops garbage RAM
        // being recorded as a high score.
        Check("nibble 0xA is rejected", !TetrisHighScore.TryDecodeScore(0xAB, 0x00, 0x00, out _));
        Check("high byte garbage is rejected", !TetrisHighScore.TryDecodeScore(0x00, 0x00, 0xFF, out _));
        Check("mid byte garbage is rejected", !TetrisHighScore.TryDecodeScore(0x00, 0x1F, 0x00, out _));

        // The tracker keeps the peak, which is the final score of the last game.
        var tracker = new HighScoreTracker();
        Check("first score is a new best", tracker.Observe(120));
        Check("a lower score is not", !tracker.Observe(50));
        CheckEqual("best is retained across a new game", 120, tracker.HighScore);
        Check("beating it counts", tracker.Observe(300));
        CheckEqual("best updates", 300, tracker.HighScore);
        Check("an equal score is not a new best", !tracker.Observe(300));
        Check("an impossible score is ignored", !tracker.Observe(1000000));

        tracker.MarkClean();
        Check("clean after a flush", !tracker.Dirty);
        tracker.Observe(400);
        Check("dirty again after a new best", tracker.Dirty);

        var seeded = new HighScoreTracker(500);
        Check("a loaded best is respected", !seeded.Observe(400));

        // Garbage reads must not be able to poison the stored best.
        var guarded = new HighScoreTracker();
        guarded.Observe(0xFF, 0xFF, 0xFF);
        CheckEqual("garbage RAM cannot set a high score", 0, guarded.HighScore);

        // The ROM gate.
        string romPath = Path.Combine(RepositoryRoot(), "TestRoms", "rom.gb");
        if (File.Exists(romPath))
        {
            byte[] rom = File.ReadAllBytes(romPath);
            Check("the shipped rom.gb is recognised", TetrisHighScore.IsSupportedRom(rom));

            byte[] tampered = (byte[])rom.Clone();
            tampered[0x200] ^= 0xFF;
            Check("a modified ROM is rejected", !TetrisHighScore.IsSupportedRom(tampered));

            ScoreReadbackTest(romPath);
        }
        else
        {
            Console.WriteLine("  skip rom.gb hash checks (file not found)");
        }

        Check("a null ROM is rejected", !TetrisHighScore.IsSupportedRom(null));

        // File round-trip.
        string temp = Path.Combine(Path.GetTempPath(), "RetrotraumaScore_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string fakeRom = Path.Combine(temp, "rom.gb");
            File.WriteAllBytes(fakeRom, new byte[16]);

            string scorePath = TetrisHighScore.FilePathFor(fakeRom);
            Check("score file sits beside the ROM",
                string.Equals(scorePath, Path.Combine(temp, "rom.highscore"), StringComparison.OrdinalIgnoreCase),
                $"(got {scorePath})");

            CheckEqual("a missing score file reads as zero", 0, TetrisHighScore.Load(scorePath));
            Check("saving succeeds", TetrisHighScore.Save(scorePath, 4242));
            CheckEqual("score round-trips", 4242, TetrisHighScore.Load(scorePath));

            File.WriteAllText(scorePath, "not a number");
            CheckEqual("a corrupt score file reads as zero", 0, TetrisHighScore.Load(scorePath));

            File.WriteAllText(scorePath, "-5");
            CheckEqual("a negative score is clamped", 0, TetrisHighScore.Load(scorePath));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { /* temp dir, best effort */ }
        }
    }

    /// <summary>
    /// End-to-end check of the whole scoring path: boot the real ROM, play a scripted game
    /// that is known to reach 33 points, and read the score back out of work RAM exactly
    /// as the mod does at runtime.
    /// </summary>
    private static void ScoreReadbackTest(string romPath)
    {
        var gb = GameBoy.FromFile(romPath, Path.GetTempPath());
        var tracker = new HighScoreTracker();

        // Same script that put SCORE 33 on the panel when captured as a frame.
        var script = new SortedDictionary<int, JoypadButton>
        {
            [500] = JoypadButton.Start,
            [515] = JoypadButton.None,
            [570] = JoypadButton.Start,
            [585] = JoypadButton.None,
            [640] = JoypadButton.Start,
            [655] = JoypadButton.None,
            [900] = JoypadButton.Left,
            [930] = JoypadButton.None,
            [1000] = JoypadButton.A,
            [1015] = JoypadButton.None,
            [1100] = JoypadButton.Right,
            [1130] = JoypadButton.None,
            [1200] = JoypadButton.Down,
            [1300] = JoypadButton.None,
            [1420] = JoypadButton.Down,
            [1600] = JoypadButton.None,
            [1650] = JoypadButton.Down,
            [1850] = JoypadButton.None
        };

        var held = JoypadButton.None;
        for (int frame = 0; frame < 2000; frame++)
        {
            if (script.TryGetValue(frame, out JoypadButton next)) held = next;
            gb.SetInput(held);
            gb.RunFrame();

            tracker.Observe(
                gb.Bus.Read(TetrisHighScore.ScoreAddress),
                gb.Bus.Read(TetrisHighScore.ScoreAddress + 1),
                gb.Bus.Read(TetrisHighScore.ScoreAddress + 2));
        }

        bool decoded = TetrisHighScore.TryDecodeScore(
            gb.Bus.Read(TetrisHighScore.ScoreAddress),
            gb.Bus.Read(TetrisHighScore.ScoreAddress + 1),
            gb.Bus.Read(TetrisHighScore.ScoreAddress + 2),
            out int live);

        Check("live score reads back from the running ROM", decoded && live == 33,
            $"(expected 33, got {live})");
        CheckEqual("tracker captured the peak score", 33, tracker.HighScore);
    }

    /// <summary>
    /// Runs the ROM and fingerprints the audio the APU produces, plus how long the
    /// emulation took. Used as a before/after regression check when optimising the hot
    /// loops: a semantics-preserving change must reproduce the checksum exactly.
    /// </summary>
    private static int AudioProfile(string romPath, int frames)
    {
        if (!File.Exists(romPath))
        {
            Console.Error.WriteLine($"no such ROM: {romPath}");
            return 2;
        }

        var gb = GameBoy.FromFile(romPath, Path.GetTempPath());

        // Same opening as the other tests so the game is actually making noise.
        var script = new SortedDictionary<int, JoypadButton>
        {
            [500] = JoypadButton.Start,
            [515] = JoypadButton.None,
            [570] = JoypadButton.Start,
            [585] = JoypadButton.None,
            [640] = JoypadButton.Start,
            [655] = JoypadButton.None,
            [900] = JoypadButton.Left,
            [930] = JoypadButton.None,
            [1000] = JoypadButton.A,
            [1015] = JoypadButton.None
        };

        // Mirror the level the mod actually ships with.
        gb.Apu.MasterVolume = 0.2f;

        var buffer = new float[2048];
        long checksum = 17;
        long sampleCount = 0;
        double energy = 0;
        double sum = 0;
        float peak = 0f;
        var held = JoypadButton.None;

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        for (int frame = 0; frame < frames; frame++)
        {
            if (script.TryGetValue(frame, out JoypadButton next)) held = next;
            gb.SetInput(held);
            gb.RunFrame();

            // Drain at the same rate a 48 kHz device would, so the buffer never wraps.
            gb.Apu.ReadSamples(buffer, 2);
            foreach (float sample in buffer)
            {
                // Quantise before hashing: exact float bits are stable here, but this
                // keeps the fingerprint meaningful rather than hostage to the last ulp.
                checksum = checksum * 31 + (long)Math.Round(sample * 32767f);
                energy += sample * (double)sample;
                sum += sample;
                if (Math.Abs(sample) > peak) peak = Math.Abs(sample);
                sampleCount++;
            }
        }

        stopwatch.Stop();

        double rms = Math.Sqrt(energy / Math.Max(1, sampleCount));
        double dc = sum / Math.Max(1, sampleCount);
        double emulatedSeconds = frames / 59.7275;

        Console.WriteLine($"frames    : {frames}");
        Console.WriteLine($"samples   : {sampleCount}");
        Console.WriteLine($"checksum  : {checksum}");
        Console.WriteLine($"rms       : {rms:F6}");
        // A healthy signal sits near zero. A large offset means silent channels are
        // contributing a DC pedestal instead of nothing.
        Console.WriteLine($"dc offset : {dc:F6}");
        Console.WriteLine($"peak      : {peak:F6}");
        Console.WriteLine($"elapsed   : {stopwatch.Elapsed.TotalMilliseconds:F1} ms " +
                          $"for {emulatedSeconds:F1}s of emulation " +
                          $"({stopwatch.Elapsed.TotalMilliseconds / emulatedSeconds / 10:F2}% of one core)");
        Console.WriteLine($"per frame : {stopwatch.Elapsed.TotalMilliseconds / frames:F3} ms");

        return 0;
    }

    /// <summary>Walks up from the test binary to the repository root.</summary>
    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Core")))
            dir = dir.Parent;
        return dir?.FullName ?? AppContext.BaseDirectory;
    }

    // ---- Real ROM mode ----------------------------------------------------

    /// <summary>
    /// --rom &lt;path&gt; [--frames N] [--script "frame:buttons;frame:buttons"] [--dump "f1,f2"]
    /// Buttons are pipe-separated (a|start), or "none" to release everything. Each entry
    /// takes effect at that frame and holds until the next entry.
    /// </summary>
    private static int RunRom(string[] args)
    {
        string path = args[1];
        int frames = 600;
        var script = new SortedDictionary<int, JoypadButton>();
        var dumpAt = new List<int>();
        int searchValue = -1;
        string peekSpec = null;
        string bootPath = null;

        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--boot" when i + 1 < args.Length:
                    bootPath = args[++i];
                    break;
                case "--frames" when i + 1 < args.Length:
                    int.TryParse(args[++i], out frames);
                    break;

                case "--script" when i + 1 < args.Length:
                    foreach (string entry in args[++i].Split(';'))
                    {
                        if (entry.Length == 0) continue;
                        string[] parts = entry.Split(':');
                        if (parts.Length != 2 || !int.TryParse(parts[0], out int at)) continue;
                        script[at] = ParseButtons(parts[1]);
                    }
                    break;

                case "--dump" when i + 1 < args.Length:
                    foreach (string entry in args[++i].Split(','))
                        if (int.TryParse(entry, out int at)) dumpAt.Add(at);
                    break;

                case "--search" when i + 1 < args.Length:
                    int.TryParse(args[++i], out searchValue);
                    break;

                case "--peek" when i + 1 < args.Length:
                    peekSpec = args[++i];
                    break;

                default:
                    if (int.TryParse(args[i], out int positional)) frames = positional;
                    break;
            }
        }

        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"no such ROM: {path}");
            return 2;
        }

        GameBoy gb;
        try
        {
            var cart = new Cartridge(File.ReadAllBytes(path), Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(path) + ".sav"));
            byte[] boot = bootPath != null ? File.ReadAllBytes(bootPath) : null;
            gb = new GameBoy(cart, bootRom: boot);
            if (bootPath != null) Console.WriteLine($"boot rom: {(gb.BootedFromBootRom ? "running" : "rejected (wrong size for this mode)")}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"failed to load: {ex.Message}");
            return 2;
        }

        Console.WriteLine($"title   : {gb.Cartridge.Title}");
        Console.WriteLine($"battery : {gb.Cartridge.HasBattery}");

        var held = JoypadButton.None;
        for (int i = 0; i < frames; i++)
        {
            if (script.TryGetValue(i, out JoypadButton next))
            {
                held = next;
                Console.WriteLine($"frame {i,5}: input -> {(held == JoypadButton.None ? "none" : held.ToString())}");
            }

            gb.SetInput(held);
            gb.RunFrame();

            if (dumpAt.Contains(i)) DumpFrame(gb, path, i);
        }

        string serial = gb.Bus.SerialLog.ToString();
        if (serial.Length > 0)
        {
            Console.WriteLine("--- link port output ---");
            Console.WriteLine(serial);
        }

        // Coarse check that the ROM actually drew something.
        var histogram = new int[4];
        foreach (byte pixel in gb.Framebuffer) histogram[pixel & 3]++;
        Console.WriteLine($"shades  : 0={histogram[0]} 1={histogram[1]} 2={histogram[2]} 3={histogram[3]}");

        if (searchValue >= 0) SearchMemory(gb, searchValue);
        if (peekSpec != null) PeekMemory(gb, peekSpec);

        DumpFrame(gb, path, null);
        return 0;
    }

    /// <summary>
    /// Hunts for a known on-screen value in RAM. Game Boy games almost always keep scores
    /// as packed BCD, so the binary encodings are checked too but rarely hit.
    /// </summary>
    private static void SearchMemory(GameBoy gb, int value)
    {
        Console.WriteLine($"--- searching RAM for {value} ---");

        byte Bcd(int digitPair) => (byte)(((digitPair / 10) % 10 << 4) | (digitPair % 10));

        byte low = Bcd(value % 100);
        byte mid = Bcd(value / 100 % 100);
        byte high = Bcd(value / 10000 % 100);

        var hits = 0;
        // Skip the FF00-FF7F I/O block: reads there are register accesses, not storage.
        foreach (var (start, end) in new[] { (0xA000, 0xFEFF), (0xFF80, 0xFFFE) })
        {
            for (int addr = start; addr <= end - 2; addr++)
            {
                byte b0 = gb.Bus.Read((ushort)addr);
                byte b1 = gb.Bus.Read((ushort)(addr + 1));
                byte b2 = gb.Bus.Read((ushort)(addr + 2));

                if (b0 == low && b1 == mid && b2 == high)
                    Report(addr, "BCD little-endian (3 bytes)", ref hits);
                else if (b0 == high && b1 == mid && b2 == low)
                    Report(addr, "BCD big-endian (3 bytes)", ref hits);
                else if (value < 10000 && b0 == low && b1 == mid)
                    Report(addr, "BCD little-endian (2 bytes)", ref hits);
                else if (value < 10000 && b0 == mid && b1 == low)
                    Report(addr, "BCD big-endian (2 bytes)", ref hits);
                else if (value < 65536 && b0 == (byte)(value & 0xFF) && b1 == (byte)(value >> 8) && value > 255)
                    Report(addr, "binary little-endian (2 bytes)", ref hits);
            }
        }

        if (hits == 0) Console.WriteLine("  no candidates");
    }

    private static void Report(int addr, string encoding, ref int hits)
    {
        if (hits >= 40) return;
        hits++;
        Console.WriteLine($"  0x{addr:X4}  {encoding}");
    }

    /// <summary>Dumps byte ranges given as "C0A0:8,FFE0:16".</summary>
    private static void PeekMemory(GameBoy gb, string spec)
    {
        foreach (string entry in spec.Split(','))
        {
            string[] parts = entry.Split(':');
            if (parts.Length != 2) continue;
            if (!int.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out int addr)) continue;
            if (!int.TryParse(parts[1], out int count)) continue;

            var bytes = new string[count];
            for (int i = 0; i < count; i++)
                bytes[i] = gb.Bus.Read((ushort)(addr + i)).ToString("X2");

            Console.WriteLine($"  0x{addr:X4}: {string.Join(" ", bytes)}");
        }
    }

    private static JoypadButton ParseButtons(string spec)
    {
        var buttons = JoypadButton.None;
        foreach (string name in spec.Split('|'))
        {
            switch (name.Trim().ToLowerInvariant())
            {
                case "a": buttons |= JoypadButton.A; break;
                case "b": buttons |= JoypadButton.B; break;
                case "start": buttons |= JoypadButton.Start; break;
                case "select": buttons |= JoypadButton.Select; break;
                case "up": buttons |= JoypadButton.Up; break;
                case "down": buttons |= JoypadButton.Down; break;
                case "left": buttons |= JoypadButton.Left; break;
                case "right": buttons |= JoypadButton.Right; break;
            }
        }
        return buttons;
    }

    /// <summary>Writes the current frame as an ASCII PGM (3 = white .. 0 = black).</summary>
    private static void DumpFrame(GameBoy gb, string romPath, int? frameNumber)
    {
        bool color = gb.Mode == HardwareMode.Cgb;
        string extension = color ? "ppm" : "pgm";
        string suffix = frameNumber.HasValue ? $".f{frameNumber.Value}.{extension}" : $".frame.{extension}";
        string outPath = Path.ChangeExtension(romPath, suffix);

        if (color)
        {
            // Colour games: raw (uncorrected) RGB, as plain-text PPM.
            try
            {
                using var stream = new FileStream(outPath, FileMode.Create);
                using var writer = new StreamWriter(stream);
                writer.Write("P3\n160 144\n255\n");
                for (int i = 0; i < 160 * 144; i++)
                {
                    uint c = ScreenColors.FromBgr555(gb.ColorFramebuffer[i], false);
                    writer.Write($"{c & 0xFF} {(c >> 8) & 0xFF} {(c >> 16) & 0xFF} ");
                    if (i % 160 == 159) writer.Write("\n");
                }
                Console.WriteLine($"dumped  : {outPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"frame dump failed: {ex.Message}");
            }
            return;
        }

        try
        {
            using var stream = new FileStream(outPath, FileMode.Create);
            using var writer = new StreamWriter(stream);
            writer.Write("P2\n160 144\n3\n");
            for (int y = 0; y < 144; y++)
            {
                for (int x = 0; x < 160; x++)
                    writer.Write((3 - gb.Framebuffer[y * 160 + x]) + " ");
                writer.Write("\n");
            }
            Console.WriteLine($"dumped  : {outPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"frame dump failed: {ex.Message}");
        }
    }
}
