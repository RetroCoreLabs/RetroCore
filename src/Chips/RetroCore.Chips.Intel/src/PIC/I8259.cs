//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intel.PIC
{
    /// <summary>
    /// Raised when the PIC's INT output line changes level.
    /// </summary>
    /// <param name="asserted">True when the line is asserted (an unmasked, higher-priority interrupt is pending), false when it is released.</param>
    public delegate void PicInterruptLineHandler(bool asserted);

    /// <summary>
    /// The two I/O ports of the Intel 8259 PIC, as offsets from its base address.
    /// </summary>
    /// <remarks>
    /// The meaning of each port depends on the access and the initialization state:
    ///  - Command port write: ICW1 (bit 4 set), OCW3 (bit 3 set), or OCW2 (otherwise).
    ///  - Command port read: the IRR or the ISR, selected by the last OCW3.
    ///  - Data port write: ICW2/ICW3/ICW4 during init, otherwise OCW1 (the mask).
    ///  - Data port read: the interrupt mask register (IMR).
    /// </remarks>
    public enum I8259Register
    {
        /// <summary>Command/status port — writes ICW1/OCW2/OCW3, reads IRR or ISR.</summary>
        [Description("Command/status — write ICW1/OCW2/OCW3, read IRR or ISR (per last OCW3)")]
        [ChipRegisterBits(typeof(I8259IrqBits), Access = RegisterAccess.ReadWrite)]
        Command = 0,

        /// <summary>Data port — writes ICW2-4 / OCW1 (mask), reads the IMR.</summary>
        [Description("Data — write ICW2-4 during init / OCW1 mask after, read IMR")]
        [ChipRegisterBits(typeof(I8259IrqBits), Access = RegisterAccess.ReadWrite)]
        Data = 1,
    }

    /// <summary>
    /// One bit per interrupt input, the layout of the three 8-bit registers the 8259A reads
    /// back: the Interrupt Request Register, the In-Service Register and the Interrupt Mask
    /// Register.
    /// </summary>
    /// <remarks>
    /// Intel 8259A data sheet, "Interrupt Request Register", "In-Service Register" and
    /// "Interrupt Mask Register": bit n belongs to input IRn. In the IRR a set bit is a
    /// request, in the ISR an interrupt being served, in the IMR a masked input. The command
    /// port reads the IRR or the ISR (whichever the last OCW3 chose); the data port reads the
    /// IMR.
    /// </remarks>
    [System.Flags]
    public enum I8259IrqBits : byte
    {
        /// <summary>
        /// Input IR0.
        /// </summary>
        [Description("Interrupt input IR0")]
        Ir0 = 1 << 0,

        /// <summary>
        /// Input IR1.
        /// </summary>
        [Description("Interrupt input IR1")]
        Ir1 = 1 << 1,

        /// <summary>
        /// Input IR2.
        /// </summary>
        [Description("Interrupt input IR2")]
        Ir2 = 1 << 2,

        /// <summary>
        /// Input IR3.
        /// </summary>
        [Description("Interrupt input IR3")]
        Ir3 = 1 << 3,

        /// <summary>
        /// Input IR4.
        /// </summary>
        [Description("Interrupt input IR4")]
        Ir4 = 1 << 4,

        /// <summary>
        /// Input IR5.
        /// </summary>
        [Description("Interrupt input IR5")]
        Ir5 = 1 << 5,

        /// <summary>
        /// Input IR6.
        /// </summary>
        [Description("Interrupt input IR6")]
        Ir6 = 1 << 6,

        /// <summary>
        /// Input IR7.
        /// </summary>
        [Description("Interrupt input IR7")]
        Ir7 = 1 << 7,
    }

    /// <summary>
    /// Intel 8259 / 8259A Programmable Interrupt Controller.
    /// </summary>
    /// <remarks>
    /// The 8259 turns up to eight prioritised IRQ inputs into a single INT line to
    /// the CPU plus a programmable interrupt vector. It supports edge / level
    /// triggering, normal and automatic end-of-interrupt, priority rotation, and
    /// master/slave cascading (up to 64 interrupts).
    ///
    /// <para>This is a CPU-agnostic chip: it raises <see cref="OnIRQ"/> when its INT
    /// line changes and the machine bridges that to the CPU. During the CPU's
    /// interrupt-acknowledge cycle the machine calls <see cref="GetInterruptVector"/>
    /// to move the highest-priority request from the IRR into the ISR and read its
    /// vector. The chip is not clocked — all behaviour is driven by port writes and
    /// IRQ-line changes.</para>
    ///
    /// IBM PC/XT uses a single master at ports 0x20-0x21 (IRQ0-7 → vectors 0x08-0x0F).
    /// The AT adds a slave at 0xA0-0xA1 cascaded on IRQ2.
    /// </remarks>
    [Chip(0,
        Name = "Intel 8259A PIC",
        Description = "Programmable Interrupt Controller — 8 prioritised IRQs, cascadable to 64, programmable vectors",
        Manufacturer = "Intel",
        PartNumber = "8259A",
        Year = 1976)]
    [ChipRegisterMap(typeof(I8259Register))]
    [ChipIndirectRegisterMap(typeof(I8259InternalRegister), RegionName = "Internal registers")]
    public class I8259 : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private readonly uint _startPort;
        private readonly uint _endPort;
        private readonly bool _isMaster;

        private byte _imr = 0xFF;        // interrupt mask (1 = masked)
        private byte _irr;               // interrupt request register
        private byte _isr;               // in-service register
        private byte _irqLineState;      // physical level of each IRQ input (edge detect)

        private readonly byte[] _icw = new byte[4];
        private int _icwStep;
        private bool _initializationMode;

        private byte _vectorOffset = 0x08;
        private bool _autoEOI;
        private bool _levelTriggered;
        private bool _rotateOnAutoEOI;
        private byte _priorityBase;
        private bool _needICW4;
        private bool _singleMode;
        private bool _readISR;

        private I8259? _slavePIC;
        private byte _slaveIRQ = 2;
        private byte _cascadeMask;

        private bool _lastIRQState;

        /// <summary>Raised when the INT output line changes level. The machine wires this to the CPU's interrupt input.</summary>
        public event PicInterruptLineHandler? OnIRQ;

        /// <summary>
        /// Construct an 8259 PIC.
        /// </summary>
        /// <param name="startPort">Base I/O port (0x20 master / 0xA0 slave on the IBM PC).</param>
        /// <param name="length">Number of ports claimed (2 — command + data).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        /// <param name="isMaster">True for the master PIC, false for a cascaded slave.</param>
        public I8259(uint startPort, uint length, string name, bool isMaster = true)
        {
            _startPort = startPort;
            _endPort = startPort + length - 1;
            _isMaster = isMaster;
            Name = name;
            Reset();
        }

        /// <summary>True when this is the master PIC, false for a slave.</summary>
        public bool IsMaster => _isMaster;

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        /// <remarks>Command port returns the IRR or ISR (per the last OCW3); data port returns the IMR. Neither read mutates state.</remarks>
        public byte ReadPort(uint port)
        {
            uint offset = port - _startPort;
            if (offset == (uint)I8259Register.Command)
                return _readISR ? _isr : _irr;
            if (offset == (uint)I8259Register.Data)
                return _imr;
            return 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((I8259InternalRegister)registerIndex)
            {
                case I8259InternalRegister.InterruptRequest: return _irr;
                case I8259InternalRegister.InService: return _isr;
                case I8259InternalRegister.InterruptMask: return _imr;
                case I8259InternalRegister.RequestLines: return _irqLineState;
                case I8259InternalRegister.Icw1: return _icw[0];
                case I8259InternalRegister.Icw2: return _icw[1];
                case I8259InternalRegister.Icw3: return _icw[2];
                case I8259InternalRegister.Icw4: return _icw[3];
                case I8259InternalRegister.VectorBase: return _vectorOffset;
                case I8259InternalRegister.HighestPriority: return _priorityBase;
                case I8259InternalRegister.ReadSelect: return _readISR ? (byte)1 : (byte)0;
                case I8259InternalRegister.RotateInAutomaticEoi: return _rotateOnAutoEOI ? (byte)1 : (byte)0;
                case I8259InternalRegister.InitializationStep: return (byte)_icwStep;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            uint offset = port - _startPort;
            if (offset == (uint)I8259Register.Command)
                WriteCommandPort(value);
            else if (offset == (uint)I8259Register.Data)
                WriteDataPort(value);
        }

        /// <summary>
        /// Set the level of an IRQ input line. Edge-triggered mode latches a request
        /// on the low→high transition; level-triggered mode tracks the line directly.
        /// </summary>
        /// <param name="irqNumber">IRQ line 0-7 (0 = highest hardware priority).</param>
        /// <param name="state">True to assert the line, false to release it.</param>
        public void SetIRQ(int irqNumber, bool state)
        {
            if (state)
                RaiseIRQ(irqNumber);
            else
                LowerIRQ(irqNumber);
        }

        /// <summary>
        /// Perform a CPU interrupt-acknowledge: move the highest-priority unmasked
        /// request from the IRR into the ISR and return its vector.
        /// </summary>
        /// <returns>The interrupt vector (vector base + IRQ), or 0xFF when nothing is pending (a spurious interrupt).</returns>
        public byte GetInterruptVector()
        {
            return TryGetPendingInterrupt(out byte vector) ? vector : (byte)0xFF;
        }

        /// <summary>
        /// Try to acknowledge the highest-priority pending interrupt.
        /// </summary>
        /// <param name="vector">Receives the acknowledged vector when the method returns true.</param>
        /// <returns>True when an unmasked interrupt was acknowledged; false when none is pending or a higher-priority interrupt is already in service.</returns>
        public bool TryGetPendingInterrupt(out byte vector)
        {
            vector = 0;
            RefreshCascade();
            for (int i = 0; i < 8; i++)
            {
                int irq = (_priorityBase + i) & 0x07;
                byte mask = (byte)(1 << irq);

                // An in-service interrupt blocks all lower priorities (8259A spec).
                if ((_isr & mask) != 0)
                    return false;

                if ((_irr & mask) != 0 && (_imr & mask) == 0)
                {
                    // Cascade: a request on the slave's line is serviced by the slave.
                    if (_isMaster && irq == _slaveIRQ && _slavePIC != null)
                    {
                        if (_slavePIC.TryGetPendingInterrupt(out vector))
                        {
                            _irr &= (byte)~mask;
                            if (!_autoEOI)
                                _isr |= mask;
                            else if (_rotateOnAutoEOI)
                                _priorityBase = (byte)((irq + 1) & 0x07);
                            UpdateIRQLine();
                            return true;
                        }
                    }

                    _irr &= (byte)~mask;
                    if (!_autoEOI)
                        _isr |= mask;
                    else if (_rotateOnAutoEOI)
                        _priorityBase = (byte)((irq + 1) & 0x07);

                    vector = (byte)(_vectorOffset + irq);
                    UpdateIRQLine();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Cascade a slave PIC onto one of this master's IRQ lines.
        /// </summary>
        /// <param name="slave">The slave PIC to attach.</param>
        /// <param name="irqLine">Master IRQ line the slave's INT output drives (IRQ2 on the IBM PC/AT).</param>
        public void SetSlave(I8259 slave, byte irqLine = 2)
        {
            if (!_isMaster)
                return;

            _slavePIC = slave;
            _slaveIRQ = irqLine;
            // The slave's INT output is the master's IR input on the cascade line: when it
            // goes low an unacknowledged cascade request is withdrawn, whatever the trigger
            // mode (see LowerIRQ).
            slave.OnIRQ += asserted => SetIRQ(_slaveIRQ, asserted);
        }

        /// <summary>Format the live register state for debugging (IRR / IMR / ISR / vector / priority).</summary>
        /// <returns>A single-line summary of the PIC's current state.</returns>
        public string GetDebugState()
        {
            return $"IRR=0x{_irr:X2} IMR=0x{_imr:X2} ISR=0x{_isr:X2} " +
                   $"Vector=0x{_vectorOffset:X2} Priority={_priorityBase} " +
                   $"AutoEOI={_autoEOI} IRQ={(byte)(_irr & ~_imr & ~_isr):X2}";
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _imr = 0xFF;
            _irr = 0;
            _isr = 0;
            _irqLineState = 0x00;

            _initializationMode = false;
            _icwStep = 0;
            for (int i = 0; i < _icw.Length; i++)
                _icw[i] = 0;

            _vectorOffset = _isMaster ? (byte)0x08 : (byte)0x70;
            _autoEOI = false;
            _levelTriggered = false;
            _rotateOnAutoEOI = false;
            _priorityBase = 0;
            _needICW4 = false;
            _singleMode = false;
            _readISR = false;
            _cascadeMask = 0;
            _lastIRQState = false;
        }

        // ── Private — port-write decode ──────────────────────────────────────────

        private void WriteCommandPort(byte value)
        {
            if ((value & 0x10) != 0)
                WriteICW1(value);
            else if ((value & 0x08) != 0)
                WriteOCW3(value);
            else
                WriteOCW2(value);
        }

        private void WriteDataPort(byte value)
        {
            if (_initializationMode)
            {
                if (_icwStep == 2)
                    WriteICW2(value);
                else if (_icwStep == 3)
                    WriteICW3(value);
                else if (_icwStep == 4)
                    WriteICW4(value);
            }
            else
            {
                WriteOCW1(value);
            }
        }

        // ── Private — initialization command words ───────────────────────────────

        private void WriteICW1(byte value)
        {
            _icw[0] = value;
            _initializationMode = true;
            _icwStep = 2;

            _levelTriggered = (value & 0x08) != 0;
            _needICW4 = (value & 0x01) != 0;
            _singleMode = (value & 0x02) != 0;

            _imr = 0xFF;
            _isr = 0;
            _irr = 0;
            _priorityBase = 0;
        }

        private void WriteICW2(byte value)
        {
            _icw[1] = value;
            _vectorOffset = (byte)(value & 0xF8);

            if (_singleMode)
            {
                _icwStep = _needICW4 ? 4 : 0;
                if (!_needICW4)
                    _initializationMode = false;
            }
            else
            {
                _icwStep = 3;
            }
        }

        private void WriteICW3(byte value)
        {
            _icw[2] = value;
            _cascadeMask = value;
            _icwStep = _needICW4 ? 4 : 0;
            if (!_needICW4)
                _initializationMode = false;
        }

        private void WriteICW4(byte value)
        {
            _icw[3] = value;
            _autoEOI = (value & 0x02) != 0;
            _initializationMode = false;
            _icwStep = 0;
        }

        // ── Private — operation command words ────────────────────────────────────

        private void WriteOCW1(byte value)
        {
            byte oldMask = _imr;
            _imr = value;
            if (oldMask != _imr)
                UpdateIRQLine();
        }

        private void WriteOCW2(byte value)
        {
            byte command = (byte)((value >> 5) & 0x07);
            byte irqLevel = (byte)(value & 0x07);

            switch (command)
            {
                case 0x01: // non-specific EOI
                    NonSpecificEOI();
                    break;
                case 0x03: // specific EOI
                    SpecificEOI(irqLevel);
                    break;
                case 0x05: // rotate on non-specific EOI
                    _rotateOnAutoEOI = true;
                    NonSpecificEOI();
                    break;
                case 0x04: // set rotate-in-auto-EOI
                    _rotateOnAutoEOI = true;
                    break;
                case 0x00: // clear rotate-in-auto-EOI
                    _rotateOnAutoEOI = false;
                    break;
                case 0x07: // rotate on specific EOI
                    SpecificEOI(irqLevel);
                    _priorityBase = (byte)((irqLevel + 1) & 0x07);
                    break;
                case 0x06: // set priority
                    _priorityBase = (byte)((irqLevel + 1) & 0x07);
                    break;
                case 0x02: // no operation
                    break;
            }

            UpdateIRQLine();
        }

        private void WriteOCW3(byte value)
        {
            if ((value & 0x03) == 0x02)
                _readISR = false; // read IRR
            else if ((value & 0x03) == 0x03)
                _readISR = true;  // read ISR
        }

        // ── Private — end of interrupt ───────────────────────────────────────────

        private void NonSpecificEOI()
        {
            for (int i = 0; i < 8; i++)
            {
                int irq = (_priorityBase + i) & 0x07;
                byte mask = (byte)(1 << irq);
                if ((_isr & mask) != 0)
                {
                    _isr &= (byte)~mask;
                    if (_rotateOnAutoEOI)
                        _priorityBase = (byte)((irq + 1) & 0x07);
                    break;
                }
            }
        }

        private void SpecificEOI(int irqLevel)
        {
            byte mask = (byte)(1 << irqLevel);
            _isr &= (byte)~mask;
        }

        // ── Private — IRQ line handling ──────────────────────────────────────────

        private void RaiseIRQ(int irqNumber)
        {
            if (irqNumber < 0 || irqNumber > 7)
                return;

            byte mask = (byte)(1 << irqNumber);
            byte previousLineState = _irqLineState;
            _irqLineState |= mask;

            if (!_levelTriggered)
            {
                // Edge-triggered: latch only on the low→high transition.
                bool wasLow = (previousLineState & mask) == 0;
                if (wasLow)
                {
                    _irr |= mask;
                    UpdateIRQLine();
                }
            }
            else
            {
                _irr |= mask;
                UpdateIRQLine();
            }
        }

        private void LowerIRQ(int irqNumber)
        {
            if (irqNumber < 0 || irqNumber > 7)
                return;

            byte mask = (byte)(1 << irqNumber);
            _irqLineState &= (byte)~mask;

            // Releasing the line withdraws a request that has not been acknowledged, in
            // edge-triggered mode as well as level-triggered: the request latch (the IRR bit)
            // is "a transparent D type latch" whose input is IR ANDed with the edge-sense
            // latch, following it whenever FREEZE is inactive (outside INTA and poll), so the
            // IRR bit goes low with the IR line. "In both the edge and level triggered modes
            // the IR inputs must remain high until after the falling edge of the first INTA.
            // If the IR input goes low before this time a DEFAULT IR7 will occur." Intel
            // 8259A data sheet (231468), Figure 9 "Priority Cell - Simplified Logic Diagram"
            // and page 18. What edge mode adds is the edge-sense latch: a line held high
            // after its request was acknowledged makes no second request until it has been
            // low again (RaiseIRQ). Until 2026-11-04 this model kept the IRR bit set in edge
            // mode after the line went low; QNX 4 reads IRR after taking a key from the 8042
            // and waits for the keyboard bit to clear, and it never did.
            _irr &= (byte)~mask;
            UpdateIRQLine();
        }

        /// <summary>
        /// True when this PIC currently drives its INT output — it has an unmasked interrupt
        /// request that is not blocked by an equal- or higher-priority in-service interrupt.
        /// A master uses this to sample a cascaded slave's INT level on the cascade IR line.
        /// </summary>
        /// <returns><c>true</c> when the INT output is asserted.</returns>
        public bool HasPendingRequest()
        {
            for (int i = 0; i < 8; i++)
            {
                int irq = (_priorityBase + i) & 0x07;
                byte mask = (byte)(1 << irq);
                if ((_isr & mask) != 0) return false;
                if ((_irr & mask) != 0 && (_imr & mask) == 0) return true;
            }
            return false;
        }

        // A master samples its cascaded slave's INT output as a LEVEL on the cascade IR line:
        // while the slave asserts INT, the cascade IRR bit is (re)set. This re-triggers the
        // edge-latched master for a SECOND slave interrupt that is still pending after the
        // first was acknowledged — the slave's INT line never returns low between them, so
        // without this the master IR2 would never re-latch and the slave's remaining requests
        // would be stuck. (Symptom: the PC/AT hanging in fixed-disk POST waiting for IRQ14
        // while IRQ8 held the slave INT high, so the IDE interrupt never reached the CPU.)
        private void RefreshCascade()
        {
            if (_isMaster && _slavePIC != null && _slavePIC.HasPendingRequest())
                _irr |= (byte)(1 << _slaveIRQ);
        }

        private void UpdateIRQLine()
        {
            RefreshCascade();
            bool foundPending = false;
            for (int i = 0; i < 8; i++)
            {
                int irq = (_priorityBase + i) & 0x07;
                byte mask = (byte)(1 << irq);

                // An in-service interrupt blocks all lower priorities.
                if ((_isr & mask) != 0)
                    break;

                if ((_irr & mask) != 0 && (_imr & mask) == 0)
                {
                    foundPending = true;
                    break;
                }
            }

            if (foundPending != _lastIRQState)
            {
                _lastIRQState = foundPending;
                OnIRQ?.Invoke(foundPending);
            }
        }
    }
}
