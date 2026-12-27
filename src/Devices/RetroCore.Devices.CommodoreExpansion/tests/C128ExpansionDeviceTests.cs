//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.C128;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The RAM Expansion Unit and the geoRAM in a Commodore 128: every test of
    /// <see cref="ExpansionMachineTestsBase"/>, run by the C128's own 8502, and the rules only
    /// the C128 has (which RAM block a transfer reaches, the 2 MHz switch).
    /// </summary>
    [TestFixture]
    public class C128ExpansionDeviceTests : ExpansionMachineTestsBase
    {
        // MMU configuration values ($FF00): bit 0 = 0 banks the I/O chips in, bits 7-6 pick the RAM block.
        private const byte AllRamIoInBlock0 = 0x3E;
        private const byte AllRamBlock1 = 0x7F;

        // MMU RAM configuration register $D506 ("rcr" in the GEOS source): bits 7-6 pick the
        // RAM block of the VIC and of DMA. GEOS 128 sets $40 = block 1 (kernal/header/header.s).
        private const uint Rcr = 0xD506;
        private const byte RcrBlock0 = 0x00;
        private const byte RcrBlock1 = 0x40;

        private C128Machine _c128 = null!;

        /// <inheritdoc/>
        internal override GeosTarget Target => GeosTarget.C128;

        /// <inheritdoc/>
        protected override ICommodoreExpansionDevice? PluggedDevice => _c128.ExpansionDevice;

        /// <inheritdoc/>
        protected override ushort ProgramCounter
        {
            get => (ushort)_c128.Cpu.Registers.State.PC;
            set => _c128.Cpu.Registers.State.PC = value;
        }

        /// <summary>
        /// Lets go of the machine of the test. The C128 is disposable since it can hold a
        /// real-ROM 1581, whose disk file is open until the machine is disposed.
        /// </summary>
        [TearDown]
        public void DisposeMachine()
        {
            _c128?.Dispose();
        }

        /// <inheritdoc/>
        protected override void NewMachine()
        {
            _c128?.Dispose();
            _c128 = new C128Machine(c64Rom: null);
            _c128.Run(1);                           // takes the RESET that building the machine left waiting
            BankAsGeos();
        }

        /// <inheritdoc/>
        protected override void Attach(ICommodoreExpansionDevice? device) => _c128.AttachExpansionDevice(device);

        /// <inheritdoc/>
        protected override byte Peek(uint address) => _c128.Peek(address);

        /// <inheritdoc/>
        protected override void Poke(uint address, byte value) => _c128.Poke(address, value);

        /// <inheritdoc/>
        protected override void Run(int instructions) => _c128.Run(instructions);

        /// <inheritdoc/>
        protected override void ResetMachine()
        {
            _c128.Reset();
            _c128.Run(1);
            BankAsGeos();
        }

        /// <inheritdoc/>
        /// <remarks>GEOS 128's own banking has the I/O chips in.</remarks>
        protected override void BankIoIn() => BankAsGeos();

        /// <inheritdoc/>
        protected override void BankAsGeos()
        {
            _c128.Poke(0xFF00, GeosReuCode.CIoIn);  // LoadB config, CIOIN
            _c128.Poke(Rcr, RcrBlock1);             // LoadB rcr, $40
        }

        /// <inheritdoc/>
        protected override void AssertBankingIsGeos()
        {
            Assert.That(_c128.Peek(0xFF00), Is.EqualTo(GeosReuCode.CIoIn), "config is CIOIN");
        }

        /// <inheritdoc/>
        protected override void PokeRamUnderIo(uint address, byte value)
        {
            _c128.Poke(0xFF00, AllRamBlock1);       // I/O chips out: $D000-$DFFF is RAM of block 1
            _c128.Poke(address, value);
            _c128.Poke(0xFF00, GeosReuCode.CIoIn);
        }

        /// <inheritdoc/>
        protected override byte PeekRamUnderIo(uint address)
        {
            _c128.Poke(0xFF00, AllRamBlock1);       // I/O chips out: $D000-$DFFF is RAM of block 1
            byte value = _c128.Peek(address);
            _c128.Poke(0xFF00, GeosReuCode.CIoIn);
            return value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// On the C128 the write to <c>$FF00</c> is itself the banking change: the value written
        /// banks the I/O chips out, and the same write starts the transfer.
        /// </remarks>
        internal override void EmitWriteFF00WithIoBankedOut(Mos6502Program p)
        {
            p.Op(0x78);                             // sei
            p.Op(0xA9, AllRamBlock1);               // lda #$7F   ; RAM block 1, I/O chips out
            p.Abs(0x8D, 0xFF00);                    // sta $FF00  ; new configuration AND execute DMA
            p.Op(0xA9, GeosReuCode.CIoIn);          // lda #CIOIN
            p.Abs(0x8D, 0xFF00);                    // sta $FF00
        }

        /// <summary>
        /// A transfer reaches the RAM block <c>$D506</c> bits 7-6 pick, not the block the
        /// processor is in through <c>$FF00</c>. Sources: the user's guide ("Bits 6 and 7 of
        /// this register control both the VIC RAM bank pointer and the C128 DMA bank pointer")
        /// and "Mapping the Commodore 128" p. 419 ("These bits, rather than bits 6-7 of the
        /// configuration register, determine which block of 128 system RAM is affected by REC
        /// transfer operations").
        /// </summary>
        [TestCase(RcrBlock0, 0x0B)]
        [TestCase(RcrBlock1, 0x1B)]
        public void Transfer_ReachesTheRamBlockOfD506_NotTheBlockOfFF00(byte rcr, int expectedFirstByte)
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);

            // The same address in both RAM blocks, with different content.
            _c128.Poke(0xFF00, AllRamIoInBlock0);
            for (int i = 0; i < 16; i++)
            {
                _c128.Poke((uint)(0x5000 + i), (byte)(0x0B + i));
            }
            _c128.Poke(0xFF00, GeosReuCode.CIoIn);  // processor in block 1 from here on
            for (int i = 0; i < 16; i++)
            {
                _c128.Poke((uint)(0x5000 + i), (byte)(0x1B + i));
            }

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            p.Op(0xA9, rcr);                        // lda #rcr
            p.Abs(0x8D, 0xD506);                    // sta $D506
            EmitLoadReuRegisters(p, computer: 0x5000, reu: 0x0000, bank: 0, length: 16);
            p.Op(0xA9, 0x90);                       // lda #%10010000 ; computer -> unit, at once
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            for (int i = 0; i < 16; i++)
            {
                Assert.That(reu.Memory[i], Is.EqualTo(expectedFirstByte + i), "unit byte " + i);
            }
        }

        /// <summary>
        /// A fetch writes into the block <c>$D506</c> picks too: with block 0 picked and the
        /// processor in block 1, block 1 is left alone.
        /// </summary>
        [Test]
        public void Fetch_WritesIntoTheRamBlockOfD506()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            reu.Memory[0] = 0xC3;
            Attach(reu);
            _c128.Poke(0x5000, 0x1B);               // block 1 (the processor's)

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            p.Op(0xA9, RcrBlock0);                  // lda #$00
            p.Abs(0x8D, 0xD506);                    // sta $D506
            EmitLoadReuRegisters(p, computer: 0x5000, reu: 0x0000, bank: 0, length: 1);
            p.Op(0xA9, 0x91);                       // lda #%10010001 ; unit -> computer, at once
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            Assert.That(_c128.Peek(0x5000), Is.EqualTo(0x1B), "block 1 was not written");
            _c128.Poke(0xFF00, AllRamIoInBlock0);
            Assert.That(_c128.Peek(0x5000), Is.EqualTo(0xC3), "block 0 got the byte");
        }
    }
}
