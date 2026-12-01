using System;
using System.Collections;
using System.IO;
using System.Linq;
using MW2.Shell;
using UnityEngine;

namespace MW2
{
    /// <summary>Opt-in, offscreen material review of real range units; never runs in normal play.</summary>
    public sealed class Mw2MechMaterialCapture : MonoBehaviour
    {
        string folder;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "--mech-material-capture");
            if (at < 0 || at + 1 >= args.Length) return;
            var review = new GameObject("Mech material review").AddComponent<Mw2MechMaterialCapture>();
            review.folder = Path.GetFullPath(args[at + 1]);
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(folder);
            float until = Time.realtimeSinceStartup + 120;
            while ((!Mw2EffectsRange.Running || Mw2MechCombat.All.Count < 3) && Time.realtimeSinceStartup < until)
            {
                var shell = FindAnyObjectByType<Mw2Shell>();
                if (shell != null && shell.Prj != null && !Mw2EffectsRange.Running)
                {
                    if (shell.FlicRunning) shell.Handler?.Invoke(0xc02b);
                    Mw2EffectsRange.Open(shell);
                }
                yield return null;
            }
            if (Mw2MechCombat.All.Count < 3)
            { Debug.LogError("MATERIAL REVIEW: range did not start"); Application.Quit(2); yield break; }
            yield return new WaitForSecondsRealtime(12);
            if (Shader.GetGlobalFloat("_Mw2MechRetexture") < 0.5f)
            { Debug.LogError("MATERIAL REVIEW: retexture mod is not active; refusing a false comparison"); Application.Quit(2); yield break; }
            Mw2Input.UseMouse = false;
            var main = Camera.main;
            if (main == null) { Debug.LogError("MATERIAL REVIEW: no camera"); Application.Quit(2); yield break; }
            var own = FindObjectsByType<Mw2Cockpit>(FindObjectsSortMode.None).FirstOrDefault(c => c.IsPlayer);
            if (own != null) own.CockpitView = false;
            yield return new WaitForSecondsRealtime(1.2f);
            var camera = new GameObject("Material review camera").AddComponent<Camera>();
            camera.CopyFrom(main);
            camera.enabled = false;
            camera.fieldOfView = 32;
            camera.nearClipPlane = .05f;
            camera.aspect = 1.5f;
            camera.allowHDR = false;
            var target = new RenderTexture(1440, 960, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = target;
            int count = 0;
            foreach (var unit in Mw2MechCombat.All.ToArray())
            {
                if (unit == null || unit.Destroyed || unit.GetComponent<Mw2MechController>() == null) continue;
                if (unit.name.IndexOf("Carrier", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var renderers = unit.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy
                    && r.sharedMaterial != null && r.sharedMaterial.shader.name.StartsWith("MW2/")) .ToArray();
                if (renderers.Length == 0) continue;
                var bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                if (bounds.size.y < 3 || bounds.size.y > 40) continue;
                string name = count + "-" + string.Concat(unit.name.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
                Debug.Log("MATERIAL REVIEW: " + name + " bounds=" + bounds + " maps=" + Shader.GetGlobalFloat("_Mw2MechRetexture"));
                foreach (int angle in new[] { 0, 45, 135 })
                {
                    var direction = Quaternion.AngleAxis(angle, Vector3.up) * unit.transform.forward;
                    camera.transform.position = bounds.center + direction * (bounds.size.y * 2.05f) + Vector3.up * bounds.size.y * .08f;
                    camera.transform.LookAt(bounds.center);
                    foreach (bool detail in new[] { false, true })
                    {
                        Shader.SetGlobalFloat("_Mw2MechRetexture", detail ? 1 : 0);
                        camera.Render();
                        var previous = RenderTexture.active;
                        RenderTexture.active = target;
                        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                        image.Apply();
                        File.WriteAllBytes(Path.Combine(folder, name + "-" + angle + (detail ? "-pbr.png" : "-base.png")), image.EncodeToPNG());
                        Destroy(image);
                        RenderTexture.active = previous;
                    }
                    yield return null;
                }
                count++;
                if (count == 4) break;
            }
            Shader.SetGlobalFloat("_Mw2MechRetexture", 1);
            bool anchored = CheckPaintAnchoring(camera);
            camera.targetTexture = null;
            target.Release(); Destroy(target); Destroy(camera.gameObject);
            Debug.Log("MATERIAL REVIEW: saved " + count + " units to " + folder);
            Application.Quit(count > 0 && anchored ? 0 : 2);
        }

        // Render identical material coordinates while moving/rotating a pair of batch-eligible
        // meshes together with their camera. Lighting is bypassed so a moving highlight cannot
        // be mistaken for slipping paint. This specifically exercises the dynamic batching path.
        bool CheckPaintAnchoring(Camera camera)
        {
            var classes = Shader.GetGlobalTexture("_Mw2ModernClassMap") as Texture2D;
            var tints = Shader.GetGlobalTexture("_Mw2MechPaintTints") as Texture2D;
            int key = -1;
            if (classes != null && tints != null)
                for (int i = 0; i < 256; i++)
                    if (Mathf.RoundToInt(classes.GetPixel(i, 0).r * 255) == 1 && tints.GetPixel(i, 0).a > .5f)
                    { key = i; break; }
            if (key < 0) { Debug.LogError("PAINT ANCHOR: no replacement armour key"); return false; }
            var stage = new GameObject("Paint anchoring probe");
            var material = new Material(Shader.Find("MW2/TexturedLit"));
            var target = new RenderTexture(640, 320, 24);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            int previousMask = camera.cullingMask;
            CameraClearFlags previousClear = camera.clearFlags;
            Color previousBackground = camera.backgroundColor;
            Mesh mesh = null;
            try
            {
                camera.targetTexture = target; camera.cullingMask = 1 << 30;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
                camera.aspect = 2; camera.fieldOfView = 40;
                material.SetTexture("_MainTex", Texture2D.whiteTexture);
                material.enableInstancing = false;
                for (int i = 0; i < 2; i++)
                {
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.layer = 30; cube.transform.SetParent(stage.transform, false);
                    cube.transform.localPosition = new Vector3(i == 0 ? -.65f : .65f, 0, 0);
                    if (mesh == null)
                    {
                        mesh = Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
                        mesh.colors32 = Enumerable.Repeat(new Color32(255, 255, 255, 255), mesh.vertexCount).ToArray();
                        mesh.SetUVs(4, Enumerable.Repeat(new Vector2(0x5000 | key, 0x100), mesh.vertexCount).ToList());
                    }
                    cube.GetComponent<MeshFilter>().sharedMesh = mesh;
                    cube.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                Shader.SetGlobalFloat("_Mw2MechAddressReview", 1);
                Color32[] reference = null;
                float worst = 0;
                for (int pose = 0; pose < 3; pose++)
                {
                    stage.transform.SetPositionAndRotation(pose == 0 ? Vector3.zero : new Vector3(7 * pose, 0, 11 * pose),
                        Quaternion.Euler(0, 37 * pose, 0));
                    camera.transform.position = stage.transform.TransformPoint(new Vector3(0, .6f, 4.5f));
                    camera.transform.LookAt(stage.transform.position);
                    camera.Render(); RenderTexture.active = target;
                    var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                    var pixels = image.GetPixels32();
                    File.WriteAllBytes(Path.Combine(folder, "paint-anchor-" + pose + ".png"), image.EncodeToPNG());
                    if (reference == null) reference = pixels;
                    else
                    {
                        long difference = 0;
                        for (int i = 0; i < pixels.Length; i++)
                            difference += Math.Abs(pixels[i].r - reference[i].r) + Math.Abs(pixels[i].g - reference[i].g) + Math.Abs(pixels[i].b - reference[i].b);
                        worst = Mathf.Max(worst, difference / (pixels.Length * 3f * 255));
                    }
                    Destroy(image);
                }
                // Raster rounding at the silhouette is allowed; visible sliding changes much more than this.
                bool pass = worst < .002f && reference.Any(p => p.r > 30 || p.g > 30 || p.b > 30);
                Debug.Log("PAINT ANCHOR: " + (pass ? "PASS" : "FAIL") + " relative image error=" + worst.ToString("F6", System.Globalization.CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(folder, "paint-anchor.txt"), "pass=" + pass + " relativeError=" + worst);
                return pass;
            }
            finally
            {
                Shader.SetGlobalFloat("_Mw2MechAddressReview", 0);
                RenderTexture.active = previousActive; camera.targetTexture = previousTarget;
                camera.cullingMask = previousMask; camera.clearFlags = previousClear; camera.backgroundColor = previousBackground;
                target.Release(); Destroy(target); Destroy(material); Destroy(stage);
                if (mesh != null) Destroy(mesh);
            }
        }
    }
}
