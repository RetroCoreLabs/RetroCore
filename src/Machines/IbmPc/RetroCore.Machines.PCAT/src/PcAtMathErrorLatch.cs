//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.CPU.Intelx86.MathUnit;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Drives the board's IRQ 13 line.
    /// </summary>
    /// <param name="level">
    /// True while the line is driven high.
    /// </param>
    public delegate void MathErrorIrqHandler(bool level);

    /// <summary>
    /// The registers of the AT math error latch, for the debugger.
    /// </summary>
    public enum PcAtMathErrorLatchRegister
    {
        /// <summary>
        /// Port F0h: a write clears the IRQ 13 latch and drives IGNNE#.
        /// </summary>
        [System.ComponentModel.Browsable(false)] // the port, where a register list wants the place in the chip
        ClearError = 0xF0,

        /// <summary>
        /// Port F0h, the only register of the circuit.
        /// </summary>
        [System.ComponentModel.Description("Port F0h; a write of any value clears the IRQ 13 latch and drives IGNNE#")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClearMathError = 0,
    }

    /// <summary>
    /// The AT-compatible numeric error circuit of a 486 DX board: the processor's FERR# output
    /// latched onto IRQ 13, cleared by a write to port F0h, which also drives the processor's
    /// IGNNE# input.
    /// </summary>
    /// <remarks>
    /// <para>Source: i486 DX data sheet (October 1992), section 7.2.15 "Floating point error
    /// handling in AT compatible systems" and Figure 7.31 "DOS Compatible Numerics Error
    /// Circuit": (1) the processor activates FERR#; (2) FERR# is latched so that OUT F0 can
    /// clear it; (3) the latched signal raises IRQ 13 at the interrupt controller; (4) the
    /// handler clears the interrupt by an OUT to port F0h, "decoded externally to clear the
    /// FERR# latch. The IGNNE# signal is also activated by the decoder output"; (5) FNINIT (or
    /// FNCLEX, FNSAVE, FNSTENV) clears FERR#. Both flip-flops are cleared by RESET in the
    /// figure.</para>
    /// <para>OUR READING of Figure 7.31 (its scan is hard to read, and the data sheet says the
    /// circuit "has not been tested"): the IRQ 13 flip-flop is set on FERR# going active (a new
    /// error is needed to raise it again after OUT F0h), and the IGNNE# flip-flop is set by OUT
    /// F0h while FERR# is active and cleared when FERR# goes inactive. ASSUMPTION: the CS4031
    /// board does this the same way; its chipset data sheet was not at hand to check whether
    /// the chipset or board logic holds the circuit. A read of F0h is not driven by the circuit
    /// and returns FFh (the floating bus of an AT).</para>
    /// </remarks>
    [Chip(0,
        Name = "AT math error latch",
        Description = "FERR# latched onto IRQ 13; OUT F0h clears it and drives IGNNE# (i486 DX data sheet Figure 7.31)",
        Manufacturer = "Intel (reference circuit)",
        PartNumber = "Figure 7.31",
        Year = 1992)]
    [ChipRegisterMap(typeof(PcAtMathErrorLatchRegister))]
    public sealed class PcAtMathErrorLatch : ChipBase, IIODevice
    {
        private const uint ClearPort = 0xF0;

        private readonly X87MathUnit _unit;
        private readonly MathErrorIrqHandler _irq13;
        private bool _irqLatched;

        /// <summary>
        /// Build the circuit between <paramref name="unit"/> and the interrupt controller.
        /// </summary>
        /// <param name="unit">
        /// The processor's math unit, whose FERR# output and IGNNE# input the circuit uses.
        /// </param>
        /// <param name="irq13">
        /// Drives IRQ 13 (input 5 of the second 8259).
        /// </param>
        public PcAtMathErrorLatch(X87MathUnit unit, MathErrorIrqHandler irq13)
        {
            _unit = unit;
            _irq13 = irq13;
            Name = "AT math error latch (FERR# to IRQ 13, port F0h)";
            _unit.OnMathErrorLineChanged = OnFerrChanged;
        }

        /// <summary>
        /// First port: F0h.
        /// </summary>
        public uint StartPort => ClearPort;

        /// <summary>
        /// Last port: F0h.
        /// </summary>
        public uint EndPort => ClearPort;

        /// <summary>
        /// Gets a value indicating whether the IRQ 13 latch is set.
        /// </summary>
        public bool Irq13Latched => _irqLatched;

        /// <summary>
        /// True for port F0h.
        /// </summary>
        /// <param name="port">
        /// The I/O port.
        /// </param>
        /// <returns>
        /// True when the port is F0h.
        /// </returns>
        public bool IsMappedPort(uint port) => port == ClearPort;

        /// <summary>
        /// A read of F0h: the circuit drives nothing, so the floating bus reads FFh.
        /// </summary>
        /// <param name="port">
        /// F0h.
        /// </param>
        /// <returns>
        /// FFh.
        /// </returns>
        public byte ReadPort(uint port) => 0xFF;

        /// <summary>
        /// The same as <see cref="ReadPort"/>; a read changes nothing.
        /// </summary>
        /// <param name="port">
        /// F0h.
        /// </param>
        /// <returns>
        /// FFh.
        /// </returns>
        public byte PeekPort(uint port) => 0xFF;

        /// <summary>
        /// OUT F0h: clear the IRQ 13 latch and, while FERR# is active, drive IGNNE#.
        /// </summary>
        /// <param name="port">
        /// F0h.
        /// </param>
        /// <param name="value">
        /// Ignored; any value clears.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            if (_irqLatched)
            {
                _irqLatched = false;
                _irq13(false);
            }
            if (_unit.MathErrorLine)
            {
                _unit.IgnoreNumericError = true;
            }
        }

        /// <summary>
        /// RESET clears both flip-flops.
        /// </summary>
        public override void Reset()
        {
            _unit.IgnoreNumericError = false;
            if (_irqLatched)
            {
                _irqLatched = false;
                _irq13(false);
            }
        }

        private void OnFerrChanged(bool asserted)
        {
            if (!asserted)
            {
                // FERR# inactive (FNINIT, FNCLEX, FNSAVE, FNSTENV): IGNNE# is released.
                _unit.IgnoreNumericError = false;
                return;
            }
            if (!_irqLatched)
            {
                _irqLatched = true;
                _irq13(true);
            }
        }
    }
}
