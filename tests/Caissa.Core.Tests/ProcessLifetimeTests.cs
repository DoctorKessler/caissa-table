using Caissa.Core.Engines;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class ProcessLifetimeTests
{
    [Fact]
    public async Task Closing_the_engine_lifetime_job_terminates_the_real_uci_process()
    {
        if (!OperatingSystem.IsWindows() ||
            Environment.GetEnvironmentVariable("CAISSA_TEST_ENGINES") != "1")
        {
            return;
        }

        await using var engine = new UciEngine(
            EngineLocator.CaissaPath,
            EngineLocator.RepositoryRoot,
            "caissa-job-test");
        await engine.StartAsync(new Dictionary<string, string>
        {
            ["Hash"] = "16",
            ["Threads"] = "1",
        });

        var process = engine.ChildProcess;
        Assert.NotNull(process);
        Assert.False(process.HasExited);

        engine.LifetimeJob.Dispose();

        Assert.True(
            process.WaitForExit(10_000),
            $"engine process {process.Id} survived its lifetime job");
    }
}
