using System;

namespace MW2.Formats
{
    /// <summary>
    /// The scene segment of Mech_Collide 0x10034470, in model units. The segment runs from the old origin (+0x50..+0x58)
    /// along this update's move; FUN_100518ee sets its length with the approximate norm FUN_100461fe and its direction
    /// as move / that length (0x1005190e). Before World_SegmentCast 0x10018cec it is lengthened by
    /// r = |dir.y| * MGEO[0] (+0xe00) + (1 - |dir.y|) * radius (+0xe1c) (0x100346b4..0x100346ff).
    /// On a hit (clipped length c, normal n): R = dir - 2 (n . dir) n; the velocity +0xe28..+0xe30 becomes
    /// R * -|saved velocity| / 4 (the saved +0xe34..+0xe3c, FUN_100461fe); the segment is set to c - r, and the
    /// rest L - (c - r) of the move, when positive, goes a quarter along R (0x100347e8..0x10034948).
    /// </summary>
    public static class MechSegmentResponse
    {
        public struct Segment
        {
            public AiLeadPoint.Vector Start, Direction;
            /// <summary>The FUN_100461fe length of the move (ebp-0x38).</summary>
            public float Length;
            /// <summary>The lengthening r.</summary>
            public float Radius;
            /// <summary>Length + Radius, the length cast against the scene.</summary>
            public float CastLength => Length + Radius;
        }

        /// <summary>0x100345df..0x1003467c: a move below 1e-7 in every component (DAT_10087eb0) casts nothing.</summary>
        public static bool TryBuild(AiLeadPoint.Vector start, AiLeadPoint.Vector move, float mgeo0, float radius, out Segment segment)
        {
            segment = default;
            if (Math.Abs(move.X) < 1e-7f && Math.Abs(move.Y) < 1e-7f && Math.Abs(move.Z) < 1e-7f) return false;
            float length = (float)MechSphereContact.Length(move.X, move.Y, move.Z);
            // 0x1005190e leaves the direction unset at length 0 (DAT_10088210); 0x10051a46 then does not move the end.
            if (!(length > 0f)) return false;
            var direction = new AiLeadPoint.Vector(move.X / length, move.Y / length, move.Z / length);
            float dy = Math.Abs(direction.Y);
            float r = mgeo0 * dy + (1f - dy) * radius;
            segment = new Segment { Start = start, Direction = direction, Length = length, Radius = r };
            return true;
        }

        /// <summary>0x1003907e..0x10039133: a hit whose normal y is above 0.7071 (DAT_10087f74), with the corrected feet within
        /// -10000..1000 units (DAT_10087f7c / DAT_10087f78) of World_GroundHeight, is a landing: no bump and no damage, the feet go
        /// to the ground; the horizontal position and the velocity stay those of the response.</summary>
        public static bool Lands(float normalY, float feetAboveGround) =>
            normalY > 0.7071f && feetAboveGround < 1000f && feetAboveGround > -10000f;

        /// <summary>The response to a hit at clipped length <paramref name="clipped"/> with normal <paramref name="normal"/>.</summary>
        public static void Respond(Segment s, float clipped, AiLeadPoint.Vector normal, AiLeadPoint.Vector saved,
            out AiLeadPoint.Vector position, out AiLeadPoint.Vector velocity)
        {
            var d = s.Direction;
            float k = normal.X * 2f * d.X + normal.Y * 2f * d.Y + normal.Z * 2f * d.Z;
            var reflected = new AiLeadPoint.Vector(d.X - k * normal.X, d.Y - k * normal.Y, d.Z - k * normal.Z);
            float speed = -(float)MechSphereContact.Length(saved.X, saved.Y, saved.Z) / 4f;
            velocity = new AiLeadPoint.Vector(reflected.X * speed, reflected.Y * speed, reflected.Z * speed);
            float length = clipped - s.Radius;
            position = new AiLeadPoint.Vector(length * d.X + s.Start.X, length * d.Y + s.Start.Y, length * d.Z + s.Start.Z);
            float rest = s.Length - length;
            if (rest > 0f)
                position = new AiLeadPoint.Vector(position.X + reflected.X * rest / 4f, position.Y + reflected.Y * rest / 4f,
                    position.Z + reflected.Z * rest / 4f);
        }
    }
}
