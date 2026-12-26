//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Memory;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// What the lamp rows of the drawn panels show, from the state the emulator has. A lamp whose
    /// source is not emulated (microcode, adder latches, parity, interface lines) stays dark.
    /// </summary>
    public abstract partial class S370MachineBase
    {
        /// <summary>Notes the CPU's storage references of the one instruction before a lamp sample.</summary>
        private readonly StorageReferenceNote _referenceNote = new StorageReferenceNote();

        /// <summary>True while <see cref="_referenceNote"/> is in the bus's streamer slot.</summary>
        private bool _noting;

        /// <summary>True when a storage reference has been sampled.</summary>
        private bool _referenceShown;

        /// <summary>The address of the last sampled storage reference.</summary>
        private uint _referenceAddress;

        /// <summary>The word of storage at <see cref="_referenceAddress"/> when it was sampled.</summary>
        private uint _referenceData;

        /// <summary>The next instruction's storage references are noted; whatever was in the streamer slot still gets every record.</summary>
        private void NoteStorageReferences()
        {
            if (_noting) return;
            _referenceNote.Next = _bus.MemoryStreamer;
            _referenceNote.Seen = false;
            _bus.MemoryStreamer = _referenceNote;
            _noting = true;
        }

        /// <summary>Give the streamer slot back and keep the last reference noted.</summary>
        private void StopNotingStorageReferences()
        {
            if (!_noting) return;
            _noting = false;

            // Someone who took the slot meanwhile keeps it and passes records on to the note.
            if (ReferenceEquals(_bus.MemoryStreamer, _referenceNote)) _bus.MemoryStreamer = _referenceNote.Next;
            _referenceNote.Next = null;
            if (!_referenceNote.Seen) return;
            uint word = _referenceNote.Address & ~3u;
            if (!_cpu.IsInStorage(word, 4)) return;
            _referenceAddress = _referenceNote.Address;
            _referenceData = ((uint)_storage[word] << 24) | ((uint)_storage[word + 1] << 16) | ((uint)_storage[word + 2] << 8) | _storage[word + 3];
            _referenceShown = true;

            // The registers the STORE or DISPLAY key filled have been used again.
            _manualShown = false;
        }

        /// <summary>Put the storage address and data rows in the panel values.</summary>
        private void FillStorageRows()
        {
            if (!_cpu.Stopped) _manualShown = false;
            if (_manualShown)
            {
                // The Model 50's register shows main storage only: a key goes to the F register, a
                // local-store word to the L register (A22-6908-0 page 15).
                bool elsewhere = _panelModel == S370PanelModel.Model50 && _manualTarget != S370ManualTarget.Main;
                _panelNow[SourceStorageAddress] = _manualAddress;
                _panelNow[SourceStorageData] = elsewhere ? 0 : _manualData;
                return;
            }

            _panelNow[SourceStorageAddress] = _referenceShown ? _referenceAddress : 0;
            _panelNow[SourceStorageData] = _referenceShown ? _referenceData : 0;
        }

        /// <summary>The value of one roller row: lamp 0 (left) is bit 35.</summary>
        /// <param name="roller">Which row.</param>
        /// <param name="stopped">The CPU is stopped.</param>
        /// <param name="waiting">The CPU waits.</param>
        /// <param name="iaShown">The instruction address may be shown.</param>
        /// <param name="ia">The instruction address.</param>
        /// <param name="s">The CPU state.</param>
        /// <returns>The row bits.</returns>
        private ulong RollerValue(int roller, bool stopped, bool waiting, bool iaShown, uint ia, ref CpuStateS370 s)
        {
            int pos = _rollers[roller];
            bool manual = stopped && _manualShown;
            if (_panelModel == S370PanelModel.Model65) return Roller65(roller, pos, manual, iaShown, ia, ref s);
            if (_panelModel != S370PanelModel.Model50) return 0;

            // A22-6908-0 Appendix E; parity lamps at 0, 9, 18 and 27 stay dark.
            switch (roller)
            {
                case 0: return pos == 5 ? Multiplexor50() : 0;
                case 1: return Selector50(pos);
                case 2:
                    if (pos == 0) return manual && (_manualTarget == S370ManualTarget.General || _manualTarget == S370ManualTarget.Psw) ? WithParityGaps((uint)_manualData) : 0;
                    return pos == 4 ? WithParityGaps((uint)_panelNow[SourceStorageAddress] << 8) : 0;
                default:
                    if (pos == 2) return (ulong)((uint)(_cpu.Registers.Psw >> 24) & 0xFF) << (35 - 31);
                    return pos == 3 ? Counters50(manual) : 0;
            }
        }

        /// <summary>Model 50 CPU 2 position 4: the timer and console interrupt stats and, after DISPLAY of a key, the F register (page 41).</summary>
        /// <param name="manual">A DISPLAY is shown.</param>
        /// <returns>The row bits.</returns>
        private ulong Counters50(bool manual)
        {
            ulong v = 0;
            int pending = _cpu.ExternalInterruptionsPending;
            if ((pending & S370Cpu.ExternalCodeIntervalTimer) != 0) v |= Lamp(4);
            if ((pending & S370Cpu.ExternalCodeInterruptKey) != 0) v |= Lamp(5);
            if (manual && _manualTarget == S370ManualTarget.Key) v |= (ulong)((_manualData >> 3) & 0xF) << (35 - 15);
            return v;
        }

        /// <summary>Model 50 common channel position 6, multiplexor control triggers (page 37).</summary>
        /// <returns>The row bits.</returns>
        private ulong Multiplexor50()
        {
            S370ChannelActivity a = _channels.ActivityOf(0);
            if (!a.Installed) return 0;
            ulong v = a.Working ? 0 : Lamp(16);
            if ((a.Flags & S370Ccw.ChainCommand) != 0) v |= Lamp(12);
            return a.InterruptionPending ? v | Lamp(15) : v;
        }

        /// <summary>A Model 50 selector-channel row for the channel of the SELECTOR CHANNEL DISPLAY switch (pages 37-40).</summary>
        /// <param name="pos">The roller position.</param>
        /// <returns>The row bits.</returns>
        private ulong Selector50(int pos)
        {
            S370ChannelActivity a = _channels.ActivityOf(1 + _selectorDisplay);
            if (!a.Installed) return 0;
            ulong v = 0;
            if (pos == 2)
            {
                // Read types are read, read backward and sense; control counts as a write type
                // (inferred: control sends bytes to the device as write does).
                if (a.Working)
                {
                    int low = a.Command & 0x0F;
                    if (low == 0x0C) v |= Lamp(20) | Lamp(21);
                    else if ((low & 3) == 2 || low == 4) v |= Lamp(21);
                    else if ((low & 1) != 0) v |= Lamp(24);
                }

                if ((a.Status & S370ChannelStatus.IncorrectLength) != 0) v |= Lamp(29);
                if ((a.Status & S370ChannelStatus.ProgramCheck) != 0) v |= Lamp(30);
                if ((a.Status & S370ChannelStatus.ProtectionCheck) != 0) v |= Lamp(31);
                return v;
            }

            if (pos == 4) return a.Working ? Lamp(9) : Lamp(8);

            // The flag register, lamps 11-15: CD, CC, SLI, SKIP, PCI as in the CCW.
            return pos == 5 ? (ulong)(a.Flags >> 3) << (35 - 15) : 0;
        }

        /// <summary>A Model 65 roller row (Y25-0501-2 pages 17-18, GA22-6884-3 page 19).</summary>
        /// <param name="roller">Which row.</param>
        /// <param name="pos">Its position.</param>
        /// <param name="manual">A STORE or DISPLAY is shown.</param>
        /// <param name="iaShown">The instruction address may be shown.</param>
        /// <param name="ia">The instruction address.</param>
        /// <param name="s">The CPU state.</param>
        /// <returns>The row bits.</returns>
        private ulong Roller65(int roller, int pos, bool manual, bool iaShown, uint ia, ref CpuStateS370 s)
        {
            bool main = manual && _manualTarget == S370ManualTarget.Main;
            switch ((roller * 10) + pos)
            {
                case 1: return iaShown ? WithParityGaps(ia << 8) : 0;
                case 2:
                case 22: return main ? WithParityGaps((uint)(_manualData >> 32)) : 0;
                case 12: return main || (manual && _manualTarget == S370ManualTarget.General) ? WithParityGaps((uint)_manualData) : 0;
                case 32: return main ? WithParityGaps((uint)_manualData) : 0;
                case 20: return _rate == RateInstructionStep ? Lamp(18) : 0;
                case 30: return Psw65();
                case 34:
                {
                    ulong v = 0;
                    int pending = _cpu.ExternalInterruptionsPending;
                    if ((pending & S370Cpu.ExternalCodeIntervalTimer) != 0) v |= Lamp(19);
                    if ((pending & S370Cpu.ExternalCodeInterruptKey) != 0) v |= Lamp(20);
                    for (int c = 0; c < 7; c++)
                    {
                        if (_channels.ActivityOf(c).InterruptionPending) v |= Lamp(27 + c);
                    }

                    return v;
                }

                case 42: return Instruction65(ref s);
                default: return 0;
            }
        }

        /// <summary>
        /// Roller 4 position 1, the PSW. The manual gives it for the stopped and wait states
        /// (GA22-6884-3 page 19); that the lamps follow it while running is inferred.
        /// </summary>
        /// <returns>The row bits.</returns>
        private ulong Psw65()
        {
            ulong psw = _cpu.Registers.Psw;
            ulong v = WithParityGaps((uint)(psw >> 48) << 16);
            uint cc, mask;
            if (_cpu.ExtendedControlMode)
            {
                cc = (uint)(psw >> 44) & 3;
                mask = (uint)(psw >> 40) & 15;
            }
            else
            {
                cc = (uint)(psw >> 28) & 3;
                mask = (uint)(psw >> 24) & 15;
            }

            return v | ((ulong)cc << (35 - 21)) | ((ulong)mask << (35 - 25));
        }

        /// <summary>
        /// Roller 5 position 3 right half, the E register: the first halfword of the current
        /// instruction (operation code and the byte after it). Dark under address translation, where
        /// storage cannot be read without it counting as a reference.
        /// </summary>
        /// <param name="s">The CPU state.</param>
        /// <returns>The row bits.</returns>
        private ulong Instruction65(ref CpuStateS370 s)
        {
            uint at = s.CurrentInstructionAddress & 0x00FFFFFEu;
            if (_cpu.TranslationActive || (at < 4096 && s.Prefix != 0) || !_cpu.IsInStorage(at, 2)) return 0;
            return WithParityGaps(((uint)_storage[at] << 8) | _storage[at + 1]);
        }

        /// <summary>The bit of a lamp in a 36-lamp row.</summary>
        /// <param name="lamp">The lamp from the left.</param>
        /// <returns>The bit.</returns>
        private static ulong Lamp(int lamp) => 1ul << (35 - lamp);

        /// <summary>What a Model 50 roller row shows and which lamps stay dark.</summary>
        /// <param name="roller">Which row.</param>
        /// <returns>The help.</returns>
        private static string RollerHelp50(int roller) => roller switch
        {
            0 => "Common and multiplexor channel (A22-6908-0 Appendix E). Position 6 shows CC, IB FULL and POLL; the rest are channel circuits this emulator does not have and stay dark.",
            1 => "The selector channel on the SELECTOR CHANNEL DISPLAY switch (A22-6908-0 Appendix E). Position 3 shows the operation and the checks, 5 INSN SCAN and CHAN IN USE, 6 the flags; the rest stay dark.",
            2 => "CPU 1 (A22-6908-0 Appendix E). Position 1: L register after DISPLAY of local storage; 5: the storage address register; the rest is microcode state and stays dark.",
            _ => "CPU 2 (A22-6908-0 Appendix E). Position 3: PSW 32-39; 4: timer and console interrupt, and the F register after DISPLAY of a storage key; the rest is microcode state and stays dark.",
        };

        /// <summary>What a Model 65 roller row shows and which lamps stay dark.</summary>
        /// <param name="roller">Which row.</param>
        /// <returns>The help.</returns>
        private static string RollerHelp65(int roller) => roller switch
        {
            0 => "Roller 1 (Y25-0501-2 page 17). Position 2: D register, the instruction address; 3: S register after STORE or DISPLAY; the rest is state this emulator does not have and stays dark.",
            1 => "Roller 2 (Y25-0501-2 page 17). Position 3: T register after STORE or DISPLAY; the rest stays dark.",
            2 => "Roller 3 (Y25-0501-2 page 17). Position 1: INSN STEP; 3: A register after STORE or DISPLAY; the rest stays dark.",
            3 => "Roller 4 (Y25-0501-2 page 18). Position 1: the PSW; 3: B register after STORE or DISPLAY; 5: timer, console signal and channel interrupt requests; the rest stays dark.",
            4 => "Roller 5 (Y25-0501-2 page 18). Position 3 right: E register, the first halfword of the instruction; the rest stays dark.",
            _ => "Roller 6 (Y25-0501-2 page 18). Position 6: lamp test; the rest is state this emulator does not have and stays dark.",
        };

        /// <summary>The printed legend of a 32-bit register with its parity lamps.</summary>
        /// <param name="name">The register.</param>
        /// <param name="first">Its first bit number.</param>
        /// <returns>The legend.</returns>
        private static OperatorRollerLegend Register(string name, int first) => Printed("0-17:" + name + "\n18-35:" + name, Bytes(first, 4));

        /// <summary>Captions of whole bytes with a parity lamp before each.</summary>
        /// <param name="first">First bit number.</param>
        /// <param name="bytes">How many bytes.</param>
        /// <returns>The captions, separated by '|'.</returns>
        private static string Bytes(int first, int bytes)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int b = 0; b < bytes; b++)
            {
                int at = first + (b * 8);
                if (b > 0) sb.Append('|');
                sb.Append("P ").Append(at).Append('-').Append(at + 7);
                for (int i = 0; i < 8; i++) sb.Append('|').Append(at + i);
            }

            return sb.ToString();
        }

        /// <summary>Numbered captions.</summary>
        /// <param name="first">The first number.</param>
        /// <param name="count">How many.</param>
        /// <returns>The captions, separated by '|'.</returns>
        private static string Numbers(int first, int count)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(first + i);
            }

            return sb.ToString();
        }

        /// <summary>A printed legend.</summary>
        /// <param name="headings">The headings.</param>
        /// <param name="captions">The captions.</param>
        /// <returns>The legend.</returns>
        private static OperatorRollerLegend Printed(string headings, string captions) => new OperatorRollerLegend(headings, captions);

        /// <summary>Model 50, switch 1: A22-6908-0 pages 36-37; position 1 as on the photograph in A22-6898-1 figure 3.</summary>
        /// <returns>The legends.</returns>
        private static OperatorRollerLegend[] Legends50Common() => new[]
        {
            Printed("0-3:I/O INSTRUCTION\n4-6:CHAN NUMBER\n7-10:INSTRUCTION REPLY", "START I/O|TEST I/O|HALT I/O|TEST CHAN|4|2|1|0|1|2|3|REPLY|BCHI|PRCD ON IRPT|TIME OUT|TIME OUT CHK|FOUL"),
            Printed("14-17:SBCR\n19-20:ROS BITS 33,34\n21-22:ROS BITS 47,48", "RTNE RCVD|PCI ENABL|BREAK IN|I/O RTNE|EARLY FIRST CYCLE|FIRST CYCLE|CHAIN FIRST CYCLE|LSRD|LSWR|CHAL DTC|ALCH DTC|CHAIN|LAST CYCLE|BREAK OUT|0|1|2|3||33|34|47|48|FIRST CYCLE CHK"),
            Printed("0-3:BUFFER 1\n4-7:BUFFER 2\n8-11:BUFFER 3\n12-16:I/O STATS\n19-21:LOG", "||||||||||||0|1|2|3|4||I/O CHECK MODE|1|2|3|LOG GATE STAT|LOG RESET"),
            Printed("0-8:BUFFER 1\n9-17:BUFFER 2", "P|0|1|2|3|4|5|6|7|P|0|1|2|3|4|5|6|7||||||REQ LOG OUT"),
            Printed("13-17:BUS OUT\n18-21:BUS OUT", "SEL OUT|SEL IN|OP IN|SUP OUT|REQ IN|SVC OUT|ADR OUT|CMND OUT|SVC IN|ADR IN|STAT IN|||P|0|1|2|3|4|5|6|7|PRGM CHK|STOR PROT CHK"),
            Printed("0-3:CONTROLLED EMIT\n4-8:ROUTINE REQUEST TGRS\n9-10:PRIORITY\n18-21:MPX I/O STAT", "0|1|2|3||||||||PCI|CC|DTC|UCW|IB FULL|POLL|BURST MODE|0|1|2|3|DATA XFR CTRL|CC RESET CTRL"),
        };

        /// <summary>Model 50, switch 2: A22-6908-0 pages 37-40; position 6 as on the photograph in A22-6898-1 figure 3.</summary>
        /// <returns>The legends.</returns>
        private static OperatorRollerLegend[] Legends50Selector() => new[]
        {
            Register("B REGISTER", 0),
            Register("C REGISTER", 0),
            Printed("0-2:BYTE COUNTER A\n3-5:BYTE COUNTER B\n6-7:END REG\n8-10:LAST WORDS\n17-19:REGS FULL", "P|||P|||||||EOR COUNT INTLK|EOR 1|EOR 2|EOR READ INTLK|BAC|LS ENABL||||READ BACK WARD|READ OP|READ RDY|READ IF|WRITE OP|WRITE RDY|WRITE IF|CD=PC TYPE CHK|SIM CHK|ILI CHK|PRGM CHK|STOR PROT CHK|CHAN DATA CHK|CHAN CTRL CHK|IF CTRL CHK|CHAIN CHK"),
            Printed("0-8:POSITION REGISTER\n9-12:CYCLE COUNTER\n13-15:A CLOCK\n18-20:PRIORITY\n21-26:REQUEST REGISTER\n27-30:STAT\n31-34:COM CHAN DETECT", "UA FETCH|CCW 1 TYPE|CCW 2 TYPE|UNIT SEL|RD STORE|WR FETCH|END UP|COMP|IRPT||||||||LS REQ|PCI REQ||||||||||||||||||CCD INH RTNE"),
            Printed("2-5:A CLOCK\n16-17:COMPARE", "POS REG TRF|INH RD STOR|||||SPD1|SPD2|INSN SCAN|CHAN IN USE|POLL|POLL IRPT END|INSN INH|BC RDY|UA TO BUS O|U SEL ADR OUT|||STOP|IF CDA FIRST BYTE|CD|BC MOD ENABL|WR CHAIN RDY|REC END|OP IN TEST|CHAN STOP|SEL OUT|STOP RTNE|SEL IN|OP IN|SVC OUT|ADR OUT|CMND OUT|SVC IN|ADR IN|STAT IN"),
            Printed("1-7:GENERAL PURPOSE REGISTER\n11-15:FLAG REG\n28-31:MP", "|1|2|3|4|5|6|7||||CDA|CC|SILI|SKIP|PCI|FIN|FIRST WORD||FIRST BYTE|TOTAL REC FETCH|WR CHAIN PRCD|STOP REL||||STAT NEXT||C1|C2|C3|C4|SUP OUT|REQ IN|SVC OUT HOLD|BLOCK STAT IN"),
        };

        /// <summary>Model 50, switch 3: A22-6908-0 page 40; position 5 as on the photograph in A22-6898-1 figure 3.</summary>
        /// <returns>The legends.</returns>
        private static OperatorRollerLegend[] Legends50Cpu1() => new[]
        {
            Register("L REGISTER", 0),
            Register("R REGISTER", 0),
            Register("M REGISTER", 0),
            Register("H REGISTER", 0),
            Printed("0-17:SAR\n18-26:SAR\n28-31:BYTE STATS\n32-35:BYTE STORE STATS", Bytes(8, 3) + "||0|1|2|3|0|1|2|3"),
            Printed("1-4:CE\n5-7:LX\n9-11:RY\n12-15:AD\n16-17:AB\n18-21:AB\n22-26:BB\n28-33:SS", "P|57|58|59|60|61|62|63|TC|65|66|67|68|69|70|71|72|73|74|75|76|77|78|79|80|81|82|83|84|85|86|87|88|89"),
        };

        /// <summary>Model 50, switch 4: A22-6908-0 pages 40-41.</summary>
        /// <returns>The legends.</returns>
        private static OperatorRollerLegend[] Legends50Cpu2() => new[]
        {
            Printed("1-3:LU\n4-5:MV\n6-11:ZP, ZF\n12-15:ZN\n16-17:TR\n18-18:TR\n20-24:WS\n26-28:SA, SF", "P|1|2|3|4|5|6|7|8|9|10|11|12|13|14|15|16|17|18||19|20|21|22|23|24|25|26|27|28|29|30"),
            Printed("1-3:IV\n4-8:AL\n9-12:WM\n13-14:UP\n18-20:DG, MG\n21-22:UL\n23-24:UR\n26-28:MOVER FN CPU\n29-31:MOVER FN I/O", "P|32|33|34|35|36|37|38|39|40|41|42|43|44|45|MD|LB|MB|49|50|51|52|53|54|55"),
            Printed("6-11:ROS BASE ADR\n12-15:FUNCTION BIT\n18-23:EXT IRPT REG\n24-31:PSW", "ONE SYL OP|REFETCH|||||0|1|2|3|4|5|6|7|8|9|BR A|BR B|||||||32|33|34|35|36|37|38|39"),
            Printed("1-3:I/O REG\n6-8:L BYTE CNTR\n9-11:M BYTE CNTR\n12-16:F REG\n18-19:EDIT STATS\n20-27:GP STATS\n32-35:STORAGE RING", "I/O MODE|P|||TIMER IRPT|CONS IRPT|P|||P|||P|0|1|2|3|Q REG|||0|1|2|3|4|5|6|7|L SIGN|R SIGN|CARRY|RTL|R1|R2|R3|W1"),
            Printed("0-6:LSAR\n7-8:FN LS\n9-13:J REG\n14-17:MD\n18-18:MD\n20-25:G1\n26-31:G2", string.Empty),
            Printed("0-3:HALF SUM\n4-7:SUM\n18-20:SAR\n21-23:ROS", "0-7|8-15|16-23|24-31|0-7|8-15|16-23|24-31|CARRY|L BYTE CNTR|M BYTE CNTR|MD CNTR|G1|G2|MOVER LEFT|MOVER RIGHT|MOVER OUT|LS ADR|8-15|16-23|24-31|1-30|32-55|57-89|STOR PROT|LCS SUMM|LOG REQ"),
            Printed("6-17:CURRENT ROS ADDRESS", "|||||EXTEND|0|1|2|3|4|5|6|7|8|9|10|11"),
            Printed("6-17:PREVIOUS ROS ADDRESS", "||||||0|1|2|3|4|5|6|7|8|9|10|11"),
        };

        /// <summary>Model 65: Y25-0501-2 pages 17 and 18.</summary>
        /// <param name="roller">Which roller.</param>
        /// <returns>The legends.</returns>
        private static OperatorRollerLegend[] Legends65(int roller)
        {
            OperatorRollerLegend blank = Printed(string.Empty, string.Empty);
            switch (roller)
            {
                case 0:
                    return new[]
                    {
                        Printed("0-6:SEGMENTED CLOCK\n19-26:G REGISTER\n27-34:LCS CHECK SUMMARY", "A|B|C|D|SEL|INH|RELOCD REQ||||||||||||MAIN PREFIX|0|1|2|3|4|5|6|7|1|2|3|4|SAR|MARK|SPF|SDR"),
                        Printed("0-17:D REGISTER\n18-26:D REGISTER\n27-35:F REGISTER", Bytes(0, 3) + "|" + Bytes(0, 1)),
                        Register("S REGISTER", 0),
                        Printed("0-11:READ ONLY STORAGE ADDRESS REGISTER\n12-17:ROS PREVIOUS\n18-23:ADDRESS REGISTER A\n24-35:ROS PREVIOUS ADDRESS REGISTER B", Numbers(0, 12) + "|" + Numbers(0, 12) + "|" + Numbers(0, 12)),
                        Storage65("STORAGE 1 OR 5", "1 - OR 3"),
                        blank,
                    };
                case 1:
                    return new[]
                    {
                        Printed("0-8:H REGISTER\n10-12:TIME CLOCK OFLO", Bytes(0, 1) + "|TIME CLOCK STEP|1|2|MACH CHK"),
                        Printed("1-9:PA FULL SUM\n19-27:PA HALF SUM\n31-33:ROS PTY\n34-35:SADD", "E REG PTY|4-7|8-15|16-23|24-31|32-39|40-47|48-55|56-63|64-67||||||||H REG PTY|MPLR DECODE PTY|4-7|8-15|16-23|24-31|32-39|40-47|48-55|56-67|ERROR TGR||||6-42|43-68|69-99|HALF SUM|FULL SUM"),
                        Register("T REGISTER", 32),
                        Printed("6-9:A  AB, IC INGATES\n10-11:B LS-T  LS-S\n12-16:C  ST, D, Q, G, PSW INGATES\n21-24:E  E, R INGATES\n25-30:F  MISC CONTROL PART 2\n31-35:G  MISC CONTROL PART 1", Numbers(0, 20) + "|P 6-42|" + Numbers(21, 15)),
                        Storage65("STORAGE 2 OR 6", "1 - OR 3"),
                        blank,
                    };
                case 2:
                    return new[]
                    {
                        Printed("0-5:STORAGE REQ\n9-10:RPT INSN\n11-12:PULSE MODE\n13-17:MANUAL CONTROLS\n22-35:FLT CONTROLS", "IC|D|FLT|SET KEY|INSERT KEY|3 CYCLE|NO STOR ADV|STOR ADR CHK|STOR DATA CHK|ADJUST|INIT|ADJUST|INIT|STOP|BLOCK|PASS PULSE|BLOCK IRPT|FORCE ADR|INSN STEP|SINGLE CYCLE|CHK SUMM|INHIB CLOCK|REPEAT TEST|FLT TEST|ROS TEST|SCC|SYNC|NO REV|REV|RESTART|CNSL LOG|SOROS|DIAG|DIAG LOAD|TIC|GAP"),
                        Register("Q REGISTER", 0),
                        Register("A REGISTER", 0),
                        Printed("2-6:H  LS LAR CONTROL\n7-10:L  STOR REQ SET MARK\n11-12:NA, AD\n13-17:NEXT ROS BASE ADDRESS\n21-25:K  Y BRANCH\n26-32:J  X OR Z BRANCH", Numbers(36, 33) + "||PREV ADR A|FLT MODE"),
                        blank,
                        blank,
                    };
                case 3:
                    return new[]
                    {
                        Printed("1-8:SYSTEM MASK (CHANNEL 0-6, EXT)\n10-13:PROTECTION KEY\n20-21:COND CODE\n22-25:PROGRAM MASK\n30-33:PROGRAM IRPT\n34-35:IRPT PRIOR", "P 0-7|0|1|2|3|4|5|6|7|P 8-15|8|9|10|11|ASCII 12|MACH CHK|WAIT 14|PROB 15|NO RETRY|IC IN LSWR|2|1|FXP OFLO|DEC OFLO|EXP UFLO|LOST SIG|MACH CHK IRPT|SUPV CALL IRPT|||8|4|2|1|1|2"),
                        Register("Q REGISTER", 32),
                        Register("B REGISTER", 32),
                        Printed("0-4:M  A SIDE CTL SERIAL ADDER\n5-8:N  B SIDE CTL SERIAL ADDR\n9-11:P  PADDL CONTROL\n13-15:Q  GATE ONES PA\n18-21:T  AB, IC, F TO PB\n23-27:U  ST, DA TO PA\n28-30:V  E, Q TO PB\n32-35:EDIT", Numbers(69, 16) + "|P 43-68|86|87|88|89|90|P 69-99|92|93|94|95|96|97|98|99||RT DIG|S|LEAVE|STEP ABC"),
                        Printed("0-7:STATUS TRIGGERS\n8-17:INSTRUCTION FETCH CONTROLS\n21-26:EXTERNAL INTERRUPT SIGNAL\n27-33:CHANNEL INTERRUPT REQUEST", "A|B|C|D|E|F|G|H|BLOCK|1|2|3|EXEC||PS CMPR|IN STO FETCH|BR INVLD ADR|INVLD ADR|IL NOT AVAIL|TC AT LIMIT|CNSL SGL|2|3|4|5|6|7|0|1|2|3|4|5|6|LOAD|TIME GATE TGR"),
                        blank,
                    };
                case 4:
                    return new[]
                    {
                        Printed("1-3:ROS FIELDS ODD", "|T 86-90|U 92-95|V 97-99"),
                        Printed("0-7:CHANNEL SELECT\n9-13:ADR SEQUENCE\n14-17:FLT COUNTER\n18-19:FLT CHK\n21-23:ROS TEST SEQ\n24-28:CHECK COUNTER", "|||||||CHAN SEL||0|1|2|3|4|0|1|2|3|0|1||0|1|2|0|1|2|3|4|PASS|FAIL|INTRM|UDC|CCC|MMSC|BFR 1"),
                        Printed("0-17:R REGISTER\n19-26:E REGISTER  OPERATION CODE\n28-35:E REGISTER", Bytes(0, 2) + "|" + Bytes(0, 2)),
                        Printed("0-35:GATE CONTROL TRIGGERS", "S00-31 32-63|T32-63 32-63||T32-63 31-62||T32-47 43-63|T48-63||D00-23 08-31||D00-23 07-30||D00-23 40-63||ONES 61-63|PA|PB|IC 40-63|A00-31 32-63|A04-07 04-07|A08-31 08-31|B32-63 32-63|B64-67 64-67|A06-31 04-29|B32-67 30-65|B64-67 28-31|EXCS-6 28-63|F04-07 60-63|HOT 1 60|E08-11 56-59|E12-15 60-63|F08-11|Q04-15 52-63|Q20-31|Q36-47 52-63|Q52-63"),
                        Storage65("STORAGE 3 OR 7", "2 - OR 4"),
                        blank,
                    };
                default:
                    return new[]
                    {
                        Register("PADDL", 32),
                        Printed("0-8:CPU MARK\n10-14:LS ADDRESS REG\n18-22:B REGISTER\n24-26:ABC\n27-31:PADDL\n33-35:STC", Bytes(0, 1) + "|ST PAR 32-39|0|1|2|3|4|LS WRITE|INHIB STORE WRITE|TX TGR|P 64-67|64|65|66|67||0|1|2|P 64-67|64|65|66|67|LS SIGN|0|1|2"),
                        Printed("0-17:INSTRUCTION COUNTER\n18-26:INSTRUCTION COUNTER\n27-35:SADDL", Bytes(0, 3) + "|" + Bytes(0, 1)),
                        Printed("0-15:STORAGE CHECKS\n28-31:STORAGE PROTECT CHECK FRAME", "ADR 1|DATA 1|ADR 2|DATA 2|ADR 3|DATA 3|ADR 4|DATA 4|ADR 5|DATA 5|ADR 6|DATA 6|ADR 7|DATA 7|ADR 8|DATA 8|||||||||||||1|2|3|4"),
                        Storage65("STORAGE 4 OR 8", "2 - OR 4"),
                        blank,
                    };
            }
        }

        /// <summary>The storage-summary legend of a Model 65 roller (position 5).</summary>
        /// <param name="storage">Which storage.</param>
        /// <param name="frame">Which protect frame.</param>
        /// <returns>The legend.</returns>
        private static OperatorRollerLegend Storage65(string storage, string frame) => Printed(
            "0-15:" + storage + " ADDRESS REGISTER\n18-25:STORAGE PROTECT FRAME " + frame + "  KEY OUT\n28-35:" + storage + " CHECKS  DATA",
            "P|1 6|2 7|3 8|4 9|5 10|6 11|7 12|P|8 13|9 14|10 15|11 16|12 17|13 18|14 19|FTH|ADR CHK|P|0|1|2|3|4|5|6|KEY CHK|MARK CHK|0-7|8-15|16-23|24-31|32-39|40-47|48-55|56-63");

        /// <summary>Notes the last storage reference the bus reports and passes every record on.</summary>
        private sealed class StorageReferenceNote : IMemoryStreamer
        {
            /// <summary>Whatever was in the streamer slot, or null.</summary>
            public IMemoryStreamer? Next;

            /// <summary>True when a reference was noted.</summary>
            public bool Seen;

            /// <summary>The address of the last reference.</summary>
            public uint Address;

            /// <inheritdoc/>
            public bool IsEnabled => true;

            /// <inheritdoc/>
            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
            {
                Note(address, accessType);
                IMemoryStreamer? next = Next;
                if (next != null && next.IsEnabled) next.RecordMemoryAccess(address, value, accessType);
            }

            /// <inheritdoc/>
            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                Note(address, accessType);
                IMemoryStreamer? next = Next;
                if (next != null && next.IsEnabled) next.RecordMemoryAccess(address, value, accessType, space);
            }

            /// <summary>Keep the address of a CPU reference; what a debugger reads is none.</summary>
            /// <param name="address">The address.</param>
            /// <param name="accessType">What kind.</param>
            private void Note(uint address, MemoryAccessType accessType)
            {
                if ((accessType & (MemoryAccessType.Read | MemoryAccessType.Write | MemoryAccessType.Execute)) == 0 || (accessType & MemoryAccessType.Debug) != 0) return;
                Seen = true;
                Address = address;
            }
        }
    }
}
