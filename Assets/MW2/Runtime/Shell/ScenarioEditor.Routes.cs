using System.Collections.Generic;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Route editing on the map and formations. ROUTES: a double click on a segment of the chosen group's route (the
    /// leader to point 1 counts) inserts a point there instead of adding one at the end; a right click on a point deletes
    /// it (a right drag still pans). Formations: with two mechs or more selected, LINE, WEDGE or COLUMN places them around
    /// the chosen mech, which stays where it is and gives the heading; the others take the nearest places so that they
    /// do not cross, and all face the same way. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        public enum Formation { Line, Wedge, Column }

        static float _formationSpacing = 30f;
        Vector2 _rightFrom;

        /// <summary>The index a point double-clicked at <paramref name="mouse"/> is inserted at: the segment under the mouse
        /// (from the leader or a point to the next point), or -1 to add at the end.</summary>
        int InsertIndex(ScenarioGroup g, Vector2 mouse)
        {
            var leader = Leader(g);
            Vector2? prev = leader != null ? ToGui(UnitPos(leader)) : (Vector2?)null;
            float best = IconSize * 1.2f;
            int at = -1;
            for (int i = 0; i < g.Route.Count; i++)
            {
                var p = ToGui(PointPos(g.Route[i]));
                if (prev != null)
                {
                    float d = DistanceToSegment(mouse, prev.Value, p);
                    // Not at the ends: there the point itself is under the mouse.
                    if (d < best && (mouse - prev.Value).magnitude > IconSize && (mouse - p).magnitude > IconSize) { best = d; at = i; }
                }
                prev = p;
            }
            return at;
        }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + ab * t)).magnitude;
        }

        /// <summary>A right click without a drag in ROUTES: the point under the mouse is deleted.</summary>
        bool RightClickDelete(Vector2 mouse)
        {
            if (_state.Mode != Mode.Routes) return false;
            var (_, group, point, _) = Pick(mouse);
            if (group == null || point < 0 || point >= group.Route.Count) return false;
            group.Route.RemoveAt(point);
            _state.Group = group.Id;
            _state.Point = -1;
            _status = Mw2Lang.Format("Point %d of %s deleted.", point + 1, group.Name);
            Changed();
            return true;
        }

        // ---- formations ----

        /// <summary>The selection placed in a formation around the chosen mech (spacing <see cref="_formationSpacing"/> m).</summary>
        void ApplyFormation(Formation kind)
        {
            var units = SelectedUnits();
            var lead = S.Unit(_state.Unit ?? "") ?? units.FirstOrDefault();
            if (lead == null || units.Count < 2) return;
            var others = units.Where(u => u != lead).ToList();
            float h = lead.Heading * Mathf.Deg2Rad;
            var forward = new Vector2(Mathf.Sin(h), Mathf.Cos(h));     // heading 0 = +Z, clockwise from above
            var right = new Vector2(Mathf.Cos(h), -Mathf.Sin(h));
            var origin = new Vector2(lead.X, lead.Z);
            float sp = _formationSpacing;
            // Places as (lateral, forward) offsets from the leader.
            var places = new List<Vector2>();
            for (int k = 1; places.Count < others.Count; k++)
            {
                if (kind == Formation.Column) places.Add(new Vector2(0f, -k * sp));
                else
                {
                    float back = kind == Formation.Wedge ? -k * sp : 0f;
                    places.Add(new Vector2(k * sp, back));
                    if (places.Count < others.Count) places.Add(new Vector2(-k * sp, back));
                }
            }
            // The mechs keep their order across (or along, for a column): the nearest places, no crossing.
            float Across(ScenarioUnit u) => Vector2.Dot(new Vector2(u.X, u.Z) - origin, right);
            float Along(ScenarioUnit u) => Vector2.Dot(new Vector2(u.X, u.Z) - origin, forward);
            var order = kind == Formation.Column ? others.OrderByDescending(Along).ToList() : others.OrderBy(Across).ToList();
            var slots = kind == Formation.Column ? places.OrderByDescending(p => p.y).ToList() : places.OrderBy(p => p.x).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                var at = origin + right * slots[i].x + forward * slots[i].y;
                var u = order[i];
                u.X = at.x;
                u.Z = at.y;
                u.Y = Floor(u.X, u.Z, u.Y);
                u.Heading = lead.Heading;
            }
            _status = Mw2Lang.Format("%d mechs in formation.", units.Count);
            Changed();
        }

        /// <summary>The formation block of the left panel, shown while two mechs or more are selected.</summary>
        void DrawFormationPanel(bool enabled)
        {
            int n = SelectedUnits().Count;
            if (n < 2) return;
            _chrome.Caption(Mw2Lang.Format("FORMATION (%d MECHS)", n));
            GUILayout.BeginHorizontal();
            if (_ui.Button(Mw2Lang.Tr("LINE")) && enabled) ApplyFormation(Formation.Line);
            if (_ui.Button(Mw2Lang.Tr("WEDGE")) && enabled) ApplyFormation(Formation.Wedge);
            if (_ui.Button(Mw2Lang.Tr("COLUMN")) && enabled) ApplyFormation(Formation.Column);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Mw2Lang.Tr("Spacing"), _chrome.RowGrey);
            if (_ui.Button("<") && enabled) _formationSpacing = Mathf.Max(10f, _formationSpacing - 5f);
            GUILayout.Label(Mw2Lang.Format("%d m", Mathf.RoundToInt(_formationSpacing)), _chrome.RowWhite);
            if (_ui.Button(">") && enabled) _formationSpacing = Mathf.Min(200f, _formationSpacing + 5f);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(Mw2Lang.Tr("Around the chosen mech (handle), facing its heading."), _ui.GreyWrap);
            GUILayout.Space(_ui.FontSize * 0.6f);
        }

        // ---- for the checks ----

        internal void CheckFormation(Formation kind, float spacing) { _formationSpacing = spacing; ApplyFormation(kind); }
        internal int CheckInsertIndex(string group, Vector3 world) => S.Group(group) is ScenarioGroup g ? InsertIndex(g, ToGui(world)) : -1;
        internal void CheckInsertPoint(string group, Vector3 world)
        {
            if (!(S.Group(group) is ScenarioGroup g)) return;
            int at = InsertIndex(g, ToGui(world));
            var p = new ScenarioWaypoint { X = world.x, Z = world.z, Y = Floor(world.x, world.z) };
            if (at >= 0) g.Route.Insert(at, p); else g.Route.Add(p);
            Changed();
        }
        internal bool CheckRightClick(Vector3 world) => RightClickDelete(ToGui(world));
    }
}
