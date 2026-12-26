// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The size of an instruction operation.
    /// Values match the standard 68K encoding in bits 7:6 for most instructions.
    /// </summary>
    public enum OperationSize : byte
    {
        /// <summary>
        /// 8-bit (byte) operation.
        /// </summary>
        Byte = 0,

        /// <summary>
        /// 16-bit (word) operation.
        /// </summary>
        Word = 1,

        /// <summary>
        /// 32-bit (long word) operation.
        /// </summary>
        Long = 2,
    }
}
