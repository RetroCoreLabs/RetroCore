using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// "Carrier missing" (bit 11) on the ND-100 terminal interface. ND-06.016.01 gives it in BOTH status
    /// registers: input status (IOX 302) and output status (IOX 306, "Bit 11: As for input channel").
    /// SINTRAN's output path reads the output status to notice a hang-up (MP-P2-TERM-DRIV DWRITE,
    /// XC-P2-1 ITTOMR), so a program that only writes, like NOTIS-BG, needs the bit there too.
    /// Found 2026-12-07 on D102 TERMINAL 8: after a TCP drop under NOTIS-BG the user stayed logged in.
    /// </summary>
    [TestFixture]
    public class NDBusTerminalCarrierTests
    {
        private const int InputStatus = 2;   // IOX base+2
        private const int OutputStatus = 6;  // IOX base+6
        private const int InputControl = 3;  // IOX base+3
        private const ushort DeviceClear = 1 << 4;
        private const ushort CarrierMissing = 1 << 11;

        [Test]
        public void NoCarrier_SetsBit11_InInputAndOutputStatus()
        {
            var terminal = new NDBusTerminal(1);

            terminal.SetNoCarrier();

            Assert.That(terminal.Read(InputStatus) & CarrierMissing, Is.EqualTo(CarrierMissing), "input status");
            Assert.That(terminal.Read(OutputStatus) & CarrierMissing, Is.EqualTo(CarrierMissing), "output status");
        }

        [Test]
        public void Carrier_ClearsBit11_InInputAndOutputStatus()
        {
            var terminal = new NDBusTerminal(1);
            terminal.SetNoCarrier();

            terminal.SetCarrier();

            Assert.That(terminal.Read(InputStatus) & CarrierMissing, Is.EqualTo(0), "input status");
            Assert.That(terminal.Read(OutputStatus) & CarrierMissing, Is.EqualTo(0), "output status");
        }

        /// <summary>
        /// Bit 11 is the line signal as it is now, not a latched flag: a device clear (input control
        /// bit 4, IOX base+3) resets the card's registers but cannot make a dead line look alive.
        /// SINTRAN writes device clear at start-up (measured on a D100 copy 2026-12-09); before this
        /// test, Reset() wiped the bit.
        /// </summary>
        [Test]
        public void NoCarrier_SurvivesDeviceClear()
        {
            var terminal = new NDBusTerminal(1);
            terminal.SetNoCarrier();

            terminal.Write(InputControl, DeviceClear);

            Assert.That(terminal.Read(InputStatus) & CarrierMissing, Is.EqualTo(CarrierMissing), "input status");
            Assert.That(terminal.Read(OutputStatus) & CarrierMissing, Is.EqualTo(CarrierMissing), "output status");
        }
    }
}
