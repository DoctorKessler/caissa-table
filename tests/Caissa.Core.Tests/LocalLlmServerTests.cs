using Caissa.Core.Dialogue;
using Caissa.Core.Processes;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace Caissa.Core.Tests;

public sealed class LocalLlmServerTests
{
    [Fact]
    public async Task Crashed_owned_child_is_disposed_before_replacement_starts()
    {
        using var workspace = new TestWorkspace();
        var events = new List<string>();
        var health = false;
        var starts = 0;
        var first = new FakeProcess(11, events);
        var second = new FakeProcess(22, events);
        var supervisor = new LocalLlmServer(
            workspace.Options(),
            _ => Task.FromResult(health),
            (_, _, _, _) =>
            {
                var process = starts++ == 0 ? first : second;
                health = true;
                events.Add($"start {process.Id}");
                return process;
            });

        try
        {
            var firstStart = await supervisor.EnsureStartedAsync();
            Assert.Equal("cpu", firstStart.Backend);
            Assert.True(firstStart.Owned);
            Assert.Equal(11, firstStart.ProcessId);

            first.Crash();
            health = false;
            var secondStart = await supervisor.EnsureStartedAsync();

            Assert.True(secondStart.Owned);
            Assert.Equal(22, secondStart.ProcessId);
            Assert.True(first.Disposed);
            Assert.True(
                events.IndexOf("dispose 11") < events.IndexOf("start 22"),
                $"replacement started before cleanup: {string.Join(", ", events)}");

            Assert.True(await supervisor.StopAsync());
            Assert.True(second.Disposed);
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public async Task Healthy_external_server_is_reused_without_starting_or_stopping_a_child()
    {
        using var workspace = new TestWorkspace();
        var starts = 0;
        var supervisor = new LocalLlmServer(
            workspace.Options(),
            _ => Task.FromResult(true),
            (_, _, _, _) =>
            {
                starts++;
                throw new InvalidOperationException("external server must not start a child");
            });

        try
        {
            var start = await supervisor.EnsureStartedAsync();
            Assert.Equal("external", start.Backend);
            Assert.False(start.Owned);
            Assert.Null(start.ProcessId);

            Assert.True(await supervisor.StopAsync());
            Assert.Equal(0, starts);
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public async Task Healthy_loopback_service_is_reused_without_starting_or_killing_a_child()
    {
        await using var service = LoopbackHealthService.Start();
        using var workspace = new TestWorkspace();
        var starts = 0;
        var supervisor = new LocalLlmServer(
            workspace.Options(service.BaseUrl),
            healthProbe: null,
            processStarter: (_, _, _, _) =>
            {
                starts++;
                throw new InvalidOperationException("healthy external service must not start a child");
            });

        try
        {
            var start = await supervisor.EnsureStartedAsync();

            Assert.Equal("external", start.Backend);
            Assert.False(start.Owned);
            Assert.Null(start.ProcessId);
            Assert.Equal(0, starts);
            Assert.True(await supervisor.IsHealthyAsync());

            Assert.True(await supervisor.StopAsync());

            Assert.Equal(0, starts);
            Assert.True(await supervisor.IsHealthyAsync());
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public async Task Http_200_without_the_llama_health_status_is_not_reused()
    {
        await using var service = LoopbackHealthService.Start("not llama.cpp");
        using var workspace = new TestWorkspace();
        var starts = 0;
        var supervisor = new LocalLlmServer(
            workspace.Options(service.BaseUrl),
            healthProbe: null,
            processStarter: (_, _, _, _) =>
            {
                starts++;
                throw new InvalidOperationException("no fake child in this test");
            });

        try
        {
            await Assert.ThrowsAsync<LocalLlmServerException>(() => supervisor.EnsureStartedAsync());
            Assert.Equal(1, starts);
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public async Task Cancellation_stops_a_child_that_is_still_starting()
    {
        using var workspace = new TestWorkspace();
        var events = new List<string>();
        var child = new FakeProcess(31, events);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = new LocalLlmServer(
            workspace.Options(),
            _ => Task.FromResult(false),
            (_, _, _, _) =>
            {
                events.Add("start 31");
                started.TrySetResult(true);
                return child;
            });
        using var cancellation = new CancellationTokenSource();

        try
        {
            var run = supervisor.EnsureStartedAsync(cancellation.Token);
            await started.Task;
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => run);
            Assert.True(child.Disposed);
            Assert.Contains("dispose 31", events);
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public async Task Dispose_stops_an_owned_child()
    {
        using var workspace = new TestWorkspace();
        var events = new List<string>();
        var child = new FakeProcess(41, events);
        var health = false;
        var supervisor = new LocalLlmServer(
            workspace.Options(),
            _ => Task.FromResult(health),
            (_, _, _, _) =>
            {
                health = true;
                events.Add("start 41");
                return child;
            });

        var start = await supervisor.EnsureStartedAsync();
        Assert.True(start.Owned);

        supervisor.Dispose();

        Assert.True(child.Disposed);
        Assert.Contains("dispose 41", events);
    }

    [Fact]
    public async Task Unconfirmed_stop_aborts_external_reuse_and_restart()
    {
        using var workspace = new TestWorkspace();
        var events = new List<string>();
        var child = new FakeProcess(51, events);
        var health = false;
        var healthChecks = 0;
        var starts = 0;
        var supervisor = new LocalLlmServer(
            workspace.Options(),
            _ =>
            {
                healthChecks++;
                return Task.FromResult(health);
            },
            (_, _, _, _) =>
            {
                starts++;
                health = true;
                events.Add("start 51");
                return child;
            });

        try
        {
            var first = await supervisor.EnsureStartedAsync();
            Assert.True(first.Owned);

            child.Crash();
            child.WaitSucceeds = false;
            health = true;
            var checksBefore = healthChecks;

            var error = await Assert.ThrowsAsync<LocalLlmServerException>(
                () => supervisor.EnsureStartedAsync());
            Assert.Contains("did not confirm exit", error.Message);
            Assert.Equal(1, starts);
            Assert.Equal(checksBefore, healthChecks);
            Assert.False(await supervisor.StopAsync());
        }
        finally
        {
            supervisor.Dispose();
        }
    }

    [Fact]
    public void Kill_on_close_job_terminates_an_assigned_child()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var job = ChildProcessJob.Create();
        using var child = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c ping -n 60 127.0.0.1",
            UseShellExecute = false,
            CreateNoWindow = true,
        });

        Assert.NotNull(child);
        Assert.True(job.Assign(child!));

        job.Dispose();

        Assert.True(child!.WaitForExit(5_000));
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), $"caissa-llm-supervisor-{Guid.NewGuid():N}");

        public TestWorkspace()
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(Path.Combine(_root, "model.gguf"), "test");
            File.WriteAllText(Path.Combine(_root, "llama-server.exe"), "test");
        }

        public LocalLlmServerOptions Options(string baseUrl = "http://127.0.0.1:9") => new()
        {
            BaseUrl = baseUrl,
            ModelPath = Path.Combine(_root, "model.gguf"),
            CpuServerPath = Path.Combine(_root, "llama-server.exe"),
            Backend = "cpu",
        };

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeProcess : ILocalLlmProcess
    {
        private readonly List<string> _events;
        private bool _exited;

        public FakeProcess(int id, List<string> events)
        {
            Id = id;
            _events = events;
        }

        public int Id { get; }
        public bool HasExited => _exited;
        public int ExitCode => 1;
        public bool Disposed { get; private set; }
        public bool WaitSucceeds { get; set; } = true;

        public void Crash() => _exited = true;

        public void Kill()
        {
            _events.Add($"kill {Id}");
            _exited = true;
        }

        public bool WaitForExit(int milliseconds)
        {
            _events.Add($"wait {Id}");
            return WaitSucceeds;
        }

        public void Dispose()
        {
            Disposed = true;
            _events.Add($"dispose {Id}");
        }
    }

    /// <summary>A minimal loopback HTTP service with llama.cpp's health contract.</summary>
    private sealed class LoopbackHealthService : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serve;
        private readonly string _body;

        public string BaseUrl { get; }

        private LoopbackHealthService(TcpListener listener, string body)
        {
            _listener = listener;
            _body = body;
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            BaseUrl = $"http://127.0.0.1:{endpoint.Port}";
            _serve = ServeAsync(_stop.Token);
        }

        public static LoopbackHealthService Start(string body = "{\"status\":\"ok\"}")
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return new LoopbackHealthService(listener, body);
        }

        private async Task ServeAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                _ = RespondAsync(client, _body);
            }
        }

        private static async Task RespondAsync(TcpClient client, string body)
        {
            try
            {
                using (client)
                await using (var stream = client.GetStream())
                {
                    using var reader = new StreamReader(
                        stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
                    {
                    }

                    var response = Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                    await stream.WriteAsync(response);
                    await stream.FlushAsync();
                }
            }
            catch (Exception)
            {
                // The test only needs the health response; a closed client is irrelevant.
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            try
            {
                await _serve;
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                _stop.Dispose();
            }
        }
    }
}