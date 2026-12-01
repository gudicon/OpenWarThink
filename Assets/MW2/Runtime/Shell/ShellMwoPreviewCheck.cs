using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Opt-in rendered check of the mech preview of the modern shell: --mwo-preview-check &lt;output folder&gt; &lt;codes&gt;
    /// opens Instant Action, shows each chassis of the comma-separated list (table codes such as ATL,KDK) and saves the
    /// preview from the front, the side and the back. Port addition for test runs.
    /// </summary>
    public sealed class ShellMwoPreviewCheck : MonoBehaviour
    {
        Mw2Shell _shell;
        string _folder;
        string[] _codes;

        public static bool Requested(out string folder, out string codes)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "--mwo-preview-check");
            folder = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
            codes = at >= 0 && at + 2 < args.Length ? args[at + 2] : null;
            return folder != null && codes != null;
        }

        public void Begin(Mw2Shell shell, string folder, string codes)
        {
            Application.runInBackground = true;
            _shell = shell;
            _folder = Path.GetFullPath(folder);
            _codes = codes.Split(',');
            Directory.CreateDirectory(_folder);
            StartCoroutine(Run());
        }

        string ScreenName => _shell.Hook?.Method.DeclaringType?.Name ?? _shell.Handler?.Method.DeclaringType?.Name ?? "";

        void Fail(string why)
        {
            File.WriteAllText(Path.Combine(_folder, "failure.txt"), why);
            Debug.LogWarning("MWO preview check: " + why);
            Application.Quit(2);
        }

        IEnumerator Run()
        {
            float end = Time.realtimeSinceStartup + 30;
            while (ScreenName != "TitleScreen" && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(1f);
            if (_codes.Length == 1 && _codes[0] == "SCREENS")
            {
                // Screens of a new career drawn by the modern shell's generic layer, with the text runs they record.
                _shell.Career = Career.New(1, _shell.Data);
                foreach (var (name, open) in new (string, Action<Mw2Shell>)[] { ("mech-factory", MechFactoryScreen.Open), ("news", NewsTerminalScreen.Open) })
                {
                    _shell.CloseHook();
                    open(_shell);
                    yield return new WaitForSecondsRealtime(2.5f);
                    yield return new WaitForEndOfFrame();
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(_folder, name + ".png"), shot.EncodeToPNG());
                    Destroy(shot);
                    var lines = new System.Text.StringBuilder();
                    foreach (var t in _shell.Surface.DisplayTexts) lines.AppendLine($"{t.X}\t{t.Y}\t{t.W}\t{t.H}\t{t.Ink}\t{t.Text}");
                    File.WriteAllText(Path.Combine(_folder, name + "-texts.txt"), lines.ToString());
                }
                File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Saved career screens");
                Application.Quit(0);
                yield break;
            }
            _shell.PresentationClick(500, 290);
            end = Time.realtimeSinceStartup + 20;
            while (ScreenName != "InstantActionScreen" && Time.realtimeSinceStartup < end) yield return null;
            if (ScreenName != "InstantActionScreen") { Fail("Instant Action did not open: " + ScreenName); yield break; }
            yield return new WaitForSecondsRealtime(1f);
            foreach (string code in _codes)
            {
                int mech = _shell.Data.Tables.FindMech(code.Trim());
                if (mech < 0) { Fail("no chassis " + code); yield break; }
                InstantAction.Step(_shell.Data, 0, mech - InstantAction.Chassis[0], 0);
                yield return new WaitForSecondsRealtime(1.5f);
                foreach (var (view, yaw) in new[] { ("front", 0f), ("side", 90f), ("back", 180f) })
                {
                    ShellModernPreview.AdjustInspection(Mathf.DeltaAngle(ShellModernPreview.InspectionYaw, yaw), 0);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return new WaitForEndOfFrame();
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(_folder, $"{code.Trim().ToLowerInvariant()}-{view}.png"), shot.EncodeToPNG());
                    Destroy(shot);
                }
                // The chassis' variants (the variant arrows), from the front.
                for (int v = 1; v <= 4; v++)
                {
                    int before = InstantAction.VariantOn[0] ? InstantAction.VariantIndex[0] : -1;
                    InstantAction.Step(_shell.Data, 0, 0, 1);
                    if (!InstantAction.VariantOn[0] || InstantAction.VariantIndex[0] == before) break;
                    yield return new WaitForSecondsRealtime(1.5f);
                    ShellModernPreview.AdjustInspection(Mathf.DeltaAngle(ShellModernPreview.InspectionYaw, 180f), 0);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return new WaitForEndOfFrame();
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    string mek = InstantAction.Variants[0][InstantAction.VariantIndex[0]];
                    File.WriteAllBytes(Path.Combine(_folder, $"{code.Trim().ToLowerInvariant()}-variant{v}-{mek}.png"), shot.EncodeToPNG());
                    Destroy(shot);
                }
                // Back to the chassis without a variant for the next one.
                while (InstantAction.VariantOn[0]) { int at = InstantAction.VariantIndex[0]; InstantAction.Step(_shell.Data, 0, 0, -1); if (InstantAction.VariantOn[0] && InstantAction.VariantIndex[0] == at) break; }
            }
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Saved previews of " + string.Join(", ", _codes));
            Debug.Log("MWO preview check done: " + _folder);
            Application.Quit(0);
        }
    }
}
