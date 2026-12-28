using System;
using R3;

namespace Baku.VMagicMirror.WordToMotion
{
    // Opt-in second page for the existing numeric Word to Motion source.
    // Uses VMM events only. No new OS listeners or synthetic key events.
    internal sealed class MotionKeyBank
    {
        private bool _leftShift;
        private bool _rightShift;
        public static bool Enabled => Array.IndexOf(Environment.GetCommandLineArgs(), "--avatar-keys") >= 0;

        public int Press(string key)
        {
            if (key == "LShiftKey") _leftShift = true;
            if (key == "RShiftKey") _rightShift = true;
            if (key == null) return -1;
            var digit = key.Length == 2 && key[0] == 'D' ? key[1] :
                key.Length == 7 && key.StartsWith("NumPad", StringComparison.Ordinal) ? key[6] : '\0';
            if (digit < '0' || digit > '9') return -1;
            return digit - '0' + (_leftShift || _rightShift ? 10 : 0);
        }

        public void Release(string key)
        {
            if (key == "LShiftKey") _leftShift = false;
            if (key == "RShiftKey") _rightShift = false;
        }

        public static void Attach(PresenterBase owner, IKeyMouseEventSource input, Func<bool> active, Action<int> send)
        {
            var page = new MotionKeyBank();
            owner.AddToDisposable(input.RawKeyUp.Subscribe(page.Release));
            owner.AddToDisposable(input.RawKeyDown.Subscribe(key =>
            {
                int slot = page.Press(key);
                if (slot >= 0 && active()) send(slot);
            }));
        }
    }
}
