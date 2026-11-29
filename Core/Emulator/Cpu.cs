#nullable disable
using System;

namespace Retrotrauma.Emulator
{
    /// <summary>
    /// Sharp SM83 core (the Game Boy's Z80-alike).
    ///
    /// Timing is instruction-stepped rather than M-cycle accurate: each instruction runs
    /// to completion and then reports its T-cycle cost, which the bus uses to advance the
    /// PPU/timer/APU. That is accurate enough for the entire commercial DMG library; it
    /// only diverges on demos that depend on mid-instruction bus timing.
    /// </summary>
    public sealed class Cpu
    {
        private const byte FlagZ = 0x80;
        private const byte FlagN = 0x40;
        private const byte FlagH = 0x20;
        private const byte FlagC = 0x10;

        private readonly Bus _bus;

        public byte A, B, C, D, E, H, L, F;
        public ushort SP, PC;

        public bool Ime;
        public bool Halted;
        private bool _imePending;
        private bool _haltBug;

        public Cpu(Bus bus)
        {
            _bus = bus;
            Reset();
        }

        /// <summary>
        /// Post-boot-ROM register state, so we can skip the boot ROM. Colour games read
        /// A = 0x11 to tell they are on a Game Boy Color, so the CGB values matter.
        /// </summary>
        public void Reset()
        {
            if (_bus.BootRomActive)
            {
                // Power-on: the boot ROM sets everything up itself and jumps to 0x0100.
                A = F = B = C = D = E = H = L = 0;
                SP = 0;
                PC = 0;
                Ime = false;
                Halted = false;
                _imePending = false;
                _haltBug = false;
                return;
            }

            if (_bus.CgbMode)
            {
                A = 0x11; F = 0x80;
                B = 0x00; C = 0x00;
                D = 0xFF; E = 0x56;
                H = 0x00; L = 0x0D;
            }
            else
            {
                A = 0x01; F = 0xB0;
                B = 0x00; C = 0x13;
                D = 0x00; E = 0xD8;
                H = 0x01; L = 0x4D;
            }
            SP = 0xFFFE;
            PC = 0x0100;
            Ime = false;
            Halted = false;
            _imePending = false;
            _haltBug = false;
        }

        private ushort BC { get { return (ushort)((B << 8) | C); } set { B = (byte)(value >> 8); C = (byte)value; } }
        private ushort DE { get { return (ushort)((D << 8) | E); } set { D = (byte)(value >> 8); E = (byte)value; } }
        private ushort HL { get { return (ushort)((H << 8) | L); } set { H = (byte)(value >> 8); L = (byte)value; } }
        private ushort AF { get { return (ushort)((A << 8) | (F & 0xF0)); } set { A = (byte)(value >> 8); F = (byte)(value & 0xF0); } }

        private bool FlagSet(byte flag) => (F & flag) != 0;

        private void SetFlag(byte flag, bool on)
        {
            if (on) F |= flag; else F &= (byte)~flag;
        }

        // ---- Memory helpers ----------------------------------------------

        private byte Read(ushort addr) => _bus.Read(addr);
        private void Write(ushort addr, byte value) => _bus.Write(addr, value);

        private byte NextByte()
        {
            byte value = Read(PC);
            // The HALT bug makes the CPU read the byte after HALT twice.
            if (_haltBug) _haltBug = false;
            else PC++;
            return value;
        }

        private ushort NextWord()
        {
            byte lo = NextByte();
            byte hi = NextByte();
            return (ushort)((hi << 8) | lo);
        }

        private void Push(ushort value)
        {
            SP--;
            Write(SP, (byte)(value >> 8));
            SP--;
            Write(SP, (byte)value);
        }

        private ushort Pop()
        {
            byte lo = Read(SP); SP++;
            byte hi = Read(SP); SP++;
            return (ushort)((hi << 8) | lo);
        }

        // ---- Main step ---------------------------------------------------

        /// <summary>Runs one instruction (or interrupt dispatch) and returns its T-cycle cost.</summary>
        public int Step()
        {
            int pending = _bus.IE & _bus.IF & 0x1F;

            // A pending interrupt wakes the CPU even when IME is clear.
            if (Halted && pending != 0) Halted = false;

            if (Ime && pending != 0) return ServiceInterrupt(pending);

            if (Halted) return 4;

            // EI enables interrupts only *after* the following instruction, and a
            // DI in that slot cancels it -- hence checking _imePending on both sides.
            bool imeWasPending = _imePending;
            int cycles = Execute();
            if (imeWasPending && _imePending)
            {
                Ime = true;
                _imePending = false;
            }
            return cycles;
        }

        private int ServiceInterrupt(int pending)
        {
            Halted = false;
            Ime = false;
            _imePending = false;

            for (int bit = 0; bit < 5; bit++)
            {
                if ((pending & (1 << bit)) == 0) continue;
                _bus.IF &= (byte)~(1 << bit);
                Push(PC);
                PC = (ushort)(0x40 + bit * 8);
                return 20;
            }
            return 0;
        }

        // ---- Register file indexed by the opcode's r-field ----------------
        // 0=B 1=C 2=D 3=E 4=H 5=L 6=(HL) 7=A

        private byte GetReg(int index)
        {
            switch (index)
            {
                case 0: return B;
                case 1: return C;
                case 2: return D;
                case 3: return E;
                case 4: return H;
                case 5: return L;
                case 6: return Read(HL);
                default: return A;
            }
        }

        private void SetReg(int index, byte value)
        {
            switch (index)
            {
                case 0: B = value; break;
                case 1: C = value; break;
                case 2: D = value; break;
                case 3: E = value; break;
                case 4: H = value; break;
                case 5: L = value; break;
                case 6: Write(HL, value); break;
                default: A = value; break;
            }
        }

        private ushort GetPair(int index)
        {
            switch (index)
            {
                case 0: return BC;
                case 1: return DE;
                case 2: return HL;
                default: return SP;
            }
        }

        private void SetPair(int index, ushort value)
        {
            switch (index)
            {
                case 0: BC = value; break;
                case 1: DE = value; break;
                case 2: HL = value; break;
                default: SP = value; break;
            }
        }

        private ushort GetPairStack(int index)
        {
            switch (index)
            {
                case 0: return BC;
                case 1: return DE;
                case 2: return HL;
                default: return AF;
            }
        }

        private void SetPairStack(int index, ushort value)
        {
            switch (index)
            {
                case 0: BC = value; break;
                case 1: DE = value; break;
                case 2: HL = value; break;
                default: AF = value; break;
            }
        }

        private bool Condition(int index)
        {
            switch (index)
            {
                case 0: return !FlagSet(FlagZ);
                case 1: return FlagSet(FlagZ);
                case 2: return !FlagSet(FlagC);
                default: return FlagSet(FlagC);
            }
        }

        // ---- ALU ---------------------------------------------------------

        private void AluAdd(byte value, bool withCarry)
        {
            int carry = withCarry && FlagSet(FlagC) ? 1 : 0;
            int result = A + value + carry;
            SetFlag(FlagH, ((A & 0x0F) + (value & 0x0F) + carry) > 0x0F);
            SetFlag(FlagC, result > 0xFF);
            A = (byte)result;
            SetFlag(FlagZ, A == 0);
            SetFlag(FlagN, false);
        }

        private void AluSub(byte value, bool withCarry)
        {
            int carry = withCarry && FlagSet(FlagC) ? 1 : 0;
            int result = A - value - carry;
            SetFlag(FlagH, ((A & 0x0F) - (value & 0x0F) - carry) < 0);
            SetFlag(FlagC, result < 0);
            A = (byte)result;
            SetFlag(FlagZ, A == 0);
            SetFlag(FlagN, true);
        }

        private void AluCp(byte value)
        {
            int result = A - value;
            SetFlag(FlagZ, (byte)result == 0);
            SetFlag(FlagN, true);
            SetFlag(FlagH, ((A & 0x0F) - (value & 0x0F)) < 0);
            SetFlag(FlagC, result < 0);
        }

        private void AluAnd(byte value)
        {
            A &= value;
            F = 0;
            SetFlag(FlagZ, A == 0);
            SetFlag(FlagH, true);
        }

        private void AluOr(byte value)
        {
            A |= value;
            F = 0;
            SetFlag(FlagZ, A == 0);
        }

        private void AluXor(byte value)
        {
            A ^= value;
            F = 0;
            SetFlag(FlagZ, A == 0);
        }

        /// <summary>Dispatch for the x=2 block and the immediate forms at 0xC6..0xFE.</summary>
        private void Alu(int op, byte value)
        {
            switch (op)
            {
                case 0: AluAdd(value, false); break;
                case 1: AluAdd(value, true); break;
                case 2: AluSub(value, false); break;
                case 3: AluSub(value, true); break;
                case 4: AluAnd(value); break;
                case 5: AluXor(value); break;
                case 6: AluOr(value); break;
                default: AluCp(value); break;
            }
        }

        private byte Inc(byte value)
        {
            byte result = (byte)(value + 1);
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagN, false);
            SetFlag(FlagH, (value & 0x0F) == 0x0F);
            return result;
        }

        private byte Dec(byte value)
        {
            byte result = (byte)(value - 1);
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagN, true);
            SetFlag(FlagH, (value & 0x0F) == 0x00);
            return result;
        }

        private void AddHl(ushort value)
        {
            int result = HL + value;
            SetFlag(FlagN, false);
            SetFlag(FlagH, ((HL & 0x0FFF) + (value & 0x0FFF)) > 0x0FFF);
            SetFlag(FlagC, result > 0xFFFF);
            HL = (ushort)result;
        }

        /// <summary>Shared by ADD SP,e8 and LD HL,SP+e8 -- both flag on the low byte.</summary>
        private ushort AddSpOffset(sbyte offset)
        {
            int result = SP + offset;
            SetFlag(FlagZ, false);
            SetFlag(FlagN, false);
            SetFlag(FlagH, ((SP & 0x0F) + (offset & 0x0F)) > 0x0F);
            SetFlag(FlagC, ((SP & 0xFF) + (offset & 0xFF)) > 0xFF);
            return (ushort)result;
        }

        private void Daa()
        {
            int adjust = 0;
            bool carry = FlagSet(FlagC);

            if (FlagSet(FlagH) || (!FlagSet(FlagN) && (A & 0x0F) > 0x09))
                adjust |= 0x06;

            if (carry || (!FlagSet(FlagN) && A > 0x99))
            {
                adjust |= 0x60;
                carry = true;
            }

            A = (byte)(FlagSet(FlagN) ? A - adjust : A + adjust);

            SetFlag(FlagZ, A == 0);
            SetFlag(FlagH, false);
            SetFlag(FlagC, carry);
        }

        // ---- CB-prefixed rotate/shift/bit --------------------------------

        private byte Rlc(byte value)
        {
            byte result = (byte)((value << 1) | (value >> 7));
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x80) != 0);
            return result;
        }

        private byte Rrc(byte value)
        {
            byte result = (byte)((value >> 1) | (value << 7));
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x01) != 0);
            return result;
        }

        private byte Rl(byte value)
        {
            byte result = (byte)((value << 1) | (FlagSet(FlagC) ? 1 : 0));
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x80) != 0);
            return result;
        }

        private byte Rr(byte value)
        {
            byte result = (byte)((value >> 1) | (FlagSet(FlagC) ? 0x80 : 0));
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x01) != 0);
            return result;
        }

        private byte Sla(byte value)
        {
            byte result = (byte)(value << 1);
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x80) != 0);
            return result;
        }

        private byte Sra(byte value)
        {
            byte result = (byte)((value >> 1) | (value & 0x80));
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x01) != 0);
            return result;
        }

        private byte Swap(byte value)
        {
            byte result = (byte)((value >> 4) | (value << 4));
            F = 0;
            SetFlag(FlagZ, result == 0);
            return result;
        }

        private byte Srl(byte value)
        {
            byte result = (byte)(value >> 1);
            F = 0;
            SetFlag(FlagZ, result == 0);
            SetFlag(FlagC, (value & 0x01) != 0);
            return result;
        }

        private int ExecuteCb()
        {
            byte op = NextByte();
            int x = op >> 6;
            int y = (op >> 3) & 7;
            int z = op & 7;

            byte value = GetReg(z);

            if (x == 0)
            {
                byte result;
                switch (y)
                {
                    case 0: result = Rlc(value); break;
                    case 1: result = Rrc(value); break;
                    case 2: result = Rl(value); break;
                    case 3: result = Rr(value); break;
                    case 4: result = Sla(value); break;
                    case 5: result = Sra(value); break;
                    case 6: result = Swap(value); break;
                    default: result = Srl(value); break;
                }
                SetReg(z, result);
                return z == 6 ? 16 : 8;
            }

            if (x == 1)
            {
                // BIT does not write back, so the (HL) form is 12 rather than 16.
                SetFlag(FlagZ, (value & (1 << y)) == 0);
                SetFlag(FlagN, false);
                SetFlag(FlagH, true);
                return z == 6 ? 12 : 8;
            }

            if (x == 2) SetReg(z, (byte)(value & ~(1 << y)));
            else SetReg(z, (byte)(value | (1 << y)));

            return z == 6 ? 16 : 8;
        }

        // ---- Instruction dispatch ----------------------------------------

        private int Execute()
        {
            byte op = NextByte();

            int x = op >> 6;
            int y = (op >> 3) & 7;
            int z = op & 7;
            int p = y >> 1;
            int q = y & 1;

            switch (x)
            {
                case 1:
                    if (op == 0x76)
                    {
                        // HALT with interrupts disabled but pending does not halt --
                        // instead the next fetch fails to advance PC (the "HALT bug").
                        if (!Ime && (_bus.IE & _bus.IF & 0x1F) != 0) _haltBug = true;
                        else Halted = true;
                        return 4;
                    }
                    SetReg(y, GetReg(z));
                    return (y == 6 || z == 6) ? 8 : 4;

                case 2:
                    Alu(y, GetReg(z));
                    return z == 6 ? 8 : 4;

                case 0:
                    return ExecuteBlock0(op, y, z, p, q);

                default:
                    return ExecuteBlock3(op, y, z, p, q);
            }
        }

        private int ExecuteBlock0(byte op, int y, int z, int p, int q)
        {
            switch (z)
            {
                case 0:
                    if (y == 0) return 4; // NOP
                    if (y == 1)
                    {
                        ushort addr = NextWord();
                        Write(addr, (byte)SP);
                        Write((ushort)(addr + 1), (byte)(SP >> 8));
                        return 20;
                    }
                    if (y == 2)
                    {
                        NextByte(); // STOP is followed by a padding byte
                        _bus.Stop(); // the Game Boy Color's speed switch
                        return 4;
                    }
                    if (y == 3)
                    {
                        sbyte offset = (sbyte)NextByte();
                        PC = (ushort)(PC + offset);
                        return 12;
                    }
                    {
                        sbyte offset = (sbyte)NextByte();
                        if (!Condition(y - 4)) return 8;
                        PC = (ushort)(PC + offset);
                        return 12;
                    }

                case 1:
                    if (q == 0)
                    {
                        SetPair(p, NextWord());
                        return 12;
                    }
                    AddHl(GetPair(p));
                    return 8;

                case 2:
                    if (q == 0)
                    {
                        switch (p)
                        {
                            case 0: Write(BC, A); break;
                            case 1: Write(DE, A); break;
                            case 2: Write(HL, A); HL = (ushort)(HL + 1); break;
                            default: Write(HL, A); HL = (ushort)(HL - 1); break;
                        }
                    }
                    else
                    {
                        switch (p)
                        {
                            case 0: A = Read(BC); break;
                            case 1: A = Read(DE); break;
                            case 2: A = Read(HL); HL = (ushort)(HL + 1); break;
                            default: A = Read(HL); HL = (ushort)(HL - 1); break;
                        }
                    }
                    return 8;

                case 3:
                    SetPair(p, (ushort)(GetPair(p) + (q == 0 ? 1 : -1)));
                    return 8;

                case 4:
                    SetReg(y, Inc(GetReg(y)));
                    return y == 6 ? 12 : 4;

                case 5:
                    SetReg(y, Dec(GetReg(y)));
                    return y == 6 ? 12 : 4;

                case 6:
                    SetReg(y, NextByte());
                    return y == 6 ? 12 : 8;

                default:
                    switch (y)
                    {
                        case 0: A = Rlc(A); SetFlag(FlagZ, false); break;
                        case 1: A = Rrc(A); SetFlag(FlagZ, false); break;
                        case 2: A = Rl(A); SetFlag(FlagZ, false); break;
                        case 3: A = Rr(A); SetFlag(FlagZ, false); break;
                        case 4: Daa(); break;
                        case 5:
                            A = (byte)~A;
                            SetFlag(FlagN, true);
                            SetFlag(FlagH, true);
                            break;
                        case 6:
                            SetFlag(FlagN, false);
                            SetFlag(FlagH, false);
                            SetFlag(FlagC, true);
                            break;
                        default:
                            SetFlag(FlagN, false);
                            SetFlag(FlagH, false);
                            SetFlag(FlagC, !FlagSet(FlagC));
                            break;
                    }
                    return 4;
            }
        }

        private int ExecuteBlock3(byte op, int y, int z, int p, int q)
        {
            switch (z)
            {
                case 0:
                    if (y < 4)
                    {
                        if (!Condition(y)) return 8;
                        PC = Pop();
                        return 20;
                    }
                    if (y == 4)
                    {
                        Write((ushort)(0xFF00 + NextByte()), A);
                        return 12;
                    }
                    if (y == 5)
                    {
                        SP = AddSpOffset((sbyte)NextByte());
                        return 16;
                    }
                    if (y == 6)
                    {
                        A = Read((ushort)(0xFF00 + NextByte()));
                        return 12;
                    }
                    HL = AddSpOffset((sbyte)NextByte());
                    return 12;

                case 1:
                    if (q == 0)
                    {
                        SetPairStack(p, Pop());
                        return 12;
                    }
                    switch (p)
                    {
                        case 0: PC = Pop(); return 16;
                        case 1: PC = Pop(); Ime = true; _imePending = false; return 16;
                        case 2: PC = HL; return 4;
                        default: SP = HL; return 8;
                    }

                case 2:
                    if (y < 4)
                    {
                        ushort addr = NextWord();
                        if (!Condition(y)) return 12;
                        PC = addr;
                        return 16;
                    }
                    switch (y)
                    {
                        case 4: Write((ushort)(0xFF00 + C), A); return 8;
                        case 5: Write(NextWord(), A); return 16;
                        case 6: A = Read((ushort)(0xFF00 + C)); return 8;
                        default: A = Read(NextWord()); return 16;
                    }

                case 3:
                    if (y == 0) { PC = NextWord(); return 16; }
                    if (y == 1) return ExecuteCb();
                    if (y == 6) { Ime = false; _imePending = false; return 4; }
                    if (y == 7) { _imePending = true; return 4; }
                    return 4; // 0xD3/0xDB/0xDD/0xE3/0xE4/0xEB.. are unmapped on hardware

                case 4:
                    if (y < 4)
                    {
                        ushort addr = NextWord();
                        if (!Condition(y)) return 12;
                        Push(PC);
                        PC = addr;
                        return 24;
                    }
                    return 4;

                case 5:
                    if (q == 0)
                    {
                        Push(GetPairStack(p));
                        return 16;
                    }
                    if (p == 0)
                    {
                        ushort addr = NextWord();
                        Push(PC);
                        PC = addr;
                        return 24;
                    }
                    return 4;

                case 6:
                    Alu(y, NextByte());
                    return 8;

                default:
                    Push(PC);
                    PC = (ushort)(y * 8);
                    return 16;
            }
        }
    }
}
