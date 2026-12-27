//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Pins the CARVED MICFU dispatch table and process-start chain in MICRO-5800-B30, which
    /// <see cref="Nd5000CpuProcessBridge"/> relies on to enter the microcode's own start path
    /// without re-walking the mailbox.
    /// </summary>
    /// <remarks>
    /// These are assertions, not a dump: if a different control-store image is ever loaded, or
    /// the decode of ABS_ADDR changes, the bridge's entry point silently becomes wrong and the
    /// only symptom would be a process that starts in the wrong place. That failure mode is
    /// exactly what this fixture exists to make loud.
    /// </remarks>
    [TestFixture]
    public class MsgDispatchCarveTests
    {
        private static ControlStore LoadB30()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            return cs;
        }

        private static ushort NextOf(ControlStore cs, int address)
            => new Microword(cs.Hi[address], cs.Lo[address]).AbsAddr;

        private static int Oct(string octal) => Convert.ToInt32(octal, 8);

        /// <summary>
        /// The dispatch slot for MICFU <c>n</c> is <c>MSG_00 + n</c>, and each slot jumps to the
        /// handler the label file names.
        /// </summary>
        /// <param name="micfuOctal">MICFU code, octal.</param>
        /// <param name="handlerOctal">Expected jump target, octal.</param>
        /// <param name="label">The label-file name of that target, for the failure message.</param>
        [TestCase("22", "15660", "MSG_STARTP0")]
        [TestCase("23", "15671", "MSG_START")]
        [TestCase("24", "15676", "-> NEWCNTXT")]
        [TestCase("25", "15671", "MSG_START (3TRACO shares the start path)")]
        [TestCase("26", "15703", "MSG_CONWR")]
        public void MsgDispatchSlot_IsBasePlusMicfu(string micfuOctal, string handlerOctal, string label)
        {
            ControlStore cs = LoadB30();
            int micfu = Oct(micfuOctal);
            int slot = Nd5000CpuProcessBridge.MsgDispatchBase + micfu;

            Assert.That(slot, Is.EqualTo(Oct("15224") + micfu),
                "dispatch slot must be MSG_00 + MICFU");
            Assert.That(NextOf(cs, slot), Is.EqualTo((ushort)Oct(handlerOctal)),
                $"MICFU {micfuOctal}B slot 0o{Convert.ToString(slot, 8)} must jump to {label}");
        }

        /// <summary>
        /// MSG_START reaches NEWCNTXT, and NEWCNTXT reaches CNTXTLOAD. This is the chain that
        /// turns "a start-class MICFU" into "context installed, process executing".
        /// </summary>
        [Test]
        public void StartChain_ReachesContextLoad()
        {
            ControlStore cs = LoadB30();
            // MSG_START 0o15671 prologue returns to 0o15672, which jumps to MSG_START1 0o15674.
            Assert.That(NextOf(cs, Oct("15672")), Is.EqualTo((ushort)Oct("15674")),
                "0o15672 -> MSG_START1");
            // MSG_START1 -> NEWCNTXT.
            Assert.That(NextOf(cs, Oct("15674")), Is.EqualTo((ushort)Oct("14660")),
                "MSG_START1 -> NEWCNTXT");
            // NEWCNTXT -> NEWCNTXT1 -> CNTXTLOAD.
            Assert.That(NextOf(cs, Oct("14661")), Is.EqualTo((ushort)Oct("14664")),
                "NEWCNTXT -> NEWCNTXT1");
            Assert.That(NextOf(cs, Oct("14664")), Is.EqualTo((ushort)Oct("14742")),
                "NEWCNTXT1 -> CNTXTLOAD");
        }

        /// <summary>
        /// The MICFU 24 (3MONCO) restart lands in the SAME NEWCNTXT entry as the start path.
        /// That shared target is the reason the bridge can treat NEWCNTXT as the generic
        /// "install this process context and run" point rather than a start-only path.
        /// </summary>
        [Test]
        public void MonitorCallRestart_SharesNewCntxtWithStart()
        {
            ControlStore cs = LoadB30();
            Assert.That(NextOf(cs, Oct("15676")), Is.EqualTo((ushort)Oct("14660")),
                "MICFU 24B handler -> NEWCNTXT, same as the start path");
        }

        /// <summary>
        /// The pre-dispatch words read the activation message through AA=5. The AA decode maps
        /// 4..7 to EA0..EA3, so AA=5 is EA1 - the single piece of state the bridge must supply
        /// when it skips the IDLE poll's message claim.
        /// </summary>
        /// <remarks>
        /// 0o15202 addresses message+8 (X5CPU), 0o15203 reads message+12 (MICFU) and 0o15204
        /// reads message+4 (N5STA). All three carry AA=5 with ADACT and AD_ARTI=1, i.e. a
        /// micro-controlled address built from EA1 plus the MARG displacement.
        /// </remarks>
        [TestCase("15202", 8)]
        [TestCase("15203", 12)]
        [TestCase("15204", 4)]
        public void PreDispatch_AddressesMessageThroughEa1(string addressOctal, int expectedDisplacement)
        {
            ControlStore cs = LoadB30();
            Microword w = new Microword(cs.Hi[Oct(addressOctal)], cs.Lo[Oct(addressOctal)]);
            Assert.That(w.Aa, Is.EqualTo((byte)5), "AA=5 (EA1) is the message base");
            Assert.That(w.Ab, Is.EqualTo((byte)1), "AB=1 (AB,MARG) supplies the field displacement");
            Assert.That((int)w.Marg, Is.EqualTo(expectedDisplacement), "message field offset");
            Assert.That(w.Adact, Is.EqualTo((byte)1), "ADACT: this word computes an address");
            Assert.That(w.AdArti, Is.EqualTo((byte)1), "AD_ARTI=1: micro-controlled, not OCA");
        }

        /// <summary>
        /// CNTXTLOAD's body latches EA3 from the context address and then loads the process
        /// context: ctx+4/+8/+12 into working registers, and ctx into B, P and L.
        /// </summary>
        [Test]
        public void ContextLoad_LatchesEa3AndLoadsPBL()
        {
            ControlStore cs = LoadB30();

            Microword latch = new Microword(cs.Hi[Oct("14750")], cs.Lo[Oct("14750")]);
            Assert.That(latch.EaSave, Is.EqualTo((byte)3), "CNTXTLOAD0 saves the context address in EA3");
            Assert.That(latch.Aa, Is.EqualTo((byte)2), "AA=2 (AA,DISP) - the DPA the prologue computed");

            // ctx+4, +8, +12 read into the working register file (Dest < WrfCount).
            string[] readers = { "14751", "14752", "14753" };
            int[] offsets = { 4, 8, 12 };
            for (int i = 0; i < readers.Length; i++)
            {
                Microword w = new Microword(cs.Hi[Oct(readers[i])], cs.Lo[Oct(readers[i])]);
                Assert.That((int)w.Marg, Is.EqualTo(offsets[i]), $"{readers[i]} reads ctx+{offsets[i]}");
                Assert.That(w.MemOp, Is.Not.EqualTo((byte)0), $"{readers[i]} performs a memory read");
                Assert.That(w.Dest, Is.LessThan((byte)Registers.WrfCount), $"{readers[i]} targets a WRF register");
            }

            // B (D,DAC,REG04 = 228), then P (D,IAC,P = 194) and L (D,IAC,L = 196).
            Assert.That(new Microword(cs.Hi[Oct("14755")], cs.Lo[Oct("14755")]).Dest,
                Is.EqualTo((byte)228), "0o14755 writes the architectural base register B");
            Assert.That(new Microword(cs.Hi[Oct("14757")], cs.Lo[Oct("14757")]).Dest,
                Is.EqualTo((byte)194), "0o14757 writes P");
            Assert.That(new Microword(cs.Hi[Oct("14760")], cs.Lo[Oct("14760")]).Dest,
                Is.EqualTo((byte)196), "0o14760 writes L");
        }
    }
}
