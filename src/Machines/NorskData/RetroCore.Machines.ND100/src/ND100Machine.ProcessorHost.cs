//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using RetroCore.Machines.ND500;

namespace RetroCore.Machines.ND100
{
    // The ND-500 and ND-5000 processors behind the cards, for the nd500.* commands.
    public partial class ND100Machine : INd500ProcessorHost
    {
        /// <inheritdoc/>
        public bool ProcessorsBelongToGuestSystem => true;

        /// <inheritdoc/>
        /// <remarks>
        /// ND-5000 processors have the numbers 1 to 4 already. The one processor of an ND-500
        /// interface card is number 1 when there is no ND-5000 with that number.
        /// </remarks>
        public CpuND500? FindNd500Processor(int number)
        {
            if (_nd5000Cpus.TryGetValue(number, out Nd5000CpuAttachment? attachment)) return attachment.Cpu;
            return number == 1 ? _nd500Cpu?.Cpu : null;
        }
    }
}
