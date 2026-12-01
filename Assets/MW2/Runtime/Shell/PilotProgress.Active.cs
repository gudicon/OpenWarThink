using System;
using MW2.Formats;

namespace MW2.Shell
{
    /// <summary>Pilot progress settings of the active mods (Mw2Mods), reread when the mod choice changes.
    /// Port addition with no counterpart in the original program.</summary>
    public sealed partial class PilotProgress
    {
        static PilotProgress _active;
        static bool _activeLoaded;

        /// <summary>The settings of the active mods, or null when no active mod has the file or it is switched off.</summary>
        public static PilotProgress Active
        {
            get
            {
                if (_activeLoaded) return _active;
                _activeLoaded = true;
                Mw2Mods.Changed -= Forget;
                Mw2Mods.Changed += Forget;
                _active = null;
                string path = null;
                try { path = Mw2Mods.Resolve(File); }
                catch (Exception e) { UnityEngine.Debug.LogWarning("MW2 mods: " + e.Message); }
                if (path == null) return null;
                try
                {
                    var p = Parse(System.IO.File.ReadAllText(path));
                    foreach (var w in p.Warnings) UnityEngine.Debug.LogWarning("MW2 pilot progress: " + w);
                    _active = p.Enabled ? p : null;
                }
                catch (Exception e) when (e is MiniJson.Error || e is System.IO.IOException || e is UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning("MW2 pilot progress: " + e.Message + " (no progress applied)");
                }
                return _active;
            }
        }

        static void Forget() => _activeLoaded = false;
    }
}
