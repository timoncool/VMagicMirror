using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Baku.VMagicMirror
{
    // Single-flight local transport. Only Pump accesses the scene; closing or
    // timing out removes pending work instead of replaying it on a later frame.
    internal sealed class AvatarListener : IDisposable
    {
        private const int MaxBody = 65536;
        private readonly HttpListener _listener = new();
        private readonly bool _inspect;
        private readonly string _authority;
        private readonly object _gate = new();
        private Pending _pending;
        private bool _closed;

        private sealed class Pending
        {
            public string Path, Body;
            public readonly TaskCompletionSource<string> Done =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public AvatarListener(ushort port, bool inspect)
        {
            if (port == 0) throw new ArgumentException();
            _inspect = inspect;
            _authority = "127.0.0.1:" + port;
            _listener.Prefixes.Add("http://" + _authority + "/");
        }

        public void Start()
        {
            _listener.Start();
            _ = Task.Run(Listen);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _closed = true;
                _pending?.Done.TrySetResult(null);
                _pending = null;
            }
            _listener.Close();
        }

        public void Pump(IAvatarScene scene)
        {
            Pending request;
            lock (_gate)
            {
                request = _pending;
                _pending = null;
            }
            if (request == null) return;
            try
            {
                var result = AvatarProtocol.Execute(scene, request.Path, request.Body, _inspect);
                request.Done.TrySetResult(JsonConvert.SerializeObject(result));
            }
            catch (Exception)
            {
                // Don't return stack traces or echo arbitrary input.
                request.Done.TrySetResult(null);
            }
        }

        private async Task Listen()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch (ObjectDisposedException) { return; }
                catch (HttpListenerException) { return; }
                try
                {
                    await Handle(ctx);
                }
                catch (Exception)
                {
                    // Invalid UTF-8, a client disconnect or listener shutdown.
                    try { ctx.Response.Abort(); } catch (Exception) { }
                }
            }
        }

        private async Task Handle(HttpListenerContext ctx)
        {
            var request = ctx.Request;
            var response = ctx.Response;
            var path = request.RawUrl;
            if (!IPAddress.Loopback.Equals(request.RemoteEndPoint?.Address) ||
                request.Headers["Host"] != _authority || request.Headers["Origin"] != null ||
                request.Headers["Sec-Fetch-Site"] != null || request.Headers["X-VMM-Agent"] != "1")
            {
                Respond(response, 403);
                return;
            }

            string body = null;
            if (request.HttpMethod == "POST" && (path == "/get" ||
                (!_inspect && path is ("/command" or "/set" or "/invoke"))))
            {
                if (request.ContentLength64 <= 0 || request.ContentLength64 > MaxBody ||
                    !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json",
                        StringComparison.OrdinalIgnoreCase))
                {
                    Respond(response, 400);
                    return;
                }
                var read = ReadBody(request.InputStream, (int)request.ContentLength64);
                if (await Task.WhenAny(read, Task.Delay(1500)) != read)
                {
                    Respond(response, 408);
                    return;
                }
                body = await read;
            }
            else if (request.HttpMethod != "GET" || request.HasEntityBody ||
                path is not ("/status" or "/ikinfo" or "/expressions" or "/motions" or "/catalog" or "/snapshot"))
            {
                Respond(response, 403);
                return;
            }

            var job = new Pending { Path = path, Body = body };
            lock (_gate)
            {
                if (_closed) return;
                _pending = job;
            }
            if (await Task.WhenAny(job.Done.Task, Task.Delay(2000)) != job.Done.Task)
            {
                lock (_gate)
                {
                    if (_pending == job) _pending = null;
                }
                Respond(response, 503);
                return;
            }
            var result = await job.Done.Task;
            Respond(response, result == null ? 400 : 200, result);
        }

        private static async Task<string> ReadBody(Stream stream, int size)
        {
            var bytes = new byte[size];
            var offset = 0;
            while (offset < size)
            {
                var read = await stream.ReadAsync(bytes, offset, size - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
            return new UTF8Encoding(false, true).GetString(bytes);
        }

        private static void Respond(HttpListenerResponse response, int code, string result = null)
        {
            var bytes = Encoding.UTF8.GetBytes(result ?? "{\"state\":\"error\",\"error\":\"request refused\"}");
            response.StatusCode = code;
            response.ContentType = "application/json; charset=utf-8";
            response.KeepAlive = false;
            response.ContentLength64 = bytes.Length;
            response.Close(bytes, false);
        }
    }
}
