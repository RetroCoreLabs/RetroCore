//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Status-switching and control-register instructions: LPSW, SSM, SPKA, IPK, LCTL, STCTL.
    /// GA22-7000-4 "System-Control Instructions", pages 104-111 (System/360: GA22-6821-8,
    /// "Status Switching"). All are privileged; the privileged check is made before the handler
    /// runs.
    /// </summary>
    /// <remarks>
    /// <para><b>BC and EC PSW.</b> Both PSW formats are modeled (GA22-7000-4 "Program Status
    /// Word", pages 32-34); every PSW that becomes current is checked by
    /// <see cref="S370Cpu.PswIntroduced"/>. Still not modeled, and stopping the CPU with a
    /// message: dynamic address translation, program-event recording, and the System/360
    /// USASCII-8 mode.</para>
    /// <para><b>Wait state.</b> A PSW with the wait bit (14) set stops instruction execution
    /// until an interruption. When nothing pending can end it, the CPU enters
    /// <see cref="StopMode.WAIT"/> and says so (how a stand-alone program normally ends); an
    /// enabled interrupt key or external signal, or a restart, clears that stop.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// LPSW D2(B2) (82): the doubleword at the operand (doubleword boundary, else
        /// specification) replaces the PSW, in BC or EC format by bit 12 (GA22-7000-4 "Load
        /// PSW", page 106). The interruption-code and ILC fields of a new PSW are ignored
        /// ("Program Status Word Format in BC Mode", page 33).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LPSW(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, false)) return;
            uint high = cpu.Read32(a);
            uint low = cpu.Read32((a + 4) & S370Cpu.AddressMask24);
            ref CpuStateS370 s = ref cpu.Registers.State;
            int code = s.InterruptionCode;
            int ilc = s.InstructionLengthCode;
            cpu.Registers.Psw = ((ulong)high << 32) | low;

            // A new PSW's interruption-code and ILC fields are ignored (page 33): keep ours.
            s.InterruptionCode = code;
            s.InstructionLengthCode = ilc;
            cpu.PswIntroduced(0, false, "LPSW");
        }

        /// <summary>
        /// STIDP D2(B2) (B202): store <see cref="S370Cpu.Identity"/> as a doubleword at the
        /// operand, which must be on a doubleword boundary, else specification (GA22-7000-4
        /// "Store CPU ID", page 111). Suppressed on addressing and protection exceptions.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STIDP(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, true)) return;
            ulong id = cpu.Identity.ToDoubleword();
            cpu.Write32(a, (uint)(id >> 32));
            cpu.Write32(a + 4, (uint)id);
        }

        /// <summary>
        /// SSK R1,R2 (08): the key of the 2,048-byte block that bits 8-20 of R2 address becomes
        /// bits 24-30 of R1 (GA22-7000-4 "Set Storage Key", page 110; GA22-6821-8 for the
        /// System/360, where the key has no reference and change bits). R2 bits 28-31 must be
        /// zero, else specification. The block address is real and not subject to protection;
        /// a block outside storage is an addressing exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SSK(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint a = r.GetGeneral(S370Fields.R2(i));
            if ((a & 0xF) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            // Real block address: prefixed, keys belong to absolute storage (GA22-7000-4 page 96).
            uint block = cpu.RealToAbsolute(a & 0x00FFF800u) >> S370StorageKeys.BlockShift;
            if (block >= (uint)cpu.StorageKeys.BlockCount)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Addressing);
                return;
            }

            cpu.StorageKeys.Set((int)block, (byte)((r.GetGeneral(S370Fields.R1(i)) >> 1) & 0x7F));
        }

        /// <summary>
        /// ISK R1,R2 (09): insert the key of the block R2 addresses into R1 (GA22-7000-4
        /// "Insert Storage Key", page 105). EC mode: all seven key bits into bits 24-30, bit 31
        /// zero. BC mode: key bits 0-4 into bits 24-28, bits 29-31 zero. Bits 0-23 of R1 are
        /// kept. Same specification and addressing checks as SSK.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ISK(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint a = r.GetGeneral(S370Fields.R2(i));
            if ((a & 0xF) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            // Real block address: prefixed, keys belong to absolute storage (GA22-7000-4 page 96).
            uint block = cpu.RealToAbsolute(a & 0x00FFF800u) >> S370StorageKeys.BlockShift;
            if (block >= (uint)cpu.StorageKeys.BlockCount)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Addressing);
                return;
            }

            uint key = cpu.StorageKeys.Get((int)block);
            uint field = r.State.PswBit12 && r.ExtendedControlInstalled ? key << 1 : (key & 0x7C) << 1;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, (r.GetGeneral(r1) & 0xFFFFFF00u) | field);
        }

        /// <summary>
        /// RRB D2(B2) (B213): clear the reference bit of the block that bits 8-20 of the operand
        /// address designate; the condition code tells the reference and change bits before
        /// (GA22-7000-4 "Reset Reference Bit", page 107). Real address, no protection; a block
        /// outside storage is an addressing exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void RRB(S370Cpu cpu, ulong i)
        {
            // Real block address: prefixed (GA22-7000-4 page 96).
            uint block = cpu.RealToAbsolute(cpu.AddressBD1(i) & 0x00FFF800u) >> S370StorageKeys.BlockShift;
            if (block >= (uint)cpu.StorageKeys.BlockCount)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Addressing);
                return;
            }

            cpu.Registers.State.ConditionCode = cpu.StorageKeys.ResetReference((int)block);
        }

        /// <summary>
        /// SSM D2(B2) (80): the byte at the operand replaces PSW bits 0-7 (page 110). In BC
        /// mode the value is not checked.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// SSM suppression (GA22-7000-4 pages 30 and 110): when the facility is installed and
        /// control register 0 bit 1 is one, SSM in the supervisor state is a special-operation
        /// exception, suppressed, ILC 2. The facility is part of the translation feature
        /// (Appendix A, "Translation Feature"), so a model with translation has it. The check
        /// comes before the operand access: special operation is priority 5.C.4, operand access
        /// 6.B (page 84). The privileged check has already passed, so the CPU is in the
        /// supervisor state here.
        /// </remarks>
        public static void SSM(S370Cpu cpu, ulong i)
        {
            if ((cpu.Registers.State.CR0 & 0x40000000u) != 0 && cpu.Model.Has(S370Facility.Translation))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.SpecialOperation);
                return;
            }

            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, false)) return;
            cpu.Registers.State.SystemMask = cpu.Read8(a);

            // In EC mode a one in an unassigned bit is a specification exception after the
            // instruction, with ILC 2 (page 34).
            cpu.PswIntroduced(2, false, "SSM");
        }

        /// <summary>
        /// STNSM D1(B1),I2 (AC): store the system mask (PSW bits 0-7) at the operand, then AND
        /// it with I2 (GA22-7000-4 "Store Then AND System Mask", page 113). Suppressed on
        /// protection and addressing exceptions; the condition code is unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STNSM(S370Cpu cpu, ulong i) => StoreThenSystemMask(cpu, i, false);

        /// <summary>
        /// STOSM D1(B1),I2 (AD): store the system mask at the operand, then OR it with I2
        /// (GA22-7000-4 "Store Then OR System Mask", page 113). In EC mode an unassigned bit
        /// left on is a specification exception after the instruction, ILC 2.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STOSM(S370Cpu cpu, ulong i) => StoreThenSystemMask(cpu, i, true);

        /// <summary>Locations 148-149: zero, then the monitor class (GA22-7000-4 page 38).</summary>
        private const uint MonitorClassLocation = 148;

        /// <summary>Locations 156-159: zero, then the 24-bit monitor code.</summary>
        private const uint MonitorCodeLocation = 156;

        /// <summary>
        /// The shared body of STNSM and STOSM: store, then AND or OR, then check the new PSW.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="or">True for OR (STOSM), false for AND (STNSM).</param>
        private static void StoreThenSystemMask(S370Cpu cpu, ulong i, bool or)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, true)) return;
            ref CpuStateS370 s = ref cpu.Registers.State;
            cpu.Write8(a, (byte)s.SystemMask);
            int i2 = S370Fields.Byte1(i);
            s.SystemMask = or ? s.SystemMask | i2 : s.SystemMask & i2;
            cpu.PswIntroduced(2, false, or ? "STOSM" : "STNSM");
        }

        /// <summary>
        /// MC D1(B1),I2 (AF): monitor call (GA22-7000-4 "Monitor Call", pages 131-132; not
        /// privileged). I2 bits 8-11 must be zero, else specification (suppressed). When the
        /// mask bit for class I2 bits 12-15 in control register 8 (bits 16-31 for classes 0-15)
        /// is one: zero at 148, the class at 149, zero at 156, the operand address (not checked
        /// for access) at 157-159, then a program interruption with code 0x0040 and ILC 2.
        /// Otherwise a no-operation. The condition code is unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MC(S370Cpu cpu, ulong i)
        {
            int i2 = S370Fields.Byte1(i);
            if ((i2 & 0xF0) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            int monitorClass = i2 & 0x0F;
            if ((cpu.Registers.GetControl(8) & (0x8000u >> monitorClass)) == 0) return;

            // Fixed locations: real addresses (never translated, but prefixed), not subject to
            // protection, but recorded (GA22-7000-4 pages 38, 65 and 96).
            cpu.WriteAssigned16(MonitorClassLocation, (ushort)monitorClass);
            cpu.WriteAssigned32(MonitorCodeLocation, cpu.AddressBD1(i) & 0x00FFFFFFu);
            cpu.ProgramInterruption(S370ProgramInterruption.Monitoring);
        }

        /// <summary>
        /// LRA R1,D2(X2,B2) (B1): translate the operand address through the tables, whether or
        /// not the PSW asks for translation and in BC or EC mode, and put the 24-bit result in
        /// R1 bits 8-31 with bits 0-7 zero (GA22-7000-4 "Load Real Address", page 106).
        /// CC 0 translated; CC 1 segment entry invalid and CC 2 page entry invalid, R1 = that
        /// entry's real address; CC 3 a table length violation, R1 = the entry that would have
        /// been used. A table entry outside storage (addressing) or a format error (translation
        /// specification) suppresses. The real address is not checked for storage, protection
        /// or validity.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LRA(S370Cpu cpu, ulong i)
        {
            S370ProgramInterruption code = cpu.Walk(cpu.AddressRX(i), out uint real, out uint entry, out int cc);
            if (code == S370ProgramInterruption.Addressing || code == S370ProgramInterruption.TranslationSpecification)
            {
                cpu.ProgramInterruption(code);
                return;
            }

            cpu.Registers.SetGeneral(S370Fields.R1(i), code == S370ProgramInterruption.None ? real : entry);
            cpu.Registers.State.ConditionCode = code == S370ProgramInterruption.None ? 0 : cc;
        }

        /// <summary>
        /// PTLB (B20D): make the translation-lookaside buffer invalid (GA22-7000-4 "Purge TLB",
        /// page 107).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void PTLB(S370Cpu cpu, ulong i)
        {
            cpu.PurgeTlb();
        }

        /// <summary>
        /// SIO / SIOF D2(B2) (9C00 / 9C01): start I/O at the channel and device in operand
        /// address bits 16-31; the condition code is the channels' answer (GA22-7000-4 pages
        /// 204-206). With no channels attached every address is not operational, CC 3. On
        /// System/360 bits 8-15 are ignored, so there is no fast-release form.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SIO(S370Cpu cpu, ulong i)
        {
            IS370Channels? ch = cpu.Channels;
            cpu.Registers.State.ConditionCode = ch == null ? 3 : ch.StartIo(IoAddress(cpu, i), Bit15(cpu, i));
        }

        /// <summary>
        /// TIO / CLRIO D2(B2) (9D00 / 9D01): test (or clear) I/O. CC 3 without channels.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TIO(S370Cpu cpu, ulong i)
        {
            IS370Channels? ch = cpu.Channels;
            cpu.Registers.State.ConditionCode = ch == null ? 3 : ch.TestIo(IoAddress(cpu, i), Bit15(cpu, i));
        }

        /// <summary>
        /// HIO / HDV D2(B2) (9E00 / 9E01): halt I/O (or one device). CC 3 without channels.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void HIO(S370Cpu cpu, ulong i)
        {
            IS370Channels? ch = cpu.Channels;
            cpu.Registers.State.ConditionCode = ch == null ? 3 : ch.HaltIo(IoAddress(cpu, i), Bit15(cpu, i));
        }

        /// <summary>
        /// TCH D2(B2) (9F00): test the channel in operand address bits 16-23. CC 3 without
        /// channels.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TCH(S370Cpu cpu, ulong i)
        {
            IS370Channels? ch = cpu.Channels;
            cpu.Registers.State.ConditionCode = ch == null ? 3 : ch.TestChannel((int)((cpu.AddressBD1(i) >> 8) & 0xFF));
        }

        /// <summary>
        /// STIDC D2(B2) (B203): store the ID of the channel in operand address bits 16-23 at 168
        /// (GA22-7000-4 page 206). CC 3 without channels.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STIDC(S370Cpu cpu, ulong i)
        {
            IS370Channels? ch = cpu.Channels;
            cpu.Registers.State.ConditionCode = ch == null ? 3 : ch.StoreChannelId((int)((cpu.AddressBD1(i) >> 8) & 0xFF));
        }

        /// <summary>Operand address bits 16-31: the I/O address (channel, device).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>The I/O address.</returns>
        private static ushort IoAddress(S370Cpu cpu, ulong i) => (ushort)cpu.AddressBD1(i);

        /// <summary>
        /// Instruction bit 15: selects SIOF, CLRIO, HDV on System/370; ignored on System/360
        /// (bits 8-15 ignored, GA22-6821-8).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>True for the bit-15 form.</returns>
        private static bool Bit15(S370Cpu cpu, ulong i) =>
            cpu.Model.Has(S370Facility.System370Standard) && (S370Fields.Byte1(i) & 1) != 0;

        /// <summary>
        /// RDD D1(B1),I2 (85): READ DIRECT (GA22-7000-4 page 107). I2 goes out on the
        /// signal-out lines, the direct-in byte from <see cref="S370Cpu.DirectControl"/> is
        /// stored at the operand. Condition code unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// <para>The store access is checked before the signals go out, so an access exception
        /// suppresses the whole instruction and nothing reaches the lines. The manual lists the
        /// exception but does not say whether the signals precede it; this order is this core's
        /// choice.</para>
        /// <para>With nothing cabled the direct-in lines read as zeros: "An open-circuited input is
        /// interpreted as a logical 0" (GA22-6845-3 page 14, the direct control interface the
        /// manual refers to), and hold-in, open too, holds nothing up, so a byte of zeros is
        /// stored. The serialization the manual asks for is
        /// already met: this CPU and the channels run on one thread.</para>
        /// </remarks>
        public static void RDD(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, true)) return;
            IS370DirectControl? dc = cpu.DirectControl;
            cpu.Write8(a, dc == null ? (byte)0 : dc.ReadDirect((byte)S370Fields.Byte1(i)));
        }

        /// <summary>
        /// WRD D1(B1),I2 (84): WRITE DIRECT (GA22-7000-4 page 113). The operand byte goes out
        /// on the direct-out lines and I2 on the signal-out lines. With nothing cabled the
        /// signals go nowhere, which the manual allows; the operand is still fetched and
        /// checked (access exceptions: fetch, operand 1). Condition code unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void WRD(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, false)) return;
            byte data = cpu.Read8(a);
            cpu.DirectControl?.WriteDirect(data, (byte)S370Fields.Byte1(i));
        }

        /// <summary>
        /// STAP D2(B2) (B212): store <see cref="S370Cpu.CpuAddress"/> as a halfword at the
        /// operand, which must be on a halfword boundary, else specification (GA22-7000-4
        /// "Store CPU Address", page 112). Suppressed on protection and addressing.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STAP(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 2, 2, true)) return;
            cpu.Write16(a, cpu.CpuAddress);
        }

        /// <summary>
        /// STPX D2(B2) (B211): store the prefix register as a word, zeros in bits 0-7 and
        /// 20-31, at the operand (word boundary, else specification; GA22-7000-4 "Store
        /// Prefix", page 113). Suppressed on protection and addressing. Operation exception
        /// without the multiprocessing feature (the table leaves the opcode out).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STPX(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 3) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 4, 4, true)) return;
            cpu.Write32(a, cpu.Prefix & 0x00FFF000u);
        }

        /// <summary>
        /// SPX D2(B2) (B210): bits 8-19 of the word at the operand become the prefix
        /// (GA22-7000-4 "Set Prefix", page 109). Word boundary, else specification; suppressed
        /// on protection and addressing; condition code unchanged. Operation exception without
        /// the multiprocessing feature, privileged-operation exception in the problem state
        /// (both before this handler runs). The TLB is cleared. The new
        /// prefix applies to the next interruption and instruction. The test of the new value
        /// is in <see cref="S370Cpu.SetPrefixFromOperand"/>.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SPX(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 3) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 4, 4, false)) return;
            cpu.SetPrefixFromOperand(cpu.Read32(a));
        }

        /// <summary>
        /// SIGP R1,R3,D2(B2) (AE): send the order in operand-address bits 24-31 to the CPU whose
        /// address is in bits 16-31 of R3 (GA22-7000-4 "Signal Processor", pages 110-111, and
        /// chapter "Multiprocessing", pages 97-100). CC 0 accepted, 1 status stored in R1 (bits
        /// 0-23 zero), 2 busy, 3 not operational. The configuration has this one CPU: any other
        /// address is not installed, CC 3, R1 unchanged. Orders to this CPU itself run in
        /// <see cref="S370Cpu.SignalSelf"/>. Operation exception without the multiprocessing
        /// feature; privileged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// Equipment check (status bit 0) comes from a malfunction of the signalling hardware;
        /// this core has none, so it never sets it.
        /// </remarks>
        public static void SIGP(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int order = (int)(cpu.AddressBD1(i) & 0xFF);
            ushort target = (ushort)r.GetGeneral(S370Fields.R2(i));
            if (target != cpu.CpuAddress)
            {
                r.State.ConditionCode = 3;
                return;
            }

            int cc = cpu.SignalSelf(order, out uint status);
            if (cc < 0) return;
            if (cc == 1) r.SetGeneral(S370Fields.R1(i), status);
            r.State.ConditionCode = cc;
        }

        /// <summary>
        /// SPKA D2(B2) (B20A): bits 24-27 of the operand address become the PSW key (page 109).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SPKA(S370Cpu cpu, ulong i)
        {
            cpu.Registers.State.ProtectionKey = (int)((cpu.AddressBD1(i) >> 4) & 0xF);
        }

        /// <summary>
        /// IPK (B20B): the PSW key goes into bits 24-27 of register 2, bits 28-31 become zero,
        /// bits 0-23 are kept (page 104).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void IPK(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.SetGeneral(2, (r.GetGeneral(2) & 0xFFFFFF00u) | (uint)(r.State.ProtectionKey << 4));
        }

        /// <summary>
        /// LCTL R1,R3,D2(B2) (B7): load control registers R1 through R3 (wrapping 15 to 0) from
        /// consecutive words (word boundary, else specification). Page 105.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LCTL(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int count = ((S370Fields.R2(i) - r1) & 15) + 1;
            uint a = cpu.AddressBD1(i);
            if ((a & 3) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, (uint)(4 * count), 4, false)) return;
            S370Registers r = cpu.Registers;
            for (int n = 0; n < count; n++)
            {
                r.SetControl((r1 + n) & 15, cpu.Read32((a + (uint)(4 * n)) & S370Cpu.AddressMask24));
            }

            // Control register 0 bit 2 (TOD-clock sync control) may have gone to zero.
            cpu.ControlRegister0Changed();

            // Control registers 9-11 may have changed: PER follows them from the next
            // instruction on (GA22-7000-4 page 40).
            cpu.RecomputePer();
        }

        /// <summary>
        /// STCTL R1,R3,D2(B2) (B6): store control registers R1 through R3 (wrapping) into
        /// consecutive words (word boundary, else specification). Page 111.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STCTL(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int count = ((S370Fields.R2(i) - r1) & 15) + 1;
            uint a = cpu.AddressBD1(i);
            if ((a & 3) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, (uint)(4 * count), 4, true)) return;
            S370Registers r = cpu.Registers;
            for (int n = 0; n < count; n++)
            {
                cpu.Write32((a + (uint)(4 * n)) & S370Cpu.AddressMask24, r.GetControl((r1 + n) & 15));
            }
        }
    }
}
