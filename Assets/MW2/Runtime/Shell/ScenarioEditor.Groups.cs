using System.Collections.Generic;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The editor's group view and edit history: dashed links from each group's leader to its other mechs (the route
    /// line starts at the leader, and the whole group follows it: the members fly the team's order with the leader),
    /// arrows along the route, the group's name over its leader, Ctrl+Z / Ctrl+Y over JSON snapshots of the scenario,
    /// and numbered names for new mechs. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        const int HistoryDepth = 100;

        /// <summary>Inside GlBegin(GL.LINES): group links (dashed) and route direction arrows.</summary>
        void DrawGroupLinks()
        {
            foreach (var g in S.Groups)
            {
                bool selected = g.Id == _state.Group;
                var leader = Leader(g);
                if (leader == null) continue;
                var c = SideColor(g.Side);
                c.a = selected ? 0.85f : 0.3f;
                var from = ToGui(UnitPos(leader));
                foreach (var u in S.Members(g.Id))
                {
                    if (u == leader) continue;
                    var to = ToGui(UnitPos(u));
                    float length = (to - from).magnitude;
                    if (length < IconSize * 2f) continue;
                    // Dashes between the icons, not over them.
                    var dir = (to - from) / length;
                    float start = IconSize * 1.3f, end = length - IconSize * 1.3f, dash = Mathf.Max(4f, IconSize * 0.6f);
                    for (float d = start; d < end; d += dash * 2f)
                        Line(from + dir * d, from + dir * Mathf.Min(end, d + dash), c, selected ? 2f : 1f);
                }
                if (!selected && _state.Mode != Mode.Routes) continue;
                // Arrows half way along each route segment: where the group goes.
                var prev = from;
                foreach (var w in g.Route)
                {
                    var p = ToGui(PointPos(w));
                    var seg = p - prev;
                    if (seg.magnitude > IconSize * 4f)
                    {
                        var dir = seg.normalized;
                        var n = new Vector2(-dir.y, dir.x);
                        var mid = prev + seg * 0.5f;
                        float s = IconSize * 0.9f;
                        var a = new Color(c.r, c.g, c.b, selected ? 0.95f : 0.4f);
                        Line(mid + dir * s * 0.5f, mid - dir * s * 0.5f + n * s * 0.6f, a, 2f);
                        Line(mid + dir * s * 0.5f, mid - dir * s * 0.5f - n * s * 0.6f, a, 2f);
                    }
                    prev = p;
                }
            }
        }

        /// <summary>The selected group's name over its leader (and every group's in GROUPS and ROUTES modes).</summary>
        void DrawGroupNames()
        {
            foreach (var g in S.Groups)
            {
                bool selected = g.Id == _state.Group;
                if (!selected && _state.Mode != Mode.Groups && _state.Mode != Mode.Routes) continue;
                var leader = Leader(g);
                if (leader == null) continue;
                var c = SideColor(g.Side);
                string text = g.Route.Count > 0 ? Mw2Lang.Format("%s: route of %d", g.Name, g.Route.Count) : g.Name;
                Label(ToGui(UnitPos(leader)) - new Vector2(0, IconSize * 1.6f + _label.fontSize * 1.4f), text, c, selected);
            }
        }

        // ---- history ----

        /// <summary>Called when the scenario changed: the state before goes on the undo stack.</summary>
        void Remember()
        {
            string now = S.Write();
            if (_state.Snapshot != null && _state.Snapshot != now)
            {
                _state.Undo.Add(_state.Snapshot);
                if (_state.Undo.Count > HistoryDepth) _state.Undo.RemoveAt(0);
                _state.Redo.Clear();
            }
            _state.Snapshot = now;
        }

        void Undo(bool redo)
        {
            var from = redo ? _state.Redo : _state.Undo;
            var to = redo ? _state.Undo : _state.Redo;
            if (from.Count == 0) { _status = Mw2Lang.Tr(redo ? "Nothing to redo." : "Nothing to undo."); return; }
            string text = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Scenario s;
            try { s = Scenario.Parse(text); }
            catch (System.Exception e) { _status = e.Message; return; }
            to.Add(_state.Snapshot ?? S.Write());
            _state.Scenario = s;
            _state.Snapshot = text;
            _state.Dirty = true;
            // The selection stays where its object still exists.
            if (S.Unit(_state.Unit ?? "") == null) _state.Unit = null;
            _state.Selection.RemoveWhere(id => S.Unit(id) == null);
            if (S.Group(_state.Group ?? "") == null) _state.Group = null;
            if (S.Trigger(_state.Trigger ?? "") == null) _state.Trigger = null;
            if (S.Objective(_state.Objective ?? "") == null) _state.Objective = null;
            var g = S.Group(_state.Group ?? "");
            if (g == null || _state.Point >= g.Route.Count) _state.Point = -1;
            if (_problems.Count > 0) RunCheck(false);
            _status = Mw2Lang.Tr(redo ? "Redone." : "Undone.");
        }

        /// <summary>A name not yet used by a mech of the scenario: "Commando", then "Commando 2", "Commando 3"...</summary>
        string FreeName(string name)
        {
            var used = new HashSet<string>(S.Units.Select(u => u.Name));
            if (!used.Contains(name)) return name;
            // "Raider 1" goes on as "Raider 2", "Raider 3"...; other names get " 2", " 3"...
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*\S)\s+(\d+)$");
            string stem = m.Success ? m.Groups[1].Value : name;
            for (int n = m.Success ? int.Parse(m.Groups[2].Value) + 1 : 2; ; n++)
                if (!used.Contains(stem + " " + n)) return stem + " " + n;
        }
    }
}
