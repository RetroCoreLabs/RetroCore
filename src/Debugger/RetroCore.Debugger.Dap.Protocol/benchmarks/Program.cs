//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Benchmarks
{
    /// <summary>
    /// Entry point. Run with <c>dotnet run -c Release --project
    /// src/Debugger/RetroCore.Debugger.Dap.Protocol/benchmarks/
    /// RetroCore.Debugger.Dap.Protocol.Benchmarks.csproj</c>.
    /// </summary>
    public static class Program
    {
        /// <summary>Main entry — forwards CLI args to BenchmarkDotNet.</summary>
        public static void Main(string[] args)
        {
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        }
    }

    /// <summary>
    /// Core framing + serialization benchmarks. Targets the hot-path operations
    /// every transport exercises on every message.
    /// </summary>
    [MemoryDiagnoser]
    public class FramingBenchmarks
    {
        private static readonly byte[] s_sampleBody = Encoding.UTF8.GetBytes(
            "{\"seq\":42,\"type\":\"request\",\"command\":\"initialize\",\"arguments\":{\"adapterID\":\"retrocore\"}}");

        private static readonly DapRequest s_sampleRequest = new DapRequest
        {
            Seq = 42,
            Command = "initialize",
        };

        /// <summary>Content-Length write of a typical request body.</summary>
        [Benchmark]
        public void ContentLengthWriter_WriteSampleBody()
        {
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, s_sampleBody);
        }

        /// <summary>Content-Length read of a typical request body.</summary>
        [Benchmark]
        public byte[] ContentLengthReader_ReadSampleBody()
        {
            using MemoryStream ms = new MemoryStream();
            ContentLengthWriter.Write(ms, s_sampleBody);
            ms.Position = 0;
            return ContentLengthReader.Read(ms);
        }

        /// <summary>DapMessageParser.Parse dispatch on type discriminator.</summary>
        [Benchmark]
        public DapMessage DapMessageParser_ParseSampleRequest()
        {
            return DapMessageParser.Parse(s_sampleBody);
        }

        /// <summary>Serialise a typical DAP request to UTF-8 bytes via the shared options.</summary>
        [Benchmark]
        public byte[] DapMessageParser_SerializeSampleRequest()
        {
            return DapMessageParser.Serialize(s_sampleRequest);
        }
    }
}
