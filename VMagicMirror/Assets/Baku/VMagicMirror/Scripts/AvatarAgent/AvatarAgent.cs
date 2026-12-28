using System;
using System.Collections.Generic;
using System.Linq;
using Baku.VMagicMirror.IK;
using Baku.VMagicMirror.WordToMotion;
using UnityEngine;
using UniVRM10;
using Zenject;

namespace Baku.VMagicMirror
{
    internal sealed class AvatarAgent : IInitializable, ITickable, IDisposable, IAvatarScene
    {
        private readonly IVRMLoadable _models;
        private readonly ExpressionAccumulator _expressions;
        private readonly IMessageDispatcher _dispatcher;
        private readonly IKTargetTransforms _ik;
        private readonly AgentGestures _gestures;
        private readonly VrmaRepository _vrma;
        private readonly BuiltInMotionClipData _builtIn;
        private readonly WordToMotionRunner _runner;
        private readonly WordToMotionRequester _requester;
        private readonly Dictionary<string, ExpressionKey> _keys = new();
        private readonly Dictionary<string, float> _weights = new();
        private MotionRequest _playing;
        private AvatarListener _listener;
        private readonly Camera _camera;
        private readonly EmbeddedAvatarList _embedded;
        public AgentRegistry Controls { get; private set; }
        private Animator _avatar;

        public AgentFace Face { get; } = new();
        public bool Loaded => _avatar != null;
        public IReadOnlyDictionary<string, float> Expressions => _weights;

        public static void Install(DiContainer container)
        {
            var args = Environment.GetCommandLineArgs();
            if (!args.Contains("--avatar-agent") && !args.Contains("--avatar-agent-inspect") &&
                !args.Contains("--avatar-agent-full")) return;
            container.BindInstance(new AgentGestures());
            container.BindInterfacesTo<AvatarAgent>().AsSingle();
        }

        [Inject]
        public AvatarAgent(IVRMLoadable models, ExpressionAccumulator expressions,
            IMessageDispatcher dispatcher, IKTargetTransforms ik, AgentGestures gestures,
            VrmaRepository vrma, BuiltInMotionClipData builtIn, WordToMotionRunner runner,
            WordToMotionRequester requester, Camera camera, EmbeddedAvatarList embedded)
        {
            _models = models;
            _expressions = expressions;
            _dispatcher = dispatcher;
            _ik = ik;
            _gestures = gestures;
            _vrma = vrma;
            _builtIn = builtIn;
            _runner = runner;
            _requester = requester;
            _camera = camera;
            _embedded = embedded;
        }

        public void Initialize()
        {
            var portText = Environment.GetEnvironmentVariable("VMM_BRIDGE_PORT") ?? "47800";
            if (!ushort.TryParse(portText, out var port) || port == 0)
            {
                Debug.LogWarning("Avatar agent disabled: invalid VMM_BRIDGE_PORT.");
                return;
            }
            try
            {
                var inspect = Environment.GetCommandLineArgs().Contains("--avatar-agent-inspect");
                var full = !inspect && Environment.GetCommandLineArgs().Contains("--avatar-agent-full");
                var local = ((InterProcess.MmfBasedMessageIo)_dispatcher).LocalDispatcher();
                Controls = local.AttachAgent(full,
                    () => _embedded.Available.Select(a => a.info.id).ToArray(), () => _camera.fieldOfView);
            }
            catch (ArgumentException)
            {
                Debug.LogWarning("Avatar agent disabled: invalid VMM_AGENT_BINDINGS. Check command names, token keys and target formats.");
                return;
            }
            catch (Exception)
            {
                Debug.LogWarning("Avatar agent disabled: player registry initialization failed.");
                return;
            }
            try
            {
                _listener = new AvatarListener(port, Environment.GetCommandLineArgs().Contains("--avatar-agent-inspect"));
                _listener.Start();
            }
            catch (Exception)
            {
                _listener?.Dispose();
                _listener = null;
                Debug.LogWarning("Avatar agent disabled: cannot open loopback listener.");
                return;
            }
            _models.VrmLoaded += OnLoaded;
            _models.VrmDisposing += OnUnloaded;
            _expressions.PreApply += ApplyFace;
        }

        private void OnLoaded(VrmLoadedInfo model) => _avatar = model.Animator;

        private void OnUnloaded()
        {
            _avatar = null;
            _playing = null;
            _keys.Clear();
            _weights.Clear();
            _gestures.Release();
            Face.Clear();
        }

        public void Tick() => _listener?.Pump(this);

        public void Dispose()
        {
            _models.VrmLoaded -= OnLoaded;
            _models.VrmDisposing -= OnUnloaded;
            _expressions.PreApply -= ApplyFace;
            _listener?.Dispose();
            OnUnloaded();
        }

        private bool SameKeys(IReadOnlyDictionary<ExpressionKey, float> values)
        {
            if (_keys.Count != values.Count) return false;
            foreach (var key in _keys.Values)
                if (!values.ContainsKey(key)) return false;
            return true;
        }

        private void ApplyFace(IReadOnlyDictionary<ExpressionKey, float> values)
        {
            // Rebuild on avatar/perfect-sync key changes only. Use the actual
            // ExpressionKey, including case and punctuation in custom keys.
            if (!SameKeys(values))
            {
                _keys.Clear();
                _weights.Clear();
                Face.Clear();
                foreach (var key in values.Keys.OrderBy(key => key.Preset == ExpressionPreset.custom))
                {
                    var name = key.Name;
                    if (key.Preset != ExpressionPreset.custom && name.Length > 0)
                        name = char.ToUpperInvariant(name[0]) + name.Substring(1);
                    while (_keys.ContainsKey(name)) name = "custom:" + name;
                    _keys[name] = key;
                }
            }

            Face.Tick(Time.deltaTime);
            foreach (var pair in _keys)
            {
                var original = values[pair.Value];
                _weights[pair.Key] = original;
                var delta = Face.Delta(pair.Key, original);
                if (delta != 0) _expressions.Accumulate(pair.Value, delta);
            }
        }

        public void Dispatch(ReceivedCommand command) => _dispatcher.ReceiveCommand(command);
        public void Pose(AgentPose pose) => _gestures.Set(pose);
        public void Gaze(float? x, float? y) => _gestures.Gaze(x, y);

        public string[] Motions(bool builtIn) => builtIn
            ? _builtIn.Items.Where(item => item.clip != null && AvatarProtocol.ValidClip(item.name, true))
                .Select(item => item.name).ToArray()
            : _vrma.GetAvailableFileItems().Where(item => AvatarProtocol.ValidClip(item.FileName, false) &&
                _vrma.TryGetDuration(item, out _)).Select(item => item.FileName).ToArray();

        public void Play(string name, bool builtIn)
        {
            if (_requester.PreviewIsActive.CurrentValue) throw new InvalidOperationException();
            _playing = new MotionRequest
            {
                MotionType = builtIn ? MotionRequest.MotionTypeBuiltInClip : MotionRequest.MotionTypeCustom,
                Word = "agent",
                BuiltInAnimationClipName = builtIn ? name : "",
                CustomMotionClipName = builtIn ? "" : name,
                PreferLipSync = true,
                AccessoryName = "",
            };
            _requester.Play(_playing);
        }

        public void Release()
        {
            Face.Clear();
            _gestures.Release();
            if (_playing != null) _runner.StopAgentMotion(_playing);
            _playing = null;
        }

        private static float[] V(Vector3 v) => new[] { v.x, v.y, v.z };

        public object Skeleton()
        {
            var left = _ik.LeftHand;
            var right = _ik.RightHand;
            var parent = right.parent;
            var bones = new Dictionary<string, object>();
            foreach (var bone in new[]
            {
                HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
                HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm,
                HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            })
            {
                var t = _avatar.GetBoneTransform(bone);
                if (t == null) continue;
                bones[bone.ToString()] = new
                {
                    pos = V(parent.InverseTransformPoint(t.position)),
                    rot = V((Quaternion.Inverse(parent.rotation) * t.rotation).eulerAngles)
                };
            }
            return new
            {
                leftTarget = new { pos = V(left.localPosition), rot = V(left.localEulerAngles) },
                rightTarget = new { pos = V(right.localPosition), rot = V(right.localEulerAngles) },
                leftParentWorld = new { pos = V(left.parent.position), rot = V(left.parent.eulerAngles) },
                parentWorldPos = V(parent.position), parentWorldRot = V(parent.eulerAngles), bones
            };
        }
    }
}
