//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.PIA.MC6821;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.PIA
{
    /// <summary>
    /// Tests for the MC6821 Peripheral Interface Adapter. Covers the four
    /// register addresses (data A, control A, data B, control B), DDR
    /// selection, CA1/CB1 edge-driven IRQ, CA2/CB2 output mode, and the
    /// combined (open-drain) <see cref="MC6821PIA.OnInterrupt"/> aggregation.
    /// </summary>
    [TestFixture]
    public class MC6821PIATests
    {
        private const uint BaseAddress = 0xFF00;

        // Register offsets — same decode as the hardware's RS1/RS0 pins.
        private const uint RegPA = BaseAddress + 0;
        private const uint RegCRA = BaseAddress + 1;
        private const uint RegPB = BaseAddress + 2;
        private const uint RegCRB = BaseAddress + 3;

        private MC6821PIA _pia = null!;

        [SetUp]
        public void SetUp()
        {
            _pia = new MC6821PIA(BaseAddress, 4, "TestPIA");
        }

        [Test]
        public void IMemoryDevice_StartEndSize_AreCorrect()
        {
            Assert.That(_pia.StartAddress, Is.EqualTo(BaseAddress));
            Assert.That(_pia.EndAddress, Is.EqualTo(BaseAddress + 3));
            Assert.That(_pia.Size, Is.EqualTo(4u));
        }

        [Test]
        public void IMemoryDevice_IsMappedAddress_ClaimsFourRegistersOnly()
        {
            Assert.That(_pia.IsMappedAddress(BaseAddress), Is.True);
            Assert.That(_pia.IsMappedAddress(BaseAddress + 3), Is.True);
            Assert.That(_pia.IsMappedAddress(BaseAddress - 1), Is.False);
            Assert.That(_pia.IsMappedAddress(BaseAddress + 4), Is.False);
        }

        [Test]
        public void AfterReset_DDRIsSelected_ReadingDataRegisterReturnsDDR()
        {
            // On reset the control register is 0 (bit 2 = 0 = DDR selected), so
            // accessing the data register address actually hits the DDR register.
            _pia.WriteByte(RegPA, 0xAA);               // writes DDR = 0xAA
            _pia.WriteByte(RegCRA, 0x04);              // flip bit 2 to select peripheral register
            Assert.That(_pia.portA.registerDDR, Is.EqualTo(0xAA));
        }

        [Test]
        public void WritingPeripheralRegister_WithAllOutputs_DrivesBusThroughOnPortWrite()
        {
            // Configure Port A as all outputs (DDR = 0xFF) then select peripheral register.
            _pia.WriteByte(RegPA, 0xFF);  // DDR
            _pia.WriteByte(RegCRA, 0x04); // CRA bit 2 = 1 — peripheral register selected

            byte receivedValue = 0x00;
            PortType receivedPort = PortType.PORT_B;
            _pia.OnPortWrite += (pt, v) => { receivedPort = pt; receivedValue = v; };

            _pia.WriteByte(RegPA, 0x55);

            Assert.That(receivedPort, Is.EqualTo(PortType.PORT_A));
            Assert.That(receivedValue, Is.EqualTo(0x55));
        }

        [Test]
        public void ReadingPortB_GivesItsInputsFromOutsideAndItsOutputsFromTheRegister()
        {
            _pia.WriteByte(RegPB, 0x0F);     // the lower four lines are outputs
            _pia.WriteByte(RegCRB, 0x04);
            _pia.WriteByte(RegPB, 0x05);
            _pia.OnPortRead += (PortType pt, ref byte v) =>
            {
                if (pt == PortType.PORT_B) v = 0xAA;
            };

            Assert.That(_pia.ReadByte(RegPB), Is.EqualTo(0xA5));
        }

        [Test]
        public void ReadingPeripheralRegister_InvokesOnPortRead_WithExternalDataInjected()
        {
            // Configure Port A as all inputs (DDR = 0x00) then select peripheral register.
            _pia.WriteByte(RegPA, 0x00);  // DDR
            _pia.WriteByte(RegCRA, 0x04); // peripheral register selected

            _pia.OnPortRead += (PortType pt, ref byte v) =>
            {
                // External peripheral places 0x3C on the pins when the PIA samples Port A.
                if (pt == PortType.PORT_A) v = 0x3C;
            };

            byte readValue = _pia.ReadByte(RegPA);

            // Port A (all inputs) returns the external value AND'd with the pin sinks;
            // out_sink = 0xFF, in_sink = 0xFF, so the external 0x3C drops through unchanged.
            Assert.That(readValue, Is.EqualTo(0x3C));
        }

        [Test]
        public void CA1_FallingEdge_WithIrqEnabled_RaisesOnInterrupt()
        {
            // CRA = 0x01 — b0=1 enables IRQ from CA1, b1=0 selects falling-edge as active.
            _pia.WriteByte(RegCRA, 0x01);

            bool irqAsserted = false;
            _pia.OnInterrupt += active => { if (active) irqAsserted = true; };

            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);

            Assert.That(irqAsserted, Is.True);
        }

        [Test]
        public void CA1_FallingEdge_WithIrqDisabled_SetsFlagButDoesNotFire()
        {
            // CRA = 0x00 — IRQ disabled; the flag still latches per hardware.
            _pia.WriteByte(RegCRA, 0x00);

            bool irqAsserted = false;
            _pia.OnInterrupt += active => { if (active) irqAsserted = true; };

            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);

            Assert.That(irqAsserted, Is.False, "CPU interrupt line must remain released while CRA bit 0 = 0.");
            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.True, "IRQ1 flag still latches on active transition even when IRQ is masked — per MC6821 datasheet.");
        }

        [Test]
        public void CA1_FallingEdge_WhileConfiguredForRisingEdge_NoFlagSet()
        {
            // CRA = 0x03 — b0=1 IRQ enabled, b1=1 rising-edge active.
            _pia.WriteByte(RegCRA, 0x03);

            bool irqAsserted = false;
            _pia.OnInterrupt += active => { if (active) irqAsserted = true; };

            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW); // wrong polarity

            Assert.That(irqAsserted, Is.False);
            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.False);
        }

        [Test]
        public void ReadingDataRegister_ClearsLatchedIrqFlag_AndReleasesInterrupt()
        {
            // MC6821: the IRQ flag (CRA bit 7) is cleared by a read of the PERIPHERAL
            // DATA register, NOT by a read of the control register. (Datasheet: IRQA1
            // "automatically cleared by an MPU Read of Output Register A".) Enable IRQ
            // on CA1 falling edge (bit 0) and select the peripheral data register
            // (bit 2) so RegPA reaches the data register rather than the DDR.
            _pia.WriteByte(RegCRA, 0x05);

            int transitions = 0;
            bool lastState = false;
            _pia.OnInterrupt += active => { transitions++; lastState = active; };

            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);
            Assert.That(lastState, Is.True, "Interrupt should be asserted after the triggering edge.");

            // A CONTROL-register read returns the flag in bit 7 but must NOT clear it.
            byte cra = _pia.ReadByte(RegCRA);
            Assert.That(cra & 0x80, Is.EqualTo(0x80), "CRA bit 7 reflects the latched IRQ1 flag at the moment of read.");
            Assert.That(lastState, Is.True, "Interrupt must STILL be asserted after a control-register read — control reads do not clear the flag.");

            // A PERIPHERAL DATA-register read clears the latched flag and releases the IRQ.
            byte pa = _pia.ReadByte(RegPA);
            Assert.That(lastState, Is.False, "Interrupt must release after reading the peripheral data register (which clears the latched flag).");
        }

        [Test]
        public void CB2_OutputMode_BitSet_InvokesOnControlLine2Update_WithPortB()
        {
            // CRB = 0x34 — b2=1 peripheral register selected, b3=0 (bit3 = line state),
            // b4=1 bit 3 controls CB2 directly, b5=1 CB2 is output.
            bool raised = false;
            PortType receivedPort = PortType.PORT_A;
            bool receivedValue = false;
            _pia.OnControlLine2Update += (pt, v) => { raised = true; receivedPort = pt; receivedValue = v; };

            _pia.WriteByte(RegCRB, 0x38); // bit 3 set → CB2 high

            Assert.That(raised, Is.True);
            Assert.That(receivedPort, Is.EqualTo(PortType.PORT_B));
            Assert.That(receivedValue, Is.True);
        }

        [Test]
        public void Both_PortA_And_PortB_Contribute_To_OpenDrain_IRQ_Aggregation()
        {
            // Enable both ports for CA1/CB1 falling-edge IRQ (bit 0) and select the
            // peripheral data registers (bit 2) so RegPA/RegPB reach the data register
            // — the MC6821 clears the IRQ flag on a DATA read, not a control read.
            _pia.WriteByte(RegCRA, 0x05);
            _pia.WriteByte(RegCRB, 0x05);

            int changes = 0;
            bool asserted = false;
            _pia.OnInterrupt += active => { changes++; asserted = active; };

            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);
            Assert.That(asserted, Is.True);
            int changesAfterA = changes;

            // Triggering B while A is still latched must NOT re-assert — the line
            // is already active-low; aggregation is edge-triggered on the combined state.
            _pia.SetControlLine(ControlPin.CB1, SignalEdge.HIGH_LOW);
            Assert.That(changes, Is.EqualTo(changesAfterA),
                "Combined IRQ only emits when aggregated state changes — no double-fire while A is already asserted.");

            // Clearing A alone (read peripheral DATA register A) does NOT release the
            // line because B is still asserted.
            _pia.ReadByte(RegPA);
            Assert.That(asserted, Is.True,
                "Open-drain aggregation: clearing one port while the other is still asserting keeps IRQ low.");

            // Clearing B (read peripheral DATA register B) now releases.
            _pia.ReadByte(RegPB);
            Assert.That(asserted, Is.False);
        }

        [Test]
        public void Reset_ClearsAllFlags_AndLowersInterrupt()
        {
            _pia.WriteByte(RegCRA, 0x01);
            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);

            bool lastState = false;
            _pia.OnInterrupt += active => lastState = active;

            _pia.Reset();

            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.False);
            Assert.That(_pia.portA.registerPeripheral, Is.EqualTo(0));
            Assert.That(_pia.portA.registerDDR, Is.EqualTo(0));
            Assert.That(_pia.portA.registerData, Is.EqualTo(0));
            // Reset does not fire OnInterrupt again here because the subscriber was
            // added after the original trigger; the important invariant is that the
            // internal flags are cleared so future activity behaves from a clean state.
            Assert.That(lastState, Is.False);
        }

        [Test]
        public void Reset_WhileIrqAsserted_ReleasesTheLine_AndTheNextEdgeAssertsItAgain()
        {
            bool lastState = false;
            int asserts = 0;
            _pia.OnInterrupt += active => { lastState = active; if (active) asserts++; };

            _pia.WriteByte(RegCRA, 0x01);
            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);
            Assert.That(lastState, Is.True);

            // RESET clears the flags and enables, so the IRQ output goes high-impedance.
            _pia.Reset();
            Assert.That(lastState, Is.False, "reset must release an asserted IRQ line");

            // If the PIA still believed its output was asserted, this edge would raise no change and be lost.
            _pia.WriteByte(RegCRA, 0x01);
            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);
            Assert.That(lastState, Is.True);
            Assert.That(asserts, Is.EqualTo(2));
        }

        [Test]
        public void LargerWindow_RepeatsTheFourRegistersEveryFourBytes()
        {
            // Only RS0/RS1 select a register, so a PIA given 32 bytes (the CoCo's $FF00-$FF1F) answers
            // every fourth byte as the same register. Color BASIC sets PIA0 up through $FF1C-$FF1F.
            MC6821PIA pia = new MC6821PIA(BaseAddress, 0x20, "WidePIA");

            pia.WriteByte(BaseAddress + 0x1D, 0x04);    // CRA image: select the data register
            pia.WriteByte(BaseAddress + 0x1F, 0x05);    // CRB image: data register + CB1 IRQ enable

            Assert.That(pia.PeekByte(BaseAddress + 1), Is.EqualTo(0x04));
            Assert.That(pia.PeekByte(BaseAddress + 3), Is.EqualTo(0x05));
            Assert.That(pia.PeekByte(BaseAddress + 0x07), Is.EqualTo(0x05), "$FF07 is CRB too");

            bool lastState = false;
            pia.OnInterrupt += active => lastState = active;
            pia.SetControlLine(ControlPin.CB1, SignalEdge.HIGH_LOW);
            Assert.That(lastState, Is.True);

            // A read of an image of data register B clears the flag, the same as $FF02 itself.
            pia.ReadByte(BaseAddress + 0x1E);
            Assert.That(lastState, Is.False);
        }

        // ─── PeekByte (debug-safe reads) — required by the Cli chip browser ───

        [Test]
        public void PeekByte_ControlA_returns_IRQ_flag_bits_without_clearing_them()
        {
            // Set up: enable CA1 IRQ, trigger a falling edge — IRQ flag 1 latches.
            _pia.WriteByte(RegCRA, 0x05);                          // bit 0 = IRQ enable, bit 2 = peripheral select
            _pia.SetControlLine(ControlPin.CA1, SignalEdge.HIGH_LOW);

            byte peek1 = _pia.PeekByte(RegCRA);
            Assert.That(peek1 & 0x80, Is.EqualTo(0x80),
                "peek of CRA must see IRQ-flag-1 set");

            // A second peek MUST STILL see the flag — peek doesn't clear.
            byte peek2 = _pia.PeekByte(RegCRA);
            Assert.That(peek2 & 0x80, Is.EqualTo(0x80),
                "peek of CRA must NOT clear the IRQ-flag bit");

            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.True,
                "the internal IRQ-flag latch must remain set after peek");

            // A live read of the CONTROL register returns the flag but does NOT clear it
            // (MC6821: control reads have no effect on the IRQ flags).
            byte liveCra = _pia.ReadByte(RegCRA);
            Assert.That(liveCra & 0x80, Is.EqualTo(0x80), "live control-register read returns the flag");
            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.True,
                "live read of CRA must NOT clear the IRQ-flag latch (real-hardware behaviour)");

            // A live read of the PERIPHERAL DATA register DOES clear the flag.
            _pia.ReadByte(RegPA);
            Assert.That(_pia.portA.irqFlag1_CA1_CB1, Is.False,
                "live read of the peripheral data register clears the IRQ-flag latch (real-hardware behaviour)");
        }

        [Test]
        public void PeekByte_PeripheralRegister_returns_same_as_ReadByte()
        {
            // Peripheral-register reads have no documented side effects on the
            // MC6821 (see Port.ReadData comment), so peek == read.
            _pia.WriteByte(RegCRA, 0x04);   // flip bit 2 to select peripheral register
            _pia.WriteByte(RegPA, 0x55);

            byte peek = _pia.PeekByte(RegPA);
            byte live = _pia.ReadByte(RegPA);
            Assert.That(peek, Is.EqualTo(live),
                "peek and read of the peripheral register must produce the same byte");
        }
    }
}
