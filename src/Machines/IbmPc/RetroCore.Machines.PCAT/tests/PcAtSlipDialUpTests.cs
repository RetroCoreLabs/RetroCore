//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Media.DiskFiles;
using RetroCore.Network.DialUp;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Dial-up to the emulated ISP (Nuget/TODO.md item 18): a guest dials out through the Hayes
    /// modem on COM2 (<c>--tty1=isp</c>), logs in at the ISP's text prompt, and runs SLIP to the
    /// internet through the built-in NAT.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PcAtSlipDialUpTests
    {
        private const string HostGreeting = "HELLO-FROM-THE-HOST-OVER-SLIP";

        // The dial-up script, in dip's own language (dip 3.3.7: its man page dip(8) and
        // usr/doc/dip/samples/sample.dip in the package). "dial" sends ATD and the number and
        // waits for CONNECT; "mode SLIP" turns the line into sl0 with these addresses, and
        // "default" makes it the default route.
        private const string DipScript =
            "main:\n" +
            "  get $local 10.0.2.15\n" +
            "  get $remote 10.0.2.2\n" +
            "  netmask 255.255.255.0\n" +
            "  port cua1\n" +
            "  speed 2400\n" +
            "  reset\n" +
            "  send ATQ0V1E1X4\\r\n" +
            "  wait OK 5\n" +
            "  if $errlvl != 0 goto failed\n" +
            "  dial 5551234\n" +
            "  if $errlvl != 1 goto failed\n" +
            "  wait ogin: 20\n" +
            "  if $errlvl != 0 goto failed\n" +
            "  send guest\\r\n" +
            "  wait assword: 20\n" +
            "  if $errlvl != 0 goto failed\n" +
            "  send secret\\r\n" +
            "  wait SLIP 20\n" +
            "  if $errlvl != 0 goto failed\n" +
            "  mtu 1006\n" +
            "  default\n" +
            "  print DIP-CONNECTED\n" +
            "  mode SLIP\n" +
            "  goto exit\n" +
            "failed:\n" +
            "  print DIP-FAILED $errlvl\n" +
            "exit:\n";

        /// <summary>
        /// Slackware 3.3 on the 386 from its installed hard disk dials the ISP with <c>dip</c>,
        /// the dial-up program of the release (N series disk n2): the modem dials, dip answers
        /// the ISP's login and password prompts, the line becomes SLIP (sl0, the kernel's
        /// <c>slip.o</c> module), <c>ping</c> gets three replies from the ISP's gateway, and
        /// <c>telnet</c> reads a line from a TCP listener on this computer's 127.0.0.1 through
        /// the gateway.
        /// </summary>
        /// <remarks>
        /// <para>The hard disk is <c>unittest-slackware-3.3-installed.img</c> (made by
        /// <c>PcAtOtherOsBootTests.Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt</c>),
        /// run from a temporary copy. Disk n6 brings <c>tcpip.tgz</c> (ping, telnet); the test
        /// adds <c>dip.tgz</c> (<c>slackware-3.3-n2-dip.tgz</c>, its source in
        /// <c>slackware-3.3-n2-dip-SOURCE.txt</c>) and the dial script to an in-memory copy of
        /// that floppy. COM2 is <c>/dev/cua1</c> in Linux 2.0.</para>
        /// </remarks>
        [Test]
        [Explicit("OS dial-up test; needs unittest-slackware-3.3-installed.img in the PC/AT HardDisks folder and slackware-3.3-n6.img and slackware-3.3-n2-dip.tgz in the PC/AT Disks folder")]
        public void Slackware33_DialsTheIspWithDip_PingsAndFetchesOverSlip_On386()
        {
            SlipDialUpService.RegisterFactory();
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string image = Path.Combine(media, "HardDisks", "unittest-slackware-3.3-installed.img");
            Assert.That(File.Exists(image), Is.True, "This test needs " + image);
            byte[] n6 = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Disks", "slackware-3.3-n6.img"));
            byte[] dip = PcAtNe2000OsTests.ReadMedia(Path.Combine(media, "Disks", "slackware-3.3-n2-dip.tgz"));
            byte[] floppy = FloppyFiles.Change(n6, Array.Empty<string>(), new[]
            {
                new DiskImageFileToAdd("DIP.TGZ", dip),
                new DiskImageFileToAdd("ISP.DIP", Encoding.ASCII.GetBytes(DipScript)),
            });
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-slackware-slip-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            StringBuilder log = new StringBuilder();
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int served = 0;
            Thread server = new Thread(() =>
            {
                try
                {
                    using TcpClient client = listener.AcceptTcpClient();
                    byte[] text = Encoding.ASCII.GetBytes(HostGreeting + "\r\n");
                    client.GetStream().Write(text, 0, text.Length);
                    Interlocked.Increment(ref served);
                    Thread.Sleep(3000);
                }
                catch (SocketException)
                {
                    // Stopped at the end of the test.
                }
            }) { IsBackground = true, Name = "SLIP test listener" };
            server.Start();
            PcAt386Machine machine = PcAtTestBios.WithExtendedRam(PcAtTestBios.New386(PcAtTestBios.Dtk386), 15232);
            try
            {
                machine.ConfigureFromArgs(new[] { "--tty1=isp" });
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of the Slackware hard disk on IDE unit 0");
                machine.Reset();
                PcAtNe2000OsTests.RunUntil(machine, "darkstar login:", 6000, log);
                PcAtNe2000OsTests.Type(machine, "root\r");
                PcAtNe2000OsTests.RunUntil(machine, "darkstar:~#", 200, log);
                Assert.That(machine.MountFloppy(0, floppy, "slackware-3.3-n6-dip.img"), Is.True, "put disk n6 with dip in A:");
                PcAtNe2000OsTests.Type(machine, "clear; M=DONE; mount -t msdos /dev/fd0 /mnt; installpkg /mnt/tcpip.tgz >/dev/null; installpkg /mnt/dip.tgz >/dev/null; cp /mnt/isp.dip /root; umount /mnt; modprobe slip; echo INSTALL-$M\r");
                PcAtNe2000OsTests.RunUntil(machine, "INSTALL-DONE", 4000, log);
                // dip looks up this computer's own name first and stops with "darkstar: Host
                // name lookup failure" when /etc/hosts does not have it (seen 2026-11-22), so
                // the line goes in first, as a dial-up user would add it.
                PcAtNe2000OsTests.Type(machine, "clear; echo '10.0.2.15 darkstar' >> /etc/hosts; dip -v /root/isp.dip\r");
                string dialScreen = PcAtNe2000OsTests.RunUntil(machine, "DIP-", 3000, log);
                Assert.That(dialScreen, Does.Contain("DIP-CONNECTED"), "dip dialled and logged in. Screen:\n" + dialScreen);
                PcAtNe2000OsTests.RunUntil(machine, "darkstar:~#", 400, log);
                // dip goes into the background at "mode SLIP" and gives the prompt back before it
                // has added the default route: a ping typed at once got "sendto: Network is
                // unreachable" for its first packet (seen 2026-11-22). Wait for the route first.
                PcAtNe2000OsTests.Type(machine, "clear; until route -n | grep -q '^0.0.0.0'; do sleep 1; done; route -n; ping -c 3 10.0.2.2\r");
                string pingScreen = PcAtNe2000OsTests.RunUntil(machine, "packets received", 1000, log);
                PcAtNe2000OsTests.Type(machine, "clear; M=DONE; (sleep 5) | telnet 10.0.2.2 " + port + "; echo FETCH-$M\r");
                string fetchScreen = PcAtNe2000OsTests.RunUntil(machine, "FETCH-DONE", 2000, log);
                Assert.That(pingScreen, Does.Contain("3 packets transmitted, 3 packets received"), "the ISP's gateway answered over SLIP. Screen:\n" + pingScreen);
                Assert.That(fetchScreen, Does.Contain(HostGreeting), "the line from the host listener came back over SLIP. Screen:\n" + fetchScreen);
                Assert.That(served, Is.EqualTo(1), "the host listener served one connection");
                Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "slackware33-slip-dialup-386", 0.005);
                GuestDesktopDriver.DocsPicture(machine, "slackware-3.3", "06-slip-dialup");
                TestContext.Out.WriteLine(dialScreen);
                TestContext.Out.WriteLine(pingScreen);
                TestContext.Out.WriteLine(fetchScreen);
            }
            finally
            {
                listener.Stop();
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-slackware-slip.txt"), log.ToString());
                machine.UnmountHardDisk(0);
                machine.Dispose();
                try { File.Delete(copy); } catch (IOException) { }
            }
        }
    }
}
