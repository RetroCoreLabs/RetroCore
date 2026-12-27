//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.C64;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The RAM Expansion Unit and the geoRAM in a Commodore 64: every test of
    /// <see cref="ExpansionMachineTestsBase"/>, run by the C64's own 6510.
    /// </summary>
    [TestFixture]
    public class C64ExpansionDeviceTests : ExpansionMachineTestsBase
    {
        private C64Machine _c64 = null!;

        private const uint PortDirection = 0x0000;

        private const byte KernalPortDirection = 0x2F;

        /// <inheritdoc/>
        internal override GeosTarget Target => GeosTarget.C64;

        /// <inheritdoc/>
        protected override ICommodoreExpansionDevice? PluggedDevice => _c64.ExpansionDevice;

        /// <inheritdoc/>
        protected override ushort ProgramCounter
        {
            get => (ushort)_c64.Cpu.Registers.State.PC;
            set => _c64.Cpu.Registers.State.PC = value;
        }

        /// <summary>
        /// Closes the machine of the test that just ran. The C64 holds drives with their own
        /// ROM and their disk files since the merge of 2026-12-27 and must be closed.
        /// </summary>
        [TearDown]
        public void DisposeMachine()
        {
            _c64?.Dispose();
        }

        /// <inheritdoc/>
        protected override void NewMachine()
        {
            _c64?.Dispose();
            _c64 = new C64Machine(basicRom: null);
            _c64.Run(1);                            // takes the RESET that building the machine left waiting
            SetPortDirection();
            BankAsGeos();
        }

        /// <inheritdoc/>
        protected override void Attach(ICommodoreExpansionDevice? device)
        {
            Assert.That(_c64.AttachExpansionDevice(device), Is.True, "the port took the device");
        }

        /// <inheritdoc/>
        protected override byte Peek(uint address) => _c64.Peek(address);

        /// <inheritdoc/>
        protected override void Poke(uint address, byte value) => _c64.Poke(address, value);

        /// <inheritdoc/>
        protected override void Run(int instructions) => _c64.Run(instructions);

        /// <inheritdoc/>
        protected override void ResetMachine()
        {
            _c64.Reset();
            _c64.Run(1);
            SetPortDirection();
            BankAsGeos();
        }

        // After a reset the 6510 port has direction 0: every bit is an input, the three bank
        // lines read high and a write to $01 changes no banking. The KERNAL writes $2F to $00
        // in its reset routine before anything else uses the port; these tests run no KERNAL,
        // so they do the same here.
        private void SetPortDirection() => _c64.Poke(PortDirection, KernalPortDirection);

        /// <inheritdoc/>
        protected override void BankIoIn() => _c64.Poke(GeosReuCode.CpuData, GeosReuCode.IoIn);

        /// <inheritdoc/>
        protected override void BankAsGeos() => _c64.Poke(GeosReuCode.CpuData, GeosReuCode.Ram64K);

        /// <inheritdoc/>
        protected override void AssertBankingIsGeos()
        {
            // END_IO_X put CPU_DATA back. Bits 2-0 are the banking; the upper bits are not GEOS's.
            Assert.That(_c64.Peek(GeosReuCode.CpuData) & 0x07, Is.EqualTo(GeosReuCode.Ram64K & 0x07), "CPU_DATA is RAM_64K again");
        }

        /// <inheritdoc/>
        protected override void PokeRamUnderIo(uint address, byte value)
        {
            BankAsGeos();                           // RAM_64K: $D000-$DFFF is RAM
            _c64.Poke(address, value);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// With nothing in the port nothing drives the data bus, and the byte the VIC-II read in
        /// the first half of the cycle stays on it (C64IoBlock.ReadOpenBus).
        /// </remarks>
        protected override byte EmptyPortByte => ((RetroCore.Chips.MOS.Video.VICII.Vic2Base)((RetroCore.Machines.Base.IGraphicsMachine)_c64).Display).FirstHalfByte();

        /// <inheritdoc/>
        protected override byte PeekRamUnderIo(uint address)
        {
            BankAsGeos();                           // RAM_64K: $D000-$DFFF is RAM
            byte value = _c64.Peek(address);
            BankIoIn();
            return value;
        }

        /// <inheritdoc/>
        /// <remarks>The example of Commodore Hacking issue 8, "Using All C64 Memory", ending in GEOS's IO_IN.</remarks>
        internal override void EmitWriteFF00WithIoBankedOut(Mos6502Program p)
        {
            p.Op(0x78);                             // sei
            p.Op(0xA5, GeosReuCode.CpuData);        // lda $01
            p.Op(0x29, 0x30);                       // and #$30
            p.Op(0x85, GeosReuCode.CpuData);        // sta $01    ; switch on 64 KByte RAM
            p.Abs(0xAD, 0xFF00);                    // lda $FF00  ; do not change the contents of $FF00
            p.Abs(0x8D, 0xFF00);                    // sta $FF00  ; execute DMA
            p.Op(0xA9, GeosReuCode.IoIn);           // lda #IO_IN
            p.Op(0x85, GeosReuCode.CpuData);        // sta $01
        }
    }
}
