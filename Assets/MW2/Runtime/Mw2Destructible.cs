using System;
using System.Collections.Generic;
using UnityEngine;

namespace MW2
{
    /// <summary>
    /// Destructible scenery object from a GT chunk: takes "Strength" points of damage, then hides the intact model and
    /// shows its replacement object (GT +2, hidden from the start, moved to the intact object's pose: 0x1005f301). The objective mask ties it to MTBL orders with the same bit.
    /// Damage rules are a stand-in until the engine's structure damage code is ported.
    /// GT record fields used by targeting (0x10066c17 / 0x10067406 / 0x10067668): +0 flags, +2 identifying teams,
    /// +0xC affiliation (side through Gt_Side 0x1002a7dc), +0x10 model radius, +0x14 name, +0x2A contents.
    /// </summary>
    public class Mw2Destructible : MonoBehaviour
    {
        /// <summary>GT records in load order (index of FUN_10070e0e 0x10070e0e, DAT_1025f3e0 + index * 0x40).</summary>
        public static readonly List<Mw2Destructible> All = new List<Mw2Destructible>();

        public string File;
        public string DisplayName;
        [Tooltip("GT +0x2A (chunk +0x2E): the text Hud_DrawTargetText 0x10065990 shows after inspecting it with I.")]
        public string Contents;
        public int ObjectiveMask;
        [Tooltip("GT +0 flags from the chunk (0x400 targetable / on radar, 0x800 never a player target, 0x1000 any range).")]
        public int Flags;
        [Tooltip("Gt_Side 0x1002a7dc: side of the AFFL affiliation (0 player's side, 1 enemy, 2 neutral / none).")]
        public int Side = 2;
        [Tooltip("Load order of the GT (its index in DAT_1025f3e0).")]
        public int Index;
        [Tooltip("GT +0x10: radius of the intact model (+0x40, AfterWorldLoader 0x100739f9), metres.")]
        public float Radius;
        [Tooltip("Model +0x28: the intact model's bounding-box centre in the space of BoundsFrame (Model_ComputeBounds 0x10003efa).")]
        public Vector3 BoundsCentre;
        [Tooltip("The transform of the intact model's mesh; null when the node shows no model (FUN_1005fc1d gives 0).")]
        public Transform BoundsFrame;
        public float Strength = 25;
        public int ModelType;           // OBJ flags & 0xf0 of the GT node (model +2), 0xb0 = falls at any damage
        public bool Destroyed;
        [Tooltip("GT +2: the replacement object, hidden until destruction (FUN_1005f27b 0x1005f27b).")]
        public Transform Replacement;
        public Renderer[] Debris = new Renderer[0];
        [Tooltip("Explosion chunk nodes (GT flag 0x8000) under the replacement: thrown as debris on destruction.")]
        public Transform[] Chunks = new Transform[0];
        [Tooltip("The meshes of the chunk nodes, one per POLY object, each thrown as its own piece.")]
        public Transform[] ChunkPieces = new Transform[0];
        [Tooltip("Each piece's pivot (the articulated object's last vertex) in its mesh space: the debris object's origin.")]
        public Vector3[] ChunkPivots = new Vector3[0];
        /// <summary>GT +2: teams that have identified it (bit = team), set with the flag 0x20 by 0x10067668.</summary>
        [NonSerialized] public int IdentifiedTeams;

        /// <summary>GT +0 as the engine sees it: the chunk flags, 0x4 once destroyed (0x1005f301), 0x20 once identified.</summary>
        public int GtFlags => Flags | (Destroyed ? 4 : 0) | (IdentifiedTeams != 0 ? 0x20 : 0);

        /// <summary>
        /// Node_Position 0x1005fc4f: the world centre of the node model's bounds (+0x34, FUN_10004acc 0x10004acc), or the
        /// node's world position (Node_GetWorldPos) when it shows no model. Every user of a GT's position in the original
        /// goes through it or through Model_GetBounds 0x10003c5e (the same +0x34): Target_CheckGt 0x10067406 (target
        /// position +0xc8, distances +0xc0 / +0xc4, bearing +0xd4 for the HUD, radar, compass and AI), Hud_DrawGtBracket
        /// 0x100340ef, Map_DrawUnits 0x1004ff5a, AI_NavsAround 0x1000b101, Objective_LeaderReached 0x10040a04,
        /// FUN_10040c74, Shot_Home 0x10011a5e and the area damage 0x10012d1a.
        /// </summary>
        public Vector3 Position => BoundsFrame != null ? BoundsFrame.TransformPoint(BoundsCentre) : transform.position;

        void OnEnable() { if (!All.Contains(this)) All.Add(this); All.Sort((a, b) => a.Index.CompareTo(b.Index)); }
        void OnDestroy() => All.Remove(this);

        /// <summary>
        /// Building_Damage 0x10013010: a destroyed GT (+0 & 4) or one whose strength +8 is 0 takes no damage; otherwise
        /// +8 -= _ftol(damage) (0x100865dc, truncation toward zero), or +8 = 0 at once when the damaged model's type
        /// (+2 & 0xf0) is 0xb0; at 0 or below it is destroyed and Effect_StartAt 0x10011e0b starts at
        /// <paramref name="point"/> effect 0xd (type 0xb0) or 3 then 0x20b (explosion, then debris pieces) with the
        /// damaging unit as the source. Area damage (0x10012d1a) passes ticks * damage per tick every update, so a
        /// fraction below 1 does nothing, as in the original. The point: the shot's hit (Shot_Move 0x10010f40), else the
        /// world centre of the model's bounds (area damage 0x10012d1a, a bump FUN_100353af). No shipped scene has a
        /// 0xb0 node (all 78 SCN1 checked); custom scenes may.
        /// </summary>
        public void ApplyDamage(float damage, Mw2MechCombat source, Vector3? point = null)
        {
            if (Destroyed || Strength == 0) return;
            bool fragile = ModelType == 0xb0;
            if (fragile) Strength = 0;
            else Strength -= (int)damage;
            if (Strength > 0) return;
            Strength = 0;
            var at = point ?? Position;
            var effects = Mw2Effects.Instance;
            if (effects != null)
            {
                if (fragile) effects.Spawn(0xd, at, null, null, source);
                else
                {
                    effects.Spawn(3, at, null, null, source);
                    effects.Spawn(0x20b, at, null, null, source);
                }
            }
            CountDestroyed(source);
            DestroyGt(source != null ? $" by {source.DisplayName}" : "");
        }

        /// <summary>
        /// Net_ApplySnapshot 0x1002257b: a GT another player reports destroyed goes straight to Gt_CountDestroyed (no
        /// Building_Damage, so no strength check and no explosion).
        /// </summary>
        public void NetDestroy()
        {
            if (Destroyed) return;
            Strength = 0;
            CountDestroyed(null);
            DestroyGt("");
        }

        /// <summary>
        /// FUN_1005f301 0x1005f301 for this GT, then the FUN_1005f52b 0x1005f52b pass that FUN_1005f481 0x1005f481 runs
        /// after it: every scene node whose parent node carries 0x200 (destroyed) and which itself lacks it gets
        /// FUN_1005f301 too, so a GT node placed under a destroyed GT node is destroyed with it (GT +0 |= 4, its own
        /// replacement shown). Hiding alone left it Destroyed = false, invisible and without colliders: SIG1's four
        /// sig1are1 s-1apgls GTs sit under the Control Tower node 10, so destroying the tower first made the mandatory
        /// air-field order unreachable. The cascade calls neither FUN_10012e9d's statistics nor its 0x40 hook.
        /// The single index-ordered pass of 1005f52b reaches deeper GTs at once only when their parents precede them;
        /// this recursion reaches them at once in every case (the next pass of the original would finish the rest).
        /// </summary>
        void DestroyGt(string cause)
        {
            Destroyed = true;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            // FUN_1005f301 0x1005f301: the replacement takes the intact object's matrix (a moving car leaves its wreck
            // where it was hit) and becomes visible.
            if (Replacement != null) Replacement.SetPositionAndRotation(transform.position, transform.rotation);
            foreach (var r in Debris) if (r != null) r.enabled = true;
            ThrowChunks();
            Debug.Log($"MW2: {DisplayName} ({File}) destroyed{cause}");
            for (int i = 0; i < transform.childCount; i++)
                if (transform.GetChild(i).TryGetComponent<Mw2Destructible>(out var child) && !child.Destroyed)
                    child.DestroyGt($" with its parent {DisplayName}");
        }

        /// <summary>
        /// Explosion chunks. Once the replacement shows, Scene_PropagateNodeFlags 0x1005f52b reaches its hidden child
        /// whose GT record has flag 0x8000. Scene_LoadObjectModel 0x1005f729 loads it only when Explosion chunks is on
        /// (DAT_1009fc4c, its only reader) and the debris pool has a free slot (FUN_10014ac0 0x10014ac0); otherwise it
        /// stays hidden. A loaded one goes at once to Part_ThrowTree 0x10014e39 (callback FUN_1006037f) and its node is
        /// freed (FUN_100602e6): every articulated object (0x2000) of its POLY is a sibling object under the
        /// replacement (Poly_ReadObject 0x10073d2f -> FUN_1005a490 0x14), so each piece flies apart through Part_Throw
        /// 0x10014cd0 (debris kind 2, no smoke, 16 hit points, removed after 0x712 ticks), hidden when no record or
        /// slot is free. The port's pieces are the node and its "name_k" mesh children, thrown children first as the
        /// recursion does. Gt_Destroy 0x1005f481 also tests the replacement's own GT record for 0x8000; no shipped
        /// replacement node has a GT record (the test then reads outside the table), so that branch is not ported.
        /// </summary>
        void ThrowChunks()
        {
            var fx = Mw2Effects.Instance;
            if (Chunks.Length == 0 || !Mw2Options.ExplosionChunks || fx == null || fx.DebrisPoolFull) return;
            for (int i = 0; i < ChunkPieces.Length; i++)
            {
                var piece = ChunkPieces[i];
                if (piece == null || !piece.TryGetComponent<MeshRenderer>(out var renderer) ||
                    !piece.TryGetComponent<MeshFilter>(out var mesh) || mesh.sharedMesh == null) continue;
                // Poly_ReadObject 0x10073d2f places the object at the pivot (FUN_1005a79b): the piece turns about it.
                var origin = new GameObject(piece.name + " debris").transform;
                origin.SetPositionAndRotation(piece.TransformPoint(i < ChunkPivots.Length ? ChunkPivots[i] : mesh.sharedMesh.bounds.center), piece.rotation);
                origin.SetParent(piece.parent, true);
                piece.SetParent(origin, true);
                renderer.enabled = true;
                if (piece.TryGetComponent<MeshCollider>(out var collider)) collider.enabled = true;
                var centre = origin.InverseTransformPoint(piece.TransformPoint(mesh.sharedMesh.bounds.center));
                if (fx.ThrowPart(origin, null, Mw2LodGroup.Radius(mesh.sharedMesh), centre)) continue;
                renderer.enabled = false;   // FUN_10014eb1: no record or debris slot free
                if (collider != null) collider.enabled = false;
            }
        }

        /// <summary>
        /// FUN_10012e9d 0x10012e9d, statistics DAT_101fd6e0: a structure destroyed by the player counts in +0xd/+0xf/+0x11,
        /// one destroyed by a member of the player's team in +0x24/+0x26/+0x28, by Gt_Side.
        /// </summary>
        void CountDestroyed(Mw2MechCombat source)
        {
            if (source == null) return;
            if (Side == 1) source.EnemyOtherKills++;     // port addition: pilot progress mod
            var stats = Mw2MissionDirector.Stats;
            if (source.IsPlayer)
                stats.AddBySide(Side, Formats.CombatCareer.FriendlyBldgKills, Formats.CombatCareer.EnemyBldgKills,
                                Formats.CombatCareer.NeutralBldgKills);
            var player = Mw2MechCombat.PlayerUnit;
            if (player != null && source.Team == player.Team)
                stats.AddBySide(Side, Formats.CombatCareer.StarFriendlyBldgKills, Formats.CombatCareer.StarEnemyBldgKills,
                                Formats.CombatCareer.StarNeutralBldgKills);
        }
    }
}
