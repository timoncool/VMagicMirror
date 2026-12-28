using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Baku.VMagicMirror;
using Baku.VMagicMirror.InterProcess;
using Baku.VMagicMirror.IpcMessage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// The transport, protocol, expression layer and IPC codecs are production sources.
// Only the scene sink is synthetic. No VMM instance or project assets are needed.
internal sealed class Scene : IAvatarScene
{
    public readonly IpcMessageDispatcher Bus = new();
    public AgentRegistry Controls { get; }
    private float _fov = 40;
    private string _camera = """{"values":[0,1,2,0,0,0]}""";
    public Scene(bool full = true)
    {
        foreach (var c in Enum.GetValues<VmmCommands>())
        {
            if (c is VmmCommands.Unknown or VmmCommands.LastCommandId) continue;
            if (c <= VmmCommands.GetAvailableCustomMotionClipNames)
                Bus.AssignQueryHandler(c, q => q.Result = c switch
                {
                    VmmCommands.CurrentCameraPosition => _camera,
                    VmmCommands.GetQualitySettingsInfo => """{"ImageQualityNames":["High"],"CurrentQualityIndex":0}""",
                    VmmCommands.ApplyDefaultImageQuality => "High",
                    VmmCommands.GetAvailableCustomMotionClipNames => "Test.vrma",
                    VmmCommands.CurrentMicrophoneDeviceName => "fixture",
                    _ => """{"Names":["fixture"]}"""
                });
            else Bus.AssignCommandHandler(c, Dispatch);
        }
        Controls = Bus.AttachAgent(full, () => new[] { "fixture" }, () => _fov);
    }
    public bool Loaded { get; set; } = true;
    public IReadOnlyDictionary<string, float> Expressions { get; } =
        new Dictionary<string, float> { ["Happy"] = 0.2f, ["Joy;=|Тест"] = 0f };
    public AgentFace Face { get; } = new();
    public object Skeleton() => new { leftTarget = new { pos = new[] { 0, 1, 0 } } };
    public string[] Motions(bool builtIn) => builtIn ? new[] { "Wave" } : new[] { "Test.vrma" };
    public string Clip;
    public AgentPose LastPose;
    public (float? X, float? Y) Look;
    public ReceivedCommand LastCommand;
    public int Commands;

    public void Play(string name, bool builtIn) => Clip = name;
    public void Dispatch(ReceivedCommand command)
    {
        if (command.Command == VmmCommands.CameraFov) _fov = command.ToInt();
        if (command.Command is VmmCommands.SetCustomCameraPosition or VmmCommands.QuickLoadViewPoint)
            _camera = command.GetStringValue();
        LastCommand = command;
        Commands++;
    }
    public void Pose(AgentPose pose) => LastPose = pose;
    public void Gaze(float? x, float? y) => Look = (x, y);
    public void Release()
    {
        Face.Clear();
        Clip = null;
        LastPose = null;
        Look = default;
    }
}

internal static class Program
{
    private static Scene Scene;
    private static int _checks;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Failed: " + label);
        _checks++;
    }

    private static async Task<T> Pump<T>(AvatarListener server, Task<T> task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (clock.Elapsed.TotalSeconds > 10) throw new TimeoutException();
            server.Pump(Scene);
            await Task.Delay(1);
        }
        return await task;
    }

    private static async Task Transport(AvatarListener server, int port, bool inspect)
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/")
        };
        async Task<int> Send(string path, object data = null, bool marker = true, bool origin = false,
            string contentType = "application/json", bool pump = true)
        {
            using var request = new HttpRequestMessage(data == null ? HttpMethod.Get : HttpMethod.Post, path);
            if (marker) request.Headers.Add("X-VMM-Agent", "1");
            if (origin) request.Headers.Add("Origin", "https://example.invalid");
            if (data != null) request.Content = new StringContent(data as string ?? JsonConvert.SerializeObject(data),
                Encoding.UTF8, contentType);
            var task = http.SendAsync(request);
            using var response = pump ? await Pump(server, task) : await task;
            return (int)response.StatusCode;
        }

        var body = new { command = "EnableWaitMotion", type = "bool", boolValue = true };
        Check(await Send("status") == 200, "status");
        Check(await Send("status", marker: false) == 403, "required custom header");
        Check(await Send("command", body, origin: true) == 403, "origin rejected");
        Check(await Send("command", body, contentType: "text/plain") >= 400, "plain text rejected");
        Check(await Send("command") == 403, "GET does not mutate");
        Check(await Send("status", body) == 403, "POST cannot reach GET routes");
        Check(await Send("snapshot", body) == 403 && await Send("record", body) == 403, "no file endpoints");
        var before = Scene.Commands;
        if (inspect)
        {
            Check(await Send("command", body) == 403 && Scene.Commands == before, "server inspect");
            Check(await Send("set", new { id = "CameraFov", value = 44 }) == 403, "no inspect set");
            Check(await Send("invoke", new { id = "ResetCameraPosition", arguments = new { } }) == 403, "no inspect invoke");
            return;
        }

        Check(await Send("command", new string('x', 65537)) >= 400, "size limit");
        foreach (var command in new[] { "EnableFaceTracking", "EnableLipSync", "EnableWebCamApplyLipSync",
            "EnableVMCP", "OpenVrm", "EnableGamepad", "TakeScreenshot", "BridgeInputLock", "BuddyEnable", "1" })
            Check(await Send("command", new { command, type = "bool", boolValue = true }) == 400, command);
        Check(await Send("command", new { command = "CameraFov", type = "int", intValue = 180 }) == 400, "FOV range");
        Check(await Send("command", new { command = "CameraFov", type = "int", intValue = "1" }) == 400, "no coercion");
        Check(await Send("command", new { command = "LightColor", type = "rgb", rgb = new[] { 0, 1, 256 } }) == 400, "RGB range");
        Check(await Send("command", """{"type":"bool","command":"EnableWaitMotion","boolValue":true,"boolValue":false}""") == 400, "duplicate key");
        Check(await Send("command", """{"type":"bool","command":"EnableWaitMotion","boolValue":true,"raw":1}""") == 400, "unknown key");
        object Command(string command, string stringValue) => new { command, type = "string", stringValue };
        Check(await Send("command", Command("BridgeLook", "NaN,0.5")) == 400, "finite gaze");
        Check(await Send("command", Command("BridgeGesture", """{"left":{"pos":[0],"rot":[0,0,0],"weight":1},"fade":0,"releaseFingers":false}""")) == 400, "invalid vector");
        Check(await Send("command", Command("BridgeFace", """{"keys":[{"name":"NotThere","value":1}],"fade":0,"replace":true}""")) == 400, "unknown expression");
        Check(await Send("command", Command("PlayWordToMotionItem", """{"MotionType":2,"CustomMotionClipName":"../Test.vrma","Word":"agent","BuiltInAnimationClipName":"","PreferLipSync":true,"UseBlendShape":false,"BlendShapeValues":{}}""")) == 400, "path");
        Check(await Send("command", body, pump: false) == 503, "main-thread timeout");
        server.Pump(Scene);
        Check(Scene.Commands == before, "no stale requests");
        Scene.Loaded = false;
        Check(await Send("status") == 200 && await Send("command", body) == 400, "unloaded");
        Scene.Loaded = true;
    }

    private static async Task RegistryChecks(JToken catalog, Func<string, object, bool, Task<JToken>> call)
    {
        var point = new { x = 1, y = 1, z = 1 };
        var pose = new { values = new[] { 0, 1, 2, 0, 180, 0 } };
        var accessory = new
        {
            FileId = "hat.png", Name = "hat", IsVisible = true, AttachTarget = 0,
            Position = point, Rotation = point, Scale = point, UseBillboardMode = false,
            FramePerSecond = 30, ResolutionLimit = 0, UseAsBlinkEffect = false
        };
        object Sample(VmmCommands command, JToken item)
        {
            switch ((string)item["type"])
            {
                case "boolean": return true;
                case "integer": return (int)item["min"];
                case "array":
                    return command switch
                    {
                        VmmCommands.Chromakey => new[] { 255, 0, 255, 0 },
                        VmmCommands.MoveWindow => new[] { 10, 20 },
                        _ => new[] { 20, 22, 200 }
                    };
            }
            if (item["choices"] is JArray choices)
            {
                if ((bool)item["write"]) return choices.First;
                if (command == VmmCommands.OpenEmbeddedAvatar) return new { id = "fixture" };
                return new { token = "fixture" };
            }
            return command switch
            {
                VmmCommands.SetCameraDeviceName or VmmCommands.SetMicrophoneDeviceName => "fixture",
                VmmCommands.SetImageQuality => "High",
                VmmCommands.FaceNeutralClip or VmmCommands.FaceOffsetClip => "Happy",
                VmmCommands.SetCustomCameraPosition or VmmCommands.QuickLoadViewPoint => pose,
                VmmCommands.SetDeviceLayout => new { gamepadModelScale = 1,
                    keyboard = new { pos = point, rot = point, scale = point } },
                VmmCommands.SetHandDownModeCustomPose => new { IsValid = true, LeftPosition = point, LeftRotation = point },
                VmmCommands.SetTrackingLostFaceSwitchSetting => new { clipName = "Happy", accessoryName = "" },
                VmmCommands.ExTrackerSetFaceSwitchSetting => new { items = new[] {
                    new { clipName = "Happy", accessoryName = "", keepLipSync = false, threshold = 50, source = "browUp" } } },
                VmmCommands.PlayWordToMotionItem or VmmCommands.SendWordToMotionPreviewInfo =>
                    new { clip = "Wave", builtIn = true },
                VmmCommands.ReloadMotionRequests => new { items = new[] { new { word = "hi", clip = "Wave", builtIn = true } } },
                VmmCommands.LoadMidiNoteToMotionMap => new { Items = new[] { new { ItemIndex = 0, NoteNumber = 14 } } },
                VmmCommands.SetAccessoryLayout => new { Items = new[] { accessory } },
                VmmCommands.SetSingleAccessoryLayout => accessory,
                VmmCommands.RequestResetAccessoryLayout => new { FileIds = new[] { "hat.png" } },
                _ => new { }
            };
        }
        var count = 0;
        var writes = 0;
        var invokes = 0;
        var reads = 0;
        foreach (var item in catalog["items"])
        {
            var id = (string)item["id"];
            var command = Enum.Parse<VmmCommands>(id["unity.".Length..]);
            if ((bool)item["read"])
            {
                var result = await call("vmm_get", new { id }, false);
                Check((string)result["id"] == id && result["value"] != null, "get: " + id);
                reads++;
            }
            var action = (bool)item["invoke"];
            if (!action && !(bool)item["write"])
            {
                if ((bool)item["read"]) count++;
                else Check((string)item["type"] is "internal" or "unavailable", "reason: " + id);
                continue;
            }

            var sample = Sample(command, item);
            var before = Scene.Commands;
            var reply = action
                ? await call("vmm_invoke", new { id, arguments = sample }, false)
                : await call("vmm_set", new { id, value = sample }, false);
            if (action) invokes++;
            else writes++;
            count++;
            if (command == VmmCommands.ApplyDefaultImageQuality)
                Check((bool)reply["verified"], "default quality rechecked");
            else
                Check(Scene.Commands == before + 1 && Scene.LastCommand.Command == command, "dispatched: " + id);
            if ((bool)item["write"] && (bool)item["read"])
            {
                Check((bool)reply["readbackMatches"], "readback: " + id);
                Check((bool)reply["verified"] == ((string)reply["verification"] == "live"), "evidence: " + id);
            }
        }
        Check(count == 209, "supported registry entries");
        Console.WriteLine($"Registry: {count}/{catalog["total"]} exercised, {reads} reads, {writes} writes, {invokes} actions");
        Scene.Bus.ReceiveCommand(new ReceivedCommand(MessageSerializer.Bool((ushort)VmmCommands.EnableWaitMotion, false)));
        Scene.Bus.Tick();
        var snapshot = await call("vmm_snapshot", new { backend = "unity", contains = "EnableWaitMotion" }, false);
        Check((bool)snapshot["values"]["unity.EnableWaitMotion"] == false, "external setting observed");
        Check((string)snapshot["sources"]["unity.EnableWaitMotion"] == "last-handled" &&
            snapshot["sources"].Count() == 1 && snapshot["values"].Count() == 1, "matching filtered snapshot keys");
        var baseline = Scene.Commands;
        foreach (var bad in new object[] { new { path = "C:/other.vrm" }, new { token = "missing" },
                     new { token = "fixture", raw = true } })
            await call("vmm_invoke", new { id = "unity.OpenVrm", arguments = bad }, true);
        await call("vmm_set", new { id = "unity.CameraFov", value = "48" }, true);
        await call("vmm_set", new { id = "unity.CameraFov", value = 180 }, true);
        await call("vmm_set", new { id = "unity.SetCustomCameraPosition", value = new { values = new[] { 1, 2 } } }, true);
        await call("vmm_invoke", new { id = "unity.MouseButton" }, true);
        await call("vmm_get", new { id = "unity.1234" }, true);
        Check(Scene.Commands == baseline, "invalid registry requests never dispatched");
    }

    private static async Task Stdio(AvatarListener server, int port, string executable, bool inspect)
    {
        var info = new ProcessStartInfo(Path.GetFullPath(executable))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        if (inspect) info.ArgumentList.Add("--inspect");
        info.Environment["VMM_BRIDGE_PORT"] = port.ToString();
        using var process = Process.Start(info);
        var id = 0;
        async Task<JObject> Request(string method, object parameters)
        {
            var json = JsonConvert.SerializeObject(new { jsonrpc = "2.0", method, id = ++id, @params = parameters });
            await process.StandardInput.WriteLineAsync(json);
            var line = await Pump(server, process.StandardOutput.ReadLineAsync());
            var response = JObject.Parse(line ?? throw new Exception("MCP closed unexpectedly"));
            Check((int)response["id"] == id, method);
            return response;
        }

        async Task<JToken> Call(string name, object arguments = null, bool refuse = false)
        {
            var response = await Request("tools/call", new { name, arguments = arguments ?? new { } });
            var failed = response["error"] != null || (bool?)response["result"]?["isError"] == true;
            Check(failed == refuse, name + " " + JsonConvert.SerializeObject(arguments));
            return failed ? null : JToken.Parse((string)response["result"]["content"][0]["text"]);
        }

        try
        {
            var hello = await Request("initialize", new { protocolVersion = "2025-11-25",
                capabilities = new { }, clientInfo = new { name = "headless-check", version = "1" } });
            Check(hello["result"]?["serverInfo"]?["name"]?.ToString() == "vmm-mcp", "identity");
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var tools = (JArray)(await Request("tools/list", new { }))["result"]["tools"];
            Check(tools.Count == (inspect ? 7 : 19), "profile tools");
            var status = await Call("avatar_status");
            Check((bool)status["readOnly"] == inspect && (string)status["state"] == "ready", "profile status");
            Check((await Call("avatar_skeleton"))["leftTarget"] != null, "hand IK");
            Check((await Call("avatar_expressions"))["Joy;=|Тест"] != null, "custom expression round trip");
            Check((string)(await Call("avatar_motions"))["builtIn"][0] == "Wave", "catalog");
            var catalog = await Call("vmm_catalog", new { backend = "unity" });
            var expected = Enum.GetNames<VmmCommands>().Except(new[] { "Unknown", "LastCommandId" })
                .Select(n => "unity." + n);
            Check(expected.Order().SequenceEqual(catalog["items"].Select(v => (string)v["id"]).Order()), "all commands described once");
            var cameraId = "unity.CameraFov";
            var fov = await Call("vmm_get", new { id = cameraId });
            Check((int)fov["value"] == 40 && (bool)fov["verified"], "live FOV");
            if (inspect)
            {
                var before = Scene.Commands;
                await Call("vmm_set", new { id = cameraId, value = 53 }, true);
                await Call("avatar_toggle", new { key = "EnableWaitMotion", enabled = true }, true);
                Check(Scene.Commands == before, "inspect rejects writes");
                return;
            }

            await RegistryChecks(catalog, Call);
            await Call("avatar_face", new { keys = new { Happy = 1 }, fade = 1f, override_mode = true });
            Scene.Face.Tick(0.5f);
            Check(Math.Abs(Scene.Face.Delta("Happy", 0.2f) - 0.4f) < 1e-5, "face fade");
            await Call("avatar_face", new { keys = new { Happy = 0 }, fade = 0, override_mode = true });
            Scene.Face.Tick(0);
            Check(Scene.Face.Delta("Happy", 0.2f) == -0.2f, "override at zero");
            await Call("avatar_face", new { keys = new { }, fade = 0 });
            Scene.Face.Tick(0);
            Check(Scene.Face.Delta("Happy", 0.2f) == 0, "face release");
            await Call("avatar_look", new { mode = "point", x = 0.25f, y = 0.75f });
            Check(Scene.Look == (0.25f, 0.75f), "look");
            var hand = new { pos = new[] { 0, 1, 0 }, rot = new[] { 0, 0, 15 }, weight = 1 };
            var body = new { offset = new[] { 0, 0, 0 }, pitch = 10, yaw = 2, roll = -5 };
            await Call("avatar_pose", new { left = hand, right = hand, body, fingers = new[] { new { finger = 9, angle = 10 } } });
            Check(Scene.LastPose.Left.Weight == 1 && Scene.LastPose.Right.Rotation[2] == 15 &&
                Scene.LastPose.Angles[2] == -5 && Scene.LastPose.Fingers[9] == 10, "pose");
            await Call("avatar_motion", new { clip = "missing.vrma" }, true);
            await Call("avatar_motion", new { clip = "../Test.vrma" }, true);
            await Call("avatar_motion", new { clip = "Test.vrma" });
            Check(Scene.Clip == "Test.vrma", "VRMA");
            await Call("avatar_motion", new { clip = "Wave", built_in = true });
            Check(Scene.Clip == "Wave", "built-in");
            await Call("avatar_camera", new { position = new[] { 0, 1, 2 }, rotation = new[] { 0, 180, 0 } });
            Check(Scene.LastCommand.Command == VmmCommands.SetCustomCameraPosition &&
                (int)JObject.Parse(Scene.LastCommand.GetStringValue())["values"][4] == 180, "camera payload");
            await Call("avatar_reset_camera");
            Check(Scene.LastCommand.Command == VmmCommands.ResetCameraPosition, "reset camera");
            foreach (var item in status["flags"])
            {
                var key = (string)item;
                await Call("avatar_toggle", new { key, enabled = true });
                Check(Scene.LastCommand.Command.ToString() == key && Scene.LastCommand.ToBoolean(), key);
            }
            foreach (var level in status["levels"])
            {
                var key = (string)level[0];
                foreach (var value in new[] { (int)level[1], (int)level[2] })
                {
                    await Call("avatar_level", new { key, value });
                    Check(Scene.LastCommand.Command.ToString() == key && Scene.LastCommand.ToInt() == value, key);
                }
            }
            foreach (var item in status["colors"])
            {
                var key = (string)item;
                var rgb = new[] { 64, 128, 255 };
                await Call("avatar_color", new { key, rgb });
                Check(Scene.LastCommand.Command.ToString() == key && Scene.LastCommand.ToIntArray().SequenceEqual(rgb), key);
            }

            await Call("avatar_release");
            Check(Scene.Clip == null && Scene.LastPose == null && Scene.Look == default, "release");
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000)) process.Kill();
        }
    }

    public static async Task Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Supply the path to a built vmm-mcp binary.");
        // Configure only the test process. Every receiver is a synthetic sink.
        var targets = new JObject();
        foreach (var name in new[]
        {
            "OpenVrm", "OpenVrmPreview", "SetBackgroundImagePath", "RequestLoadVRoidWithId", "BuddyEnable",
            "BuddyDisable", "BuddyRefreshData", "BuddySetProperty", "BuddyInvokeAction", "SetVMCPSources",
            "SetVMCPSendSettings", "ExTrackerSetCalibrateData", "SetCalibrateFaceDataHighPower",
            "SetKeyboardGameInputKeyAssign", "SetGamepadGameInputKeyAssign"
        })
            targets[name] = new JObject { ["fixture"] = name switch
            {
                "OpenVrm" or "OpenVrmPreview" => "C:/fixture.vrm",
                "SetBackgroundImagePath" => "C:/fixture.png",
                "RequestLoadVRoidWithId" => "fixture",
                "BuddyEnable" or "BuddyDisable" => "C:/fixture/Buddy",
                _ => new JObject()
            }};
        Environment.SetEnvironmentVariable("VMM_AGENT_BINDINGS", targets.ToString(Formatting.None));
        var limited = new Scene(false);
        var controls = JObject.FromObject(limited.Controls.Execute(limited, "/catalog", "", false));
        foreach (var key in new[] { "OpenVrm", "EnableFaceTracking", "EnableVMCP", "EnableLipSync", "CameraDeviceNames" })
        {
            var row = controls["items"].Single(v => (string)v["id"] == key);
            Check(!(bool)row["read"] && !(bool)row["invoke"] && !(bool)row["write"], "restricted: " + key);
        }
        foreach (var inspect in new[] { false, true })
        {
            Scene = new Scene(!inspect);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = (ushort)((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            using var server = new AvatarListener(port, inspect);
            server.Start();
            await Transport(server, port, inspect);
            await Stdio(server, port, args[0], inspect);
        }
        Console.WriteLine($"PASS: {_checks} checks; Rust MCP stdio -> loopback -> VMM controller / IPC, synthetic scene.");
    }
}
