using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

// Мінімальний запускач тестів: без сторонніх пакетів, щоб збирався тим самим компілятором, що й застосунок.
// Тест — це будь-який public static void метод без параметрів у класі, назва якого закінчується на Tests.
static class TestProgram
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string filter = args.Length > 0 ? args[0] : "";
        int passed = 0;
        var failures = new List<string>();
        var tests = typeof(TestProgram).Assembly.GetTypes()
            .Where(type => type.Name.EndsWith("Tests", StringComparison.Ordinal))
            .OrderBy(type => type.Name)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0));
        foreach (var test in tests)
        {
            string name = test.DeclaringType.Name + "." + test.Name;
            if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            try
            {
                test.Invoke(null, null);
                passed++;
            }
            catch (TargetInvocationException error)
            {
                failures.Add(name + ": " + error.InnerException.Message);
                Console.WriteLine("FAIL " + name);
                Console.WriteLine("     " + error.InnerException.ToString().Replace(Environment.NewLine, Environment.NewLine + "     "));
            }
        }
        Console.WriteLine(passed + " passed, " + failures.Count + " failed");
        return failures.Count == 0 && passed > 0 ? 0 : 1;
    }
}

sealed class CheckException : Exception
{
    public CheckException(string message) : base(message) { }
}

static class Check
{
    public static void True(bool condition, string what = "condition")
    {
        if (!condition) throw new CheckException("Expected true: " + what);
    }

    public static void False(bool condition, string what = "condition")
    {
        if (condition) throw new CheckException("Expected false: " + what);
    }

    public static void Equal<T>(T expected, T actual, string what = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckException((what == null ? "" : what + ": ") + "expected <" + expected + ">, got <" + actual + ">");
    }

    public static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what = null)
    {
        Equal(string.Join(" | ", expected), string.Join(" | ", actual), what);
    }
}
