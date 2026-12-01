using System.Collections.Generic;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// A mission of the game opened as a scenario (ScenarioImport): on the start page a switch makes a map tile bring
    /// the mission's units and orders along. Once the map is built the units and points stand on its floors, the
    /// structure objectives' stars by their structures, and what could not be carried over is listed on the left.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        static bool _importOrders;
        readonly List<string> _importNotes = new List<string>();
        bool _afterImport;
        /// <summary>The zone each structure-list objective's list was made for; the list is made again only when it moves.</summary>
        readonly Dictionary<string, (float x, float z, float r)> _zoneOf = new Dictionary<string, (float, float, float)>();

        /// <summary>The mission's units and orders as a new scenario on its map; null (with the reason) when it cannot be read.</summary>
        Scenario ImportMission(ScenarioMaps.Map map)
        {
            _importNotes.Clear();
            Mission mission;
            var maps = ScenarioRun.Maps(_shell);
            Mission.LooseBwd = maps.LooseFiles(map.Ref);
            try { mission = Mission.Load(_shell.Prj, map.Prefix); }
            catch (System.Exception e) { _status = Mw2Lang.Format("The mission could not be read: %s", e.Message); return null; }
            finally { Mission.LooseBwd = null; }
            string title = map.Title == map.Prefix ? map.Prefix : map.Prefix + " " + map.Title;
            var s = ScenarioImport.FromMission(mission, map.Ref, title, _importNotes);
            if (string.IsNullOrEmpty(s.Description)) s.Description = map.Subtitle ?? "";
            _afterImport = true;
            return s;
        }

        /// <summary>After the map of an imported mission is built: floors, structure stars, the zones' lists kept.</summary>
        void AfterImport()
        {
            if (!_afterImport) return;
            _afterImport = false;
            foreach (var u in S.Units) u.Y = Floor(u.X, u.Z);
            foreach (var g in S.Groups) foreach (var w in g.Route) w.Y = Floor(w.X, w.Z);
            foreach (var o in S.Objectives)
            {
                var at = o.OneStructure ? _allStructures.Where(x => x.index == o.Structure).Select(x => (Vector3?)x.at).FirstOrDefault()
                    : o.StructureList && o.Structures.Count > 0
                        ? _allStructures.Where(x => o.Structures.Contains(x.index)).Select(x => x.at).Aggregate(Vector3.zero, (a, b) => a + b) / Mathf.Max(1, o.Structures.Count)
                        : (Vector3?)null;
                if (at != null) { o.X = at.Value.x; o.Z = at.Value.z; }
                if (o.StructureList && o.Structures.Count > 0)
                    o.Radius = Mathf.Max(10f, _allStructures.Where(x => o.Structures.Contains(x.index))
                        .Max(x => new Vector2(x.at.x - o.X, x.at.z - o.Z).magnitude) + 5f);
                o.Y = Floor(o.X, o.Z);
                KeepZone(o);
            }
            foreach (var t in S.Triggers) t.Y = Floor(t.X, t.Z);
            _state.Snapshot = S.Write();
            _status = Mw2Lang.Format("Imported %s: %d units in %d groups, %d objectives, %d triggers; %d parts not carried over (left, at the bottom).",
                S.Map.Mission, S.Units.Count, S.Groups.Count, S.Objectives.Count, S.Triggers.Count, _importNotes.Count);
        }

        /// <summary>Remembers the zone an objective's structure list stands for.</summary>
        void KeepZone(ScenarioObjective o) => _zoneOf[o.Id] = (o.X, o.Z, o.Radius);

        /// <summary>True when the objective's zone moved or changed size since its list was made.</summary>
        bool ZoneMoved(ScenarioObjective o) =>
            !_zoneOf.TryGetValue(o.Id, out var z) || Mathf.Abs(z.x - o.X) > 0.01f || Mathf.Abs(z.z - o.Z) > 0.01f || Mathf.Abs(z.r - o.Radius) > 0.01f;

        /// <summary>The notes of the import at the bottom of the left panel.</summary>
        void DrawImportNotes()
        {
            if (_importNotes.Count == 0) return;
            GUILayout.Space(_ui.FontSize * 0.6f);
            _chrome.Caption(Mw2Lang.Format("NOT CARRIED OVER (%d)", _importNotes.Count));
            foreach (var n in _importNotes.Take(30)) GUILayout.Label(n, _ui.GreyWrap);
            if (_importNotes.Count > 30) GUILayout.Label(Mw2Lang.Format("... and %d more", _importNotes.Count - 30), _ui.GreyWrap);
        }

        internal List<string> CheckImportNotes => _importNotes;
        internal void CheckImport(ScenarioMaps.Map map) { _importOrders = true; NewScenario(map); _importOrders = false; }
    }
}
