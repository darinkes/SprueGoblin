using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.Resources;

namespace SprueGoblin.Enrichment.BuiltIn;

/// <summary>The files llama.cpp's server needs: the program, the model and the model's eyes.</summary>
/// <param name="Projector">The vision part ("mmproj"); without it the model can't see the pictures.</param>
/// <param name="Draft">
/// The model's own draft heads (MTP), which guess the next tokens; they doubled the answer speed. Null to go without,
/// on cards whose memory they don't fit.
/// </param>
public sealed record LlamaServerFiles(string Server, string Model, string Projector, string? Draft = null);

/// <summary>A started server program, behind an interface so tests need no real one.</summary>
public interface IServerProcess : IDisposable
{
    bool HasExited { get; }

    /// <summary>The last lines the server wrote, to tell the user why it ended.</summary>
    string RecentOutput { get; }

    void Kill();
}

/// <summary>
/// Runs llama.cpp's server for the built-in AI: started when the first kit is described, reachable only from this
/// computer, and stopped again after a while without work, so the graphics card is free for games.
/// </summary>
public sealed class LlamaServerHost : IAsyncDisposable
{
    /// <summary>Tokens of prompt and answer together, as for Ollama; see OpenAiCompatibleOptions.</summary>
    public const int ContextLength = OpenAiCompatibleOptions.DefaultContextLength;

    // The first start ever compiles CUDA kernels for the card: 137 s on an RTX 2080 Ti, later ones 5 s. A slower
    // disk or card needs longer.
    private static readonly TimeSpan s_startTimeout = TimeSpan.FromMinutes(10);

    private readonly LlamaServerFiles _files;
    private readonly HttpClient _http;
    private readonly Func<ProcessStartInfo, IServerProcess> _start;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _idleTimeout;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IAppLog _log;
    private IServerProcess? _process;
    private Uri? _endpoint;
    private ITimer? _idleTimer;

    /// <param name="start">Starts the program; <see cref="StartProcess"/> outside of tests.</param>
    /// <param name="idleTimeout">How long the server may sit without work before it is stopped; 5 minutes by default.</param>
    /// <param name="log">Gets each start; a detailed log also the command and what the server said while loading.</param>
    public LlamaServerHost(
        LlamaServerFiles files,
        HttpClient http,
        Func<ProcessStartInfo, IServerProcess>? start = null,
        TimeSpan? pollInterval = null,
        TimeSpan? idleTimeout = null,
        IAppLog? log = null)
    {
        _files = files;
        _http = http;
        _start = start ?? StartProcess;
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);
        _idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(5);
        _log = log ?? NullAppLog.Instance;
    }

    public bool IsRunning => _process is { HasExited: false };

    /// <summary>
    /// New at every start. The server listens on 127.0.0.1, but any web page in the user's browser can reach that,
    /// and llama.cpp's server allows every origin; without the key a page gets no answer.
    /// </summary>
    public string? ApiKey { get; private set; }

    /// <summary>
    /// The whole model on the graphics card, one request at a time with the full context, and no web page: the
    /// server is SprueGoblin's own.
    /// </summary>
    public static ProcessStartInfo StartInfo(LlamaServerFiles files, int port, string apiKey)
    {
        var start = new ProcessStartInfo(files.Server)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(files.Server) ?? "",
        };
        string[] arguments =
        [
            "-m", files.Model,
            "--mmproj", files.Projector,
            "--host", "127.0.0.1",
            "--port", port.ToString(CultureInfo.InvariantCulture),
            "-c", ContextLength.ToString(CultureInfo.InvariantCulture),
            "-ngl", "99",
            "-np", "1",
            "--jinja",
            "--no-webui",
            "--reasoning", "off",
            "--api-key", apiKey,
            "--cors-origins", "localhost",
        ];
        if (files.Draft is { } draft)
        {
            // As Ollama runs gemma 4: up to three tokens guessed ahead, 92 % of them right on the sample.
            arguments = [.. arguments, "--spec-type", "draft-mtp", "--spec-draft-n-max", "3", "--spec-draft-backend-sampling", "--spec-draft-model", draft];
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    /// <summary>Starts the server unless it runs, and waits until the model is loaded; gives its OpenAI address.</summary>
    /// <exception cref="EnrichmentException">The server ended or did not get ready in time.</exception>
    public async Task<Uri> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
            if (_process is { HasExited: false } && _endpoint is not null)
            {
                return _endpoint;
            }

            StopProcess();
            int port = FreePort();
            ApiKey = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            ProcessStartInfo startInfo = StartInfo(_files, port, ApiKey);
            if (_log.IsDetailed)
            {
                // The key is new at every start and of no use in a report.
                IEnumerable<string> shown = startInfo.ArgumentList.Select(argument => argument == ApiKey ? "(key)" : argument);
                _log.Debug("AI", $"Built-in AI: starting {startInfo.FileName} {string.Join(' ', shown)}");
            }

            var starting = Stopwatch.StartNew();
            _process = _start(startInfo);
            var root = new Uri($"http://127.0.0.1:{port}/");
            await WaitUntilReadyAsync(_process, root, cancellationToken);
            _endpoint = new Uri(root, "v1/");
            string seconds = starting.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            _log.Info("AI", $"Built-in AI: server ready after {seconds} s{(_files.Draft is null ? ", without draft heads" : "")}");
            if (_log.IsDetailed)
            {
                _log.Debug("AI", $"Built-in AI: the server's last lines while loading:\n{_process.RecentOutput}");
            }

            return _endpoint;
        }
        catch (Exception e) when (e is not EnrichmentException and not OperationCanceledException)
        {
            StopProcess();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A kit was described: the idle time starts again.</summary>
    public void Used()
    {
        _idleTimer?.Dispose();
        _idleTimer = TimeProvider.System.CreateTimer(_ => StopIfIdle(), null, _idleTimeout, Timeout.InfiniteTimeSpan);
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _idleTimer?.Dispose();
            StopProcess();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    /// <summary>The real program, its output kept for when it ends early.</summary>
    public static IServerProcess StartProcess(ProcessStartInfo start)
    {
        return new ServerProcess(Process.Start(start) ?? throw new EnrichmentException(EnrichmentStrings.ServerNotStarted));
    }

    private async Task WaitUntilReadyAsync(IServerProcess process, Uri root, CancellationToken cancellationToken)
    {
        // llama-server answers /health with 503 while it loads the model, and with 200 once it can answer.
        var waited = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                string output = process.RecentOutput;
                StopProcess();
                throw new EnrichmentException(string.Format(CultureInfo.CurrentCulture, EnrichmentStrings.ServerEnded, output));
            }

            if (await IsHealthyAsync(root, cancellationToken))
            {
                return;
            }

            if (waited.Elapsed > s_startTimeout)
            {
                StopProcess();
                throw new EnrichmentException(string.Format(CultureInfo.CurrentCulture, EnrichmentStrings.ServerNotReady, s_startTimeout.TotalMinutes));
            }

            await Task.Delay(_pollInterval, cancellationToken);
        }
    }

    private async Task<bool> IsHealthyAsync(Uri root, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root, "health"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);
            using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException)
        {
            // Not listening yet.
            return false;
        }
    }

    private void StopIfIdle()
    {
        if (_gate.Wait(0))
        {
            try
            {
                StopProcess();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private void StopProcess()
    {
        if (_process is { } process)
        {
            if (!process.HasExited)
            {
                process.Kill();
            }

            process.Dispose();
        }

        _process = null;
        _endpoint = null;
    }

    /// <summary>A port nothing listens on, from the system; the server takes it a moment later.</summary>
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>A real process; the last lines it wrote are kept for an error message.</summary>
    private sealed class ServerProcess : IServerProcess
    {
        private const int KeptLines = 20;

        private readonly Process _process;
        private readonly Queue<string> _lines = new();

        public ServerProcess(Process process)
        {
            _process = process;
            _process.OutputDataReceived += (_, e) => Keep(e.Data);
            _process.ErrorDataReceived += (_, e) => Keep(e.Data);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public bool HasExited => _process.HasExited;

        public string RecentOutput
        {
            get
            {
                lock (_lines)
                {
                    return string.Join('\n', _lines);
                }
            }
        }

        public void Kill()
        {
            try
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
            catch (InvalidOperationException)
            {
                // It ended on its own meanwhile.
            }
        }

        public void Dispose()
        {
            _process.Dispose();
        }

        private void Keep(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            lock (_lines)
            {
                _lines.Enqueue(line);
                while (_lines.Count > KeptLines)
                {
                    _lines.Dequeue();
                }
            }
        }
    }
}
