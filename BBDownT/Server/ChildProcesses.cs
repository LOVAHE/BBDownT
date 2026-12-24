using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;

namespace BBDownT.Server;

internal static class ChildProcesses
{
    private static readonly HashSet<Process> Running = [];

    internal static bool Closed { get; set; }

    internal static IDisposable Start(Process process)
    {
        lock (Running)
        {
            if (Closed) throw new OperationCanceledException();
            process.Start();
            Running.Add(process);
        }
        return new TaskClaim(() =>
        {
            lock (Running) Running.Remove(process);
        });
    }

    internal static void KillAll()
    {
        lock (Running)
        {
            Closed = true;
            foreach (var process in Running)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception e) when (e is Win32Exception or AggregateException)
                {
                }
            }
        }
    }
}
