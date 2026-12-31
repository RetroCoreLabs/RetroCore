//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   801-3137-10 SPARCclassic Engine OEM Technical Manual, Part Three, NCR89C105 Chip Specification,
//   Table 6-23, Figures 6-8 to 6-12 and Table 6-24 (pages 6-38 to 6-41)
//   950-1373-01 Sun-4M System Architecture, Rev 50, July 1991, sections 5.7.1 to 5.7.3 (interrupt target register)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the block for one processor.
    /// </summary>
    public enum SlavioProcessorInterruptRegister
    {
        /// <summary>
        /// Interrupt levels waiting for this processor.
        /// </summary>
        [Description("Interrupt levels waiting for this processor")]
        [ChipRegisterBits(typeof(SlavioProcessorPendingBits), Access = RegisterAccess.ReadOnly)]
        Pending = 0x0,

        /// <summary>
        /// Write 1 to a bit to clear that software interrupt, or level 15.
        /// </summary>
        [Description("Write 1 to a bit to clear that software interrupt, or level 15")]
        [ChipRegisterBits(typeof(SlavioProcessorClearBits), Access = RegisterAccess.WriteOnly)]
        ClearPending = 0x4,

        /// <summary>
        /// Write 1 to a bit to raise that software interrupt.
        /// </summary>
        [Description("Write 1 to a bit to raise that software interrupt")]
        [ChipRegisterBits(typeof(SlavioProcessorSetBits), Access = RegisterAccess.WriteOnly)]
        SetSoftwareInterrupt = 0x8,
    }

    /// <summary>
    /// Bits of the processor interrupt pending register.
    /// </summary>
    [Flags]
    public enum SlavioProcessorPendingBits : uint
    {
        /// <summary>
        /// Software interrupts waiting; the lowest bit is level 1.
        /// </summary>
        [Description("Software interrupts waiting; the lowest bit is level 1")]
        SoftwareLevels = 0xFFFE0000u,

        /// <summary>
        /// Levels asked for by hardware; the lowest bit is level 1.
        /// </summary>
        [Description("Levels asked for by hardware; the lowest bit is level 1")]
        HardwareLevels = 0x0000FFFEu,
    }

    /// <summary>
    /// Bits of the processor clear-pending register.
    /// </summary>
    [Flags]
    public enum SlavioProcessorClearBits : uint
    {
        /// <summary>
        /// Clear these software interrupts; the lowest bit is level 1.
        /// </summary>
        [Description("Clear these software interrupts; the lowest bit is level 1")]
        SoftwareLevels = 0xFFFE0000u,

        /// <summary>
        /// Clear the hardware interrupt on level 15.
        /// </summary>
        [Description("Clear the hardware interrupt on level 15")]
        Level15 = 1u << 15,
    }

    /// <summary>
    /// Bits of the processor set-software-interrupt register.
    /// </summary>
    [Flags]
    public enum SlavioProcessorSetBits : uint
    {
        /// <summary>
        /// Raise these software interrupts; the lowest bit is level 1.
        /// </summary>
        [Description("Raise these software interrupts; the lowest bit is level 1")]
        SoftwareLevels = 0xFFFE0000u,
    }

    /// <summary>
    /// Registers of the block shared by all processors.
    /// </summary>
    public enum SlavioSystemInterruptRegister
    {
        /// <summary>
        /// Sources asking for an interrupt now.
        /// </summary>
        [Description("Sources asking for an interrupt now")]
        [ChipRegisterBits(typeof(SlavioSystemInterruptBits), Access = RegisterAccess.ReadOnly)]
        Pending = 0x0,

        /// <summary>
        /// Sources that are blocked: 1 = blocked.
        /// </summary>
        [Description("Sources that are blocked: 1 = blocked")]
        [ChipRegisterBits(typeof(SlavioSystemInterruptBits), Access = RegisterAccess.ReadOnly)]
        Mask = 0x4,

        /// <summary>
        /// Write 1 to a bit to let that source through.
        /// </summary>
        [Description("Write 1 to a bit to let that source through")]
        [ChipRegisterBits(typeof(SlavioSystemInterruptBits), Access = RegisterAccess.WriteOnly)]
        MaskClear = 0x8,

        /// <summary>
        /// Write 1 to a bit to block that source.
        /// </summary>
        [Description("Write 1 to a bit to block that source")]
        [ChipRegisterBits(typeof(SlavioSystemInterruptBits), Access = RegisterAccess.WriteOnly)]
        MaskSet = 0xC,

        /// <summary>
        /// Which processor gets the hardware interrupts.
        /// </summary>
        [Description("Which processor gets the hardware interrupts")]
        [ChipRegisterBits(typeof(SlavioInterruptTargetBits), Access = RegisterAccess.ReadWrite)]
        Target = 0x10,
    }

    /// <summary>
    /// Interrupt sources of the system registers, the same in all four.
    /// </summary>
    [Flags]
    public enum SlavioSystemInterruptBits : uint
    {
        /// <summary>
        /// SBus interrupt levels 1 to 7; the lowest bit is level 1.
        /// </summary>
        [Description("SBus interrupt levels 1 to 7; the lowest bit is level 1")]
        SbusLevels = 0x00003F80u,

        /// <summary>
        /// Keyboard and mouse, processor level 12.
        /// </summary>
        [Description("Keyboard and mouse, processor level 12")]
        KeyboardMouse = 1u << 14,

        /// <summary>
        /// Serial ports, processor level 12.
        /// </summary>
        [Description("Serial ports, processor level 12")]
        SerialPorts = 1u << 15,

        /// <summary>
        /// Ethernet, processor level 6.
        /// </summary>
        [Description("Ethernet, processor level 6")]
        Ethernet = 1u << 16,

        /// <summary>
        /// SCSI, processor level 4.
        /// </summary>
        [Description("SCSI, processor level 4")]
        Scsi = 1u << 18,

        /// <summary>
        /// System counter, processor level 10.
        /// </summary>
        [Description("System counter, processor level 10")]
        SystemCounter = 1u << 19,

        /// <summary>
        /// Video, processor level 8, SuperSPARC boards only.
        /// </summary>
        [Description("Video, processor level 8, SuperSPARC boards only")]
        Video = 1u << 20,

        /// <summary>
        /// Floppy disk, processor level 11.
        /// </summary>
        [Description("Floppy disk, processor level 11")]
        Floppy = 1u << 22,

        /// <summary>
        /// Memory error from the ECC controller, level 15, SuperSPARC boards only.
        /// </summary>
        [Description("Memory error from the ECC controller, level 15, SuperSPARC boards only")]
        MemoryController = 1u << 28,

        /// <summary>
        /// Error from the MBus-to-SBus bridge, level 15, SuperSPARC boards only.
        /// </summary>
        [Description("Error from the MBus-to-SBus bridge, level 15, SuperSPARC boards only")]
        SbusBridge = 1u << 29,

        /// <summary>
        /// Module error, level 15.
        /// </summary>
        [Description("Module error, level 15")]
        ModuleError = 1u << 30,

        /// <summary>
        /// In the mask registers: block everything.
        /// </summary>
        [Description("In the mask registers: block everything")]
        MaskAll = 1u << 31,
    }

    /// <summary>
    /// Bits of the interrupt target register.
    /// </summary>
    [Flags]
    public enum SlavioInterruptTargetBits : uint
    {
        /// <summary>
        /// Number of the processor.
        /// </summary>
        [Description("Number of the processor")]
        Processor = 0x00000003u,
    }
}
