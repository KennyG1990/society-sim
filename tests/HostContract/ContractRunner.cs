#nullable enable
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;

/// <summary>Marks a contract test that measures time or changes its process, such as an environment variable. No other test runs next to it.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class RunsAloneAttribute : Attribute;

/// <summary>
/// Finds and runs the contract tests: every class with a static <c>void Check(string directory)</c>. A new test only needs its own file, so two
/// branches that add one never touch the same line. Each test gets a folder of its own.
/// </summary>
internal static class ContractRunner
{
    // How many tests there were when this was written. Fewer means that some got lost.
    private const int Least = 51;
    private const int AtOnce = 4;

    internal sealed record Test(string Name, Action<string> Check, bool Alone);

    internal static void Run(string directory)
    {
        var watch = Stopwatch.StartNew();
        var (tests, problems) = Find(typeof(ContractRunner).Assembly.GetTypes().Where(t => t.DeclaringType != typeof(ContractRunnerContract)));
        if (tests.Length < Least) problems = [.. problems, $"Found {tests.Length} contract tests, but there must be at least {Least}."];
        if (problems.Length > 0) throw new Exception(string.Join(Environment.NewLine, problems));
        var took = Run(tests, directory);
        Console.WriteLine($"PASS: {tests.Length} contract tests in {watch.Elapsed.TotalSeconds:F0} s. Slowest: " +
                          string.Join(", ", took.OrderByDescending(t => t.Seconds).Take(3).Select(t => $"{t.Name} {t.Seconds:F0} s")) + ".");
    }

    /// <summary>Runs some of them by name, such as while working on one part. Fails if there's no test with that name.</summary>
    internal static void Only(string[] names)
    {
        var tests = Find(typeof(ContractRunner).Assembly.GetTypes().Where(t => t.DeclaringType != typeof(ContractRunnerContract))).Tests;
        if (names.Except(tests.Select(t => t.Name)).ToArray() is { Length: > 0 } unknown) throw new Exception($"There's no contract test called {string.Join(", ", unknown)}.");
        var directory = Directory.CreateTempSubdirectory("only");
        try
        {
            foreach (var (name, seconds) in Run([.. tests.Where(t => names.Contains(t.Name))], directory.FullName)) Console.WriteLine($"PASS: {name} in {seconds:F1} s");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>The tests among these types in order of name, and what is wrong with classes that look like a test but would never run.</summary>
    internal static (Test[] Tests, string[] Problems) Find(IEnumerable<Type> types)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var tests = new List<Test>();
        var problems = new List<string>();
        foreach (var type in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var checks = type.GetMethods(any).Where(m => m.Name == "Check").ToArray();
            if (checks.Length == 0 && !type.Name.EndsWith("Contract", StringComparison.Ordinal)) continue;
            if (checks is [{ IsStatic: true, IsAbstract: false, IsGenericMethod: false } check] && check.ReturnType == typeof(void) &&
                check.GetParameters() is [{ ParameterType: var given }] && given == typeof(string) && !type.ContainsGenericParameters)
                tests.Add(new(type.Name, check.CreateDelegate<Action<string>>(), type.IsDefined(typeof(RunsAloneAttribute))));
            else
                problems.Add($"{type.FullName} looks like a contract test but needs exactly one 'static void Check(string directory)'.");
        }
        // On Windows and macOS, folders whose names differ only in case are the same folder.
        foreach (var twice in tests.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"Two contract tests are called {twice.Key}.");
        return ([.. tests], [.. problems]);
    }

    /// <summary>Runs all tests even when some fail, and then names every one that did.</summary>
    internal static (string Name, double Seconds)[] Run(Test[] tests, string directory)
    {
        var took = new ConcurrentBag<(string Name, double Seconds)>();
        var failed = new ConcurrentBag<(string Name, string Why)>();
        void One(Test test)
        {
            var watch = Stopwatch.StartNew();
            try { test.Check(Directory.CreateDirectory(Path.Combine(directory, test.Name)).FullName); }
            catch (Exception thrown)
            {
                Exception wrong = thrown;
                while (wrong is TargetInvocationException { InnerException: { } inner }) wrong = inner;
                // This line comes first, so it's there even if asking for the reason goes wrong.
                Console.Error.WriteLine($"FAIL {test.Name}: {wrong}");
                failed.Add((test.Name, Why(wrong)));
            }
            took.Add((test.Name, watch.Elapsed.TotalSeconds));
        }
        foreach (var test in tests.Where(t => t.Alone)) One(test);
        var waiting = new ConcurrentQueue<Test>(tests.Where(t => !t.Alone));
        var threads = Enumerable.Range(0, Math.Min(AtOnce, Environment.ProcessorCount)).Select(_ => new Thread(() =>
        {
            while (waiting.TryDequeue(out var test)) One(test);
        })).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        if (!failed.IsEmpty)
            throw new Exception($"{failed.Count} of {tests.Length} contract tests failed: {string.Join(", ", failed.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name} ({f.Why})"))}.");
        return [.. took];
    }

    // Whoever only sees the last lines of the output still has to know the reason. The whole story with the stack is further up.
    private static string Why(Exception wrong)
    {
        if (wrong is AggregateException several) wrong = several.Flatten().InnerExceptions[0];
        while (wrong is TargetInvocationException { InnerException: { } inner }) wrong = inner;
        string said = $"{wrong.GetType().Name}: {wrong.Message.ReplaceLineEndings(" ")}";
        return said.Length <= 400 ? said : said[..400] + "…";
    }
}

/// <summary>The runner must not lose a test: neither one with a wrong shape nor one that fails.</summary>
[RunsAlone]
internal static class ContractRunnerContract
{
    private static int running, company;
    private static class Good
    {
        internal static void Check(string directory)
        {
            Interlocked.Increment(ref running);
            Thread.Sleep(50);
            File.WriteAllText(Path.Combine(directory, "ran"), "");
            Interlocked.Decrement(ref running);
        }
    }
    private static class GOOD { internal static void Check(string directory) => Good.Check(directory); }
    [RunsAlone] private static class Tidy
    {
        public static void Check(string directory)
        {
            for (int i = 0; i < 20; i++, Thread.Sleep(5)) company += Volatile.Read(ref running);
        }
    }
    private static class Broken { internal static void Check(string directory) => throw new InvalidOperationException("broken on purpose"); }
    private static class Indirect
    {
        internal static void Check(string directory) => typeof(Broken).GetMethod(nameof(Broken.Check), BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [directory]);
    }
    private static class InTurn { internal static void Check(string directory) => Parallel.For(0, 1, _ => Indirect.Check(directory)); }
    private static class NoFolder { internal static void Check() { } }
    private static class Unwaited { internal static Task Check(string directory) => Task.CompletedTask; }
    private sealed class NotStatic { internal void Check(string directory) { } }
    private static class TwoChecks { internal static void Check(string directory) { } internal static void Check(int number) { } }
    private static class MisspelledContract { internal static void Chek(string directory) { } }
    private interface IPromise { static abstract void Check(string directory); }
    private static class Helper { internal static void Help() { } }

    internal static void Check(string directory)
    {
        var (tests, problems) = ContractRunner.Find([typeof(NoFolder), typeof(Helper), typeof(Good), typeof(Unwaited), typeof(Tidy), typeof(NotStatic),
            typeof(TwoChecks), typeof(MisspelledContract), typeof(IPromise)]);
        Require(tests.Select(t => (t.Name, t.Alone)).SequenceEqual([("Good", false), ("Tidy", true)]), "The two good tests must be found in order of name.");
        foreach (string name in new[] { "NoFolder", "Unwaited", "NotStatic", "TwoChecks", "MisspelledContract", "IPromise" })
            Require(problems.Count(p => p.Contains($"+{name} ")) == 1, $"{name} must be reported.");
        Require(problems.Length == 6, "A class that only helps is no problem.");
        foreach (var same in new[] { typeof(Good), typeof(GOOD) })
            Require(ContractRunner.Find([typeof(Good), same]).Problems.Length == 1, "Two tests with one name would share a folder.");

        Require(ContractRunner.Run(tests, directory).Length == 2 && File.Exists(Path.Combine(directory, "Good", "ran")), "Each test runs in its own folder.");
        Require(company == 0, "Nothing may run next to a test that runs alone.");
        File.Delete(Path.Combine(directory, "Good", "ran"));
        string? said = null;
        var error = Console.Error;
        Console.SetError(TextWriter.Null);
        try { ContractRunner.Run(ContractRunner.Find([typeof(Broken), typeof(Good), typeof(Indirect), typeof(InTurn)]).Tests, directory); }
        catch (Exception failure) { said = failure.Message; }
        finally { Console.SetError(error); }
        Require(said == "3 of 4 contract tests failed: Broken (InvalidOperationException: broken on purpose), InTurn (InvalidOperationException: broken on purpose), Indirect (InvalidOperationException: broken on purpose).", $"The failing test must be named, not: {said ?? "nothing"}.");
        said = null;
        try { ContractRunner.Only(["NeedDeltasContract", "Nobody"]); } catch (Exception failure) { said = failure.Message; }
        Require(said == "There's no contract test called Nobody.", $"A wrong name must not look like a test that passed: {said ?? "nothing"}.");
        Require(File.Exists(Path.Combine(directory, "Good", "ran")), "A failing test must not keep the others from running.");
        Console.WriteLine("PASS: ContractRunner (#403) finds every test, reports wrong shapes and names failures.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
