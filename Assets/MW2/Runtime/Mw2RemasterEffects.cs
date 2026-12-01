using System.Collections.Generic;
using UnityEngine;

namespace MW2
{
    /// <summary>Bounded cosmetic marks and dust. No colliders, damage calls, game RNG, or weapon timing changes.</summary>
    internal sealed class Mw2RemasterEffects : MonoBehaviour
    {
        sealed class Mark
        {
            internal Transform Transform, Follow;
            internal Collider Source;
            internal Vector3 LocalPosition;
            internal Quaternion LocalRotation;
            internal Renderer Renderer, SourceRenderer;
            internal Mesh Mesh;
            internal float Born, Heat;
        }
        static Mw2RemasterEffects host;
        readonly List<Mark> marks = new List<Mark>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        Material material;
        ParticleSystem dust;
        int stepSide;
        static bool failed;

        static Mw2RemasterEffects Get()
        {
            if (host != null) return host;
            var shader = Shader.Find("MW2/SurfaceMark");
            if (shader == null || !shader.isSupported) return null;
            host = new GameObject("Remaster cosmetic effects").AddComponent<Mw2RemasterEffects>();
            DontDestroyOnLoad(host.gameObject);
            host.material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return host;
        }

        internal static void Clear()
        {
            if (host != null)
            {
                foreach (var mark in host.marks) if (mark.Renderer != null) mark.Renderer.enabled = false;
                if (host.dust != null) host.dust.gameObject.SetActive(false);
                Destroy(host.gameObject);
            }
            host = null;
            failed = false;
        }

        internal static void Impact(Vector3 point, Vector3 towardsSource, Collider collider, string weapon)
        {
            if (failed || !Mw2Remaster.Enabled || !Mw2Remaster.DamageMarks) return;
            var random = UnityEngine.Random.state;
            try { ImpactCore(point, towardsSource, collider, weapon); }
            catch (System.Exception e) { failed = true; Debug.LogWarning("Remaster cosmetic impact disabled: " + e.Message); }
            finally { UnityEngine.Random.state = random; }
        }

        static void ImpactCore(Vector3 point, Vector3 towardsSource, Collider collider, string weapon)
        {
            if (!Mw2Remaster.Enabled || !Mw2Remaster.DamageMarks || collider == null) return;
            var h = Get(); if (h == null) return;
            Vector3 normal = towardsSource.sqrMagnitude > 1e-8f ? towardsSource.normalized : Vector3.up;
            // Combat reports intersections with native model spheres, which can lie in empty space.
            // A cosmetic mark requires an actual rendered mesh surface along the incoming shot.
            if (!(collider is MeshCollider source) || source.sharedMesh == null || !source.sharedMesh.isReadable) return;
            float reach = Mathf.Max(2,collider.bounds.size.magnitude + .1f);
            Mesh surfaceMesh=source.sharedMesh; Transform surfacePose=source.transform;
            var cosmeticRay=new Ray(point+normal*reach,-normal);
            if(Mw2PantherRemodel.HasVisualSurface(source))
            {
                // Test the visible geometry first, including details outside the old surface and real gaps.
                if(!Mw2PantherRemodel.VisualSurface(source,cosmeticRay,reach*2,out surfaceMesh,out surfacePose,out point,out normal)) return;
            }
            else
            {
                if(!collider.Raycast(cosmeticRay,out var hit,reach*2)) return;
                point=hit.point;normal=hit.normal;
            }
            var rotation = Quaternion.LookRotation(-normal);
            var patch = SurfacePatch(surfaceMesh,surfacePose,point,rotation);
            if (patch == null) return;
            while (h.marks.Count >= Mw2Remaster.MaxMarks)
            { if (h.marks[0].Transform != null) Destroy(h.marks[0].Transform.gameObject); Destroy(h.marks[0].Mesh); h.marks.RemoveAt(0); }
            var go = new GameObject("Cosmetic scorch");
            go.AddComponent<MeshFilter>().sharedMesh = patch;
            go.name = "Cosmetic scorch";
            go.transform.SetPositionAndRotation(point + normal * .004f, rotation);

            // Keep visual renderers OUTSIDE the unit tree: targeting and section bounds
            // enumerate that tree. Follow the hit part without changing those enumerations.
            go.transform.SetParent(h.transform, true);
            var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = h.material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            bool hot = !string.IsNullOrEmpty(weapon) && (weapon.ToUpperInvariant().Contains("LAS") || weapon.ToUpperInvariant().Contains("PPC"));
            h.block.SetColor("_Color", new Color(.025f, .021f, .018f, .7f));
            h.block.SetFloat("_Heat", hot ? 1 : .25f);
            renderer.SetPropertyBlock(h.block);
            h.marks.Add(new Mark { Transform = go.transform, Follow = surfacePose, Source = collider,
                LocalPosition = surfacePose.InverseTransformPoint(go.transform.position),
                LocalRotation = Quaternion.Inverse(surfacePose.rotation) * go.transform.rotation,
                Mesh = patch, Renderer = renderer, SourceRenderer = collider.GetComponent<Renderer>(), Born = Time.unscaledTime, Heat = hot ? 1 : .25f });
        }

        // Clip the scorch footprint to coplanar source triangles. A free quad would overhang thin armor.
        static Mesh SurfacePatch(Mesh mesh, Transform surfacePose, Vector3 point, Quaternion rotation)
        {
            var input = mesh.vertices; var triangles = mesh.triangles;
            var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var indices = new List<int>();
            var inverse = Quaternion.Inverse(rotation);
            for (int at=0;at<triangles.Length;at+=3)
            {
                var polygon = new List<Vector3>(3);
                for (int corner=0;corner<3;corner++)
                    polygon.Add(inverse*(surfacePose.TransformPoint(input[triangles[at+corner]])-point));
                if (Mathf.Abs(polygon[0].z)>.025f || Mathf.Abs(polygon[1].z)>.025f || Mathf.Abs(polygon[2].z)>.025f) continue;
                for (int plane=0;plane<4 && polygon.Count>0;plane++)
                {
                    var clipped = new List<Vector3>();
                    for (int i=0;i<polygon.Count;i++)
                    {
                        var a=polygon[i]; var b=polygon[(i+1)%polygon.Count];
                        float da=.325f-(plane<2 ? a.x : a.y)*(plane%2==0 ? 1 : -1);
                        float db=.325f-(plane<2 ? b.x : b.y)*(plane%2==0 ? 1 : -1);
                        if (da>=0) clipped.Add(a);
                        if ((da>=0)!=(db>=0)) clipped.Add(Vector3.LerpUnclamped(a,b,da/(da-db)));
                    }
                    polygon=clipped;
                }
                if (polygon.Count<3) continue;
                int first=vertices.Count;
                foreach(var v in polygon) { vertices.Add(v); uv.Add(new Vector2(v.x/.65f+.5f,v.y/.65f+.5f)); }
                for(int i=1;i<polygon.Count-1;i++) { indices.Add(first); indices.Add(first+i); indices.Add(first+i+1); }
            }
            if (indices.Count==0) return null;
            var result=new Mesh { name="Scorch clipped to armor" };
            result.SetVertices(vertices); result.SetUVs(0,uv); result.SetTriangles(indices,0); result.RecalculateBounds();
            return result;
        }

        internal static void Step(Transform unit)
        {
            if (failed || !Mw2Remaster.Enabled || !Mw2Remaster.FootDust) return;
            var random = UnityEngine.Random.state;
            try { StepCore(unit); }
            catch (System.Exception e) { failed = true; Debug.LogWarning("Remaster cosmetic dust disabled: " + e.Message); }
            finally { UnityEngine.Random.state = random; }
        }

        static void StepCore(Transform unit)
        {
            if (!Mw2Remaster.Enabled || !Mw2Remaster.FootDust || unit == null) return;
            var camera = Camera.main;
            if (camera == null || (camera.transform.position - unit.position).sqrMagnitude > 180 * 180) return;
            var h = Get(); if (h == null) return;
            if (h.dust == null)
            {
                h.dust = new GameObject("Cosmetic foot dust").AddComponent<ParticleSystem>();
                h.dust.transform.SetParent(h.transform, false);
                h.dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = h.dust.main; main.loop = false; main.playOnAwake = false; main.maxParticles = 96;
                main.simulationSpace = ParticleSystemSimulationSpace.World; main.startLifetime = 1.4f; main.gravityModifier = -.025f;
                var emission = h.dust.emission; emission.enabled = false;
                var shape = h.dust.shape; shape.enabled = false;
                var fade = h.dust.colorOverLifetime; fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.white,0), new GradientColorKey(Color.white,1) },
                    new[] { new GradientAlphaKey(0,0), new GradientAlphaKey(.8f,.15f), new GradientAlphaKey(0,1) });
                fade.color = gradient;
                var renderer = h.dust.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial = h.material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                h.dust.useAutoRandomSeed = false; h.dust.randomSeed = 7193;
            }
            Vector3 foot = unit.position + unit.right * ((h.stepSide++ & 1) == 0 ? -.8f : .8f);
            foot.y = Mw2Ground.Height(foot) + .08f;
            Color dustColor = Mw2Remaster.ActiveBiome == 3 ? new Color(.72f,.79f,.84f,.12f) :
                Mw2Remaster.ActiveBiome == 2 ? new Color(.52f,.43f,.28f,.12f) :
                Mw2Remaster.ActiveBiome == 1 ? new Color(.3f,.3f,.31f,.12f) : new Color(.35f,.31f,.25f,.12f);
            for (int i = 0; i < 7; i++)
            {
                float angle = i * 2.39996f;
                h.dust.Emit(new ParticleSystem.EmitParams { position = foot + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .3f,
                    velocity = new Vector3(Mathf.Cos(angle) * .7f, .25f + i * .04f, Mathf.Sin(angle) * .7f),
                    startSize = .6f + i * .08f, startLifetime = 1.2f + i * .08f,
                    startColor = dustColor, randomSeed = (uint)(i + 19) }, 1);
            }
            h.dust.Play();
        }

        void Update()
        {
            if (!Mw2Remaster.Enabled) { Clear(); return; }
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                var mark = marks[i];
                float age = Time.unscaledTime - mark.Born;
                if (mark.Transform == null || mark.Follow == null || age > Mw2Remaster.MarkLife)
                { if (mark.Transform != null) Destroy(mark.Transform.gameObject); Destroy(mark.Mesh); marks.RemoveAt(i); continue; }
                block.SetColor("_Color", new Color(.025f, .021f, .018f, Mathf.Clamp01((Mw2Remaster.MarkLife-age)/4) * .7f));
                block.SetFloat("_Heat", mark.Heat * Mathf.Exp(-age * 1.1f));
                mark.Renderer.SetPropertyBlock(block);
            }
        }
        void OnEnable() => Camera.onPreCull += FollowParts;
        void OnDisable() => Camera.onPreCull -= FollowParts;
        void FollowParts(Camera camera)
        {
            foreach (var mark in marks)
            {
                if (mark.Transform == null || mark.Follow == null || mark.Renderer == null) continue;
                mark.Renderer.enabled = mark.Source != null && mark.Source.enabled && mark.Follow.gameObject.activeInHierarchy &&
                    (mark.SourceRenderer == null || (mark.SourceRenderer.enabled && !mark.SourceRenderer.forceRenderingOff));
                mark.Transform.SetPositionAndRotation(mark.Follow.TransformPoint(mark.LocalPosition), mark.Follow.rotation * mark.LocalRotation);
            }
        }
        void OnDestroy()
        {
            foreach (var mark in marks) { if (mark.Transform != null) Destroy(mark.Transform.gameObject); if (mark.Mesh != null) Destroy(mark.Mesh); }
            marks.Clear();
            if (material != null) Destroy(material);
            if (host == this) host = null;
        }
    }
}
