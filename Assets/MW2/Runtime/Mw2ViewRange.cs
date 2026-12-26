using System;
using System.Collections.Generic;
using MW2.Formats;
using UnityEngine;

namespace MW2
{
    /// <summary>
    /// The far limit of a mission: chunk VIEW of PLT1, near and far distance (World_LoadChunks 0x10070e92 ->
    /// DAT_1009e864 / DAT_1009e868), which becomes the camera's +0x40 (500 m in BET1, 800 m in most missions, 1000 m in SIG2).
    /// The scene pass 0x100560bf asks FUN_1006ad7b 0x1006ad7b about every node and skips the one whose model sphere
    /// (centre +0x34, radius +0x40 of Model_ComputeBounds 0x10003efa) lies wholly beyond it:
    /// |centre - camera| > far + radius. Of a node on the limit Render_Polygon 0x10056eb6 drops each polygon whose vertices
    /// all lie deeper than the far distance along the view axis (vertex +0x30 bit 2) and draws the others whole. The sky files are drawn before that pass with an unlimited far distance
    /// (DAT_100b0080 and the nodes 0x90, SecondRender 0x1001bd1e, 0x1001bea2), so they are never listed here.
    ///
    /// The limit belongs to a view, not to the object: the target window and the map look from their own cameras. The
    /// renderers are therefore hidden only while the main camera or a cockpit view window renders.
    /// Not covered: shells, thrown pieces and effects, the polygons of units (whole parts only), and the choice of map cells around the camera (0x10048150).
    /// </summary>
    public sealed class Mw2ViewRange : MonoBehaviour
    {
        [Serializable]
        public class Item
        {
            public Transform Node;
            /// <summary>Model centre in the node's space and radius, metres.</summary>
            public Vector3 Centre;
            public float Radius;
            public Renderer[] Renderers;
            [NonSerialized] public CutMesh[] Cuts;
        }

        /// <summary>A copy of one mesh of a node that shows only the polygons within the limit.</summary>
        public sealed class CutMesh
        {
            readonly MeshFilter _filter;
            readonly Mesh _whole;
            Mesh _cut;
            readonly Vector3[] _vertices;
            readonly int[][] _indices;
            readonly int[] _polygon;        // the polygon of each vertex: polygons do not share vertices
            readonly float[] _nearest;      // least depth of each polygon's vertices
            readonly bool[] _dropped;
            readonly int _polygons;
            bool _built;

            CutMesh(MeshFilter filter)
            {
                _filter = filter;
                _whole = filter.sharedMesh;
                _vertices = _whole.vertices;
                _indices = new int[_whole.subMeshCount][];
                var parent = new int[_vertices.Length];
                for (int i = 0; i < parent.Length; i++) parent[i] = i;
                int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
                for (int s = 0; s < _indices.Length; s++)
                {
                    var list = _indices[s] = _whole.GetIndices(s);
                    int n = Size(s);
                    for (int i = 0; i + n <= list.Length; i += n)
                        for (int k = 1; k < n; k++) parent[Root(list[i + k])] = Root(list[i]);
                }
                _polygon = new int[_vertices.Length];
                var numbers = new Dictionary<int, int>();
                for (int i = 0; i < _polygon.Length; i++)
                {
                    int root = Root(i);
                    if (!numbers.TryGetValue(root, out int number)) numbers[root] = number = numbers.Count;
                    _polygon[i] = number;
                }
                _polygons = numbers.Count;
                _nearest = new float[_polygons];
                _dropped = new bool[_polygons];
            }

            int Size(int sub)
            {
                var kind = _whole.GetTopology(sub);
                return kind == MeshTopology.Triangles ? 3 : kind == MeshTopology.Lines ? 2 : 1;
            }

            /// <summary>Null for a mesh that cannot be cut: a material task writes its colours into the shown mesh.</summary>
            public static CutMesh For(Renderer renderer)
            {
                if (renderer == null || renderer.TryGetComponent<Mw2MaterialTask>(out _)) return null;
                if (!renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return null;
                return new CutMesh(filter);
            }

            /// <summary>Puts the cut copy on the node; false when every polygon is within the limit.</summary>
            public bool Show(Vector3 origin, Vector3 forward, float far)
            {
                if (_filter == null || _filter.sharedMesh != _whole) return false;
                var t = _filter.transform;
                float start = Vector3.Dot(t.position - origin, forward);
                var axis = new Vector3(Vector3.Dot(t.TransformVector(Vector3.right), forward),
                    Vector3.Dot(t.TransformVector(Vector3.up), forward), Vector3.Dot(t.TransformVector(Vector3.forward), forward));
                for (int p = 0; p < _polygons; p++) _nearest[p] = float.MaxValue;
                for (int i = 0; i < _vertices.Length; i++)
                {
                    float depth = start + Vector3.Dot(_vertices[i], axis);
                    if (depth < _nearest[_polygon[i]]) _nearest[_polygon[i]] = depth;
                }
                bool any = false, changed = !_built;
                for (int p = 0; p < _polygons; p++)
                {
                    bool drop = _nearest[p] > far;
                    any |= drop;
                    if (drop == _dropped[p]) continue;
                    _dropped[p] = drop;
                    changed = true;
                }
                if (!any) return false;
                if (changed) Build();
                _filter.sharedMesh = _cut;
                return true;
            }

            void Build()
            {
                if (_cut == null) _cut = UnityEngine.Object.Instantiate(_whole);
                var left = new List<int>();
                for (int s = 0; s < _indices.Length; s++)
                {
                    left.Clear();
                    int n = Size(s);
                    var list = _indices[s];
                    for (int i = 0; i + n <= list.Length; i += n)
                        if (!_dropped[_polygon[list[i]]]) for (int k = 0; k < n; k++) left.Add(list[i + k]);
                    _cut.SetIndices(left, _whole.GetTopology(s), s, false);
                }
                _built = true;
            }

            public void Restore()
            {
                if (_filter != null && _filter.sharedMesh == _cut) _filter.sharedMesh = _whole;
            }

            public void Release()
            {
                Restore();
                if (_cut != null) UnityEngine.Object.Destroy(_cut);
                _cut = null;
                _built = false;
            }
        }

        /// <summary>VIEW +4 in metres; zero means no limit.</summary>
        public float Far;
        public List<Item> Scenery = new List<Item>();

        /// <summary>Another camera drawn with the main camera's limit: Hud_RenderView 0x100325e8 copies the camera with its +0x40.</summary>
        public static Camera Window;

        static Mw2ViewRange s_active;
        readonly List<Renderer> _hidden = new List<Renderer>();
        readonly List<CutMesh> _cut = new List<CutMesh>();
        readonly List<Renderer> _unitRenderers = new List<Renderer>();
        Camera _hiddenFor;
        float _unitsTime = -1f;

        /// <summary>Renderers hidden for the view drawn last.</summary>
        public int LastHidden { get; private set; }

        void OnEnable()
        {
            s_active = this;
            Camera.onPreCull += BeforeCamera;
            Camera.onPostRender += AfterCamera;
        }

        void OnDisable()
        {
            Camera.onPreCull -= BeforeCamera;
            Camera.onPostRender -= AfterCamera;
            Restore();
            foreach (var item in Scenery)
                if (item.Cuts != null)
                {
                    foreach (var cut in item.Cuts) cut?.Release();
                    item.Cuts = null;
                }
            if (s_active == this) s_active = null;
        }

        /// <summary>The rule of 0x1006ad7b for one sphere.</summary>
        public static bool Beyond(float distance, float radius, float far) => far > 0f && distance > far + radius;

        /// <summary>For passes drawn ahead of the camera itself, which must see the same objects.</summary>
        public static void Apply(Camera camera)
        {
            if (s_active != null) s_active.BeforeCamera(camera);
        }

        void BeforeCamera(Camera camera)
        {
            if (camera == null || camera == _hiddenFor || Far <= 0f) return;
            if (camera != Camera.main && camera != Window) return;
            Restore();
            _hiddenFor = camera;
            var origin = camera.transform.position;
            var forward = camera.transform.forward;
            foreach (var item in Scenery)
            {
                if (item.Node == null) continue;
                float distance = (item.Node.TransformPoint(item.Centre) - origin).magnitude;
                if (Beyond(distance, item.Radius, Far)) { foreach (var r in item.Renderers) Hide(r); continue; }
                if (distance + item.Radius <= Far) continue;
                item.Cuts ??= Array.ConvertAll(item.Renderers, CutMesh.For);
                for (int i = 0; i < item.Cuts.Length; i++)
                    if (item.Cuts[i] != null && item.Renderers[i] != null && item.Renderers[i].enabled &&
                        !item.Renderers[i].forceRenderingOff && item.Cuts[i].Show(origin, forward, Far)) _cut.Add(item.Cuts[i]);
            }
            // The parts of the units, looked up again every 2 s; each part is a scene node of its own.
            if (_unitsTime < 0f || Time.unscaledTime - _unitsTime > 2f)
            {
                _unitsTime = Time.unscaledTime;
                _unitRenderers.Clear();
                foreach (var unit in FindObjectsByType<Mw2MechCombat>(FindObjectsSortMode.None))
                    _unitRenderers.AddRange(unit.GetComponentsInChildren<Renderer>(true));
            }
            foreach (var r in _unitRenderers)
            {
                if (r == null || !r.enabled) continue;
                var box = r.bounds;
                if (Beyond((box.center - origin).magnitude, box.extents.magnitude, Far)) Hide(r);
            }
            LastHidden = _hidden.Count;
        }

        void Hide(Renderer r)
        {
            // Already hidden by its LOD step (Mw2SceneLod): that state is not ours to restore.
            if (r == null || r.forceRenderingOff) return;
            r.forceRenderingOff = true;
            _hidden.Add(r);
        }

        void AfterCamera(Camera camera)
        {
            if (camera == _hiddenFor) Restore();
        }

        void Restore()
        {
            foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
            _hidden.Clear();
            foreach (var cut in _cut) cut.Restore();
            _cut.Clear();
            _hiddenFor = null;
        }

        /// <summary>Lists a placed node with the sphere of its model (Model_ComputeBounds reads the first LOD step).</summary>
        public void Add(Transform node, Renderer[] renderers, IEnumerable<Mesh> model)
        {
            Bounds? box = null;
            foreach (var mesh in model)
            {
                if (mesh == null || mesh.vertexCount == 0) continue;
                if (box == null) box = mesh.bounds;
                else { var all = box.Value; all.Encapsulate(mesh.bounds); box = all; }
            }
            if (box == null) return;
            var centre = box.Value.center;
            float radius = 0f;
            foreach (var mesh in model)
                if (mesh != null)
                    foreach (var v in mesh.vertices) radius = Mathf.Max(radius, (v - centre).sqrMagnitude);
            Scenery.Add(new Item { Node = node, Centre = centre, Radius = Mathf.Sqrt(radius), Renderers = renderers });
        }
    }
}
