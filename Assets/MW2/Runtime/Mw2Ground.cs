using MW2.Formats;
using UnityEngine;

namespace MW2
{
    /// <summary>
    /// World_GroundHeight 0x100186b1: the height of the walkable surfaces (collision types 0 box top and 5 surface,
    /// height functions FUN_10017e21 / FUN_100183f8) under (x, z): the highest one within 1000 units of the given height,
    /// else the highest one below it, else 0 (_DAT_100871d8). Surfaces are found with a downward ray through the
    /// colliders built for those types (Mw2Surface).
    /// </summary>
    public static class Mw2Ground
    {
        const float Units = PolyModel.UnitsToMeters;
        static RaycastHit[] s_hits = new RaycastHit[32];

        /// <summary>Ground height in metres under <paramref name="point"/> (metres).</summary>
        public static float Height(Vector3 point) => Height(point, out _);

        /// <summary>The same with the normal of the chosen surface (DAT_100a66f0..f8), zero when there is none.</summary>
        public static float Height(Vector3 point, out Vector3 normal)
        {
            normal = Vector3.zero;
            int n = Cast(point);
            Vector3 nearNormal = Vector3.zero, belowNormal = Vector3.zero;
            float near = float.NegativeInfinity, below = float.NegativeInfinity;
            float tolerance = 1000f * Units;
            for (int i = 0; i < n; i++)
            {
                var h = s_hits[i];
                var surface = h.collider.GetComponentInParent<Mw2Surface>();
                if (surface == null || !surface.Walkable) continue;
                float y = h.point.y;
                if (y < point.y && y > below) { below = y; belowNormal = h.normal; }
                if (point.y < y + tolerance && y - tolerance < point.y && y > near) { near = y; nearNormal = h.normal; }
            }
            if (!float.IsNegativeInfinity(near)) { normal = nearNormal; return near; }
            if (!float.IsNegativeInfinity(below)) { normal = belowNormal; return below; }
            return 0f;
        }

        static int Cast(Vector3 point)
        {
            var from = new Vector3(point.x, Mathf.Max(point.y, 0f) + 10000f * Units + 1000f, point.z);
            // 100186b1 traverses every candidate. A full Unity buffer may have omitted
            // the only walkable surface, so retry with more space before filtering hits.
            while (true)
            {
                int n = Physics.RaycastNonAlloc(from, Vector3.down, s_hits, from.y + 20000f, Mw2HitPart.MovementMask,
                                                QueryTriggerInteraction.Ignore);
                if (n < s_hits.Length) return n;
                System.Array.Resize(ref s_hits, s_hits.Length * 2);
            }
        }

        /// <summary>DAT_100a66e4..ec: the normal left by the last polygon, box or sphere that any segment or height test hit.</summary>
        internal static Vector3 LastNormal;
        static int s_stamp;

        /// <summary>
        /// The query of Mech_UpdatePhysics 0x1003880d, surfaces in list order. Inside the rectangle of a type 5 object without a polygon
        /// under the point Quadtree_Height 0x1001ad58 answers height 0 and leaves the normal alone, so the unit gets the one of the
        /// last test (<paramref name="stale"/>) and the slope term acts on level ground near hills. Approximate: a cast here leaves the
        /// normal of its nearest hit, the original that of the last face it accepted; the grid cells of 0x10048690 are not modelled.
        /// </summary>
        internal static float UnitHeight(Vector3 point, out Vector3 normal, out bool stale)
        {
            normal = Vector3.zero; stale = false;
            int n = Cast(point), stamp = ++s_stamp;
            for (int i = 0; i < n; i++)
            {
                var surface = s_hits[i].collider.GetComponentInParent<Mw2Surface>();
                if (surface == null || !surface.Walkable) continue;
                float y = s_hits[i].point.y;
                if (surface.QueryStamp == stamp && surface.QueryY >= y) continue;
                surface.QueryStamp = stamp; surface.QueryY = y; surface.QueryNormal = s_hits[i].normal;
            }
            float near = float.NegativeInfinity, below = float.NegativeInfinity, tolerance = 1000f * Units;
            foreach (var surface in Mw2Surface.All)
            {
                float y = 0f; bool hole = false;
                if (surface.QueryStamp == stamp) { y = surface.QueryY; LastNormal = surface.QueryNormal; }
                else
                {
                    if (surface.CollisionType != 5 || surface.Shape == null || !surface.Shape.enabled) continue;
                    var b = surface.Shape.bounds;
                    if (point.x < b.min.x || point.x > b.max.x || point.z < b.min.z || point.z > b.max.z) continue;
                    hole = true;
                }
                if (float.IsNegativeInfinity(near) && y < point.y && y > below) { below = y; normal = LastNormal; stale = hole; }
                if (point.y < y + tolerance && y - tolerance < point.y && y > near) { near = y; normal = LastNormal; stale = hole; }
            }
            return !float.IsNegativeInfinity(near) ? near : !float.IsNegativeInfinity(below) ? below : 0f;
        }
    }
}
