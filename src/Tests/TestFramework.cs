using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace BetterJoy.Tests;

/// <summary>Marks a public static or instance method (no parameters) as a test.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute
{
}

public sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message)
    {
    }
}

public static class Assert
{
    public static void True(bool condition, string message = "expected true")
    {
        if (!condition) throw new AssertionException(message);
    }

    public static void False(bool condition, string message = "expected false") => True(!condition, message);

    public static void Equal<T>(T expected, T actual, string context = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new AssertionException($"{context} expected <{expected}> but got <{actual}>".Trim());
        }
    }

    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string context = "")
    {
        T[] e = expected.ToArray(), a = actual.ToArray();
        if (!e.SequenceEqual(a))
        {
            throw new AssertionException($"{context} expected [{string.Join(", ", e)}] but got [{string.Join(", ", a)}]".Trim());
        }
    }

    public static void Near(double expected, double actual, double tolerance, string context = "")
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new AssertionException($"{context} expected {expected} ± {tolerance} but got {actual}".Trim());
        }
    }

    public static void NotNull(object value, string context = "") =>
        True(value != null, $"{context} expected a value but got null".Trim());

    public static void Null(object value, string context = "") =>
        True(value == null, $"{context} expected null but got <{value}>".Trim());
}

internal static class TestRunner
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--snapshots") return FormSnapshots.Run(args[1]);
        string filter = args.Length > 0 ? args[0] : null;
        var tests = typeof(TestRunner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<TestAttribute>() != null)
            .Where(m => filter == null || $"{m.DeclaringType!.Name}.{m.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType!.Name).ThenBy(m => m.Name)
            .ToList();

        int failed = 0;
        var sw = Stopwatch.StartNew();
        foreach (MethodInfo test in tests)
        {
            string name = $"{test.DeclaringType!.Name}.{test.Name}";
            try
            {
                object instance = test.IsStatic ? null : Activator.CreateInstance(test.DeclaringType);
                test.Invoke(instance, null);
                Console.WriteLine($"  PASS  {name}");
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                Exception inner = ex.InnerException ?? ex;
                Console.WriteLine($"  FAIL  {name}: {inner.GetType().Name}: {inner.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{tests.Count - failed}/{tests.Count} tests passed in {sw.ElapsedMilliseconds} ms.");
        return failed;
    }
}
