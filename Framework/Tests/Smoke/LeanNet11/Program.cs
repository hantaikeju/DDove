using System;
using System.Collections.Generic;

internal sealed class Program
{
    private int _sum;
    private event Action<int>? Changed;
    private void Add(int n) => _sum += n;
    private void Raise(int n) => Changed?.Invoke(n);
    private static int Twice(int n) => 2 * n;
    private static T Apply<T>(Func<T, T> f, T value) => f(value);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
        Check(typeof(object).Assembly.GetName().Version!.Major == 11, "CoreLib version");
        Check(Apply<int>(Twice, 21) == 42, "static generic delegate");
        var source = new Program();
        var receiver = new Program();
        Action<int> first = receiver.Add;
        Check(first.Target == receiver && first == receiver.Add, "bound target and equality");
        Check(first.Method.Name == nameof(Add), "delegate method");
        var rebound = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), receiver, first.Method);
        rebound(7);
        Check(receiver._sum == 7 && rebound == first, "reflection binding");
        receiver._sum = 0;
        Func<int, int> twice = Twice;
        Check(twice.Method.CreateDelegate<Func<int, int>>()(21) == 42, "static binding");
        Check(Delegate.CreateDelegate(typeof(Action<string>), receiver, first.Method, false) == null,
              "reject incompatible delegate");
        var callbacks = new Dictionary<Action<int>, int> { [first] = 42 };
        Check(callbacks[receiver.Add] == 42 && first != new Action<int>(source.Add), "delegate hashing");
        int captured = 0;
        Action<int> second = n => captured += n;
        source.Changed += first;
        source.Changed += second;
        source.Changed += receiver.Add;
        var snapshot = source.Changed!;
        source.Changed -= receiver.Add;
        Check(snapshot.GetHashCode() == ((Action<int>)snapshot.Clone()).GetHashCode(), "multicast hashing");
        Check(snapshot.GetInvocationList().Length == 3 && source.Changed!.GetInvocationList().Length == 2,
              "immutable multicast list");
        GC.Collect();
        snapshot(3);
        source.Raise(5);
        Check(receiver._sum == 11 && captured == 8, "event ordering and duplicate removal");
        source.Changed -= first;
        source.Changed -= second;
        Check(source.Changed == null, "empty event");
        Func<int, int> chain = Twice;
        chain += n => { GC.Collect(); return n + 1; };
        chain += n => n + 1;
        Check(chain(9) == 10, "last return value");
        var values = new Dictionary<int, string> { [42] = "rooted" };
        Func<string> read = () => values[42];
        GC.Collect();
        Check(read() == "rooted", "generic closure after collection");
        Action fail = () => throw new ArgumentException("expected");
        fail += () => captured = -1;
        try
        {
            fail();
            throw new InvalidOperationException("missing exception");
        }
        catch (ArgumentException e) when (e.Message == "expected")
        {
            Check(captured == 8, "invocation must stop on throw");
        }
    }
}
