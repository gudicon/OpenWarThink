using System;

namespace MW2.Formats
{
    /// <summary>
    /// Cockpit eye jolt: a short sequence of camera offsets played over the cockpit view (mercsw.dll 0x10022e55 clear,
    /// 0x10022e96 add a key, 0x10022c69 start, 0x10022c9f init a key, 0x10022b1a per-frame update, 0x10022f11 active).
    /// Up to ten keys of 0x1c bytes (DAT_100a6d00): x, y, z offsets in world units, pitch, yaw, roll in degrees and the
    /// key length in ticks (trunc(seconds * 181)). Each key restarts six Approach blocks (Approach_Init 0x10025396) from
    /// the value reached so far towards the key's offsets with a time constant equal to the key length; key 0 starts from
    /// the last drawn camera minus the current cockpit view. While a sequence runs, the camera is the cockpit view
    /// (FUN_10023d89, pilot look included) plus the six values; the frame after the last key ends it and the plain view
    /// returns. The tick counter is set to 0, not carried, when a key ends. Only the cockpit camera mode advances it
    /// (0x100235e1 path), and entering that mode from another one clears it.
    /// </summary>
    public sealed class EyeJolt
    {
        public const int MaxKeys = 10;

        struct Key { public float X, Y, Z, Pitch, Yaw, Roll; public int Ticks; }

        readonly Key[] _keys = new Key[MaxKeys];
        int _count, _index, _elapsed;
        bool _active, _keyZeroPending;
        ApproachFilter _x, _y, _z, _pitch, _yaw, _roll;

        /// <summary>FUN_10022f11 0x10022f11: a sequence is playing (DAT_100a6e28).</summary>
        public bool Active => _active;
        public float X => _x.Value;
        public float Y => _y.Value;
        public float Z => _z.Value;
        public float Pitch => _pitch.Value;
        public float Yaw => _yaw.Value;
        public float Roll => _roll.Value;
        public int KeyCount => _count;
        public int KeyIndex => _index;

        /// <summary>FUN_10022e55 0x10022e55: no keys, not playing.</summary>
        public void Clear()
        {
            Array.Clear(_keys, 0, _keys.Length);
            _count = _index = _elapsed = 0;
            _active = _keyZeroPending = false;
        }

        /// <summary>FUN_10022e96 0x10022e96: appends a key (ignored past ten); the length is ftol(seconds * 181f).</summary>
        public void Add(float x, float y, float z, float pitch, float yaw, float roll, float seconds)
        {
            if (_count >= MaxKeys) return;
            _keys[_count++] = new Key { X = x, Y = y, Z = z, Pitch = pitch, Yaw = yaw, Roll = roll, Ticks = (int)(seconds * 181f) };
        }

        /// <summary>
        /// FUN_10022c69 0x10022c69: plays from key 0. The original initialises key 0 at once from the last drawn camera
        /// minus the current view; the port does that in the next <see cref="Step"/>, before that frame's update, which
        /// gives the same values because the Approach step of the starting frame is 0 in both.
        /// </summary>
        public void Start()
        {
            _index = 0;
            _elapsed = 0;
            if (_count > 0) { _active = true; _keyZeroPending = true; }
        }

        /// <summary>
        /// FUN_10032cfb 0x10032cfb without its guards (the player's GP not destroyed, flag 2 of +0x14, and no sequence
        /// playing): the direction is normalised (FUN_10046464, only when longer than DAT_100880f8); pitch = y * 30 when x
        /// and z are both 0, else (y - z) * 5; the offsets are the direction * -10. Keys: that offset for 0.2 s, minus
        /// half of it for 0.5 s, back to 0 for 0.2 s. A landing passes (0, -vy, 0) (Mech_LandingSound 0x10032c4e), so it
        /// is always 10 units down and 30 degrees down, then 5 up and 15 up, whatever the speed.
        /// </summary>
        public void Jolt(float x, float y, float z)
        {
            float length = (float)Math.Sqrt(z * z + y * y + x * x);
            if (length > 1e-7f) { x /= length; y /= length; z /= length; }
            float pitch = x == 0f && z == 0f ? y * 30f : (y - z) * 5f;
            x *= -10f; y *= -10f; z *= -10f;
            Clear();
            Add(x, y, z, pitch, 0f, 0f, 0.2f);
            Add(-(x / 2f), -(y / 2f), -(z / 2f), -(pitch / 2f), -(0f / 2f), -(0f / 2f), 0.5f);
            Add(0f, 0f, 0f, 0f, 0f, 0f, 0.2f);
            Start();
        }

        /// <summary>
        /// FUN_10022b1a 0x10022b1a for one cockpit frame: <paramref name="frameTicks"/> is DAT_100a6644,
        /// <paramref name="now"/> DAT_100a663c. The start offsets are used only on the frame after <see cref="Start"/>
        /// (last drawn camera minus the current view, angles in degrees). Returns false when no sequence is applied
        /// this frame (the plain cockpit view is drawn).
        /// </summary>
        public bool Step(int now, int frameTicks, float startX, float startY, float startZ,
            float startPitch, float startYaw, float startRoll)
        {
            if (_index < 0 || _count <= _index) _active = false;
            if (!_active) return false;
            if (_keyZeroPending)
            {
                _keyZeroPending = false;
                InitKey(0, now, startX, startY, startZ, startPitch, startYaw, startRoll);
            }
            _elapsed += frameTicks;
            if (_keys[_index].Ticks <= _elapsed)
            {
                _elapsed = 0;
                _index++;
                if (_index < _count) InitKey(_index, now, X, Y, Z, Pitch, Yaw, Roll);
            }
            _x.Update(now); _y.Update(now); _z.Update(now);
            _pitch.Update(now); _yaw.Update(now); _roll.Update(now);
            return true;
        }

        /// <summary>FUN_10022c9f 0x10022c9f: six Approach blocks from the given values to the key, key ticks / 181.0 seconds.</summary>
        void InitKey(int i, int now, float x, float y, float z, float pitch, float yaw, float roll)
        {
            if (i >= _count || i >= MaxKeys || i < 0) return;
            var k = _keys[i];
            double seconds = k.Ticks / 181.0;
            _x = ApproachFilter.Init(k.X, x, seconds, now);
            _y = ApproachFilter.Init(k.Y, y, seconds, now);
            _z = ApproachFilter.Init(k.Z, z, seconds, now);
            _pitch = ApproachFilter.Init(k.Pitch, pitch, seconds, now);
            _yaw = ApproachFilter.Init(k.Yaw, yaw, seconds, now);
            _roll = ApproachFilter.Init(k.Roll, roll, seconds, now);
        }
    }
}
