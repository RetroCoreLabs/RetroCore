//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Placeholder tests for <see cref="StdInOutTransport"/>. The
    /// background reader thread blocks on <c>TextReader.Read()</c> which
    /// is awkward to deterministically wake from a unit test without
    /// risking a process-stdin race. The full contract test will land
    /// in Wave 2 once the renderer + Cli wiring picks a deterministic
    /// shutdown model (cancellation token vs. closing the underlying
    /// stream).
    /// </summary>
    /// <remarks>
    /// <para>Approach planned for Wave 2:</para>
    /// <list type="bullet">
    ///   <item><description>Inject a custom <c>TextReader</c> backed by a blocking queue so the test can push characters then signal EOF.</description></item>
    ///   <item><description>Inject a <c>StringWriter</c> for output and assert the captured string.</description></item>
    ///   <item><description>Verify the reader thread joins within a bounded timeout on <c>Detach</c>.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public sealed class StdInOutTransportTests
    {
        [Test]
        [Ignore("Wave 2 — needs blocking-queue TextReader fake; see XML doc for the planned approach.")]
        public void Output_WritesEachByteAsCharToInjectedWriter()
        {
            Assert.Fail("Wave 2 test stub.");
        }

        [Test]
        [Ignore("Wave 2 — needs blocking-queue TextReader fake; see XML doc for the planned approach.")]
        public void Input_FromInjectedReader_IsForwardedToTryWriteByte()
        {
            Assert.Fail("Wave 2 test stub.");
        }

        [Test]
        [Ignore("Wave 2 — needs cancellation-friendly reader; see XML doc for the planned approach.")]
        public void Detach_JoinsReaderThreadWithinTimeout()
        {
            Assert.Fail("Wave 2 test stub.");
        }
    }
}
