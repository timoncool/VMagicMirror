using System;
using UnityEngine;

namespace Baku.VMagicMirror
{
    // Scene-scoped and optional. These layers alter the generated targets, not
    // the input providers. They never consume keyboard/mouse events or holds.
    internal sealed class AgentGestures
    {
        private sealed class Hand
        {
            private Vector3 _from, _to, _position;
            private Quaternion _start = Quaternion.identity, _end = Quaternion.identity, _rotation = Quaternion.identity;
            private float _startWeight, _endWeight, _weight, _elapsed, _duration;

            public void Set(AgentPose.Hand next, float duration)
            {
                _elapsed = 0;
                _duration = duration;
                _startWeight = _weight;
                _endWeight = next.Weight;
                _from = _position;
                _start = _rotation;
                _to = next.Weight == 0 ? _position : Vector(next.Position);
                _end = next.Weight == 0 ? _rotation : Quaternion.Euler(Vector(next.Rotation));
                if (_weight == 0)
                {
                    _from = _to;
                    _start = _end;
                }
            }

            public void Clear() => _weight = _endWeight = 0;

            public void Apply(Transform target)
            {
                if (_endWeight == 0 && _weight == 0) return;
                var t = Progress(ref _elapsed, _duration);
                _position = Vector3.Lerp(_from, _to, t);
                _rotation = Quaternion.Slerp(_start, _end, t);
                _weight = Mathf.Lerp(_startWeight, _endWeight, t);
                target.localPosition = Vector3.Lerp(target.localPosition, _position, _weight);
                target.localRotation = Quaternion.Slerp(target.localRotation, _rotation, _weight);
            }
        }

        private readonly Hand _left = new(), _right = new();
        private readonly float?[] _fingers = new float?[10];
        private Vector2? _gaze;
        private Vector3 _previousOffset, _nextOffset, _offset, _previousAngles, _nextAngles, _angles;
        private float _elapsed, _duration;
        private bool _body;

        private static Vector3 Vector(float[] v) => new(v[0], v[1], v[2]);

        private static float Progress(ref float elapsed, float duration)
        {
            elapsed += Time.deltaTime;
            return duration <= 0 ? 1 : Mathf.SmoothStep(0, 1, elapsed / duration);
        }

        public void Set(AgentPose pose)
        {
            if (pose.Left != null) _left.Set(pose.Left, pose.Fade);
            if (pose.Right != null) _right.Set(pose.Right, pose.Fade);
            if (pose.Offset != null)
            {
                _body = true;
                _elapsed = 0;
                _duration = pose.Fade;
                _previousOffset = _offset;
                _previousAngles = _angles;
                _nextOffset = Vector(pose.Offset);
                _nextAngles = Vector(pose.Angles);
            }
            if (pose.ReleaseFingers) Array.Clear(_fingers, 0, _fingers.Length);
            foreach (var pair in pose.Fingers) _fingers[pair.Key] = pair.Value;
        }

        public void Release()
        {
            _gaze = null;
            Array.Clear(_fingers, 0, _fingers.Length);
            _left.Clear();
            _right.Clear();
            _body = false;
            _offset = _angles = Vector3.zero;
        }

        public void ApplyHands(Transform left, Transform right)
        {
            _left.Apply(left);
            _right.Apply(right);
        }

        public float? Finger(int i) => _fingers[i];
        public void Gaze(float? x, float? y) =>
            _gaze = x.HasValue && y.HasValue ? new Vector2(x.Value, y.Value) : null;

        public Vector3 LookAt(Transform camera, Vector3 fallback)
        {
            if (!_gaze.HasValue) return fallback;
            var p = _gaze.Value;
            return camera.TransformPoint(p.x - 0.5f, 0.5f - p.y, 0);
        }

        public void ApplyBody(Transform body, Transform root)
        {
            if (!_body) return;
            var t = Progress(ref _elapsed, _duration);
            _offset = Vector3.Lerp(_previousOffset, _nextOffset, t);
            _angles = Vector3.Lerp(_previousAngles, _nextAngles, t);
            body.localPosition += _offset;
            root.localRotation *= Quaternion.Euler(_angles);
        }
    }
}
