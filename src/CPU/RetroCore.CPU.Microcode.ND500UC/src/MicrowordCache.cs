//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// Pre-decoded view of the control store: one <see cref="Microword"/> per address,
    /// kept in sync with control-store writes.
    /// </summary>
    /// <remarks>
    /// The execution loop reads decoded words from <see cref="Words"/> and never
    /// touches raw bits (the ND5000/ND110CPU decode-on-load pattern). The cache
    /// subscribes to <see cref="ControlStore.OnWordWritten"/>, so the 5015 word-by-word
    /// CS-load path and patches re-decode eagerly - a written word is executable
    /// immediately, mirroring the hardware where the control store IS the decoded
    /// state.
    /// </remarks>
    public sealed class MicrowordCache
    {
        /// <summary>
        /// The decoded microwords, indexed by control-store address. Public array (not
        /// a property) per the CPU hot-path rules: the engine indexes it every tick.
        /// </summary>
        public readonly Microword[] Words = new Microword[ControlStore.WordCount];

        private readonly ControlStore _controlStore;

        /// <summary>
        /// Creates the cache over a control store, decodes its current contents, and
        /// subscribes to subsequent writes.
        /// </summary>
        /// <param name="controlStore">
        /// The control store to shadow.
        /// </param>
        public MicrowordCache(ControlStore controlStore)
        {
            _controlStore = controlStore;
            for (int address = 0; address < ControlStore.WordCount; address++)
            {
                Words[address] = new Microword(
                    controlStore.Hi[address], controlStore.Mid[address], controlStore.Arg[address]);
            }
            controlStore.OnWordWritten += Redecode;
        }

        private void Redecode(int address)
        {
            Words[address] = new Microword(
                _controlStore.Hi[address], _controlStore.Mid[address], _controlStore.Arg[address]);
        }
    }
}
