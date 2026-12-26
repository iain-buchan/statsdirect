using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace StatsDirect.UI;

/// <summary>
/// The programs that work for StatsDirect: the component of an AI provider, the R window, an R script. What each writes, and its
/// errors, are read by two threads of the pool that do nothing but wait for as long as the program runs. The pool keeps as many threads
/// ready as the computer has processors, so on a computer with four processors two such programs used them all. Each further step of
/// StatsDirect then waited until the pool added a thread: half a second to a second, and several seconds on a busy computer.
/// </summary>
internal static class HelperPrograms
{
    /// <summary>More programs than work at the same time in practice.</summary>
    private const int AtOnce = 6;

    /// <summary>Before anything else runs, in StatsDirect and in its tests alike. A thread is only made when there is work for it.</summary>
    [ModuleInitializer]
    internal static void KeepThreadsReady()
    {
        ThreadPool.GetMinThreads(out int workers, out int completions);
        ThreadPool.SetMinThreads(Math.Max(workers, Environment.ProcessorCount + 2 * AtOnce), completions);
    }
}
