using System.Collections.Generic;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Several mechs at once in the editor: a box drawn on free ground (UNITS mode) or Shift+click selects them, a drag
    /// moves all of them, Delete and Q / E act on all; a handle at the tip of the chosen mech's heading turns it with the
    /// mouse (5 degree steps, Shift 1) and the other selected mechs by the same angle; Ctrl+C / Ctrl+V copy and paste
    /// mechs at the mouse, Ctrl+D duplicates them beside. A copied whole group is pasted as a new group of the same side
    /// with its route moved along; mechs of part of a group join that group while it has room, else a new group.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        sealed class Copied
        {
            public ScenarioUnit Unit;
            public ScenarioGroup Group;   // a copy of the mech's group as it was (name, side, loop, route)
            public bool WholeGroup;
        }

        static readonly List<Copied> _clipboard = new List<Copied>();
        readonly Dictionary<string, Vector2> _moveStart = new Dictionary<string, Vector2>();
        readonly Dictionary<string, float> _headingStart = new Dictionary<string, float>();
        Vector3 _moveFrom;
        Vector2 _boxTo;

        bool IsSelected(ScenarioUnit u) => u != null && (u.Id == _state.Unit || _state.Selection.Contains(u.Id));

        List<ScenarioUnit> SelectedUnits() => S.Units.Where(IsSelected).ToList();

        static ScenarioUnit CloneUnit(ScenarioUnit u) => new ScenarioUnit
        {
            Id = u.Id, Name = u.Name, Model = u.Model, Mek = u.Mek, Group = u.Group,
            X = u.X, Y = u.Y, Z = u.Z, Heading = u.Heading, Player = u.Player, Skill = u.Skill, AiStyle = u.AiStyle,
        };

        static ScenarioWaypoint ClonePoint(ScenarioWaypoint w, float dx, float dz) => new ScenarioWaypoint
        {
            X = w.X + dx, Y = w.Y, Z = w.Z + dz, Radius = w.Radius, Action = w.Action, HoldSeconds = w.HoldSeconds, TargetGroup = w.TargetGroup,
        };

        // ---- the heading handle ----

        Vector2 HandlePos(ScenarioUnit u) => ToGui(UnitPos(u)) + HeadingDir(u.Heading) * IconSize * 3.2f;

        ScenarioUnit HandleUnit => _state.Mode == Mode.Units ? S.Unit(_state.Unit ?? "") : null;

        bool OverHandle(Vector2 mouse) => HandleUnit is ScenarioUnit u && (HandlePos(u) - mouse).magnitude <= IconSize * 0.9f;

        /// <summary>Inside GlBegin(GL.LINES): the heading handle of the chosen mech and the selection box being drawn.</summary>
        void DrawSelectionOverlay()
        {
            if (HandleUnit is ScenarioUnit u)
            {
                var p = ToGui(UnitPos(u));
                var h = HandlePos(u);
                var hot = _drag == Drag.Rotate || (h - Event.current.mousePosition).magnitude <= IconSize * 0.9f;
                var c = hot ? ShellOptionsLook.Red : new Color(1f, 1f, 1f, 0.8f);
                Line(p + HeadingDir(u.Heading) * IconSize * 1.6f, h, new Color(c.r, c.g, c.b, 0.6f), 1.5f);
                Circle(h, IconSize * 0.5f, c, 2f);
            }
            if (_drag == Drag.Box && _dragMoved)
            {
                var c = new Color(1f, 1f, 1f, 0.85f);
                var a = _dragFrom;
                var b = _boxTo;
                Line(a, new Vector2(b.x, a.y), c, 1.5f);
                Line(new Vector2(b.x, a.y), b, c, 1.5f);
                Line(b, new Vector2(a.x, b.y), c, 1.5f);
                Line(new Vector2(a.x, b.y), a, c, 1.5f);
            }
        }

        // ---- moving, turning, box ----

        void BeginMove(Vector2 mouse)
        {
            _moveFrom = ToWorld(mouse);
            _moveStart.Clear();
            foreach (var u in SelectedUnits()) _moveStart[u.Id] = new Vector2(u.X, u.Z);
        }

        void MoveTo(Vector2 mouse)
        {
            var d = ToWorld(mouse) - _moveFrom;
            foreach (var u in S.Units)
                if (_moveStart.TryGetValue(u.Id, out var start)) { u.X = start.x + d.x; u.Z = start.y + d.z; }
        }

        void EndMove()
        {
            // Each dropped mech stands on the floor nearest the one it was on (a hangar floor stays the floor).
            foreach (var u in S.Units) if (_moveStart.ContainsKey(u.Id)) u.Y = Floor(u.X, u.Z, u.Y);
            _moveStart.Clear();
        }

        void BeginRotate()
        {
            _headingStart.Clear();
            foreach (var u in SelectedUnits()) _headingStart[u.Id] = u.Heading;
        }

        /// <summary>The chosen mech faces the mouse; the other selected mechs turn by the same angle.</summary>
        void RotateTo(Vector2 mouse, bool fine)
        {
            if (!(S.Unit(_state.Unit ?? "") is ScenarioUnit primary) || !_headingStart.TryGetValue(primary.Id, out float from)) return;
            var v = mouse - ToGui(UnitPos(primary));
            if (v.magnitude < 2f) return;
            float step = fine ? 1f : 5f;
            float heading = Mathf.Repeat(Mathf.Round(Mathf.Atan2(v.x, -v.y) * Mathf.Rad2Deg / step) * step, 360f);
            float delta = heading - from;
            foreach (var u in S.Units)
                if (_headingStart.TryGetValue(u.Id, out float start)) u.Heading = Mathf.Repeat(start + delta, 360f);
        }

        void FinishBox(bool add)
        {
            var r = Rect.MinMaxRect(Mathf.Min(_dragFrom.x, _boxTo.x), Mathf.Min(_dragFrom.y, _boxTo.y),
                                    Mathf.Max(_dragFrom.x, _boxTo.x), Mathf.Max(_dragFrom.y, _boxTo.y));
            if (!add) { _state.Selection.Clear(); _state.Unit = null; }
            foreach (var u in S.Units)
                if (r.Contains(ToGui(UnitPos(u)))) _state.Selection.Add(u.Id);
            var first = SelectedUnits().FirstOrDefault();
            if (_state.Unit == null && first != null) _state.Unit = first.Id;
            if (first != null) _state.Group = S.Unit(_state.Unit).Group;
            int n = SelectedUnits().Count;
            _status = n > 0 ? Mw2Lang.Format("%d mechs selected.", n) : "";
        }

        void ToggleSelect(ScenarioUnit u)
        {
            if (IsSelected(u))
            {
                _state.Selection.Remove(u.Id);
                if (_state.Unit == u.Id) _state.Unit = _state.Selection.FirstOrDefault();
            }
            else
            {
                if (_state.Unit != null) _state.Selection.Add(_state.Unit);
                _state.Selection.Add(u.Id);
                _state.Unit = u.Id;
                _state.Group = u.Group;
            }
        }

        void DeleteUnits(List<ScenarioUnit> units)
        {
            foreach (var u in units) S.Units.Remove(u);
            _state.Unit = null;
            _state.Selection.Clear();
            _status = Mw2Lang.Format("%d mechs deleted.", units.Count);
            Changed();
        }

        void TurnSelected(float degrees)
        {
            foreach (var u in SelectedUnits()) u.Heading = Mathf.Repeat(u.Heading + degrees, 360f);
            Changed();
        }

        // ---- copy and paste ----

        void Copy()
        {
            var units = SelectedUnits();
            // In GROUPS and ROUTES the chosen group's mechs when no mech is chosen.
            if (units.Count == 0 && _state.Mode != Mode.Units && S.Group(_state.Group ?? "") is ScenarioGroup chosen)
                units = S.Members(chosen.Id).ToList();
            if (units.Count == 0) { _status = Mw2Lang.Tr("Select mechs to copy (click, Shift+click or a box)."); return; }
            _clipboard.Clear();
            foreach (var u in units)
            {
                var g = S.Group(u.Group);
                ScenarioGroup gc = null;
                if (g != null)
                {
                    gc = new ScenarioGroup { Id = g.Id, Name = g.Name, Side = g.Side, Loop = g.Loop, StartAfter = g.StartAfter, AttackAfter = g.AttackAfter, AttackGroup = g.AttackGroup };
                    foreach (var w in g.Route) gc.Route.Add(ClonePoint(w, 0f, 0f));
                }
                bool whole = g != null && S.Members(g.Id).All(m => units.Contains(m));
                _clipboard.Add(new Copied { Unit = CloneUnit(u), Group = gc, WholeGroup = whole });
            }
            _status = Mw2Lang.Format("Copied %d mechs.", units.Count);
        }

        /// <summary>Pastes the copied mechs with their centre at <paramref name="at"/>; returns the new mechs.</summary>
        List<ScenarioUnit> Paste(Vector3 at)
        {
            var pasted = new List<ScenarioUnit>();
            if (_clipboard.Count == 0) { _status = Mw2Lang.Tr("Nothing copied: Ctrl+C copies the selected mechs."); return pasted; }
            float cx = _clipboard.Average(c => c.Unit.X), cz = _clipboard.Average(c => c.Unit.Z);
            float dx = at.x - cx, dz = at.z - cz;
            var groupFor = new Dictionary<string, ScenarioGroup>();
            ScenarioGroup Destination(Copied c)
            {
                string key = c.Group?.Id ?? "";
                if (groupFor.TryGetValue(key, out var known)) return known;
                ScenarioGroup g = null;
                int count = _clipboard.Count(x => (x.Group?.Id ?? "") == key);
                var existing = c.Group != null ? S.Group(c.Group.Id) : null;
                if (!c.WholeGroup && existing != null && S.Members(existing.Id).Count() + count <= Scenario.MaxGroupUnits) g = existing;
                else
                {
                    var src = c.Group ?? new ScenarioGroup { Side = ScenarioGroup.Enemy, Name = "Group" };
                    g = new ScenarioGroup { Id = S.NewId("g"), Name = FreeGroupName(src.Name), Side = src.Side, Loop = c.WholeGroup && src.Loop, StartAfter = c.WholeGroup ? src.StartAfter : "", AttackAfter = c.WholeGroup ? src.AttackAfter : "", AttackGroup = c.WholeGroup ? src.AttackGroup : "" };
                    // A whole group brings its route, moved with it.
                    if (c.WholeGroup) foreach (var w in src.Route) g.Route.Add(ClonePoint(w, dx, dz));
                    S.Groups.Add(g);
                }
                groupFor[key] = g;
                return g;
            }
            foreach (var c in _clipboard)
            {
                var u = CloneUnit(c.Unit);
                u.Id = S.NewId("u");
                u.Name = FreeName(c.Unit.Name);
                u.Player = false;
                u.Group = Destination(c).Id;
                u.X += dx;
                u.Z += dz;
                u.Y = Floor(u.X, u.Z, u.Y);
                S.Units.Add(u);
                pasted.Add(u);
            }
            foreach (var g in groupFor.Values) foreach (var w in g.Route) w.Y = Floor(w.X, w.Z, w.Y);
            if (_state.Mode != Mode.Units) SetMode(Mode.Units);
            _state.Selection.Clear();
            foreach (var u in pasted) _state.Selection.Add(u.Id);
            _state.Unit = pasted[0].Id;
            _state.Group = pasted[0].Group;
            _status = Mw2Lang.Format("Pasted %d mechs.", pasted.Count);
            Changed();
            return pasted;
        }

        /// <summary>A copy beside the selection, a few icons to the side at the current zoom.</summary>
        void Duplicate()
        {
            var units = SelectedUnits();
            Copy();
            if (_clipboard.Count == 0 || units.Count == 0) return;
            float offset = IconSize * 5f / Mathf.Max(0.001f, PixelsPerMetre);
            Paste(new Vector3(units.Average(u => u.X) + offset, 0f, units.Average(u => u.Z) - offset));
        }

        string FreeGroupName(string name)
        {
            var used = new HashSet<string>(S.Groups.Select(g => g.Name));
            if (!used.Contains(name)) return name;
            for (int n = 2; ; n++)
                if (!used.Contains(name + " " + n)) return name + " " + n;
        }

        // ---- for the checks ----

        internal void CheckSelect(IEnumerable<string> ids)
        {
            _state.Selection.Clear();
            _state.Unit = null;
            foreach (string id in ids) { _state.Selection.Add(id); if (_state.Unit == null) _state.Unit = id; }
        }

        internal List<string> CheckSelected => SelectedUnits().Select(u => u.Id).ToList();

        /// <summary>A box drawn between two world points (UNITS mode).</summary>
        internal void CheckBox(Vector3 a, Vector3 b)
        {
            _dragFrom = ToGui(a);
            _boxTo = ToGui(b);
            FinishBox(false);
        }

        internal void CheckCopy() => Copy();
        internal List<ScenarioUnit> CheckPaste(Vector3 at) => Paste(at);

        /// <summary>Drags the heading handle of the chosen mech to face <paramref name="heading"/>.</summary>
        internal void CheckTurn(float heading)
        {
            if (!(S.Unit(_state.Unit ?? "") is ScenarioUnit u)) return;
            BeginRotate();
            RotateTo(ToGui(UnitPos(u)) + HeadingDir(heading) * 100f, false);
            Changed();
        }
    }
}
