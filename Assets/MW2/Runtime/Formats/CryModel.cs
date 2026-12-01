using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MW2.Formats
{
    /// <summary>
    /// Reader for the CryEngine 3 geometry files of MechWarrior Online (.cga/.cgf parts, .chr skeletons), used by the
    /// MechWarrior Online model import. Port addition with no counterpart in the original program: the format is
    /// CryEngine's, not MW2's.
    ///
    /// File: "CryTek\0\0", u32 file type, u32 version 0x745, u32 offset of the chunk table; the table is a u32 count then
    /// 20-byte entries (u32 type, u32 version, u32 offset, u32 id, u32 size). Every chunk repeats a 16-byte header
    /// (type, version, offset, id) before its data. Coordinates are right-handed, Z up, the mech facing +Y, in metres.
    /// </summary>
    public static class CryModel
    {
        public const uint Mesh = 0xCCCC0000, Node = 0xCCCC000B, DataStream = 0xCCCC0016, MeshSubsets = 0xCCCC0017,
                          CompiledBones = 0xACDC0000;

        public struct Chunk { public uint Type, Version; public int Offset, Id, Size; }

        public sealed class Subset { public int FirstIndex, IndexCount, Material; }

        /// <summary>A mesh of one node, in the node's own space.</summary>
        public sealed class Part
        {
            public string Node;
            /// <summary>
            /// Node to file space 4x4 (through its parent nodes), in the vertices' axes and metres; row-major with the
            /// translation in the last row (row vectors).
            /// </summary>
            public float[] Matrix = new float[16];
            public float[] Positions, Normals, Uvs;   // xyz, xyz, uv per vertex
            public int[] Indices;
            public readonly List<Subset> Subsets = new List<Subset>();
            public int VertexCount => Positions.Length / 3;
        }

        public sealed class Bone
        {
            public string Name;
            public int Parent = -1;
            /// <summary>Controller id: the CRC32 of the name, the key of the bone's animation tracks.</summary>
            public uint Controller;
            /// <summary>Bone to model 3x4, row-major with the translation in the fourth column.</summary>
            public float[] BoneToModel = new float[12];
            public float X => BoneToModel[3];
            public float Y => BoneToModel[7];
            public float Z => BoneToModel[11];
        }

        public static Dictionary<int, Chunk> Chunks(byte[] b)
        {
            if (b == null || b.Length < 20 || Encoding.ASCII.GetString(b, 0, 6) != "CryTek")
                throw new InvalidDataException("not a CryEngine file");
            int table = BitConverter.ToInt32(b, 16);
            int count = BitConverter.ToInt32(b, table);
            var d = new Dictionary<int, Chunk>();
            for (int i = 0; i < count; i++)
            {
                int at = table + 4 + i * 20;
                var c = new Chunk
                {
                    Type = BitConverter.ToUInt32(b, at), Version = BitConverter.ToUInt32(b, at + 4),
                    Offset = BitConverter.ToInt32(b, at + 8), Id = BitConverter.ToInt32(b, at + 12), Size = BitConverter.ToInt32(b, at + 16)
                };
                if (c.Offset < 0 || c.Offset + c.Size > b.Length) throw new InvalidDataException("chunk outside the file");
                d[c.Id] = c;
            }
            return d;
        }

        /// <summary>
        /// The visible meshes: every node 0x823 (name[64], i32 object, parent, children, material, flags, float[16]) whose
        /// object is a mesh chunk 0x800; nodes named "$..." (physics proxies) are left out.
        /// </summary>
        public static List<Part> Parts(byte[] b)
        {
            var chunks = Chunks(b);
            var world = World(b, chunks);
            var parts = new List<Part>();
            foreach (var c in chunks.Values)
            {
                if (c.Type != Node) continue;
                int at = c.Offset + 16;
                string name = Text(b, at, 64);
                int obj = BitConverter.ToInt32(b, at + 64);
                if (name.StartsWith("$") || !chunks.TryGetValue(obj, out var mesh) || mesh.Type != Mesh) continue;
                var p = ReadMesh(b, chunks, mesh);
                if (p == null) continue;
                p.Node = name;
                Array.Copy(world[c.Id], p.Matrix, 16);
                parts.Add(p);
            }
            return parts;
        }

        /// <summary>The nodes without a mesh (helpers such as a gun's "fire" muzzle points): name and position in file space.</summary>
        public static List<(string name, float x, float y, float z)> Helpers(byte[] b)
        {
            var chunks = Chunks(b);
            var world = World(b, chunks);
            var r = new List<(string, float, float, float)>();
            foreach (var c in chunks.Values)
            {
                if (c.Type != Node) continue;
                int at = c.Offset + 16;
                string name = Text(b, at, 64);
                int obj = BitConverter.ToInt32(b, at + 64);
                if (name.StartsWith("$") || chunks.TryGetValue(obj, out var mesh) && mesh.Type == Mesh) continue;
                var w = world[c.Id];
                r.Add((name, w[12], w[13], w[14]));
            }
            return r;
        }

        /// <summary>
        /// Node to file space of every node (row vectors: local * parent * ...). Each node's matrix is relative to its parent
        /// node (int at +68, -1 for none) with its translation in centimetres: a gun barrel hangs under its recoil helper,
        /// which sits at the gun's muzzle.
        /// </summary>
        static Dictionary<int, float[]> World(byte[] b, Dictionary<int, Chunk> chunks)
        {
            var local = new Dictionary<int, (int parent, float[] m)>();
            foreach (var c in chunks.Values)
            {
                if (c.Type != Node) continue;
                int at = c.Offset + 16;
                var m = new float[16];
                for (int i = 0; i < 16; i++) m[i] = BitConverter.ToSingle(b, at + 84 + i * 4);
                for (int i = 12; i < 15; i++) m[i] /= 100f;
                m[3] = m[7] = m[11] = 0;
                m[15] = 1;
                local[c.Id] = (BitConverter.ToInt32(b, at + 68), m);
            }
            var world = new Dictionary<int, float[]>();
            foreach (var kv in local)
            {
                var w = kv.Value.m;
                int up = kv.Value.parent;
                for (int depth = 0; depth < 64 && local.TryGetValue(up, out var parent); depth++)
                {
                    w = Multiply(w, parent.m);
                    up = parent.parent;
                }
                world[kv.Key] = w;
            }
            return world;
        }

        static float[] Multiply(float[] a, float[] c)
        {
            var r = new float[16];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    for (int k = 0; k < 4; k++) r[i * 4 + j] += a[i * 4 + k] * c[k * 4 + j];
            return r;
        }

        /// <summary>
        /// Mesh 0x800: i32 flags, flags, vertices, indices, subsets, subsets chunk, morph chunk, then the stream chunks
        /// (positions, normals, uvs, colours, colours 2, indices, tangents, ...).
        /// </summary>
        static Part ReadMesh(byte[] b, Dictionary<int, Chunk> chunks, Chunk mesh)
        {
            int at = mesh.Offset + 16;
            int F(int i) => BitConverter.ToInt32(b, at + i * 4);
            int subsets = F(5), positions = F(7), normals = F(8), uvs = F(9), indices = F(12);
            if (!chunks.ContainsKey(positions) || !chunks.ContainsKey(indices)) return null;
            var p = new Part { Positions = Floats(b, chunks[positions], 3) };
            int n = p.VertexCount;
            p.Normals = chunks.ContainsKey(normals) ? Floats(b, chunks[normals], 3) : null;
            if (p.Normals != null && p.Normals.Length != n * 3) p.Normals = null;
            p.Uvs = chunks.ContainsKey(uvs) ? Floats(b, chunks[uvs], 2) : new float[n * 2];
            if (p.Uvs.Length != n * 2) p.Uvs = new float[n * 2];
            p.Indices = Indices(b, chunks[indices]);
            if (chunks.TryGetValue(subsets, out var s))
            {
                int count = BitConverter.ToInt32(b, s.Offset + 20);
                for (int i = 0; i < count; i++)
                {
                    int sa = s.Offset + 32 + i * 36;
                    p.Subsets.Add(new Subset
                    {
                        FirstIndex = BitConverter.ToInt32(b, sa), IndexCount = BitConverter.ToInt32(b, sa + 4),
                        Material = BitConverter.ToInt32(b, sa + 16)
                    });
                }
            }
            if (p.Subsets.Count == 0) p.Subsets.Add(new Subset { IndexCount = p.Indices.Length });
            foreach (var sub in p.Subsets)
                if (sub.FirstIndex < 0 || sub.FirstIndex + sub.IndexCount > p.Indices.Length) throw new InvalidDataException("subset outside the indices");
            foreach (int i in p.Indices) if (i < 0 || i >= n) throw new InvalidDataException("index outside the vertices");
            return p;
        }

        /// <summary>Data stream 0x800: header, u32 flags, type, count, bytes per element, 8 reserved, then the data.</summary>
        static (int count, int size, int data) Stream(byte[] b, Chunk c)
        {
            int count = BitConverter.ToInt32(b, c.Offset + 24), size = BitConverter.ToInt32(b, c.Offset + 28);
            int data = c.Offset + 40;
            if (count < 0 || size <= 0 || data + (long)count * size > b.Length) throw new InvalidDataException("stream outside the file");
            return (count, size, data);
        }

        /// <summary>Float or half-float vectors of <paramref name="width"/> components (extra components are dropped).</summary>
        static float[] Floats(byte[] b, Chunk c, int width)
        {
            var (count, size, data) = Stream(b, c);
            var r = new float[count * width];
            bool half = size < width * 4;
            for (int i = 0; i < count; i++)
                for (int k = 0; k < width; k++)
                    r[i * width + k] = half ? Half(BitConverter.ToUInt16(b, data + i * size + k * 2)) : BitConverter.ToSingle(b, data + i * size + k * 4);
            return r;
        }

        static int[] Indices(byte[] b, Chunk c)
        {
            var (count, size, data) = Stream(b, c);
            var r = new int[count];
            for (int i = 0; i < count; i++) r[i] = size == 2 ? BitConverter.ToUInt16(b, data + i * 2) : BitConverter.ToInt32(b, data + i * 4);
            return r;
        }

        /// <summary>
        /// Compiled bones 0x800: 32 reserved bytes after the header, then 584-byte records: u32 controller, two 104-byte
        /// physics records, f32 mass, world-to-bone 3x4, bone-to-world 3x4, name[256], i32 limb, parent offset (0 none),
        /// children count, children offset.
        /// </summary>
        public static List<Bone> Bones(byte[] b)
        {
            foreach (var c in Chunks(b).Values)
            {
                if (c.Type != CompiledBones) continue;
                int count = (c.Size - 48) / 584;
                var bones = new List<Bone>(count);
                for (int i = 0; i < count; i++)
                {
                    int at = c.Offset + 48 + i * 584;
                    var bone = new Bone { Name = Text(b, at + 312, 256), Controller = BitConverter.ToUInt32(b, at) };
                    for (int k = 0; k < 12; k++) bone.BoneToModel[k] = BitConverter.ToSingle(b, at + 264 + k * 4);
                    int parent = BitConverter.ToInt32(b, at + 572);
                    bone.Parent = parent == 0 ? -1 : i + parent;
                    if (bone.Parent >= count) bone.Parent = -1;
                    bones.Add(bone);
                }
                return bones;
            }
            throw new InvalidDataException("no compiled bones");
        }

        static string Text(byte[] b, int at, int max)
        {
            int n = 0;
            while (n < max && at + n < b.Length && b[at + n] != 0) n++;
            return Encoding.ASCII.GetString(b, at, n);
        }

        public static float Half(ushort h)
        {
            int sign = (h >> 15) & 1, exp = (h >> 10) & 31, mant = h & 1023;
            float v = exp == 0 ? mant / 1024f * (1f / 16384f) : exp == 31 ? float.PositiveInfinity : (1 + mant / 1024f) * (float)Math.Pow(2, exp - 15);
            return sign != 0 ? -v : v;
        }
    }

    /// <summary>A DDS texture as stored in the MechWarrior Online archives (DXT1, DXT5, ATI1/BC4, ATI2/BC5, BC7).</summary>
    public sealed class DdsImage
    {
        public int Width, Height, Mips;
        /// <summary>"DXT1", "DXT5", "BC4", "BC5", "BC7" or the unsupported FourCC.</summary>
        public string Format;
        public int DataOffset;
        public byte[] Bytes;

        public int BlockBytes => Format == "DXT1" || Format == "BC4" ? 8 : 16;
        public bool Supported => Format == "DXT1" || Format == "DXT5" || Format == "BC4" || Format == "BC5" || Format == "BC7";

        public static DdsImage Read(byte[] b)
        {
            if (b == null || b.Length < 128 || Encoding.ASCII.GetString(b, 0, 4) != "DDS ") throw new InvalidDataException("not a DDS file");
            var d = new DdsImage
            {
                Height = BitConverter.ToInt32(b, 12), Width = BitConverter.ToInt32(b, 16),
                Mips = Math.Max(1, BitConverter.ToInt32(b, 28)), Bytes = b, DataOffset = 128
            };
            string four = Encoding.ASCII.GetString(b, 84, 4);
            if (four == "DX10")
            {
                int dxgi = BitConverter.ToInt32(b, 128);
                d.DataOffset = 148;
                four = dxgi == 71 || dxgi == 72 ? "DXT1" : dxgi == 77 || dxgi == 78 ? "DXT5" : dxgi == 80 ? "BC4" :
                       dxgi == 83 ? "BC5" : dxgi == 98 || dxgi == 99 ? "BC7" : "DXGI" + dxgi;
            }
            else if (four == "ATI2" || four == "BC5U") four = "BC5";
            else if (four == "ATI1" || four == "BC4U") four = "BC4";
            d.Format = four;
            // Keep only the mips the file really holds.
            int mips = 0;
            long at = d.DataOffset;
            for (int m = 0; m < d.Mips; m++)
            {
                long size = d.MipSize(m);
                if (at + size > b.Length) break;
                at += size;
                mips++;
            }
            d.Mips = Math.Max(1, mips);
            return d;
        }

        public long MipSize(int mip)
        {
            int w = Math.Max(1, Width >> mip), h = Math.Max(1, Height >> mip);
            return (long)Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * BlockBytes;
        }

        /// <summary>The data from mip <paramref name="first"/> to the last one.</summary>
        public byte[] Data(int first)
        {
            long at = DataOffset, size = 0;
            for (int m = 0; m < first; m++) at += MipSize(m);
            for (int m = first; m < Mips; m++) size += MipSize(m);
            var r = new byte[size];
            Buffer.BlockCopy(Bytes, (int)at, r, 0, (int)size);
            return r;
        }
    }
}
