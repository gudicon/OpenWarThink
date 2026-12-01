using System.Collections.Generic;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The choice of a radio voice for triggers, objectives and the mission's end: the voices the game's MTBL tables
    /// name (ScenarioRadioCatalog), the current map's own first, each with where the missions use it, and a button that
    /// plays it. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        ScenarioRadioCatalog _radio;
        List<string> _radioOrder;
        string _radioMap;

        /// <summary>The radio voices of the game's missions, read from the files once per editor.</summary>
        ScenarioRadioCatalog Radio => _radio ??= ScenarioRadioCatalog.Load(_shell.Prj);

        /// <summary>"" (none), then the voices this map's mission uses, then the generic ones (GENE...), then the rest.</summary>
        List<string> RadioOrder()
        {
            string map = S.Map.Mission ?? "";
            if (_radioOrder != null && _radioMap == map) return _radioOrder;
            int Rank(ScenarioRadioCatalog.Entry e) =>
                e.Uses.Any(u => u.StartsWith(map + " ", System.StringComparison.OrdinalIgnoreCase)) ? 0
                : e.Sound.StartsWith("gene", System.StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            _radioOrder = new List<string> { "" };
            _radioOrder.AddRange(Radio.Items.OrderBy(Rank).ThenBy(e => e.Sound, System.StringComparer.OrdinalIgnoreCase).Select(e => e.Sound));
            _radioMap = map;
            return _radioOrder;
        }

        /// <summary>The mission area's centre at the middle of the view.</summary>
        void AreaHere()
        {
            S.AreaX = _state.Center.x;
            S.AreaZ = _state.Center.z;
        }

        /// <summary>One "&lt; voice &gt; PLAY" row with the voice's first use in the missions below it.</summary>
        string SoundRow(string label, string sound)
        {
            var order = RadioOrder();
            int i = order.FindIndex(x => string.Equals(x, sound ?? "", System.StringComparison.OrdinalIgnoreCase));
            GUILayout.BeginHorizontal();
            RowLabel(label);
            int step = 0;
            if (_ui.Button("<")) step = -1;
            GUILayout.Label(string.IsNullOrEmpty(sound) ? Mw2Lang.Tr("none") : sound, _chrome.RowValue, GUILayout.Width(ValueColumn));
            if (_ui.Button(">")) step = 1;
            if (!string.IsNullOrEmpty(sound) && _ui.Button(Mw2Lang.Tr("PLAY")) && Mw2Audio.Instance != null) Mw2Audio.Instance.PlayVoice(sound);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (step != 0) sound = order[Wrap((i < 0 ? 0 : i) + step, order.Count)];
            string hint = Radio.Hint(sound);
            if (!string.IsNullOrEmpty(hint))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(LabelColumn);
                GUILayout.Label(Fit(Mw2Lang.Format("used in %s", hint), _ui.GreyText, _ui.FontSize * 26f), _ui.GreyText);
                GUILayout.EndHorizontal();
            }
            return sound ?? "";
        }
    }
}
