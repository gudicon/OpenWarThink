using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MW2.Formats
{
    /// <summary>
    /// A mission of the game as a user scenario, so it can be opened in the scenario editor and changed: its teams
    /// become groups (side from STAR, units from GPS placed as the builder places them: the leader on the team's start
    /// NAVP, the others in the FTBL slots rotated by its heading, 0x1002a44b / 0x1002a57c), the AI teams' MTBL entries a
    /// route (go to nav 0x100, hold 0x200 / 0x400, destroy 0x2, team reset 0x200000), and the player's MTBL entries
    /// objectives (with their kind, 'M', voices and conditions), the leave-area pair and the time limit. Conditions
    /// on other teams' entries become events (an objective done / failed, a hidden destroy entry as "group
    /// destroyed", a player nav point as a zone trigger). What the scenario format cannot say is listed in the notes.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public static class ScenarioImport
    {
        /// <summary>A nav point further than this is one no one reaches (BET1 bet1gou1 at 40000, 4000, 4000).</summary>
        const float Unreachable = 20000f;

        public static Scenario FromMission(Mission m, ScenarioMapRef map, string title, List<string> notes)
        {
            var s = new Scenario { Name = string.IsNullOrWhiteSpace(title) ? map.Mission : title.Trim(), Map = map };
            var t0 = m.Teams.FirstOrDefault(t => t.Team == 0);
            NavPoint? Nav(string file) => m.NavPoints.Cast<NavPoint?>().FirstOrDefault(n => string.Equals(n.Value.File, file, StringComparison.OrdinalIgnoreCase));

            // ---- groups and units ----
            var groupOfTeam = new Dictionary<int, ScenarioGroup>();
            var groupOfFile = new Dictionary<string, ScenarioGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var team in m.Spawns.GroupBy(sp => sp.Team).OrderBy(g => g.Key))
            {
                var members = team.OrderByDescending(sp => sp.Player).ThenByDescending(sp => sp.Leader).ToList();
                var lead = members[0];
                string name = team.Key == 0 ? "Player lance" : !string.IsNullOrWhiteSpace(lead.DisplayName) ? lead.DisplayName.Trim() : lead.File;
                string unique = name;
                for (int n = 2; s.Groups.Any(g => g.Name == unique); n++) unique = $"{name} {n}";
                var group = new ScenarioGroup { Id = s.NewId("g"), Name = unique, Side = Mathf.Clamp(m.SideOf(team.Key), 0, 2) };
                if (team.Key == 0) group.Side = ScenarioGroup.Friendly;
                s.Groups.Add(group);
                groupOfTeam[team.Key] = group;
                foreach (var sp in members) groupOfFile[sp.File] = group;
                if (members.Any(sp => sp.Player)) groupOfFile["userstar"] = group;

                if (!m.TryGetTeamStart(team.Key, out var start)) notes.Add($"team {team.Key}: no start point; its units are at the map's origin");
                string formationName = team.Key < m.InitialFormationNames.Length ? m.InitialFormationNames[team.Key] : null;
                var formation = m.Formations.FirstOrDefault(f => string.Equals(f.Name, formationName, StringComparison.OrdinalIgnoreCase));   // none: zero slots, as in the mission
                double h = start.Heading * Math.PI / 180.0;
                float cos = (float)Math.Cos(h), sin = (float)Math.Sin(h);
                for (int slot = 0; slot < members.Count; slot++)
                {
                    var sp = members[slot];
                    Vector3 offset = Vector3.zero;
                    float heading = slot == 0 ? start.Heading : 0f;
                    if (formation != null && formation.Slots.Count > 0)
                    {
                        offset = formation.InitialOffset(slot);
                        heading = formation.InitialHeading(slot, start.Heading);
                    }
                    var at = start.Position + new Vector3(offset.x * cos + offset.z * sin, 0, -offset.x * sin + offset.z * cos);
                    s.Units.Add(new ScenarioUnit
                    {
                        Id = s.NewId("u"), Name = string.IsNullOrWhiteSpace(sp.DisplayName) ? sp.Model : sp.DisplayName.Trim(),
                        Model = (sp.Model ?? "").ToLowerInvariant(), Mek = (sp.Loadout ?? "").ToUpperInvariant(), Group = group.Id,
                        X = at.x, Y = 0f, Z = at.z, Heading = Mathf.Repeat(heading, 360f), Player = sp.Player,
                        Skill = Mathf.Clamp(sp.PilotSkill == 0 ? 1 : sp.PilotSkill, 1, 6), AiStyle = Math.Max(0, sp.AiStyle),
                        Inspect = (sp.InspectText ?? "").Trim()
                    });
                }
            }
            if (t0 == null) { notes.Add("the mission has no table for the player's team"); return s; }

            // ---- what the player's entries stand for ----
            var objectiveOf = new Dictionary<int, ScenarioObjective>();
            var helperOf = new Dictionary<int, ScenarioGroup>();          // hidden destroy entries: "group destroyed"
            var navTrigger = new Dictionary<int, ScenarioTrigger>();       // the player's go-to-nav entries, as zone triggers
            var handled = new HashSet<int> { 0 };
            for (int i = 1; i < t0.Orders.Count; i++)
            {
                var o = t0.Orders[i];
                if (o.Mask == MissionOrder.Destroy && !o.Vital && o.Kind == 0 && o.Target != null && groupOfFile.TryGetValue(o.Target, out var hg) && o.Target != "userstar")
                {
                    helperOf[i] = hg;
                    handled.Add(i);
                }
            }

            // Objectives first, so conditions can name them.
            for (int i = 1; i < t0.Orders.Count; i++)
            {
                var o = t0.Orders[i];
                // An objective: on the objectives screen ('V'), or listed in a group (kind) with a text a 0x40000 entry may show.
                if (handled.Contains(i) || !(o.Vital || (o.Kind != 0 && !string.IsNullOrWhiteSpace(o.Text))) || (o.Mask & 0xFFFF0000u) != 0) continue;
                if (o.Mask == MissionOrder.LeaveArea) continue;
                var ob = new ScenarioObjective
                {
                    Id = s.NewId("o"), Text = (o.Text ?? "").Trim(), Required = o.Mandatory || o.Kind == 8, Return = o.Kind == 8,
                    Bounty = o.Kind == 4 || o.Kind == 0, SuccessSound = (o.StartSound ?? "").Trim(), FailureSound = (o.FinishSound ?? "").Trim()
                };
                if (ob.Text.Length > ScenarioObjective.MaxText) ob.Text = ob.Text.Substring(0, ScenarioObjective.MaxText);
                var gts = Enumerable.Range(0, m.Destructibles.Count)
                    .Where(k => string.Equals(m.Destructibles[k].File, o.Target, StringComparison.OrdinalIgnoreCase) && (m.Destructibles[k].ObjectiveMask & (int)o.Mask) != 0).ToList();
                var nav = Nav(o.Target);
                bool ok = true;
                switch (o.Mask)
                {
                    case MissionOrder.Destroy:
                    case MissionOrder.Protect:
                    case 0x8:
                        if (o.Target != null && groupOfFile.TryGetValue(o.Target, out var g))
                        {
                            ob.Type = o.Mask == MissionOrder.Destroy ? ScenarioObjective.DestroyGroup : o.Mask == MissionOrder.Protect ? ScenarioObjective.ProtectGroup : ScenarioObjective.IdentifyGroup;
                            ob.Group = g.Id;
                            var lead = s.Members(g.Id).FirstOrDefault();
                            if (lead != null) { ob.X = lead.X; ob.Z = lead.Z; }
                        }
                        else if (gts.Count > 0)
                        {
                            if (o.Mask == MissionOrder.Protect) ob.Type = ScenarioObjective.ProtectStructures;
                            else if (gts.Count == 1) ob.Type = o.Mask == 0x8 ? ScenarioObjective.IdentifyStructure : ScenarioObjective.DestroyStructure;
                            else if (o.Mask == MissionOrder.Destroy) ob.Type = ScenarioObjective.DestroyStructures;
                            else { ob.Type = ScenarioObjective.IdentifyStructure; notes.Add($"entry {i} \"{o.Text}\": identify {gts.Count} structures, only the first is kept"); }
                            if (ob.OneStructure) ob.Structure = gts[0];
                            else ob.Structures.AddRange(gts);
                        }
                        else ok = false;
                        break;
                    case MissionOrder.GotoNav:
                        if (nav == null) { ok = false; break; }
                        var p = nav.Value.Position;
                        if (new Vector2(p.x, p.z).magnitude > Unreachable)
                        {
                            // BET1 entry 5: a point no one reaches, closed by a 0x100000 entry on hidden destroy entries.
                            var closer = t0.Orders.Select((x, k) => (x, k)).FirstOrDefault(e => e.x.Mask == 0x100000 && e.x.TargetTeam == 0 && e.x.TargetOrder == i);
                            var groups = closer.x == null ? new List<ScenarioGroup>()
                                : closer.x.ConditionA.Select((a, c) => (a, b: closer.x.ConditionB[c] & 0xf)).Where(x => x.b == 0 && helperOf.ContainsKey(x.a)).Select(x => helperOf[x.a]).Distinct().ToList();
                            if (groups.Count == 0) { ok = false; break; }
                            ob.Type = ScenarioObjective.DestroyGroups;
                            ob.Groups.AddRange(groups.Select(g2 => g2.Id));
                            handled.Add(closer.k);
                        }
                        else
                        {
                            ob.Type = ScenarioObjective.ReachZone;
                            ob.X = p.x; ob.Z = p.z; ob.Radius = Mathf.Max(10f, nav.Value.Radius > 0 ? nav.Value.Radius : 100f);
                        }
                        break;
                    default:
                        ok = false;
                        break;
                }
                if (!ok) { notes.Add($"entry {i} \"{o.Text}\" (type 0x{o.Mask:x} on {o.Target}): not carried over"); continue; }
                if (ob.Type == ScenarioObjective.ProtectStructures || ob.Type == ScenarioObjective.DestroyStructures || ob.OneStructure)
                {
                    // The icon by the first of its structures is placed by the editor; here at the map's origin.
                    ob.X = 0f; ob.Z = 0f;
                }
                s.Objectives.Add(ob);
                objectiveOf[i] = ob;
                handled.Add(i);
            }

            // The player's go-to-nav entries without 'V' (BET1 entry 1 "Goto Nav Alpha"): the player's nav points.
            var mine = s.Groups.FirstOrDefault(g => s.Members(g.Id).Any(u => u.Player));
            for (int i = 1; i < t0.Orders.Count; i++)
            {
                var o = t0.Orders[i];
                if (handled.Contains(i) || o.Mask != MissionOrder.GotoNav || Nav(o.Target) is not NavPoint nav) continue;
                if (mine != null)
                    mine.Route.Add(new ScenarioWaypoint { X = nav.Position.x, Z = nav.Position.z, Radius = Mathf.Max(10f, nav.Radius > 0 ? nav.Radius : 100f), Name = (nav.Name ?? "").Trim() });
                handled.Add(i);
                // Entries waiting for it wait for the player there: a zone trigger.
                navTrigger[i] = new ScenarioTrigger
                {
                    Id = s.NewId("t"), Name = string.IsNullOrWhiteSpace(nav.Name) ? $"Reached {o.Target}" : $"Reached {nav.Name.Trim()}",
                    Condition = ScenarioTrigger.PlayerInZone, X = nav.Position.x, Z = nav.Position.z,
                    Radius = Mathf.Max(10f, nav.Radius > 0 ? nav.Radius : 100f), Action = ScenarioTrigger.Nothing
                };
            }
            // Other player nav points (type 1 of team 0) the entries do not name, so the player still sees them.
            if (mine != null)
                foreach (var nav in m.NavPoints.Where(n => n.Team == 0 && n.Type == 1))
                {
                    var p = nav.Position;
                    if (mine.Route.Any(w => Mathf.Abs(w.X - p.x) < 1f && Mathf.Abs(w.Z - p.z) < 1f)) continue;
                    if (s.Objectives.Any(ob => ob.Type == ScenarioObjective.ReachZone && Mathf.Abs(ob.X - p.x) < 1f && Mathf.Abs(ob.Z - p.z) < 1f)) continue;
                    mine.Route.Add(new ScenarioWaypoint { X = p.x, Z = p.z, Radius = Mathf.Max(10f, nav.Radius > 0 ? nav.Radius : 100f), Name = (nav.Name ?? "").Trim() });
                }
            var usedTriggers = new HashSet<ScenarioTrigger>();

            // An entry's conditions as an event; false when they cannot be said.
            bool Event(MissionOrder o, int ownTeam, out string ev, string what)
            {
                ev = "";
                var parts = new List<string>();
                bool partial = false;
                for (int c = 0; c < o.ConditionTypes.Length && c < 8; c++)
                {
                    char kind = o.ConditionTypes[c];
                    if (kind != 'C' && kind != 'S' && kind != 'F') break;
                    int a = c < o.ConditionA.Length ? o.ConditionA[c] : 0, b = c < o.ConditionB.Length ? o.ConditionB[c] & 0xf : 0;
                    if (b == ownTeam && ownTeam != 0) continue;          // the team's own chain
                    if (b == 0 && a == 0) continue;                      // the start point: at once
                    if (b != 0) { partial = true; continue; }
                    if (objectiveOf.TryGetValue(a, out var ob))
                    {
                        if (kind == 'S') parts.Add(ScenarioEvent.Make(ScenarioEvent.Done, ob.Id));
                        else if (kind == 'F') parts.Add(ScenarioEvent.Make(ScenarioEvent.Failed, ob.Id));
                        else { parts.Add(ScenarioEvent.Make(ScenarioEvent.Done, ob.Id)); parts.Add(ScenarioEvent.Make(ScenarioEvent.Failed, ob.Id)); }
                    }
                    else if (helperOf.TryGetValue(a, out var g)) parts.Add(ScenarioEvent.Make(ScenarioEvent.Destroyed, g.Id));
                    else if (navTrigger.TryGetValue(a, out var t)) { parts.Add(ScenarioEvent.Make(ScenarioEvent.Trigger, t.Id)); usedTriggers.Add(t); }
                    else partial = true;
                }
                if (o.AllConditions && parts.Count > 1) notes.Add($"{what}: waits for all of {parts.Count} events; kept as any of them");
                if (partial) notes.Add($"{what}: a condition on another entry is not carried over");
                ev = ScenarioEvent.Join(parts.Take(ScenarioEvent.MaxAny));
                return true;
            }

            foreach (var (i, ob) in objectiveOf.Select(p => (p.Key, p.Value)).ToList())
            {
                Event(t0.Orders[i], 0, out string ev, $"objective \"{ob.Text}\"");
                ob.After = ev;
                // A 0x40000 entry on it shows it later (its 'V' toggled): hidden until its own event.
                var show = t0.Orders.Select((x, k) => (x, k)).FirstOrDefault(e => e.x.Mask == 0x40000 && e.x.TargetTeam == 0 && e.x.TargetOrder == i);
                if (show.x != null && !t0.Orders[i].Vital)
                {
                    Event(show.x, 0, out string showEv, $"objective \"{ob.Text}\" (shown later)");
                    if (!string.IsNullOrEmpty(showEv)) { ob.After = showEv; ob.Hidden = true; }
                    handled.Add(show.k);
                }
            }

            // ---- the rest of the player's table ----
            for (int i = 1; i < t0.Orders.Count; i++)
            {
                if (handled.Contains(i)) continue;
                var o = t0.Orders[i];
                string what = $"entry {i} (0x{o.Mask:x}{(string.IsNullOrWhiteSpace(o.Text) ? "" : " \"" + o.Text.Trim() + "\"")})";
                switch (o.Mask)
                {
                    case MissionOrder.LeaveArea:
                    {
                        var nav = Nav(o.Target);
                        if (nav == null) { notes.Add(what + ": no nav point"); break; }
                        if (s.AreaRadius <= 0f)
                        {
                            s.AreaRadius = nav.Value.Radius; s.AreaX = nav.Value.Position.x; s.AreaZ = nav.Value.Position.z;
                            s.LeavingSound = (o.StartSound ?? "").Trim();
                        }
                        else s.LeftSound = (o.StartSound ?? "").Trim();
                        handled.Add(i);
                        break;
                    }
                    case 0x20000:
                    case 0x10000:
                    {
                        // After the leave-area pair: part of it. 'F' on a protection: the protection is required.
                        int a = o.ConditionA.Length > 0 ? o.ConditionA[0] : -1;
                        if (a > 0 && t0.Orders[a].Mask == MissionOrder.LeaveArea) { handled.Add(i); break; }
                        if (o.Mask == 0x20000 && o.ConditionTypes == "F" && objectiveOf.TryGetValue(a, out var pob) &&
                            (pob.Type == ScenarioObjective.ProtectGroup || pob.Type == ScenarioObjective.ProtectStructures))
                        {
                            pob.Required = true;
                            handled.Add(i);
                            break;
                        }
                        Event(o, 0, out string ev, what);
                        if (string.IsNullOrEmpty(ev)) { notes.Add(what + ": ends the mission on conditions not carried over"); handled.Add(i); break; }
                        s.Triggers.Add(new ScenarioTrigger
                        {
                            Id = s.NewId("t"), Name = o.Mask == 0x10000 ? "Mission won" : "Mission lost", Condition = ScenarioTrigger.AfterEvent, Event = ev,
                            Action = o.Mask == 0x10000 ? ScenarioTrigger.Victory : ScenarioTrigger.Defeat
                        });
                        handled.Add(i);
                        break;
                    }
                    case MissionOrder.Hold:
                    case MissionOrder.HoldWith:
                    case 0:
                        if (!string.IsNullOrWhiteSpace(o.StartSound))
                        {
                            // BET1 entry 11: hold 5 s once the 3rd floor is done, then its voice (bet1001S).
                            Event(o, 0, out string ev, what);
                            s.Triggers.Add(new ScenarioTrigger
                            {
                                Id = s.NewId("t"), Name = $"Radio {o.StartSound.Trim()}", Condition = string.IsNullOrEmpty(ev) ? ScenarioTrigger.TimePassed : ScenarioTrigger.AfterEvent,
                                Event = ev, Seconds = 0, Delay = Math.Max(0, o.TimeLimit), Sound = o.StartSound.Trim(), Action = ScenarioTrigger.Nothing,
                                Message = (o.Text ?? "").Trim()
                            });
                        }
                        else notes.Add(what + ": a hold without a voice, not carried over");
                        handled.Add(i);
                        break;
                    case 0x100000:
                        // A closer of a protection once the required entries succeeded: the compiler adds its own.
                        if (objectiveOf.TryGetValue(o.TargetOrder, out var cob) && (cob.Type == ScenarioObjective.ProtectGroup || cob.Type == ScenarioObjective.ProtectStructures))
                        { handled.Add(i); break; }
                        notes.Add(what + $": sets entry {o.TargetOrder} done; not carried over");
                        handled.Add(i);
                        break;
                    default:
                        notes.Add(what + ": not carried over");
                        handled.Add(i);
                        break;
                }
            }
            s.TimeLimit = Math.Max(0, t0.TimeLimit);
            s.VictorySound = (t0.SuccessSound ?? "").Trim();
            s.DefeatSound = (t0.FailureSound ?? "").Trim();

            // ---- the AI teams' routes ----
            foreach (var t in m.Teams.Where(x => x.Team != 0).OrderBy(x => x.Team))
            {
                if (!groupOfTeam.TryGetValue(t.Team, out var g)) { if (t.Orders.Count > 1) notes.Add($"team {t.Team}: orders without units"); continue; }
                var lead = s.Members(g.Id).FirstOrDefault();
                Vector3 last = lead != null ? new Vector3(lead.X, 0f, lead.Z) : Vector3.zero;
                for (int i = 1; i < t.Orders.Count; i++)
                {
                    var o = t.Orders[i];
                    string what = $"team {t.Team} ({g.Name}) entry {i} (0x{o.Mask:x})";
                    Event(o, t.Team, out string ev, what);
                    var nav = Nav(o.Target);
                    switch (o.Mask)
                    {
                        case MissionOrder.Destroy:
                        {
                            if (o.Target == null || !groupOfFile.TryGetValue(o.Target, out var target) || target == g)
                            {
                                notes.Add(what + $": destroys {o.Target}, not a group; not carried over");
                                break;
                            }
                            if (!string.IsNullOrEmpty(ev) && string.IsNullOrEmpty(g.AttackAfter))
                            {
                                g.AttackAfter = ev;
                                g.AttackGroup = target.Id;
                            }
                            else g.Route.Add(new ScenarioWaypoint { X = last.x, Z = last.z, Action = ScenarioWaypoint.Destroy, TargetGroup = target.Id });
                            break;
                        }
                        case MissionOrder.GotoNav:
                            if (nav == null) { notes.Add(what + ": no nav point"); break; }
                            if (g.Route.Count == 0 && !string.IsNullOrEmpty(ev)) g.StartAfter = ev;
                            last = nav.Value.Position;
                            g.Route.Add(new ScenarioWaypoint { X = last.x, Z = last.z, Radius = Mathf.Max(10f, nav.Value.Radius > 0 ? nav.Value.Radius : 40f) });
                            break;
                        case MissionOrder.Hold:
                        case MissionOrder.HoldWith:
                            if (nav != null) last = nav.Value.Position;
                            if (g.Route.Count == 0 && !string.IsNullOrEmpty(ev)) g.StartAfter = ev;
                            g.Route.Add(new ScenarioWaypoint
                            {
                                X = last.x, Z = last.z, Action = ScenarioWaypoint.Hold, HoldSeconds = o.TimeLimit < 0 ? 0 : Math.Max(1, o.TimeLimit),
                                Radius = nav != null && nav.Value.Radius > 0 ? nav.Value.Radius : 40f
                            });
                            break;
                        case 0x200000:
                            g.Loop = true;
                            break;
                        default:
                            notes.Add(what + ": not carried over");
                            break;
                    }
                }
            }
            s.Triggers.InsertRange(0, navTrigger.Values.Where(usedTriggers.Contains));
            return s;
        }
    }
}
