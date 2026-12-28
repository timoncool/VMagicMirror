using System;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Baku.VMagicMirrorConfig
{
    // One request at a time, loopback only. No listener is created on an
    // ordinary launch. All settings and their change callbacks stay on the
    // dispatcher; cancellation removes a blocked, still queued operation.
    internal sealed class WpfAgent : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly string _authority;
        private readonly bool _inspect;
        private readonly AgentCatalog _catalog;
        private readonly Dispatcher _dispatcher;
        private static readonly JsonSerializerOptions ResponseOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        internal WpfAgent(ushort port, bool inspect, AgentCatalog catalog, Dispatcher dispatcher)
        {
            if (port == 0) throw new ArgumentOutOfRangeException(nameof(port));
            _inspect = inspect;
            _catalog = catalog;
            _dispatcher = dispatcher;
            _authority = "127.0.0.1:" + port;
            _listener.Prefixes.Add("http://" + _authority + "/");
        }

        internal static WpfAgent? TryStart()
        {
            var mode = Environment.GetEnvironmentVariable("VMM_WPF_AGENT");
            if (mode is not ("control" or "inspect")) return null;
            if (!ushort.TryParse(Environment.GetEnvironmentVariable("VMM_WPF_PORT") ?? "47801", out var port) || port == 0)
                return null;

            WpfAgent? agent = null;
            try
            {
                agent = new(port, mode == "inspect", AgentCatalog.FromLiveSettings(), Dispatcher.CurrentDispatcher);
                agent.Start();
                return agent;
            }
            catch (Exception ex)
            {
                agent?.Dispose();
                LogOutput.Instance.Write(ex);
                return null;
            }
        }

        internal void Start()
        {
            _listener.Start();
            _ = Task.Run(Listen);
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Close();
        }

        private async Task Listen()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }

                byte[] data;
                int code;
                try
                {
                    data = await Handle(context.Request);
                    code = 200;
                }
                catch (Exception ex)
                {
                    code = ex switch
                    {
                        UnauthorizedAccessException => 403,
                        OperationCanceledException => 503,
                        _ => 400
                    };
                    data = "{\"state\":\"error\",\"error\":\"request refused\"}"u8.ToArray();
                }

                try
                {
                    using var response = context.Response;
                    response.StatusCode = code;
                    response.ContentType = "application/json; charset=utf-8";
                    response.Headers["Cache-Control"] = "no-store";
                    response.KeepAlive = false;
                    response.ContentLength64 = data.Length;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    timeout.CancelAfter(1500);
                    await response.OutputStream.WriteAsync(data, timeout.Token);
                }
                catch (Exception) { /* disconnected client or listener shutdown */ }
            }
        }

        private async Task<byte[]> Handle(HttpListenerRequest request)
        {
            var path = request.RawUrl;
            if (!IPAddress.Loopback.Equals(request.RemoteEndPoint?.Address) ||
                request.Headers["Host"] != _authority || request.Headers["Origin"] != null ||
                request.Headers["Sec-Fetch-Site"] != null || request.Headers["X-VMM-Agent"] != "1")
                throw new UnauthorizedAccessException();

            var input = default(JsonElement);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            if (request.HttpMethod == "POST" && (path == "/get" || (!_inspect && path is "/set" or "/invoke")))
            {
                if (request.ContentLength64 is <= 0 or > 65536 ||
                    !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                timeout.CancelAfter(1500);
                byte[] body = new byte[request.ContentLength64];
                await request.InputStream.ReadExactlyAsync(body, timeout.Token).AsTask().WaitAsync(timeout.Token);
                using var document = JsonDocument.Parse(body, AgentCatalog.JsonOptions);
                input = document.RootElement.Clone();
            }
            else if (request.HttpMethod != "GET" || request.HasEntityBody || path is not ("/catalog" or "/snapshot"))
                throw new UnauthorizedAccessException();

            timeout.CancelAfter(2000);
            var result = await _dispatcher.InvokeAsync(
                () => _catalog.ExecuteAsync(path, input, _inspect, timeout.Token),
                DispatcherPriority.Normal, timeout.Token).Task.Unwrap().WaitAsync(timeout.Token);
            return JsonSerializer.SerializeToUtf8Bytes(result, ResponseOptions);
        }
    }
}
