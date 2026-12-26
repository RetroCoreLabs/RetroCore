//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The three joystick interfaces, checked against their manuals (Kempston Joystick Interface
    /// instructions, ZX Interface 2 manual, Protek Switchable Joystick Interface manual), and the
    /// joystick setting of the machine.
    /// </summary>
    [TestFixture]
    public class ZXSpectrumJoystickInterfaceTests
    {
        private const byte Row1To5 = 0xF7;   // high byte of IN 63486 ($F7FE)
        private const byte Row6To0 = 0xEF;   // high byte of IN 61438 ($EFFE)

        // ── Kempston: IN 31, right 1, left 2, down 4, up 8, fire 16, centre 0 ──

        [Test]
        public void Kempston_ReadsTheManualsValues()
        {
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Kempston, new ZXSpectrumKeyboard());

            Assert.That(joy.ReadPort(0x001F), Is.EqualTo(0), "centre reads 0");
            Assert.That(Read(joy, ControllerDirections.Right, false), Is.EqualTo(1));
            Assert.That(Read(joy, ControllerDirections.Left, false), Is.EqualTo(2));
            Assert.That(Read(joy, ControllerDirections.Down, false), Is.EqualTo(4));
            Assert.That(Read(joy, ControllerDirections.Up, false), Is.EqualTo(8));
            Assert.That(Read(joy, ControllerDirections.None, true), Is.EqualTo(16));
            Assert.That(Read(joy, ControllerDirections.Up | ControllerDirections.Right, true), Is.EqualTo(25), "up, right and fire add up");
        }

        [Test]
        public void Kempston_DoesNotTouchTheKeyboard()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Kempston, kb);
            joy.Set(0, Held(ControllerDirections.Left | ControllerDirections.Up, true));

            Assert.That(kb.ReadRows(Row1To5), Is.EqualTo(0x1F));
            Assert.That(kb.ReadRows(Row6To0), Is.EqualTo(0x1F));
        }

        // ── ZX Interface 2 ──

        [Test]
        public void Interface2_Joystick1_ReadsAsKeys6To0()
        {
            // IN 61438: bit 0 fire, 1 up, 2 down, 3 right, 4 left; a closed switch reads 0.
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Sinclair, kb);

            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.None, true, Row6To0), Is.EqualTo(0x1E), "fire = 0");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Up, false, Row6To0), Is.EqualTo(0x1D), "up = 9");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Down, false, Row6To0), Is.EqualTo(0x1B), "down = 8");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Right, false, Row6To0), Is.EqualTo(0x17), "right = 7");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Left, false, Row6To0), Is.EqualTo(0x0F), "left = 6");
            Assert.That(kb.ReadRows(Row1To5), Is.EqualTo(0x1F), "joystick 1 leaves keys 1-5 alone");
        }

        [Test]
        public void Interface2_Joystick2_ReadsAsKeys1To5()
        {
            // IN 63486: bit 0 left, 1 right, 2 down, 3 up, 4 fire.
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Sinclair, kb);

            Assert.That(ReadRow(kb, joy, 1, ControllerDirections.Left, false, Row1To5), Is.EqualTo(0x1E), "left = 1");
            Assert.That(ReadRow(kb, joy, 1, ControllerDirections.Right, false, Row1To5), Is.EqualTo(0x1D), "right = 2");
            Assert.That(ReadRow(kb, joy, 1, ControllerDirections.Down, false, Row1To5), Is.EqualTo(0x1B), "down = 3");
            Assert.That(ReadRow(kb, joy, 1, ControllerDirections.Up, false, Row1To5), Is.EqualTo(0x17), "up = 4");
            Assert.That(ReadRow(kb, joy, 1, ControllerDirections.None, true, Row1To5), Is.EqualTo(0x0F), "fire = 5");
            Assert.That(kb.ReadRows(Row6To0), Is.EqualTo(0x1F), "joystick 2 leaves keys 6-0 alone");
        }

        [Test]
        public void Interface2_AKeyHeldOnTheKeyboard_IsNotLetGoByTheJoystick()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Sinclair, kb);
            kb.KeyDown(HostKey.D0);
            joy.Set(0, Held(ControllerDirections.None, true));
            joy.Set(0, ControllerPortState.Idle);

            Assert.That(kb.ReadRows(Row6To0), Is.EqualTo(0x1E), "the 0 key is still down");
        }

        [Test]
        public void Interface2_IsAlsoSeenByAPeek()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Sinclair, kb);
            joy.Set(0, Held(ControllerDirections.Up, false));

            Assert.That(kb.PeekRows(Row6To0), Is.EqualTo(0x1D));
        }

        // ── Cursor: left 5, down 6, up 7, right 8, fire 0 ──

        [Test]
        public void Cursor_ReadsAsKeys5To8And0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Cursor, kb);

            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Left, false, Row1To5), Is.EqualTo(0x0F), "left = 5");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Down, false, Row6To0), Is.EqualTo(0x0F), "down = 6");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Up, false, Row6To0), Is.EqualTo(0x17), "up = 7");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.Right, false, Row6To0), Is.EqualTo(0x1B), "right = 8");
            Assert.That(ReadRow(kb, joy, 0, ControllerDirections.None, true, Row6To0), Is.EqualTo(0x1E), "fire = 0");
            Assert.That(joy.IsMappedPort(0x001F), Is.False, "no Kempston port");
        }

        [Test]
        public void ChangingTheInterface_LetsGoOfTheOldSwitches()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(ZXSpectrumJoystickInterface.Sinclair, kb);
            joy.Set(0, Held(ControllerDirections.Left, true));
            joy.Interface = ZXSpectrumJoystickInterface.Kempston;

            Assert.That(kb.ReadRows(Row6To0), Is.EqualTo(0x1F));
            Assert.That(joy.ReadPort(0x001F), Is.EqualTo(0));
            Assert.That(joy.IsMappedPort(0x001F), Is.True);
        }

        // ── The machine's joystick setting ──

        [Test]
        public void Machine_StartsWithAKempston_OnePort()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine();
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;

            Assert.That(ports, Has.Count.EqualTo(1));
            Assert.That(ports[0].Id, Is.EqualTo("kempston"));
        }

        [Test]
        public void Machine_Interface2_HasTwoPorts_DrivingKeys6To0And1To5()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine();
            int changes = 0;
            machine.ControllerPorts.PortsChanged += () => changes++;
            machine.ConfigureFromArgs(new[] { "--joystick=sinclair" });
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;

            Assert.That(changes, Is.EqualTo(1), "the port list told its readers");
            Assert.That(ports, Has.Count.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("sinclair1"));
            Assert.That(ports[1].Id, Is.EqualTo("sinclair2"));

            ports[0].Set(Held(ControllerDirections.Up, false));
            ports[1].Set(Held(ControllerDirections.None, true));
            Assert.That(machine.Keyboard.ReadRows(Row6To0), Is.EqualTo(0x1D), "joystick 1 up = 9");
            Assert.That(machine.Keyboard.ReadRows(Row1To5), Is.EqualTo(0x0F), "joystick 2 fire = 5");
        }

        [Test]
        public void Machine_Cursor_HasOnePort()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine();
            machine.ConfigureFromArgs(new[] { "--joystick=cursor" });

            Assert.That(machine.ControllerPorts.Ports, Has.Count.EqualTo(1));
            Assert.That(machine.ControllerPorts.Ports[0].Id, Is.EqualTo("cursor"));
            Assert.That(machine.JoystickDevice.Interface, Is.EqualTo(ZXSpectrumJoystickInterface.Cursor));
        }

        [Test]
        public void Machine_KempstonPort_IsReadOnTheBus()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine();
            machine.ControllerPorts.Ports[0].Set(Held(ControllerDirections.Down, true));

            Assert.That(machine.JoystickDevice.ReadPort(0x001F), Is.EqualTo(0x14));
            Assert.That(machine.Bus.ReadIO(0x001F), Is.EqualTo(0x14), "IN 31 reaches the interface");
        }

        [Test]
        public void Machine_UnknownJoystickValue_IsAnError()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine();
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--joystick=fuller" }));
        }

        [Test]
        public void Plus2AndPlus3_HaveTheSocketsBuiltIn()
        {
            Assert.That(ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.SpectrumPlus2).HasJoystickSockets, Is.True);
            Assert.That(ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.SpectrumPlus2A).HasJoystickSockets, Is.True);
            Assert.That(ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.SpectrumPlus3).HasJoystickSockets, Is.True);
            Assert.That(ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.Spectrum128).HasJoystickSockets, Is.False);
            Assert.That(ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.Spectrum48K).HasJoystickSockets, Is.False);
        }

        // ── Helpers ──

        private static ControllerPortState Held(ControllerDirections directions, bool fire)
        {
            return new ControllerPortState(directions, fire ? 1 : 0, 0, 0);
        }

        private static byte Read(ZXSpectrumJoystick joy, ControllerDirections directions, bool fire)
        {
            joy.Set(0, Held(directions, fire));
            return joy.ReadPort(0x001F);
        }

        private static byte ReadRow(ZXSpectrumKeyboard kb, ZXSpectrumJoystick joy, int stick, ControllerDirections directions, bool fire, byte rowSelect)
        {
            joy.Set(stick, Held(directions, fire));
            byte value = kb.ReadRows(rowSelect);
            joy.Set(stick, ControllerPortState.Idle);
            return value;
        }
    }
}
