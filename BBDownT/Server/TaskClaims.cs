using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BBDownT.Server;

internal sealed class TaskClaims
{
    internal const string Login = "login";
    internal const string Archive = "archive";

    private readonly object gate = new();
    private readonly Dictionary<string, List<Action<string>>> claimants = new(OutputPathPolicy.PathComparer);

    internal IDisposable Take(string name)
    {
        var granted = new SemaphoreSlim(0);
        Action<string> grant = _ => granted.Release();
        Claim(name, grant);
        granted.Wait();
        return new TaskClaim(() => Release(name, grant));
    }

    internal void Claim(string name, Action<string> grant)
    {
        lock (gate)
        {
            if (!claimants.TryGetValue(name, out var waiting)) claimants[name] = waiting = [];
            waiting.Add(grant);
            if (waiting.Count == 1) grant(name);
        }
    }

    internal void Release(string name, Action<string> grant)
    {
        lock (gate)
        {
            if (!claimants.TryGetValue(name, out var waiting)) return;
            var position = waiting.IndexOf(grant);
            if (position < 0) return;
            waiting.RemoveAt(position);
            if (waiting.Count == 0) claimants.Remove(name);
            else if (position == 0) waiting[0](name);
        }
    }

    internal void ReleaseAll(Action<string> grant)
    {
        lock (gate)
        {
            foreach (var name in claimants.Keys.ToArray()) Release(name, grant);
        }
    }
}

internal sealed class TaskClaim(Action release) : IDisposable
{
    private Action? release = release;

    public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
}
