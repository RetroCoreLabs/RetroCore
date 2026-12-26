// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

namespace RetroCore.CPU.MC68K.Benchmarks
{
    public class Program
    {
        public static void Main(string[] args)
        {
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        }
    }

    [MemoryDiagnoser]
    public class MC68KCpuBenchmarks
    {
        private MC68KCpu _cpu = null!;

        [GlobalSetup]
        public void Setup()
        {
            _cpu = new MC68KCpu();
        }

        [Benchmark]
        public MC68KCpu Instantiation()
        {
            return new MC68KCpu();
        }
    }
}
