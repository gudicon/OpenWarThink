using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MW2.Formats
{
    /// <summary>
    /// The animation database of a CryEngine character (.dba): one controller chunk 0xCCCC000D version 0x905 holding the
    /// key tracks of all clips. Port addition with no counterpart in the original program; read for the MechWarrior Online
    /// mechs (Mw2MwoMechs).
    /// Layout after the 16-byte chunk header: u32 position tracks, rotation tracks, key time tracks, clips; then per kind
    /// the u16 key count of each track and the u32 track counts of each storage format (7 time formats, 9 position and
    /// rotation formats; tracks are grouped by format in that order); then u32 offsets of every time, position and
    /// rotation track into the data block; u32 data size, the data from the next 4-byte boundary, padded to 4 bytes;
    /// then the clips.
    /// A clip: u16 name length and the .caf path; motion parameters (u32 flags, compression, i32 ticks per frame, f32
    /// seconds per tick, i32 start and end frame, f32 move speed, turn speed, asset turn, distance, slope, two 7-float
    /// locations and 8 foot plant floats); u16 foot plant bytes and the bytes; u16 controller count and per controller
    /// u32 bone CRC32 (of the bone name), i32 position time track, position track, rotation time track, rotation track
    /// (-1 none). Tracks are local to the parent bone; the root bone's are relative to the model origin.
    /// </summary>
    public sealed class CryAnimations
    {
        public sealed class Track
        {
            public float[] PosTimes, Pos, RotTimes, Rot;   // frames; x y z; x y z w
        }

        public sealed class Clip
        {
            public string Path;                // lower case, '/' separated
            public int Start, End;
            public float SecondsPerFrame, MoveSpeed, TurnSpeed, AssetTurn, Distance, Slope;
            public readonly Dictionary<uint, Track> Tracks = new Dictionary<uint, Track>();
            public float Frames => Math.Max(1, End - Start);
            public float Seconds => Frames * SecondsPerFrame;
        }

        public readonly List<Clip> Clips = new List<Clip>();
        public readonly List<string> Notes = new List<string>();

        public Clip Find(string path)
        {
            path = Norm(path);
            return Clips.Find(c => c.Path == path);
        }

        static string Norm(string p) => (p ?? "").Replace('\\', '/').Trim().ToLowerInvariant().TrimStart('/');

        /// <summary>Reads the clips of a database; <paramref name="want"/> picks which clips get their keys decoded.</summary>
        public static CryAnimations Read(byte[] b, Func<string, bool> want = null)
        {
            var chunks = CryModel.Chunks(b);
            CryModel.Chunk c = default;
            bool found = false;
            foreach (var k in chunks.Values) if (k.Type == 0xCCCC000D && k.Version == 0x905) { c = k; found = true; break; }
            if (!found) throw new InvalidDataException("no animation chunk 0x905");
            var r = new CryAnimations();
            int o = c.Offset + 16;
            int nPos = I(b, o), nRot = I(b, o + 4), nTime = I(b, o + 8), nClips = I(b, o + 12);
            o += 16;
            if (nPos < 0 || nRot < 0 || nTime < 0 || nClips < 0 || nPos + nRot + nTime > 1 << 22) throw new InvalidDataException("bad track counts");
            int[] timeLen = U16s(b, ref o, nTime), timeFmt = Formats(b, ref o, 7, nTime);
            int[] posLen = U16s(b, ref o, nPos), posFmt = Formats(b, ref o, 9, nPos);
            int[] rotLen = U16s(b, ref o, nRot), rotFmt = Formats(b, ref o, 9, nRot);
            int[] timeOff = I32s(b, ref o, nTime), posOff = I32s(b, ref o, nPos), rotOff = I32s(b, ref o, nRot);
            int size = I(b, o);
            int data = (o + 4 + 3) & ~3;
            if (size < 0 || data + size > b.Length) throw new InvalidDataException("track data outside the file");
            o = (data + size + 3) & ~3;

            var times = new float[nTime][];
            var positions = new float[nPos][];
            var rotations = new float[nRot][];
            for (int a = 0; a < nClips; a++)
            {
                int n = BitConverter.ToUInt16(b, o);
                var clip = new Clip { Path = Norm(Encoding.ASCII.GetString(b, o + 2, n)) };
                o += 2 + n;
                clip.SecondsPerFrame = BitConverter.ToInt32(b, o + 8) * F(b, o + 12);
                clip.Start = I(b, o + 16);
                clip.End = I(b, o + 20);
                clip.MoveSpeed = F(b, o + 24);
                clip.TurnSpeed = F(b, o + 28);
                clip.AssetTurn = F(b, o + 32);
                clip.Distance = F(b, o + 36);
                clip.Slope = F(b, o + 40);
                if (!(clip.SecondsPerFrame > 0 && clip.SecondsPerFrame < 1)) clip.SecondsPerFrame = 1f / 30f;
                o += 132;
                int plants = BitConverter.ToUInt16(b, o);
                o += 2 + plants;
                int controllers = BitConverter.ToUInt16(b, o);
                o += 2;
                bool decode = want == null || want(clip.Path);
                for (int i = 0; i < controllers; i++, o += 20)
                {
                    if (!decode) continue;
                    uint bone = BitConverter.ToUInt32(b, o);
                    int pt = I(b, o + 4), pk = I(b, o + 8), rt = I(b, o + 12), rk = I(b, o + 16);
                    var t = new Track();
                    try
                    {
                        if (pk >= 0 && pk < nPos && pt >= 0 && pt < nTime)
                        {
                            t.PosTimes = times[pt] ?? (times[pt] = Times(b, data + timeOff[pt], timeLen[pt], timeFmt[pt]));
                            t.Pos = positions[pk] ?? (positions[pk] = Positions(b, data + posOff[pk], posLen[pk], posFmt[pk]));
                        }
                        if (rk >= 0 && rk < nRot && rt >= 0 && rt < nTime)
                        {
                            t.RotTimes = times[rt] ?? (times[rt] = Times(b, data + timeOff[rt], timeLen[rt], timeFmt[rt]));
                            t.Rot = rotations[rk] ?? (rotations[rk] = Rotations(b, data + rotOff[rk], rotLen[rk], rotFmt[rk]));
                        }
                    }
                    catch (NotSupportedException e) { r.Notes.Add($"{clip.Path}: {e.Message}"); continue; }
                    if (t.Pos != null && t.Pos.Length / 3 != t.PosTimes.Length) t.Pos = t.PosTimes = null;
                    if (t.Rot != null && t.Rot.Length / 4 != t.RotTimes.Length) t.Rot = t.RotTimes = null;
                    if (t.Pos != null || t.Rot != null) clip.Tracks[bone] = t;
                }
                r.Clips.Add(clip);
            }
            return r;
        }

        /// <summary>The position and rotation of a bone at a frame (clamped to the clip); false for each the clip lacks.</summary>
        public static void Sample(Track t, float frame, float[] pos, float[] rot, out bool hasPos, out bool hasRot)
        {
            hasPos = t.Pos != null;
            hasRot = t.Rot != null;
            if (hasPos)
            {
                Interval(t.PosTimes, frame, out int i, out int j, out float u);
                for (int k = 0; k < 3; k++) pos[k] = t.Pos[i * 3 + k] + (t.Pos[j * 3 + k] - t.Pos[i * 3 + k]) * u;
            }
            if (hasRot)
            {
                Interval(t.RotTimes, frame, out int i, out int j, out float u);
                float dot = 0;
                for (int k = 0; k < 4; k++) dot += t.Rot[i * 4 + k] * t.Rot[j * 4 + k];
                float s = dot < 0 ? -1 : 1, n = 0;
                for (int k = 0; k < 4; k++)
                {
                    rot[k] = t.Rot[i * 4 + k] * (1 - u) + s * t.Rot[j * 4 + k] * u;
                    n += rot[k] * rot[k];
                }
                n = n > 1e-12f ? 1f / (float)Math.Sqrt(n) : 0;
                for (int k = 0; k < 4; k++) rot[k] *= n;
                if (n == 0) rot[3] = 1;
            }
        }

        public static void Interval(float[] times, float frame, out int i, out int j, out float u)
        {
            int n = times.Length;
            if (n == 1 || frame <= times[0]) { i = j = 0; u = 0; return; }
            if (frame >= times[n - 1]) { i = j = n - 1; u = 0; return; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (times[mid] <= frame) lo = mid; else hi = mid;
            }
            i = lo; j = hi;
            float span = times[hi] - times[lo];
            u = span > 0 ? (frame - times[lo]) / span : 0;
        }

        /// <summary>Key times: 0 f32, 1 u16, 2 u8 (frames); 6 a bitset (u16 start, end, key count, then one bit per frame).</summary>
        static float[] Times(byte[] b, int o, int n, int format)
        {
            var r = new float[n];
            switch (format)
            {
                case 0: for (int i = 0; i < n; i++) r[i] = F(b, o + i * 4); return r;
                case 1: for (int i = 0; i < n; i++) r[i] = BitConverter.ToUInt16(b, o + i * 2); return r;
                case 2: for (int i = 0; i < n; i++) r[i] = b[o + i]; return r;
                case 6:
                {
                    int start = BitConverter.ToUInt16(b, o), end = BitConverter.ToUInt16(b, o + 2), count = BitConverter.ToUInt16(b, o + 4);
                    var keys = new List<float>(count);
                    for (int k = 0; k <= end - start && 3 + k / 16 < n; k++)
                        if ((BitConverter.ToUInt16(b, o + 6 + (k / 16) * 2) >> (k % 16) & 1) != 0) keys.Add(start + k);
                    if (keys.Count != count) throw new NotSupportedException("bitset key count");
                    return keys.ToArray();
                }
                default: throw new NotSupportedException("key time format " + format);
            }
        }

        /// <summary>Positions: 0 and 2 are three floats per key.</summary>
        static float[] Positions(byte[] b, int o, int n, int format)
        {
            if (format != 0 && format != 2) throw new NotSupportedException("position format " + format);
            var r = new float[n * 3];
            for (int i = 0; i < r.Length; i++) r[i] = F(b, o + i * 4);
            return r;
        }

        const float Range = 0.707106781186f;

        /// <summary>
        /// Rotations x y z w: 1 four floats; 5 "small tree" 48 bits (three 15-bit components of the smallest three,
        /// index of the largest in bits 46..47); 8 the 64-bit form (21, 21 and 20 bits, index in bits 62..63).
        /// The components map 0..max to -1/sqrt2..1/sqrt2; the largest is rebuilt from the unit length.
        /// </summary>
        static float[] Rotations(byte[] b, int o, int n, int format)
        {
            var r = new float[n * 4];
            for (int i = 0; i < n; i++)
            {
                ulong t;
                int largest;
                float c0, c1, c2;
                switch (format)
                {
                    case 1:
                        for (int k = 0; k < 4; k++) r[i * 4 + k] = F(b, o + i * 16 + k * 4);
                        continue;
                    case 5:
                        t = BitConverter.ToUInt16(b, o + i * 6) | (ulong)BitConverter.ToUInt16(b, o + i * 6 + 2) << 16 |
                            (ulong)BitConverter.ToUInt16(b, o + i * 6 + 4) << 32;
                        largest = (int)(t >> 46) & 3;
                        c0 = (t & 0x7fff) / 23170f - Range;
                        c1 = (t >> 15 & 0x7fff) / 23170f - Range;
                        c2 = (t >> 30 & 0x7fff) / 23170f - Range;
                        break;
                    case 8:
                        t = BitConverter.ToUInt64(b, o + i * 8);
                        largest = (int)(t >> 62);
                        c0 = (t & 0x1fffff) / 1482909f - Range;
                        c1 = (t >> 21 & 0x1fffff) / 1482909f - Range;
                        c2 = (t >> 42 & 0xfffff) / 741454f - Range;
                        break;
                    default: throw new NotSupportedException("rotation format " + format);
                }
                float sum = c0 * c0 + c1 * c1 + c2 * c2;
                if (sum > 1)
                {
                    float s = 1f / (float)Math.Sqrt(sum);
                    c0 *= s; c1 *= s; c2 *= s; sum = 1;
                }
                float big = (float)Math.Sqrt(1 - sum);
                int c = 0;
                for (int k = 0; k < 4; k++)
                    r[i * 4 + k] = k == largest ? big : c++ == 0 ? c0 : c == 2 ? c1 : c2;
            }
            return r;
        }

        static int I(byte[] b, int o) => BitConverter.ToInt32(b, o);
        static float F(byte[] b, int o) => BitConverter.ToSingle(b, o);

        static int[] U16s(byte[] b, ref int o, int n)
        {
            var r = new int[n];
            for (int i = 0; i < n; i++) r[i] = BitConverter.ToUInt16(b, o + i * 2);
            o += n * 2;
            return r;
        }

        static int[] I32s(byte[] b, ref int o, int n)
        {
            var r = new int[n];
            for (int i = 0; i < n; i++) r[i] = I(b, o + i * 4);
            o += n * 4;
            return r;
        }

        /// <summary>The storage format of each track from the per-format counts (tracks are grouped by format, in order).</summary>
        static int[] Formats(byte[] b, ref int o, int kinds, int tracks)
        {
            var r = new int[tracks];
            int at = 0;
            for (int f = 0; f < kinds; f++)
            {
                int count = I(b, o + f * 4);
                for (int k = 0; k < count && at < tracks; k++) r[at++] = f;
            }
            o += kinds * 4;
            if (at != tracks) throw new InvalidDataException("track formats do not add up");
            return r;
        }

        /// <summary>CRC32 (IEEE) of a bone name, the controller id of its tracks.</summary>
        public static uint Crc32(string name)
        {
            uint crc = 0xffffffff;
            foreach (byte x in Encoding.ASCII.GetBytes(name ?? ""))
            {
                crc ^= x;
                for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
            }
            return ~crc;
        }
    }
}
