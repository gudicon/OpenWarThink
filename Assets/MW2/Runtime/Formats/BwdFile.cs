using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MW2.Formats
{
    /// <summary>
    /// A BWD resource as a list of chunks, for writing a map: "BWD\0", u32 total size, u32 (kept as read), then chunks
    /// "tag[4], u32 length with the 8-byte head, body" as World_LoadChunks 0x10070e92 walks them. Bytes after the last
    /// whole chunk are kept, so a file of the game is written back byte for byte. Port addition (the original only reads).
    /// </summary>
    public sealed class BwdFile
    {
        public sealed class Chunk
        {
            public string Tag;
            public byte[] Body;
            public Chunk(string tag, byte[] body) { Tag = tag; Body = body; }
            public override string ToString() => $"{Tag} ({Body.Length})";
        }

        /// <summary>The u32 at +8 of the header (written as read; 0 for a new file).</summary>
        public uint HeaderWord;
        public readonly List<Chunk> Chunks = new List<Chunk>();
        /// <summary>Bytes after the last whole chunk (none in a file this class writes).</summary>
        public byte[] Tail = Array.Empty<byte>();
        /// <summary>The size at +4 as read; Write puts the real size there unless <see cref="KeepSize"/>.</summary>
        public uint StoredSize;
        public bool KeepSize;

        public static BwdFile Parse(byte[] d)
        {
            if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 3) != "BWD" || d[3] != 0)
                throw new InvalidDataException("not a BWD resource");
            var f = new BwdFile { StoredSize = BitConverter.ToUInt32(d, 4), HeaderWord = BitConverter.ToUInt32(d, 8) };
            int pos = 0xC;
            while (pos + 8 <= d.Length)
            {
                int length = BitConverter.ToInt32(d, pos + 4);
                if (length < 8 || pos + length > d.Length) break;
                var body = new byte[length - 8];
                Buffer.BlockCopy(d, pos + 8, body, 0, body.Length);
                f.Chunks.Add(new Chunk(Encoding.ASCII.GetString(d, pos, 4).TrimEnd('\0'), body));
                pos += length;
            }
            f.Tail = new byte[d.Length - pos];
            Buffer.BlockCopy(d, pos, f.Tail, 0, f.Tail.Length);
            f.KeepSize = f.StoredSize != d.Length;
            return f;
        }

        public byte[] Write()
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("BWD\0"));
            w.Write(0u);
            w.Write(HeaderWord);
            foreach (var c in Chunks)
            {
                if (c.Tag.Length == 0 || c.Tag.Length > 4) throw new InvalidDataException($"bad chunk tag '{c.Tag}'");
                var tag = new byte[4];
                Encoding.ASCII.GetBytes(c.Tag, 0, c.Tag.Length, tag, 0);
                w.Write(tag);
                w.Write(c.Body.Length + 8);
                w.Write(c.Body);
            }
            w.Write(Tail);
            w.Flush();
            var bytes = ms.ToArray();
            BitConverter.GetBytes(KeepSize ? StoredSize : (uint)bytes.Length).CopyTo(bytes, 4);
            return bytes;
        }

        // ---- chunk bodies ----

        /// <summary>
        /// An OBJ node (World_LoadObj 0x10070785, 52 bytes): +0 u16 node, +2 i16 parent (-1 none), +4 i16 collision type
        /// (-1 or out of 0..7 reads as 4), +6 i32 scale[3], +18 i32 rotation[3] (degrees 16.16), +30 i32 position[3]
        /// (model units, 1 cm), +42 u16 (Lod_Register's parameter), +44 u32 flags (0x800 ground tile), +48 u32 POLY id.
        /// </summary>
        public static byte[] Obj(int node, int parent, int collision, int px, int py, int pz, uint flags, int poly,
                                 int rx = 0, int ry = 0, int rz = 0, int scale = 1, ushort extra = 0)
        {
            var b = new byte[52];
            BitConverter.GetBytes((ushort)node).CopyTo(b, 0);
            BitConverter.GetBytes((short)parent).CopyTo(b, 2);
            BitConverter.GetBytes((short)collision).CopyTo(b, 4);
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(scale).CopyTo(b, 6 + i * 4);
            BitConverter.GetBytes(rx).CopyTo(b, 18); BitConverter.GetBytes(ry).CopyTo(b, 22); BitConverter.GetBytes(rz).CopyTo(b, 26);
            BitConverter.GetBytes(px).CopyTo(b, 30); BitConverter.GetBytes(py).CopyTo(b, 34); BitConverter.GetBytes(pz).CopyTo(b, 38);
            BitConverter.GetBytes(extra).CopyTo(b, 42);
            BitConverter.GetBytes(flags).CopyTo(b, 44);
            BitConverter.GetBytes((uint)poly).CopyTo(b, 48);
            return b;
        }

        /// <summary>An INCL body (FUN_100078be): i16 id (-1: the archive first, -2: a file beside the game), the name, NUL.</summary>
        public static byte[] Incl(string name, short id = -1)
        {
            var b = new byte[2 + name.Length + 1];
            BitConverter.GetBytes(id).CopyTo(b, 0);
            Encoding.ASCII.GetBytes(name, 0, name.Length, b, 2);
            return b;
        }
    }
}
