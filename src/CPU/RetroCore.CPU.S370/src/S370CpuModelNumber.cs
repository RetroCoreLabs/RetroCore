//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The model-number field that STORE CPU ID stores for each System/370-architecture CPU
    /// (GA22-7000-4 "Store CPU ID", page 111: four digits, a zero then the three-digit model,
    /// "such as 0145 or 0168"). Each value IS the field: the digits written as hexadecimal
    /// digits, so model 158 is <c>0x0158</c>.
    /// </summary>
    /// <remarks>
    /// <para>System/360 has no STORE CPU ID instruction, so no System/360 models are listed.</para>
    /// <para>The 303x and 43xx processors have four-digit model numbers, which fill the field
    /// with no leading zero (3033 is <c>0x3033</c>). Not verified against each processor's
    /// own manual: that the stored field is exactly the marketed model number for these.</para>
    /// <para>Use <see cref="S370CpuIdentity.ForModel"/> to build an identity from one of these.</para>
    /// </remarks>
    public enum S370CpuModelNumber : ushort
    {
        /// <summary>No real model: the generic machines (field 0000).</summary>
        Generic = 0x0000,

        /// <summary>System/370 Model 115.</summary>
        Model115 = 0x0115,

        /// <summary>System/370 Model 125.</summary>
        Model125 = 0x0125,

        /// <summary>System/370 Model 135.</summary>
        Model135 = 0x0135,

        /// <summary>System/370 Model 138.</summary>
        Model138 = 0x0138,

        /// <summary>System/370 Model 145.</summary>
        Model145 = 0x0145,

        /// <summary>System/370 Model 148.</summary>
        Model148 = 0x0148,

        /// <summary>System/370 Model 155.</summary>
        Model155 = 0x0155,

        /// <summary>System/370 Model 158.</summary>
        Model158 = 0x0158,

        /// <summary>System/370 Model 165.</summary>
        Model165 = 0x0165,

        /// <summary>System/370 Model 168.</summary>
        Model168 = 0x0168,

        /// <summary>System/370 Model 195.</summary>
        Model195 = 0x0195,

        /// <summary>IBM 3031 processor.</summary>
        Model3031 = 0x3031,

        /// <summary>IBM 3032 processor.</summary>
        Model3032 = 0x3032,

        /// <summary>IBM 3033 processor (the model the TK5 MVS 3.8J kit is set up for).</summary>
        Model3033 = 0x3033,

        /// <summary>IBM 4331 processor.</summary>
        Model4331 = 0x4331,

        /// <summary>IBM 4341 processor.</summary>
        Model4341 = 0x4341,

        /// <summary>IBM 4361 processor.</summary>
        Model4361 = 0x4361,

        /// <summary>IBM 4381 processor.</summary>
        Model4381 = 0x4381,
    }
}
