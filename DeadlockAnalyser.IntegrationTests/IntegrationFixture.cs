global using System.IO;
global using DeadlockAnalyser.Core.Interfaces;
global using DeadlockAnalyser.Core.Models;
global using DeadlockAnalyser.Core.Overview;
global using Microsoft.Extensions.DependencyInjection;
global using NUnit.Framework;

namespace DeadlockAnalyser.IntegrationTests;

public abstract class IntegrationFixture
{
    private ServiceProvider services = null!;

    [SetUp]
    public void Start() => services = App.CreateServices();

    [TearDown]
    public void Stop() => services?.Dispose();

    protected T Get<T>() where T : notnull => services.GetRequiredService<T>();

    protected static string Setting(string name)
    {
        var value = TestContext.Parameters[name];
        if (string.IsNullOrWhiteSpace(value)) Assert.Ignore($"Configure {name} in local runsettings to enable this test.");
        return value!;
    }

    protected static string Example => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "OppositeOrder.xml");
    protected static string Simulation(string file) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Simulations", file);

    protected DeadlockGraph[] Read(string path)
    {
        using var input = File.OpenRead(path);
        var graphs = Get<IDeadlockXmlReader>().Read(input, out var repaired).ToArray();
        Assert.That(graphs, Is.Not.Empty, Path.GetFileName(path));
        if (repaired) TestContext.Progress.WriteLine($"Repaired XML in memory: {Path.GetFileName(path)}");
        return graphs;
    }
}
