using System.Collections.Generic;
using UnityEngine;

namespace MW2.Autopilot
{
    /// <summary>
    /// Test tooling, not logic of the original: a route over the whole mission, so that units which wait for a trigger get one.
    /// First every NAV, then every unit that is still powered down. A stop is done after a wait on the spot, or given up when
    /// the pilot cannot get there in time. The route reads the scene directly; runs made with it say nothing about difficulty.
    /// </summary>
    public sealed class PilotTour
    {
        const float NavRadius = 60f, UnitRadius = 90f, NavWait = 8f, UnitWait = 25f, StopLimit = 150f;
        public int Reached, Skipped;
        /// <summary>Pilot time when nothing was left to visit; negative while the tour runs.</summary>
        public float DoneAt = -1f;
        readonly HashSet<int> _navs = new HashSet<int>();
        readonly HashSet<Mw2MechCombat> _units = new HashSet<Mw2MechCombat>();
        int _nav = -1;
        Mw2MechCombat _unit;
        float _begun, _arrived = -1f;

        public string Stop => _unit != null ? "unit " + _unit.name : "nav " + _nav;

        /// <summary>The current stop; false when the tour is over. <paramref name="wait"/>: the pilot is there and stands.</summary>
        public bool Update(Mw2MissionDirector director, Mw2MechCombat self, float now, out Vector3 goal, out bool wait)
        {
            goal = self.transform.position; wait = false;
            // A unit that woke up (or died) needs no visit any more.
            if (_unit != null && (_unit.Destroyed || !_unit.PoweredDown)) Leave("awake", now);
            if (_nav < 0 && _unit == null && !Next(director, self, now))
            {
                if (DoneAt < 0) { DoneAt = now; MissionTelemetry.Note("tour_done", "reached=" + Reached + ";skipped=" + Skipped); }
                return false;
            }
            bool toUnit = _unit != null;
            goal = toUnit ? _unit.transform.position : director.Navs[_nav].Position;
            if (_arrived < 0 && Flat(goal, self.transform.position) <= (toUnit ? UnitRadius : NavRadius)) _arrived = now;
            if (_arrived >= 0)
            {
                wait = true;
                if (now - _arrived >= (toUnit ? UnitWait : NavWait)) { Reached++; Leave(toUnit ? "still down" : "visited", now); }
            }
            else if (now - _begun > StopLimit) { Skipped++; Leave("not reached", now); }
            return true;
        }

        bool Next(Mw2MissionDirector director, Mw2MechCombat self, float now)
        {
            float best = float.PositiveInfinity;
            var from = self.transform.position;
            for (int i = 0; i < director.Navs.Count; i++)
            {
                float d = Flat(director.Navs[i].Position, from);
                if (!_navs.Contains(i) && d < best) { best = d; _nav = i; }
            }
            if (_nav < 0)
                foreach (var unit in Object.FindObjectsByType<Mw2MechCombat>(FindObjectsSortMode.None))
                {
                    if (unit == self || unit.Destroyed || !unit.PoweredDown || _units.Contains(unit)) continue;
                    float d = Flat(unit.transform.position, from);
                    if (d < best) { best = d; _unit = unit; }
                }
            if (_nav < 0 && _unit == null) return false;
            if (_nav >= 0) _navs.Add(_nav); else _units.Add(_unit);
            _begun = now; _arrived = -1f;
            return true;
        }

        void Leave(string how, float now)
        {
            MissionTelemetry.Note("tour", Stop + ";" + how + ";" + (now - _begun).ToString("0") + "s");
            _nav = -1; _unit = null; _arrived = -1f;
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0; return Vector3.Distance(a, b); }
    }
}
