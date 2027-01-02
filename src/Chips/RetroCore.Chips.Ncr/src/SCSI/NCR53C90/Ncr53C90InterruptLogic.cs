//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 31 and 32
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 14 to 16
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The interrupt register, the interrupt output and the bits of the status and sequence
    /// step registers that are held with an interrupt.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 53C90 data sheet page 32: "Reading the Interrupt Register while the interrupt pin is
    /// active, causes the interrupt pin, Interrupt Status Register, and Sequence Step Registers
    /// to be cleared ... If the ESP is waiting for the interrupt to be cleared to report the
    /// status of its command, the interrupt pin will be reasserted."
    /// </para>
    /// <para>
    /// 53C94 data sheet page 14: "If the first interrupt is not serviced before the second
    /// finishes, the second interrupt is stacked behind the first. When the interrupt register
    /// is read by the host to service the first interrupt, the contents of the status register,
    /// sequence step register, and interrupt register will change to describe the second
    /// interrupt."
    /// </para>
    /// <para>
    /// So there is one shown interrupt and room for one that waits behind it.
    /// </para>
    /// </remarks>
    internal sealed class Ncr53C90InterruptLogic
    {
        private byte _interrupt;
        private byte _sequenceStep;
        private byte _statusLatch;
        private bool _pin;
        private bool _waiting;
        private byte _waitingInterrupt;
        private byte _waitingSequenceStep;

        /// <summary>
        /// True while the interrupt output is driven.
        /// </summary>
        public bool Pin => _pin;

        /// <summary>
        /// The interrupt register as a read would give it, without the effects of a read.
        /// </summary>
        public byte Interrupt => _interrupt;

        /// <summary>
        /// The sequence step held with the shown interrupt.
        /// </summary>
        public byte SequenceStep => _sequenceStep;

        /// <summary>
        /// The held bits of the status register: gross error, parity error and transfer complete.
        /// </summary>
        public byte StatusLatch => _statusLatch;

        /// <summary>
        /// True while a second interrupt waits behind the shown one.
        /// </summary>
        public bool HasWaiting => _waiting;

        /// <summary>
        /// Sets held bits of the status register.
        /// </summary>
        /// <param name="bits">
        /// The bits to set.
        /// </param>
        public void SetStatus(StatusFlags bits)
        {
            _statusLatch |= (byte)bits;
        }

        /// <summary>
        /// Clears held bits of the status register.
        /// </summary>
        /// <param name="bits">
        /// The bits to clear.
        /// </param>
        public void ClearStatus(StatusFlags bits)
        {
            _statusLatch &= (byte)~(byte)bits;
        }

        /// <summary>
        /// Reports an interrupt.
        /// </summary>
        /// <param name="bits">
        /// The bits of the interrupt register to set.
        /// </param>
        /// <param name="sequenceStep">
        /// The sequence step that belongs to this interrupt.
        /// </param>
        /// <returns>
        /// True when the interrupt output went from off to on. False when an earlier interrupt
        /// is still unread: this one then waits behind it.
        /// </returns>
        public bool Raise(InterruptFlags bits, byte sequenceStep)
        {
            if (_pin)
            {
                _waiting = true;
                _waitingInterrupt |= (byte)bits;
                _waitingSequenceStep = sequenceStep;
                return false;
            }

            _interrupt |= (byte)bits;
            _sequenceStep = sequenceStep;
            _pin = true;
            return true;
        }

        /// <summary>
        /// Sets bits of the interrupt register without driving the interrupt output.
        /// </summary>
        /// <param name="bits">
        /// The bits to set.
        /// </param>
        public void SetWithoutInterrupt(InterruptFlags bits)
        {
            _interrupt |= (byte)bits;
        }

        /// <summary>
        /// The host reads the interrupt register.
        /// </summary>
        /// <param name="wasActive">
        /// True when the interrupt output was driven: the read then cleared the interrupt
        /// register, the held sequence step and the held status bits.
        /// </param>
        /// <param name="again">
        /// True when a waiting interrupt took the place of the one read: the output is driven again.
        /// </param>
        /// <returns>
        /// The interrupt register as it was before the read.
        /// </returns>
        public byte Read(out bool wasActive, out bool again)
        {
            byte value = _interrupt;
            wasActive = _pin;
            again = false;
            if (!_pin)
            {
                return value;
            }

            _interrupt = 0;
            _sequenceStep = 0;
            _statusLatch = 0;
            _pin = false;
            if (_waiting)
            {
                _interrupt = _waitingInterrupt;
                _sequenceStep = _waitingSequenceStep;
                _waiting = false;
                _waitingInterrupt = 0;
                _waitingSequenceStep = 0;
                _pin = true;
                again = true;
            }

            return value;
        }

        /// <summary>
        /// Clears everything and releases the interrupt output.
        /// </summary>
        /// <returns>
        /// True when the interrupt output was driven before.
        /// </returns>
        public bool Reset()
        {
            bool was = _pin;
            _interrupt = 0;
            _sequenceStep = 0;
            _statusLatch = 0;
            _pin = false;
            _waiting = false;
            _waitingInterrupt = 0;
            _waitingSequenceStep = 0;
            return was;
        }
    }
}
