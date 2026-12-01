using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Mod tool "mwo-mechs": where MechWarrior Online is installed and which mechs it shows (Mw2MwoMechs). The folder is
    /// typed or found in a Steam library; SAVE keeps it for the next missions. Port addition with no counterpart in the
    /// original program.
    /// </summary>
    public sealed class MwoMechsTool : MonoBehaviour
    {
        static MwoMechsTool _instance;
        Mw2Shell _shell;
        string _folder = "";
        string _status = "";
        List<(string model, string name, string mwo)> _matches;
        Vector2 _scroll;
        readonly ShellOptionsLook _ui = new ShellOptionsLook(42f);

        public static void Open(Mw2Shell shell)
        {
            if (_instance != null || shell == null) return;
            var go = new GameObject("MW2 MWO mechs tool");
            _instance = go.AddComponent<MwoMechsTool>();
            _instance._shell = shell;
            _instance._folder = Mw2MwoMechs.Folder ?? "";
            _instance.Check();
            shell.enabled = false;
        }

        void Check()
        {
            if (!Formats.MwoArchive.IsInstall(_folder))
            {
                _matches = null;
                _status = Mw2Lang.Tr("No MechWarrior Online here: the folder must hold Game\\mechs\\*.pak.");
                return;
            }
            _matches = Mw2MwoMechs.Matches(_shell.Prj, _folder);
            _status = string.Format(Mw2Lang.Tr("{0} of {1} mechs have a MechWarrior Online model."),
                _matches.Count(m => m.mwo != null), _matches.Count);
        }

        void Close()
        {
            Destroy(gameObject);
            ScenarioRun.ReturnToShell(_shell);
        }

        void OnDestroy() { if (_instance == this) _instance = null; }

        void OnGUI()
        {
            GUI.depth = -500;
            var picture = ShellOptionsLook.Picture();
            _ui.Update(picture.height);
            var e = Event.current;
            if (e.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _ui.Black);
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { e.Use(); Close(); return; }
            GUILayout.BeginArea(new Rect(picture.x + picture.width * 0.03f, picture.y + picture.height * 0.02f, picture.width * 0.94f, picture.height * 0.96f));
            _ui.TitleLine(Mw2Lang.Tr("MECHWARRIOR ONLINE MECHS"));
            GUILayout.Label(Mw2Lang.Tr("Shows the mechs of your MechWarrior Online install in place of the original models. Only the look changes; the install is only read."), _ui.GreyWrap);
            GUILayout.Space(_ui.FontSize * 0.5f);
            GUILayout.Label(Mw2Lang.Tr("MechWarrior Online folder"), _ui.WhiteText);
            _folder = _ui.TextField(_folder, picture.width * 0.9f, 400);
            GUILayout.BeginHorizontal();
            if (_ui.Button(Mw2Lang.Tr("FIND"))) { Mw2MwoMechs.FolderChanged(); _folder = Mw2MwoMechs.Detect() ?? _folder; Check(); }
            GUILayout.Space(_ui.FontSize);
            if (_ui.Button(Mw2Lang.Tr("CHECK"))) Check();
            GUILayout.Space(_ui.FontSize);
            if (_ui.Button(Mw2Lang.Tr("SAVE")))
            {
                Check();
                if (_matches != null)
                {
                    PlayerPrefs.SetString(Mw2MwoMechs.FolderPref, _folder.Trim());
                    PlayerPrefs.Save();
                    Mw2MwoMechs.FolderChanged();
                    _status += " " + Mw2Lang.Tr("Saved: the next mission shows them.");
                }
            }
            GUILayout.Space(_ui.FontSize);
            if (_ui.Button(Mw2Lang.Tr("BACK"))) { GUILayout.EndHorizontal(); GUILayout.EndArea(); Close(); return; }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status, _matches == null ? _ui.RedWrap : _ui.WhiteWrap);
            if (!Mw2MwoMechs.Enabled) GUILayout.Label(Mw2Lang.Tr("The mod is off: turn it on in Options -> Mods."), _ui.RedWrap);
            if (_matches != null)
            {
                _scroll = GUILayout.BeginScrollView(_scroll);
                foreach (var m in _matches)
                    GUILayout.Label($"{m.name}  ->  {(m.mwo ?? "-")}", m.mwo != null ? _ui.WhiteText : _ui.GreyText);
                GUILayout.EndScrollView();
            }
            GUILayout.EndArea();
        }
    }
}
