using System;
using System.Diagnostics;
using Mediapipe.Tasks.Components.Containers;
using Mediapipe.Tasks.Vision.FaceLandmarker;
using UnityEngine;
using Estimator = MediaPipeUnityAddon.HolisticFacePoseEstimator.HolisticFacePoseEstimator;

namespace Baku.VMagicMirror.MediaPipeTracker
{
    // One instance per dual-graph session. Only the primary Face task owns
    // expression, blink and calibration data. Never retain a borrowed MP list.
    internal sealed class HolisticHeadRecovery
    {
        internal static bool Enabled =>
            System.Environment.GetEnvironmentVariable("VMM_HOLISTIC_HEAD_RECOVERY") == "1";

        private readonly object _sync = new();
        private readonly Action<FaceLandmarkerResult> _primary;
        private readonly Action _resetExpressions;
        private readonly Action<Matrix4x4?> _fallback;
        private long _frame = -1;
        private long _lastPrimary = -1;
        private long _started;
        private int _width, _height;
        private bool _stopped, _waiting, _received;
        private Matrix4x4? _estimate;

        internal HolisticHeadRecovery(
            Action<FaceLandmarkerResult> primary,
            Action resetExpressions,
            Action<Matrix4x4?> fallback)
        {
            _primary = primary;
            _resetExpressions = resetExpressions;
            _fallback = fallback;
        }

        internal void BeginFrame(long timestamp, int width, int height, bool paired)
        {
            lock (_sync)
            {
                if (_stopped) return;
                // A graph can drop any image in LIVE_STREAM. Do not wait past
                // the next submission, and never match neighbouring frames.
                if (_waiting) _fallback(null);
                if (timestamp < _frame) _lastPrimary = -1; // camera clock restarted
                _frame = timestamp;
                _started = Stopwatch.GetTimestamp();
                _width = paired ? width : 0;
                _height = height;
                _waiting = _received = false;
                _estimate = null;
            }
        }

        private bool IsCurrent(long timestamp) =>
            timestamp == _frame && _width > 0 && _height > 0 &&
            Stopwatch.GetTimestamp() - _started <= Stopwatch.Frequency / 10;

        internal void OnFace(long timestamp, FaceLandmarkerResult face)
        {
            lock (_sync)
            {
                if (_stopped || timestamp <= _lastPrimary || timestamp > _frame) return;
                _lastPrimary = timestamp;
                if (face.faceLandmarks is { Count: > 0 } &&
                    face.facialTransformationMatrixes is { Count: > 0 })
                {
                    _primary(face);
                    return;
                }

                _resetExpressions();
                if (!IsCurrent(timestamp)) _fallback(null);
                else if (_received) _fallback(_estimate);
                else _waiting = true;
            }
        }

        internal void OnHolistic(long timestamp, NormalizedLandmarks face)
        {
            lock (_sync)
            {
                if (_stopped || _received || !IsCurrent(timestamp) ||
                    (timestamp == _lastPrimary && !_waiting)) return;

                _received = true;
                if (Estimator.TryEstimate(face, _width, _height, out var matrix) && IsFinite(matrix))
                {
                    _estimate = matrix;
                }
                if (!_waiting) return;
                _waiting = false;
                _fallback(IsCurrent(timestamp) ? _estimate : null);
            }
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (var i = 0; i < 16; i++)
            {
                if (float.IsNaN(matrix[i]) || float.IsInfinity(matrix[i])) return false;
            }
            return true;
        }

        internal void Stop()
        {
            lock (_sync) _stopped = true;
        }
    }
}
