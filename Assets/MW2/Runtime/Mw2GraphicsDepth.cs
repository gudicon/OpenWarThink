using MW2.Formats;
using UnityEngine;

namespace MW2
{
    /// <summary>
    /// Depth pictures of a graphics mod's lighting (GraphicsQuality "lighting"), drawn before every frame of a mission with
    /// the replacement shader MW2/Depth: the sun's shadow map (an orthographic camera along the mission's light slot A, the
    /// wa light of SKYGND.PAR, over a square of the shadow distance in front of the main camera) and, for the ambient
    /// occlusion, the depth of the main camera's view; and the reflection probe, a cube of the world drawn at the camera a
    /// few faces a frame into one of two cubes while the shaders read the other (the finished one), its mips blurred for
    /// rough surfaces. Shaders read them through Mw2Modern.cginc and MW2/ModPost. Without the mod nothing is drawn and
    /// _Mw2SunShadowParams.w, _Mw2ViewParams.w and _Mw2EnvParams.x stay 0.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class Mw2GraphicsDepth : MonoBehaviour
    {
        bool _drawing;
        static Mw2GraphicsDepth s_host;
        static readonly int SunMapId = Shader.PropertyToID("_Mw2SunShadowMap");
        static readonly int SunVpId = Shader.PropertyToID("_Mw2SunShadowVP");
        static readonly int SunViewId = Shader.PropertyToID("_Mw2SunShadowView");
        static readonly int SunParamsId = Shader.PropertyToID("_Mw2SunShadowParams");
        static readonly int SunTexelId = Shader.PropertyToID("_Mw2SunShadowTexel");
        static readonly int ViewDepthId = Shader.PropertyToID("_Mw2ViewDepth");
        static readonly int ViewParamsId = Shader.PropertyToID("_Mw2ViewParams");
        static readonly int ViewSurfaceId = Shader.PropertyToID("_Mw2ViewSurface");
        static readonly int EnvCubeId = Shader.PropertyToID("_Mw2EnvCube");
        static readonly int EnvCubePrevId = Shader.PropertyToID("_Mw2EnvCubePrev");
        static readonly int EnvPosId = Shader.PropertyToID("_Mw2EnvPos");
        static readonly int EnvPrevPosId = Shader.PropertyToID("_Mw2EnvPrevPos");
        static readonly int EnvParamsId = Shader.PropertyToID("_Mw2EnvParams");
        static readonly int EnvPassId = Shader.PropertyToID("_Mw2EnvPass");

        Camera _sun, _view, _env;
        RenderTexture _sunMap, _viewDepth, _viewSurface, _envShown, _envDrawn, _envPrev;
        readonly RenderBuffer[] _viewTargets = new RenderBuffer[2];
        int _envFace;
        Vector3 _envCapturePosition, _envShownPosition, _envPrevPosition;
        /// <summary>Checks that compare two frames hold the probe: no new faces, no cross-fade progress.</summary>
        internal static bool HoldEnv;
        bool _envReady, _envHasPrev;
        Shader _shader;

        /// <summary>Creates the host once; it stays for the whole run and draws only while the lighting is on.</summary>
        public static void Ensure()
        {
            if (s_host != null) return;
            var go = new GameObject("MW2 graphics depth") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            s_host = go.AddComponent<Mw2GraphicsDepth>();
        }

        /// <summary>The direction the sun's light travels (Unity space), from light slot A; false without such a light.</summary>
        public static bool SunVector(Mw2Atmosphere atmosphere, out Vector3 dir)
        {
            dir = Vector3.down;
            if (atmosphere == null || !atmosphere.LightsSet) return false;
            var a = atmosphere.RenderingLightA;
            if (a.Color.r + a.Color.g + a.Color.b == 0) return false;
            var cam = Camera.main;
            Vector3 v = a.IsDirection ? a.Vector
                : (cam != null ? cam.transform.position : Vector3.zero) - a.Vector * PolyModel.UnitsToMeters;
            if (v.sqrMagnitude < 1e-12f) return false;
            dir = v.normalized;
            return true;
        }

        void OnEnable() => Camera.onPreCull += BeforeCamera;
        void BeforeCamera(Camera camera) { if (camera == Camera.main) { Mw2ViewRange.Apply(camera); RenderFor(camera); } }

        /// <summary>Also used by offscreen validation: all depth/probe transforms must match the reviewed view.</summary>
        public static void RenderFor(Camera camera)
        {
            Ensure();
            if (s_host._drawing || camera == null) return;
            s_host._drawing = true;
            try { s_host.Draw(camera); }
            finally { s_host._drawing = false; Shader.SetGlobalFloat(EnvPassId, 0); }
        }

        internal static void PrepareReview(Camera camera)
        {
            Ensure();
            s_host._envFace = 0;
            RenderFor(camera);
            var q = Mw2Graphics.Current;
            if (!q.Lighting || !q.Probe) return;
            s_host._drawing = true;
            try { for (int i = 0; i < 6 && s_host._envFace != 0; i++) s_host.DrawEnv(camera, q); }
            finally { s_host._drawing = false; Shader.SetGlobalFloat(EnvPassId, 0); }
        }

        void OnDisable()
        {
            Camera.onPreCull -= BeforeCamera;
            Shader.SetGlobalVector(SunParamsId, Vector4.zero);
            Shader.SetGlobalVector(ViewParamsId, Vector4.zero);
            Shader.SetGlobalVector(EnvParamsId, Vector4.zero);
        }

        void OnDestroy()
        {
            DropEnv();
            if (_sunMap != null) { _sunMap.Release(); Destroy(_sunMap); }
            if (_viewDepth != null) { _viewDepth.Release(); Destroy(_viewDepth); }
            if (_viewSurface != null) { _viewSurface.Release(); Destroy(_viewSurface); }
        }

        Camera MakeCamera(string name)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(transform, false);
            var c = go.AddComponent<Camera>();
            c.enabled = false;
            return c;
        }

        void Draw(Camera cam)
        {
            var q = Mw2Graphics.Current;
            var atmosphere = Mw2Atmosphere.Instance;
            bool on = q.Lighting && cam != null && atmosphere != null && atmosphere.isActiveAndEnabled && Shader.GetGlobalFloat("_Mw2Infrared") < .5f;
            if (on && _shader == null)
            {
                _shader = Shader.Find("MW2/Depth");
                if (_shader == null || !_shader.isSupported) { _shader = null; on = false; }
            }

            if (on && q.Shadows > 0f && SunVector(atmosphere, out var dir)) DrawSun(cam, dir, q);
            else Shader.SetGlobalVector(SunParamsId, Vector4.zero);

            if (on && q.NeedsViewDepth) DrawView(cam);
            else Shader.SetGlobalVector(ViewParamsId, Vector4.zero);

            if (on && q.Probe) DrawEnv(cam, q);
            else if (_envShown != null) DropEnv();
        }

        RenderTexture MakeCube(int size)
        {
            var rt = new RenderTexture(size, size, 16, RenderTextureFormat.ARGBHalf)
            {
                name = "MW2 reflection probe",
                dimension = UnityEngine.Rendering.TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = false,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            rt.Create();
            return rt;
        }

        void DropEnv()
        {
            Shader.SetGlobalVector(EnvParamsId, Vector4.zero);
            if (_envShown != null) { _envShown.Release(); Destroy(_envShown); _envShown = null; }
            if (_envDrawn != null) { _envDrawn.Release(); Destroy(_envDrawn); _envDrawn = null; }
            if (_envPrev != null) { _envPrev.Release(); Destroy(_envPrev); _envPrev = null; }
            _envFace = 0;
            _envReady = false;
            _envHasPrev = false;
        }

        /// <summary>The reflection probe: q.ProbeFacesPerFrame faces into the cube being drawn; when all six are there it
        /// gets its mips and becomes the one the shaders read. The cockpit shell stays out (_Mw2EnvPass).
        /// The cube shown before stays as _Mw2EnvCubePrev and the shaders cross-fade from it to the new one while the next
        /// cube is drawn (_Mw2EnvParams.z = share of the new one, grows with the faces drawn), so a new cube never pops in.
        /// _Mw2EnvPos / _Mw2EnvPrevPos: where each cube was taken and the parallax radius (q.ProbeParallax).</summary>
        void DrawEnv(Camera cam, GraphicsQuality q)
        {
            if (HoldEnv && _envReady) return;
            int size = q.ProbeResolution;
            if (_envShown != null && _envShown.width != size) DropEnv();
            if (_envShown == null)
            {
                _envShown = MakeCube(size);
                _envDrawn = MakeCube(size);
                _envPrev = MakeCube(size);
                _envFace = 0;
                _envReady = false;
                _envHasPrev = false;
            }
            if (_env == null) _env = MakeCamera("MW2 reflection probe");
            _env.CopyFrom(cam);
            if (_envFace == 0) _envCapturePosition = cam.transform.position;
            _env.transform.SetPositionAndRotation(_envCapturePosition, Quaternion.identity);
            _env.enabled = false;
            _env.targetTexture = null;
            _env.allowMSAA = false;
            _env.allowHDR = true;
            _env.nearClipPlane = 0.3f;
            _env.farClipPlane = Mathf.Min(cam.farClipPlane, 4000f);
            int mask = 0;
            for (int i = 0; i < q.ProbeFacesPerFrame && _envFace + i < 6; i++) mask |= 1 << (_envFace + i);
            Shader.SetGlobalFloat(EnvPassId, 1f);
            Mw2VolumetricClouds.PrepareFor(_env); // clouds belong in reflections, never in replacement depth cameras
            try { if (!Mw2VolumetricClouds.RenderProbe(_env,_envDrawn,mask)) _env.RenderToCubemap(_envDrawn, mask); }
            finally { Shader.SetGlobalFloat(EnvPassId, 0f); }
            _envFace += q.ProbeFacesPerFrame;
            if (_envFace >= 6)
            {
                _envFace = 0;
                _envDrawn.GenerateMips();
                // Three distinct cubes rotate: shown -> previous, drawn -> shown, previous -> drawn next. Until a second
                // cube exists the first one is shown as its own previous (the unused cube is drawn next).
                if (!_envReady)
                {
                    var unused = _envShown;
                    _envShown = _envDrawn;
                    _envDrawn = unused;
                    _envPrevPosition = _envCapturePosition;
                    _envHasPrev = false;
                }
                else
                {
                    var spare = _envPrev;
                    _envPrev = _envShown;
                    _envPrevPosition = _envShownPosition;
                    _envShown = _envDrawn;
                    _envDrawn = spare;
                    _envHasPrev = true;
                }
                _envShownPosition = _envCapturePosition;
                _envReady = true;
                Shader.SetGlobalTexture(EnvCubeId, _envShown);
                Shader.SetGlobalTexture(EnvCubePrevId, _envHasPrev ? _envPrev : _envShown);
            }
            if (_envReady)
            {
                float radius = Mathf.Max(0f, q.ProbeParallax);
                Shader.SetGlobalVector(EnvPosId, new Vector4(_envShownPosition.x, _envShownPosition.y, _envShownPosition.z, radius));
                Shader.SetGlobalVector(EnvPrevPosId, new Vector4(_envPrevPosition.x, _envPrevPosition.y, _envPrevPosition.z, radius));
                Shader.SetGlobalVector(EnvParamsId, new Vector4(1f, Mathf.Log(size, 2) - 1f, q.ProbeFacesPerFrame >= 6 ? 1f : _envFace / 6f, 0));
            }
        }

        void DrawSun(Camera cam, Vector3 dir, GraphicsQuality q)
        {
            if (_sun == null)
            {
                _sun = MakeCamera("MW2 sun shadow");
                _sun.orthographic = true;
                _sun.clearFlags = CameraClearFlags.SolidColor;
                _sun.backgroundColor = Color.white;
                _sun.allowMSAA = false;
                _sun.allowHDR = false;
                _sun.useOcclusionCulling = false;
            }
            int sunSize = q.ShadowResolution;
            if (_sunMap != null && _sunMap.width != sunSize) { _sunMap.Release(); Destroy(_sunMap); _sunMap = null; }
            if (_sunMap == null)
            {
                _sunMap = new RenderTexture(sunSize, sunSize, 24, RenderTextureFormat.RFloat)
                    { name = "MW2 sun shadow map", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _sunMap.Create();
            }
            float distance = q.ShadowDistance;
            float half = distance * 0.55f;
            float depth = Mathf.Max(distance * 4f, 2000f);
            Vector3 forward = cam.transform.forward;
            forward.y = 0;
            forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            Vector3 center = cam.transform.position + forward * (distance * 0.45f);

            // Steady texels: the square moves in whole texels across the light, so its edges do not crawl.
            var rotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.99f ? Vector3.forward : Vector3.up);
            Vector3 local = Quaternion.Inverse(rotation) * center;
            float texel = 2f * half / sunSize;
            local.x = Mathf.Round(local.x / texel) * texel;
            local.y = Mathf.Round(local.y / texel) * texel;
            center = rotation * local;

            _sun.transform.SetPositionAndRotation(center - dir * (depth * 0.5f), rotation);
            _sun.orthographicSize = half;
            _sun.aspect = 1f;
            _sun.nearClipPlane = 0.1f;
            _sun.farClipPlane = depth;
            _sun.cullingMask = cam.cullingMask;
            _sun.targetTexture = _sunMap;
            _sun.RenderWithShader(_shader, "Mw2Depth");
            _sun.targetTexture = null;

            Matrix4x4 view = _sun.worldToCameraMatrix;
            Shader.SetGlobalTexture(SunMapId, _sunMap);
            Shader.SetGlobalMatrix(SunVpId, _sun.projectionMatrix * view);
            Shader.SetGlobalVector(SunViewId, view.GetRow(2));
            Shader.SetGlobalVector(SunParamsId, new Vector4(1f / depth, texel * 1.5f / depth, q.Shadows, 1f));
            Shader.SetGlobalVector(SunTexelId, new Vector4(1f / sunSize, texel * .7f, 0, 0));
        }

        void DrawView(Camera cam)
        {
            if (_view == null) _view = MakeCamera("MW2 view depth");
            int w = Mathf.Max(1, cam.pixelWidth), h = Mathf.Max(1, cam.pixelHeight);
            if (_viewDepth == null || _viewDepth.width != w || _viewDepth.height != h)
            {
                if (_viewDepth != null) { _viewDepth.Release(); Destroy(_viewDepth); }
                if (_viewSurface != null) { _viewSurface.Release(); Destroy(_viewSurface); }
                _viewDepth = new RenderTexture(w, h, 24, RenderTextureFormat.RFloat)
                    { name = "MW2 view depth", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _viewDepth.Create();
                // Normal in view space and how strongly the surface mirrors (MW2/Depth target 1), for the reflections.
                _viewSurface = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf)
                    { name = "MW2 view surface", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _viewSurface.Create();
            }
            _view.CopyFrom(cam);
            _view.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            _view.enabled = false;
            _view.clearFlags = CameraClearFlags.SolidColor;
            _view.backgroundColor = Color.white;
            _view.allowMSAA = false;
            _view.allowHDR = false;
            _viewTargets[0] = _viewDepth.colorBuffer;
            _viewTargets[1] = _viewSurface.colorBuffer;
            _view.SetTargetBuffers(_viewTargets, _viewDepth.depthBuffer);
            Shader.SetGlobalFloat("_Mw2DepthViewPass", 1);
            try { _view.RenderWithShader(_shader, "Mw2Depth"); }
            finally { Shader.SetGlobalFloat("_Mw2DepthViewPass", 0); }
            _view.targetTexture = null;
            Matrix4x4 p = cam.projectionMatrix;
            Shader.SetGlobalTexture(ViewDepthId, _viewDepth);
            Shader.SetGlobalTexture(ViewSurfaceId, _viewSurface);
            Shader.SetGlobalVector(ViewParamsId, new Vector4(p.m00, p.m11, cam.farClipPlane, 1f));
        }
    }
}
