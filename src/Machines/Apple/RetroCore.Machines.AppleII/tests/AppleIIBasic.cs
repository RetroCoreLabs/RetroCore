//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>A person at the keyboard: starts a model with its real ROM and types.</summary>
    internal static class AppleIIBasic
    {
        /// <summary>Makes a machine of a model.</summary>
        /// <param name="model">The model.</param>
        /// <returns>The machine.</returns>
        public static AppleIIMachine Create(AppleIIModel model) => model switch
        {
            AppleIIModel.AppleII => new AppleIIOriginalMachine(),
            AppleIIModel.AppleIIPlus => new AppleIIPlusMachine(),
            AppleIIModel.AppleIIJPlus => new AppleIIJPlusMachine(),
            AppleIIModel.AppleIIe => new AppleIIeMachine(),
            AppleIIModel.AppleIIeEnhanced => new AppleIIeEnhancedMachine(),
            AppleIIModel.Clone => new AppleIICloneMachine(),
            _ => throw new ArgumentOutOfRangeException(nameof(model)),
        };

        /// <summary>Switches a model on and runs it until BASIC waits for a key; stops the test when its ROM is not there.</summary>
        /// <param name="model">The class of the machine.</param>
        /// <returns>The running machine.</returns>
        public static AppleIIMachine Start(Type model)
        {
            AppleIIMachine machine = (AppleIIMachine)Activator.CreateInstance(model)!;
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                if (machine.RomReport[i].Slot == "system" && !machine.RomReport[i].IsSatisfied)
                {
                    Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom("the system ROM of the " + model.Name)));
                }
            }
            machine.Cpu.TurboMode = true;
            machine.Run(2_000_000);
            return machine;
        }

        /// <summary>
        /// Types on the keyboard, the next key when the machine has taken the last one ($C010), and
        /// lets the program run.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="keys">The keys; a carriage return is '\r'.</param>
        public static void Type(AppleIIMachine machine, string keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                machine.Keyboard.SetKeyboardInput((byte)keys[i]);
                for (int wait = 0; wait < 2000 && (machine.Keyboard.KeyboardRegister & 0x80) != 0; wait++)
                {
                    machine.Run(1000);
                }
                Assert.That(machine.Keyboard.KeyboardRegister & 0x80, Is.Zero,
                    "key " + i + " was not taken\n" + string.Join("\n", machine.ReadScreenText()));
            }
            machine.Run(6_000_000);
        }
    }
}
