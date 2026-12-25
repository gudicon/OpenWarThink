using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MW2.Formats
{
    /// <summary>
    /// Writes POLY resources: WTBO objects in the layout Poly_ReadObject 0x10073d2f reads (see PolyModel), with the
    /// checksum at +4 the loader accumulates. Coordinates are kept as the file's integers (1 cm), so a model of the game
    /// read with <see cref="Read"/> is written back byte for byte. Port addition (the original only reads).
    /// </summary>
    public static class PolyWriter
    {
        const uint Magic = 0x4F425457;  // "WTBO"

        public sealed class Polygon
        {
            public ushort Material;
            /// <summary>The vertex count n of the polygon (u16 +2).</summary>
            public ushort Count;
            /// <summary>All index slots as stored: 4 when n &lt; 5, else 7 (unused ones as in the file).</summary>
            public ushort[] Slots;

            public static Polygon Of(ushort material, params int[] indices)
            {
                if (indices.Length < 1 || indices.Length > 7) throw new ArgumentException("a polygon has 1..7 vertices");
                var slots = new ushort[indices.Length < 5 ? 4 : 7];
                for (int i = 0; i < indices.Length; i++) slots[i] = checked((ushort)indices[i]);
                return new Polygon { Material = material, Count = (ushort)indices.Length, Slots = slots };
            }
        }

        public sealed class Object
        {
            /// <summary>The 16 name bytes as stored (negated in the file when the first byte is above 0x80).</summary>
            public byte[] NameBytes = new byte[16];
            public ushort Flags;
            /// <summary>The u16 at +0x1E.</summary>
            public ushort Reserved;
            /// <summary>The checksum at +4 as read (11 objects of MW2.PRJ carry a wrong one; the loader only compares).</summary>
            public int StoredChecksum;
            public readonly List<(int x, int y, int z, short a, short b)> Vertices = new List<(int, int, int, short, short)>();
            public readonly List<Polygon> Polygons = new List<Polygon>();

            public string Name
            {
                set
                {
                    if (value.Length > 15) throw new ArgumentException("an object name has at most 15 characters");
                    NameBytes = new byte[16];
                    Encoding.ASCII.GetBytes(value, 0, value.Length, NameBytes, 0);
                }
            }
        }

        static int Fold(long v)
        {
            int x = unchecked((int)v);
            return x < 0 ? -((-x) & 0xFFFFF) : x & 0xFFFFF;
        }

        /// <summary>The checksum Poly_ReadObject 0x10073d2f compares with +4 (PolyModel.DecodeObject sums the same way).</summary>
        public static int Checksum(Object o)
        {
            long sum = 0;
            foreach (var (x, y, z, a, b) in o.Vertices) sum = Fold(sum + x + y + z + a + b);
            foreach (var p in o.Polygons)
            {
                for (int k = 0; k < p.Slots.Length && k < Math.Max((int)p.Count, 4); k++) sum += p.Slots[k];
                sum = Fold(sum + p.Material + p.Count);
            }
            return (int)sum;
        }

        /// <summary>
        /// The objects as a POLY. The checksum is computed, or with <paramref name="keepStoredChecksums"/> the one read
        /// (to write a file of the game back unchanged).
        /// </summary>
        public static byte[] Write(IEnumerable<Object> objects, bool keepStoredChecksums = false)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            foreach (var o in objects)
            {
                if (o.Vertices.Count > short.MaxValue || o.Polygons.Count > short.MaxValue)
                    throw new InvalidDataException("too many vertices or polygons in one object");
                w.Write(Magic);
                w.Write(keepStoredChecksums ? o.StoredChecksum : Checksum(o));
                var name = (byte[])o.NameBytes.Clone();
                Array.Resize(ref name, 16);
                w.Write(name);
                w.Write((short)o.Vertices.Count);
                w.Write((short)o.Polygons.Count);
                w.Write(o.Flags);
                w.Write(o.Reserved);
                foreach (var (x, y, z, a, b) in o.Vertices) { w.Write(x); w.Write(y); w.Write(z); w.Write(a); w.Write(b); }
                foreach (var p in o.Polygons)
                {
                    if (p.Slots.Length != (p.Count < 5 ? 4 : 7)) throw new InvalidDataException("polygon slots do not match its count");
                    w.Write(p.Material);
                    w.Write(p.Count);
                    foreach (var s in p.Slots) w.Write(s);
                }
            }
            w.Flush();
            return ms.ToArray();
        }

        /// <summary>
        /// The objects of a POLY as stored, and the bytes after the last whole object (PolyModel.Decode stops at a
        /// truncated one the same way). Returns null when <paramref name="d"/> does not start with a WTBO object.
        /// </summary>
        public static List<Object> Read(byte[] d, out byte[] tail)
        {
            var list = new List<Object>();
            int pos = 0;
            while (pos + 0x20 <= d.Length && BitConverter.ToUInt32(d, pos) == Magic)
            {
                int vertexCount = BitConverter.ToInt16(d, pos + 0x18), polygonCount = BitConverter.ToInt16(d, pos + 0x1A);
                if (vertexCount < 0 || polygonCount < 0) break;
                var o = new Object { Flags = BitConverter.ToUInt16(d, pos + 0x1C), Reserved = BitConverter.ToUInt16(d, pos + 0x1E),
                                     StoredChecksum = BitConverter.ToInt32(d, pos + 4) };
                Buffer.BlockCopy(d, pos + 8, o.NameBytes, 0, 16);
                int p = pos + 0x20;
                if (p + vertexCount * 16 > d.Length) break;
                for (int i = 0; i < vertexCount; i++, p += 16)
                    o.Vertices.Add((BitConverter.ToInt32(d, p), BitConverter.ToInt32(d, p + 4), BitConverter.ToInt32(d, p + 8),
                                    BitConverter.ToInt16(d, p + 12), BitConverter.ToInt16(d, p + 14)));
                bool whole = true;
                for (int i = 0; i < polygonCount; i++)
                {
                    if (p + 4 > d.Length) { whole = false; break; }
                    ushort material = BitConverter.ToUInt16(d, p), n = BitConverter.ToUInt16(d, p + 2);
                    int slots = n < 5 ? 4 : 7;
                    if (p + 4 + slots * 2 > d.Length) { whole = false; break; }
                    var s = new ushort[slots];
                    for (int k = 0; k < slots; k++) s[k] = BitConverter.ToUInt16(d, p + 4 + k * 2);
                    o.Polygons.Add(new Polygon { Material = material, Count = n, Slots = s });
                    p += 4 + slots * 2;
                }
                if (!whole) break;
                list.Add(o);
                pos = p;
            }
            tail = new byte[d.Length - pos];
            Buffer.BlockCopy(d, pos, tail, 0, tail.Length);
            return list;
        }
    }
}
