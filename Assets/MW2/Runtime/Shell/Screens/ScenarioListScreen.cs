using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Mercenary -> Play Scenario: the user scenarios exported by the scenario editor (Scenarios/*.mw2scenario in the
    /// user-data folder). PLAY checks the map, the player unit and the group references and starts it through the normal
    /// mission (ScenarioRun); leaving the mission comes back here. The editor mod is not needed to play them.
    /// Drawn in the look of the Options screens, as a modal hook over the current shell screen.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public static class ScenarioListScreen
    {
        static Mw2Shell _host;
        static readonly ShellOptionsLook Look = new ShellOptionsLook();
        static List<(string path, Scenario scenario, string error)> _items;
        static Vector2 _scroll;
        static readonly List<string> _messages = new List<string>();
        static string _deleteAsk;

        public static bool IsOpen => _host != null;

        public static void Open(Mw2Shell s)
        {
            _host = s;
            _scroll = Vector2.zero;
            _deleteAsk = null;
            _messages.Clear();
            Refresh();
            s.Hook = pass => { if (pass == 0) Close(); };
            s.Menu.Enable(ShellMenu.PlayScenario, false);
        }

        static void Refresh()
        {
            _items = new List<(string, Scenario, string)>();
            foreach (string path in ScenarioStore.Exported())
            {
                var s = ScenarioStore.Read(path, out string error);
                _items.Add((path, s, error));
            }
        }

        public static void Close()
        {
            if (_host == null) return;
            var s = _host;
            _host = null;
            s.Hook = null;
            s.Menu.Enable(ShellMenu.PlayScenario, true);
        }

        public static void Draw(Mw2Shell host)
        {
            if (_host == null || !ReferenceEquals(host, _host)) return;
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { e.Use(); Close(); return; }
            var picture = host.ScreenRect();
            Look.Update(picture.height);
            if (e.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Look.Black);
            GUILayout.BeginArea(new Rect(picture.x + picture.width * 0.03f, picture.y + picture.height * 0.02f, picture.width * 0.94f, picture.height * 0.96f));
            Look.TitleLine(Mw2Lang.Tr("PLAY SCENARIO"));
            GUILayout.Label(Mw2Lang.Format("Scenarios exported by the scenario editor, in %s.", ScenarioStore.Folder), Look.GreyWrap);
            foreach (var m in _messages) GUILayout.Label(m, Look.RedWrap);
            GUILayout.Space(Look.FontSize * 0.5f);
            Scenario play = null;
            string delete = null;
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            if (_items.Count == 0) GUILayout.Label(Mw2Lang.Tr("No exported scenarios yet. Make one with Mercenary -> Scenario Editor (the Scenario Editor mod) and press EXPORT."), Look.GreyWrap);
            foreach (var (path, scenario, error) in _items)
            {
                GUILayout.Space(Look.FontSize * 0.4f);
                GUILayout.BeginHorizontal();
                if (scenario != null && Look.Button(Mw2Lang.Tr("PLAY"))) play = scenario;
                GUILayout.Label(scenario != null ? scenario.Name : Path.GetFileName(path), scenario != null ? Look.WhiteText : Look.GreyText);
                if (scenario != null) GUILayout.Label("   " + Mw2Lang.Format("map %s", scenario.Map.ToString()), Look.GreyText);
                GUILayout.FlexibleSpace();
                // DELETE asks once more on the same button (DELETE?).
                bool asking = _deleteAsk == path;
                if (GUILayout.Button(Mw2Lang.Tr(asking ? "DELETE?" : "DELETE"), asking ? Look.OptionOn : Look.OptionGrey)) delete = path;
                GUILayout.EndHorizontal();
                if (error != null) GUILayout.Label(error, Look.RedWrap);
                else if (!string.IsNullOrEmpty(scenario.Description)) GUILayout.Label(scenario.Description, Look.GreyWrap);
            }
            GUILayout.EndScrollView();
            GUILayout.Space(Look.FontSize * 0.5f);
            GUILayout.BeginHorizontal();
            if (Look.Button(Mw2Lang.Tr("RELOAD"))) { Refresh(); _messages.Clear(); }
            bool back = Look.Button(Mw2Lang.Tr("BACK"));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            if (delete != null)
            {
                if (_deleteAsk != delete) { _deleteAsk = delete; return; }
                _deleteAsk = null;
                string error = ScenarioStore.Delete(delete);
                _messages.Clear();
                if (error != null) _messages.Add(Mw2Lang.Format("Cannot delete: %s", error));
                Refresh();
                return;
            }
            if (play != null || back) _deleteAsk = null;
            if (play != null) Play(host, play);
            else if (back) Close();
        }

        internal static void Play(Mw2Shell host, Scenario s)
        {
            _messages.Clear();
            host.StartCoroutine(ScenarioRun.Launch(host, s,
                problems =>
                {
                    _messages.Add(Mw2Lang.Format("\"%s\" cannot start:", s.Name));
                    _messages.AddRange(problems.Select(p => p.Text));
                },
                () =>
                {
                    // Back on this list after the mission.
                    host.enabled = true;
                    host.FlushKeys();
                    _messages.Clear();
                    _messages.Add(Mw2Lang.Format("Last game: %s", ScenarioRun.LastOutcome));
                }));
        }
    }
}
