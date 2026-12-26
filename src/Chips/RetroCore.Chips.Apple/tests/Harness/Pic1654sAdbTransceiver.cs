//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.CPU.PIC16C5x;

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// LOW-LEVEL-EMULATION reference for the Apple 342S0440-B ADB transceiver: it runs the
    /// REAL PIC1654S firmware (<c>342s0440-b.bin</c>) on the <see cref="Pic16C5xCpu"/> core
    /// and exposes it through <see cref="IAdbTransceiverPins"/>. Because it executes the
    /// actual silicon firmware, its output waveform is ground truth — any hand-written HLE
    /// must match it event-for-event (compared via <see cref="PinTrace"/>).
    /// </summary>
    /// <remarks>
    /// <para>Pin mapping is taken verbatim from the reference ADB-modem device model:</para>
    /// <list type="bullet">
    ///   <item><description><c>porta_r = (newaction &amp; 3) | (adbIn &lt;&lt; 3)</c> — RA0/RA1 newaction, RA3 ADB in.</description></item>
    ///   <item><description><c>porta_w</c>: ADB line out = <c>BIT(data,2) ^ 1</c> (RA2 inverted).</description></item>
    ///   <item><description><c>portb_r = cb2In &lt;&lt; 3</c> — RB3 = CB2 data in.</description></item>
    ///   <item><description><c>portb_w</c>: CB1 = RB2, CB2 = RB3, IRQ = <c>BIT(data,4) ^ 1</c> (RB4 inverted).</description></item>
    /// </list>
    /// Output events fire only on a level CHANGE, so the recorded trace is a clean edge list.
    /// </remarks>
    public sealed class Pic1654sAdbTransceiver : IAdbTransceiverPins
    {
        private readonly Pic16C5xCpu _pic;

        // Host/bus input pin state, presented to the firmware via OnPortRead.
        private byte _newAction;        // RA0/RA1
        private bool _cb2In;            // RB3 (host-driven CB2)
        private bool _adbIn = true;     // RA3 (ADB line idles high/released)

        // Last driven output bytes, for level-change detection.
        private byte _lastPortA;
        private byte _lastPortB;
        private bool _firstWriteA = true;
        private bool _firstWriteB = true;

        /// <inheritdoc/>
        public event PinLevelChanged? Cb1Changed;

        /// <inheritdoc/>
        public event PinLevelChanged? Cb2OutChanged;

        /// <inheritdoc/>
        public event PinLevelChanged? IrqChanged;

        /// <inheritdoc/>
        public event PinLevelChanged? AdbLineOutChanged;

        /// <summary>
        /// Create the LLE transceiver and load the firmware.
        /// </summary>
        /// <param name="bus">A system bus for the CPU base (the PIC is Harvard; the bus is unused).</param>
        /// <param name="firmware">The raw <c>342s0440-b.bin</c> image (1024 bytes).</param>
        public Pic1654sAdbTransceiver(ISystemBus bus, ReadOnlySpan<byte> firmware)
        {
            _pic = new Pic16C5xCpu(bus, Pic16C5xVariant.Pic1654S);
            _pic.LoadProgram(firmware);
            _pic.OnPortRead = ReadPort;
            _pic.OnPortWrite += WritePort;
            _pic.Reset();
        }

        /// <summary>The underlying PIC core (for cycle/PC inspection in tests).</summary>
        public Pic16C5xCpu Cpu => _pic;

        /// <inheritdoc/>
        public void WriteNewAction(byte newAction)
        {
            _newAction = (byte)(newAction & 0x03);
        }

        /// <inheritdoc/>
        public void WriteCb2(bool level)
        {
            _cb2In = level;
        }

        /// <inheritdoc/>
        public void WriteAdbLineIn(bool level)
        {
            _adbIn = level;
        }

        /// <inheritdoc/>
        public void Tick()
        {
            _pic.ExecuteOne();
        }

        private byte ReadPort(Pic16C5xPort port)
        {
            if (port == Pic16C5xPort.PortA)
            {
                return (byte)(_newAction | (_adbIn ? 0x08 : 0x00));
            }
            if (port == Pic16C5xPort.PortB)
            {
                return (byte)(_cb2In ? 0x08 : 0x00);
            }
            return 0x00;
        }

        private void WritePort(Pic16C5xPort port, byte value, byte trisMask)
        {
            if (port == Pic16C5xPort.PortA)
            {
                bool adbOut = (value & 0x04) == 0; // RA2 inverted (reference write_linechange(BIT(data,2)^1))
                if (_firstWriteA || adbOut != ((_lastPortA & 0x04) == 0))
                {
                    AdbLineOutChanged?.Invoke(adbOut);
                }
                _lastPortA = value;
                _firstWriteA = false;
                return;
            }
            if (port == Pic16C5xPort.PortB)
            {
                bool cb1 = (value & 0x04) != 0; // RB2
                bool cb2 = (value & 0x08) != 0; // RB3
                bool irq = (value & 0x10) == 0; // RB4 inverted -> IRQ asserted when RB4 low
                if (_firstWriteB || cb1 != ((_lastPortB & 0x04) != 0))
                {
                    Cb1Changed?.Invoke(cb1);
                }
                if (_firstWriteB || cb2 != ((_lastPortB & 0x08) != 0))
                {
                    Cb2OutChanged?.Invoke(cb2);
                }
                if (_firstWriteB || irq != ((_lastPortB & 0x10) == 0))
                {
                    IrqChanged?.Invoke(irq);
                }
                _lastPortB = value;
                _firstWriteB = false;
            }
        }
    }
}
