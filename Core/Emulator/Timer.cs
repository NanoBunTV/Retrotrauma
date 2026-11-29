#nullable disable
using System;

namespace Retrotrauma.Emulator
{
    /// <summary>
    /// DIV/TIMA divider chain. TIMA is clocked by the falling edge of a selected bit of
    /// the same internal counter that drives DIV, which is why writing DIV can itself
    /// tick the timer -- games do rely on that.
    /// </summary>
    public sealed class GameBoyTimer
    {
        private static readonly int[] FrequencyBits = { 9, 3, 5, 7 };

        private readonly Bus _bus;

        private ushort _counter = 0xAB00;
        private bool _lastEdge;

        public byte Tima;
        public byte Tma;
        public byte Tac = 0xF8;

        public GameBoyTimer(Bus bus)
        {
            _bus = bus;
        }

        public byte Div => (byte)(_counter >> 8);

        /// <summary>Power-on state, for running a boot ROM (the post-boot DIV is 0xAB).</summary>
        public void PowerOn()
        {
            _counter = 0;
            _lastEdge = false;
        }

        public void WriteDiv()
        {
            _counter = 0;
            CheckEdge();
        }

        public void WriteTac(byte value)
        {
            Tac = (byte)(value | 0xF8);
            CheckEdge();
        }

        /// <summary>
        /// Advances the divider. The watched bit falls exactly once per 2^(bit+1) counter
        /// steps, so the number of TIMA ticks in an interval is a subtraction rather than
        /// a loop -- this used to iterate once per T-cycle, i.e. 4.2 million times a
        /// second, which is far too hot to run inside a game's frame budget.
        /// </summary>
        public void Step(int cycles)
        {
            if (cycles <= 0) return;

            int start = _counter;
            int end = start + cycles;
            _counter = (ushort)end;

            if ((Tac & 0x04) == 0)
            {
                // Disabling with the bit still high registers as a falling edge.
                if (_lastEdge) TickTima();
                _lastEdge = false;
                return;
            }

            int bit = FrequencyBits[Tac & 0x03];
            int ticks = (end >> (bit + 1)) - (start >> (bit + 1));

            for (int i = 0; i < ticks; i++) TickTima();

            // Low 16 bits of end are the wrapped counter, so this is the final bit state.
            _lastEdge = ((end >> bit) & 1) != 0;
        }

        private void TickTima()
        {
            Tima++;
            if (Tima != 0) return;

            Tima = Tma;
            _bus.RequestInterrupt(Bus.InterruptTimer);
        }

        private void CheckEdge()
        {
            bool enabled = (Tac & 0x04) != 0;
            int bit = FrequencyBits[Tac & 0x03];
            bool edge = enabled && ((_counter >> bit) & 1) != 0;

            if (_lastEdge && !edge)
            {
                Tima++;
                if (Tima == 0)
                {
                    Tima = Tma;
                    _bus.RequestInterrupt(Bus.InterruptTimer);
                }
            }

            _lastEdge = edge;
        }
    }

    [Flags]
    public enum JoypadButton
    {
        None = 0,
        Right = 1 << 0,
        Left = 1 << 1,
        Up = 1 << 2,
        Down = 1 << 3,
        A = 1 << 4,
        B = 1 << 5,
        Select = 1 << 6,
        Start = 1 << 7
    }

    public sealed class Joypad
    {
        private readonly Bus _bus;
        private JoypadButton _state;
        private byte _select = 0x30;

        public Joypad(Bus bus)
        {
            _bus = bus;
        }

        public void SetState(JoypadButton state)
        {
            JoypadButton newlyPressed = state & ~_state;
            _state = state;
            if (newlyPressed != JoypadButton.None) _bus.RequestInterrupt(Bus.InterruptJoypad);
        }

        public void Write(byte value)
        {
            _select = (byte)(value & 0x30);
        }

        public byte Read()
        {
            // Pressed reads as 0, and unselected lines read as 1.
            int result = 0x0F;

            if ((_select & 0x10) == 0)
            {
                if ((_state & JoypadButton.Right) != 0) result &= ~0x01;
                if ((_state & JoypadButton.Left) != 0) result &= ~0x02;
                if ((_state & JoypadButton.Up) != 0) result &= ~0x04;
                if ((_state & JoypadButton.Down) != 0) result &= ~0x08;
            }

            if ((_select & 0x20) == 0)
            {
                if ((_state & JoypadButton.A) != 0) result &= ~0x01;
                if ((_state & JoypadButton.B) != 0) result &= ~0x02;
                if ((_state & JoypadButton.Select) != 0) result &= ~0x04;
                if ((_state & JoypadButton.Start) != 0) result &= ~0x08;
            }

            return (byte)(0xC0 | _select | (result & 0x0F));
        }
    }
}
