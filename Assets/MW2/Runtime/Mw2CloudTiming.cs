using System;
using UnityEngine;
using UnityEngine.Profiling;

namespace MW2
{
    /// <summary>GPU cost of the optional volumetric clouds. The cloud command buffer wraps its passes in named profiler
    /// samples; this reads them back with Recorder (GPU time of the previous frame) and averages over a window.
    /// Enabled by the "--cloud-timing" command-line flag or the ShowTiming toggle on the cloud host.
    /// Shows an overlay in the top-left corner and logs a summary every LogInterval seconds.
    /// Release players return no per-sample GPU time, so "--cloud-timing-ab" measures the cost there: the frame cap and
    /// vsync are lifted so the GPU runs at full clocks, the cloud host is switched on and off every AbPhase seconds in
    /// the same scene, and the whole-frame GPU time of the two phases is compared.</summary>
    public sealed class Mw2CloudTiming : MonoBehaviour
    {
        internal const string Total = "MW2 Clouds", March = "MW2 Clouds March", Resolve = "MW2 Clouds Resolve", Shadow = "MW2 Clouds Shadow";
        const float LogInterval = 5;
        static readonly string[] Names = { Total, March, Resolve, Shadow };
        readonly Recorder[] recorders = new Recorder[Names.Length];
        readonly double[] sum = new double[Names.Length];
        readonly double[] peak = new double[Names.Length];
        readonly double[] shown = new double[Names.Length];
        double frameSum, frameShown, cpuFrameShown;
        int frames, cloudFrames;
        float windowStart, logStart;
        string status = "";
        readonly FrameTiming[] timing = new FrameTiming[1];
        GUIStyle style;
        const float AbPhase = 5, AbSettle = 1;
        bool ab;
        float abStart;
        int abPhase = -1;
        readonly double[] abSum = new double[2];
        readonly int[] abFrames = new int[2];
        string abShown = "";

        static bool Flag(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;
        internal static bool RequestedByCommandLine => Flag("--cloud-timing") || Flag("--cloud-timing-ab");

        /// <summary>The command-line flag gets its own host, so whole-frame GPU time is also reported with the clouds
        /// off or unsupported, as the baseline for their cost.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!RequestedByCommandLine) return;
            var go = new GameObject("MW2 cloud timing") { hideFlags = HideFlags.DontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Mw2CloudTiming>();
        }

        void OnEnable()
        {
            for (int i = 0; i < Names.Length; i++) { recorders[i] = Recorder.Get(Names[i]); recorders[i].enabled = true; }
            windowStart = logStart = Time.unscaledTime;
            ab = Flag("--cloud-timing-ab");
            if (!SystemInfo.supportsGpuRecorder) status = "GPU recorder unsupported on " + SystemInfo.graphicsDeviceType;
            else if (!recorders[0].isValid) status = "profiler samples unavailable in this build";
            else if (!Application.isEditor && !Debug.isDebugBuild) status = "per-pass GPU time needs the editor or a development build; use --cloud-timing-ab";
        }
        void OnDisable() { foreach (var r in recorders) if (r != null) r.enabled = false; }

        void Update()
        {
            // Recorder values describe the previous completed frame.
            bool any = false;
            for (int i = 0; i < Names.Length; i++)
            {
                double ms = recorders[i].gpuElapsedNanoseconds / 1e6;
                sum[i] += ms; if (ms > peak[i]) peak[i] = ms;
                if (i == 0 && ms > 0) any = true;
            }
            if (any) cloudFrames++;
            FrameTimingManager.CaptureFrameTimings();
            double gpu = FrameTimingManager.GetLatestTimings(1, timing) > 0 ? timing[0].gpuFrameTime : 0;
            frameSum += gpu;
            frames++;
            float now = Time.unscaledTime;
            if (ab) StepAb(now, gpu);
            if (now - windowStart >= .5f && frames > 0)
            {
                for (int i = 0; i < Names.Length; i++) shown[i] = sum[i] / frames;
                frameShown = frameSum / frames;
                cpuFrameShown = (now - windowStart) * 1000 / frames;
                if (now - logStart >= LogInterval)
                {
                    Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "MW2 clouds GPU: total {0:F2} ms (peak {1:F2}), march {2:F2}, resolve {3:F2}, shadow {4:F2} avg/{5:F2} peak; " +
                        "GPU frame {6:F2} ms; frame {7:F2} ms; {8}x{9}, scale {10}, steps {11}/{12}; clouds drawn {13}/{14} frames {15}",
                        shown[0], peak[0], shown[1], shown[2], shown[3], peak[3], frameShown, cpuFrameShown,
                        Screen.width, Screen.height, Settings?.resolutionScale, Settings?.steps, Settings?.lightSteps,
                        cloudFrames, frames, status));
                    logStart = now; Array.Clear(peak, 0, peak.Length);
                }
                Array.Clear(sum, 0, sum.Length); frameSum = 0; frames = 0; cloudFrames = 0; windowStart = now;
            }
        }

        void StepAb(float now, double gpu)
        {
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; // the game restores its cap on mission start
            var host = Mw2VolumetricClouds.Host;
            if (host == null || !Mw2VolumetricClouds.Enabled) { abShown = "A/B: cloud mod not loaded"; return; }
            if (abPhase < 0) { abStart = now; abPhase = 0; }
            int phase = (int)((now - abStart) / AbPhase) % 2; // 0 clouds on, 1 clouds off
            bool on = phase == 0;
            if (host.enabled != on) host.enabled = on;
            // Skip the first frames of a phase: history reset, shadow map rebuild and timing latency.
            if ((now - abStart) % AbPhase >= AbSettle && gpu > 0) { abSum[phase] += gpu; abFrames[phase]++; }
            if (phase == 0 && abPhase == 1 && abFrames[0] > 0 && abFrames[1] > 0)
            {
                double withClouds = abSum[0] / abFrames[0], without = abSum[1] / abFrames[1];
                abShown = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "A/B: GPU frame with clouds {0:F2} ms, without {1:F2} ms, clouds cost {2:F2} ms ({3}+{4} frames, {5}x{6}, {7})",
                    withClouds, without, withClouds - without, abFrames[0], abFrames[1], Screen.width, Screen.height, SystemInfo.graphicsDeviceName);
                Debug.Log("MW2 clouds " + abShown);
                Array.Clear(abSum, 0, 2); Array.Clear(abFrames, 0, 2);
            }
            abPhase = phase;
        }

        static Mw2CloudSettings Settings => Mw2VolumetricClouds.Host != null && Mw2VolumetricClouds.Enabled ? Mw2VolumetricClouds.Host.Settings : null;

        void OnGUI()
        {
            if (style == null) style = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = false };
            var s = Settings;
            string text = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Clouds GPU {0:F2} ms  (march {1:F2}, resolve {2:F2}, shadow {3:F2})\nGPU frame {4:F2} ms   frame {5:F2} ms   {6}x{7}{8}{9}",
                shown[0], shown[1], shown[2], shown[3], frameShown, cpuFrameShown, Screen.width, Screen.height,
                s != null ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "   scale {0} steps {1}/{2}", s.resolutionScale, s.steps, s.lightSteps) : "",
                status.Length > 0 ? "\n" + status : "") + (abShown.Length > 0 ? "\n" + abShown : "");
            var rect = new Rect(8, 8, 900, 80);
            GUI.color = new Color(0, 0, 0, .6f); GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = Color.white;
            GUI.Label(new Rect(14, 10, 890, 78), text, style);
        }
    }
}
