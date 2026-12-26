//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>The 32 general registers: four groups of eight (GC30-3004-6 page 2-1).</summary>
    [InlineArray(32)]
    public struct Ibm3705GeneralRegisters
    {
        private uint _element0;
    }

    /// <summary>One key per storage block of 2,048 bytes (256 blocks on the largest model).</summary>
    [InlineArray(256)]
    public struct Ibm3705StorageKeys
    {
        private byte _element0;
    }

    /// <summary>Eight protect keys, one per user (GC30-3004-6 page 5-4).</summary>
    [InlineArray(8)]
    public struct Ibm3705ProtectKeys
    {
        private byte _element0;
    }

    /// <summary>The condition latches, one byte per program level (index 1 to 5): bit 1 is C, bit 0 is Z.</summary>
    [InlineArray(6)]
    public struct Ibm3705ConditionLatches
    {
        private byte _element0;
    }

    /// <summary>Everything the processor holds.</summary>
    public struct Ibm3705State
    {
        /// <summary>The C bit of a condition latch byte.</summary>
        public const byte ConditionC = 2;

        /// <summary>The Z bit of a condition latch byte.</summary>
        public const byte ConditionZ = 1;

        /// <summary>The general registers; group times eight plus register.</summary>
        public Ibm3705GeneralRegisters General;

        /// <summary>First register of the active group: 0 (levels 1, 2), 8 (3), 16 (4) or 24 (5).</summary>
        public int GroupBase;

        /// <summary>The active program level, 1 to 5; 0 while level 5 is masked and nothing else is to be done.</summary>
        public int Level;

        /// <summary>Interrupt-entered latches: bit n is level n (1 to 4).</summary>
        public int Entered;

        /// <summary>
        /// Level 1 was just entered: the next instruction comes from X'0010' while general
        /// register 0 still holds the address of level 2 (SY27-0107-6 page 6-270).
        /// </summary>
        public bool LevelOneEntry;

        /// <summary>The condition latches of each level.</summary>
        public Ibm3705ConditionLatches Conditions;

        /// <summary>The lagging address register.</summary>
        public uint LaggingAddress;

        /// <summary>The program level masks, as Output X'7E' sets them.</summary>
        public ushort Masks;

        /// <summary>CCU level 1 requests (Input X'7E').</summary>
        public ushort Requests7E;

        /// <summary>CCU level 2, 3 and 4 requests (Input X'7F').</summary>
        public ushort Requests7F;

        /// <summary>Adapter level 1 requests (Input X'76').</summary>
        public ushort Requests76;

        /// <summary>Adapter level 2 and 3 requests (Input X'77').</summary>
        public ushort Requests77;

        /// <summary>The CCU check register (Input X'7D') without its summary bit.</summary>
        public ushort CheckRegister;

        /// <summary>Byte 1 bits 0-3 of Input X'79': the level that level 1 interrupted.</summary>
        public ushort InterruptedLevel;

        /// <summary>The CRC remainder (P).</summary>
        public ushort CrcRemainder;

        /// <summary>The CRC data register (Q).</summary>
        public byte CrcData;

        /// <summary>Display register 1.</summary>
        public uint Display1;

        /// <summary>Display register 2.</summary>
        public uint Display2;

        /// <summary>The Program Display light.</summary>
        public bool ProgramDisplay;

        /// <summary>Test mode.</summary>
        public bool TestMode;

        /// <summary>Bypass CCU check stop.</summary>
        public bool BypassCheckStop;

        /// <summary>CCU check hard stop mode (set in IPL phase 1).</summary>
        public bool CheckStopMode;

        /// <summary>The load latch and light: on during IPL.</summary>
        public bool Load;

        /// <summary>The IPL phase, 1 to 3; 0 when the controller is initialized (GC30-3004-6 page 5-7).</summary>
        public int IplPhase;

        /// <summary>The temporary address register in IPL phase 2: where the next halfword goes (SY27-0107-6 page 6-961).</summary>
        public uint BootstrapAddress;

        /// <summary>Storage protection is on (after the first Output X'73').</summary>
        public bool ProtectionEnabled;

        /// <summary>Output X'73' last addressed a storage key, not a protect key.</summary>
        public bool SelectedStorageKey;

        /// <summary>The block or the user Output X'73' addressed last.</summary>
        public int SelectedKeyAddress;

        /// <summary>The storage keys.</summary>
        public Ibm3705StorageKeys StorageKeys;

        /// <summary>The protect keys.</summary>
        public Ibm3705ProtectKeys ProtectKeys;

        /// <summary>Utilized machine cycles since the last Output X'7A'.</summary>
        public uint UtilizedCycles;

        /// <summary>Nanoseconds to the next interval timer request.</summary>
        public long TimerNanoseconds;

        /// <summary>The ADDRESS/DATA switches A to E, four bits each.</summary>
        public uint PanelSwitches;

        /// <summary>The DISPLAY/FUNCTION SELECT switch as Input X'72' shows it.</summary>
        public ushort FunctionSelect;
    }
}
