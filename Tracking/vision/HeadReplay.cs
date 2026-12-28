using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Globalization;
using System.Runtime.CompilerServices;
using Baku.VMagicMirror.MediaPipeTracker;
using Mediapipe.Tasks.Components.Containers;
using Mediapipe.Tasks.Vision.FaceLandmarker;
using UnityEngine;

static class HeadReplay
{
    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run(args[1]);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string file)
    {
        Environment.SetEnvironmentVariable("VMM_HOLISTIC_HEAD_RECOVERY", null);
        Check(!HolisticHeadRecovery.Enabled, "must default to off");
        Environment.SetEnvironmentVariable("VMM_HOLISTIC_HEAD_RECOVERY", "1");
        Check(HolisticHeadRecovery.Enabled, "opt-in flag");
        using var data = new BinaryReader(File.OpenRead(file));
        var elapsed = new List<double>();
        var estimates = new List<double>();
        var sample = default(NormalizedLandmarks);
        for (var sequence = 0; sequence < 4; sequence++)
        {
            int primary = 0, recovered = 0, lost = 0, resets = 0;
            var rollResidual = new List<double>();
            Matrix4x4? output = null;
            var tracker = new HolisticHeadRecovery(
                f => { primary++; output = f.facialTransformationMatrixes[0]; },
                () => resets++,
                m => { if (m.HasValue) recovered++; else lost++; output = m; });
            for (var i = 0; i < 60; i++)
            {
                Check(data.ReadInt32() == sequence && data.ReadInt32() == i, "frame order");
                int w = data.ReadInt32(), h = data.ReadInt32();
                var roll = data.ReadSingle();
                var detected = data.ReadBoolean();
                var count = data.ReadInt32();
                Check(count == 0 || count == 478, "holistic face count");
                var face = FaceLandmarkerResult.Alloc(1, false, true);
                if (detected)
                {
                    var matrix = new Matrix4x4();
                    for (int row = 0; row < 4; row++)
                        for (int col = 0; col < 4; col++)
                            matrix[row, col] = data.ReadSingle();
                    face.faceLandmarks.Add(default);
                    face.facialTransformationMatrixes.Add(matrix);
                }
                var whole = NormalizedLandmarks.Alloc(count);
                for (int k = 0; k < count; k++)
                {
                    var p = new Mediapipe.NormalizedLandmark
                    {
                        X = data.ReadSingle(), Y = data.ReadSingle(), Z = data.ReadSingle()
                    };
                    whole.landmarks.Add(NormalizedLandmark.CreateFrom(p));
                }
                if (count == 478) sample = whole;
                var t = 33L * i;
                output = null;
                var before = primary;
                var previousHits = recovered;
                var start = Stopwatch.GetTimestamp();
                tracker.BeginFrame(t, w, h, true);
                if ((i & 1) == 0) tracker.OnHolistic(t, whole);
                tracker.OnFace(t, face);
                if ((i & 1) != 0) tracker.OnHolistic(t, whole);
                elapsed.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                if (recovered > previousHits) estimates.Add(elapsed.Last());
                Check(primary == before + (detected ? 1 : 0), "primary priority");
                Check(primary + recovered + lost == i + 1, "exactly one result");
                if (output.HasValue)
                {
                    var m = output.Value;
                    Check(!float.IsNaN(m.m00) && !float.IsInfinity(m.m00), "finite pose");
                    rollResidual.Add(Math.Atan2(m.m10, m.m00) * 180.0 / Math.PI - roll);
                }
            }
            tracker.Stop();
            Check(resets == 60 - primary, "expressions never synthesized");
            if (sequence == 0) Check(recovered > 0 && recovered + primary >= 50, "masked fixture regression");
            if (sequence == 2) Check(primary == 60 && recovered == 0, "portrait regression");
            if (sequence == 3) Check(lost == 60, "false head on hands");
            var mean = rollResidual.Count > 0 ? rollResidual.Average() : 0;
            var mae = rollResidual.Count > 0 ? rollResidual.Average(v => Math.Abs(v - mean)) : 0;
            if (rollResidual.Count > 0) Check(mae < 4, "head roll no longer follows the known rotation");
            var degrees = rollResidual.Count > 0 ? $"{mae:F2}deg" : "n/a";
            Console.WriteLine($"photo={sequence} primary={primary} recovered={recovered} lost={lost} reset={resets} centered-roll-MAE={degrees}");
        }
        Check(data.BaseStream.Position == data.BaseStream.Length, "extra records");
        elapsed.Sort();
        Console.WriteLine($"callback p50/p95={elapsed[120]:F4}/{elapsed[227]:F4}ms");
        estimates.Sort();
        Console.WriteLine($"recovery p50/p95={estimates[estimates.Count/2]:F4}/{estimates[(int)(estimates.Count*0.95)]:F4}ms");
        CheckDrops(sample);
    }

    private static void CheckDrops(NormalizedLandmarks sample)
    {
        int losses = 0, hits = 0;
        var tracker = new HolisticHeadRecovery(
            _ => throw new Exception("unexpected primary"), () => {},
            m => { if (m.HasValue) hits++; else losses++; });
        tracker.BeginFrame(10, 820, 1024, true);
        tracker.OnFace(10, default);
        tracker.BeginFrame(20, 820, 1024, true);
        tracker.OnHolistic(10, sample);
        tracker.OnFace(20, default);
        tracker.OnHolistic(20, sample);
        tracker.OnHolistic(20, sample);
        tracker.OnFace(20, default);
        tracker.BeginFrame(30, 820, 1024, false);
        tracker.OnHolistic(30, sample);
        tracker.OnFace(30, default);
        tracker.BeginFrame(40, 820, 1024, true);
        tracker.OnFace(40, default);
        System.Threading.Thread.Sleep(120);
        tracker.OnHolistic(40, sample);
        tracker.BeginFrame(50, 820, 1024, true);
        tracker.OnFace(50, default);
        tracker.Stop();
        tracker.OnHolistic(50, sample);
        Check(losses == 3 && hits == 1, "drop, stale, duplicate, interlace, expiry, stop");
        Console.WriteLine("off/on, both callback orders, drop, stale, duplicate, interlace, expiry, stop: PASS");
    }
}
