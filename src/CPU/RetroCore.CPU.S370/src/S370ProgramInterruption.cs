//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Program-interruption codes: the value placed in bits 16-31 of the old PSW.
    /// </summary>
    /// <remarks>
    /// Codes 1-15 from GA22-6821-8 Appendix G, "Interruption Action", Program (page 156).
    /// The System/370 translation, special-operation, monitor and program-event codes are
    /// added with the instructions that raise them, each from GA22-7000-4.
    /// </remarks>
    public enum S370ProgramInterruption : ushort
    {
        /// <summary>
        /// No program interruption.
        /// </summary>
        None = 0,

        /// <summary>
        /// Operation: the code is not assigned, or not installed on this model.
        /// </summary>
        Operation = 0x0001,

        /// <summary>
        /// Privileged operation: a privileged instruction in the problem state.
        /// </summary>
        PrivilegedOperation = 0x0002,

        /// <summary>
        /// Execute: the target of EXECUTE is another EXECUTE.
        /// </summary>
        Execute = 0x0003,

        /// <summary>
        /// Protection: the storage key does not match the PSW key.
        /// </summary>
        Protection = 0x0004,

        /// <summary>
        /// Addressing: an address outside installed storage.
        /// </summary>
        Addressing = 0x0005,

        /// <summary>
        /// Specification: an odd instruction address, a misaligned operand, a wrong register number.
        /// </summary>
        Specification = 0x0006,

        /// <summary>
        /// Data: invalid decimal digit or sign.
        /// </summary>
        Data = 0x0007,

        /// <summary>
        /// Fixed-point overflow (masked by program mask bit 36).
        /// </summary>
        FixedPointOverflow = 0x0008,

        /// <summary>
        /// Fixed-point divide.
        /// </summary>
        FixedPointDivide = 0x0009,

        /// <summary>
        /// Decimal overflow (masked by program mask bit 37).
        /// </summary>
        DecimalOverflow = 0x000A,

        /// <summary>
        /// Decimal divide.
        /// </summary>
        DecimalDivide = 0x000B,

        /// <summary>
        /// Exponent overflow.
        /// </summary>
        ExponentOverflow = 0x000C,

        /// <summary>
        /// Exponent underflow (masked by program mask bit 38).
        /// </summary>
        ExponentUnderflow = 0x000D,

        /// <summary>
        /// Significance (masked by program mask bit 39).
        /// </summary>
        Significance = 0x000E,

        /// <summary>
        /// Floating-point divide.
        /// </summary>
        FloatingPointDivide = 0x000F,

        /// <summary>
        /// Segment-translation exception: the segment-table entry is outside the table or
        /// invalid (GA22-7000-4 page 78). Nullified; logical address at 145-147.
        /// </summary>
        SegmentTranslation = 0x0010,

        /// <summary>
        /// Page-translation exception: the page-table entry is outside the table or invalid
        /// (GA22-7000-4 page 78). Nullified; logical address at 145-147.
        /// </summary>
        PageTranslation = 0x0011,

        /// <summary>
        /// Translation-specification exception: a bad size code in control register 0 or
        /// nonzero reserved bits in a table entry (GA22-7000-4 pages 78-79). Suppressed.
        /// </summary>
        TranslationSpecification = 0x0012,

        /// <summary>
        /// Special-operation exception: SET SYSTEM MASK in the supervisor state while the
        /// SSM-suppression bit (control register 0 bit 1) is one (GA22-7000-4 page 110).
        /// Suppressed, ILC 2.
        /// </summary>
        SpecialOperation = 0x0013,

        /// <summary>
        /// HFP-square-root exception: the operand of an HFP SQUARE ROOT (hex floating-point
        /// extension group) is less than zero. Suppressed. SA22-7832-13 page 6-29: code 001D hex.
        /// </summary>
        SquareRoot = 0x001D,

        /// <summary>
        /// Monitor event: bit 9 of the interruption code (GA22-7000-4 "Monitoring", page 38;
        /// MONITOR CALL, page 131). The class and the monitor code are stored at 148-149 and
        /// 156-159.
        /// </summary>
        Monitoring = 0x0040,

        /// <summary>
        /// Program event: bit 8 of the interruption code (GA22-7000-4 "Program-Event
        /// Recording", page 41). The PER code is stored at 150-151 and the PER address at
        /// 152-155. It may come together with another code in the same interruption.
        /// </summary>
        ProgramEvent = 0x0080,
    }
}
