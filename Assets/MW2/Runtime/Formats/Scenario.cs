using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace MW2.Formats
{
    /// <summary>
    /// The map a scenario is played on, kept apart from the scenario's own contents so that the same scenario format can
    /// later name a map published by a mod. Source "original": a mission of the game (its SCN1 tree in MW2.PRJ or a
    /// MISSIONS\*.MWM archive) whose terrain, buildings, sky and light are used, without its units and orders.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioMapRef
    {
        public const string Original = "original";
        public const string ModMap = "mod";

        public string Source = Original;
        /// <summary>The mission prefix of an original map (BAS4, BET1...).</summary>
        public string Mission = "";
        /// <summary>For a mod map: the id of the mod that publishes it (not read yet: map mods are a later step).</summary>
        public string Mod = "";

        public Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["source"] = Source, ["mission"] = Mission, ["mod"] = Mod
        };

        public static ScenarioMapRef FromJson(Dictionary<string, object> o) => new ScenarioMapRef
        {
            Source = MiniJson.Text(o, "source") ?? Original,
            Mission = (MiniJson.Text(o, "mission") ?? "").ToUpperInvariant(),
            Mod = MiniJson.Text(o, "mod") ?? ""
        };

        public override string ToString() => Source == Original ? Mission : Mod + ":" + Mission;
    }

    /// <summary>A unit placed by the author: a mech of the game's mech table with one of its standard configurations.</summary>
    public sealed class ScenarioUnit
    {
        public string Id = "", Name = "", Model = "", Mek = "", Group = "";
        /// <summary>Position in metres (game axes, the same as the scene's). Y is the floor the author put it on.</summary>
        public float X, Y, Z;
        /// <summary>Heading of the hull in degrees (0 = +Z, clockwise seen from above, as the game's headings).</summary>
        public float Heading;
        public bool Player;
        /// <summary>GPS parameter 4 (pilot skill, 1..6; 0x10007f35 clamps it).</summary>
        public int Skill = 3;
        /// <summary>GPS +0x14, the AI style (index of the style table, 0x10007f35). The editor gives a vehicle the style
        /// the game's missions give it most often; mechs keep 0.</summary>
        public int AiStyle;
        /// <summary>GPS +0x44, the text the player reads when inspecting the unit with I (0x10065990); empty: the group's name.</summary>
        public string Inspect = "";
    }

    /// <summary>One point of a group's route and what the group does there.</summary>
    public sealed class ScenarioWaypoint
    {
        public const string Move = "move", Hold = "hold", Destroy = "destroy";
        public float X, Y, Z;
        /// <summary>Arrival radius in metres (NAVP +0x18).</summary>
        public float Radius = 40f;
        public string Action = Move;
        /// <summary>Hold: seconds the group stays (MTBL order +0x2A); 0 holds to the end (no time limit, -1).</summary>
        public int HoldSeconds = 30;
        /// <summary>The nav point's name (NAVP +0x1C), shown for the player's points; empty: "NAV n".</summary>
        public string Name = "";
        /// <summary>Destroy: the group to attack.</summary>
        public string TargetGroup = "";
    }

    /// <summary>A group of units: one team of the game with its side, its orders and its formation.</summary>
    public sealed class ScenarioGroup
    {
        public const int Friendly = 0, Enemy = 1, Neutral = 2;
        public string Id = "", Name = "";
        /// <summary>Side towards the player (STAR +4): 0 the player's side, 1 enemy, 2 neutral.</summary>
        public int Side = Enemy;
        /// <summary>After the last point the route starts again (order 0x200000, reset of the team).</summary>
        public bool Loop;
        public readonly List<ScenarioWaypoint> Route = new List<ScenarioWaypoint>();
        /// <summary>The route starts only after this event (<see cref="ScenarioEvent"/>; empty: at once). Until then the
        /// group stands at its start point, as the shipped tables keep a team on its start entry.</summary>
        public string StartAfter = "";
        /// <summary>After this event the group attacks <see cref="AttackGroup"/> before anything else on its route (a
        /// destroy entry right after the start point, current as soon as its condition holds), then goes on.</summary>
        public string AttackAfter = "", AttackGroup = "";
    }

    /// <summary>
    /// An event other parts of a scenario wait for, kept as text: "" at once, "trigger:ID" when the trigger fires,
    /// "done:ID" / "failed:ID" when the objective succeeds / fails, "destroyed:ID" when every unit of the group is
    /// destroyed; several joined by "|" mean any of them (an OR of up to 8 conditions, MTBL +0xA). Compiled into the
    /// MTBL conditions 'S' / 'F' on the entries that stand for them (FUN_10041469 0x10041469), as the shipped tables
    /// chain their entries; a destroyed group is a hidden destroy entry of team 0, as BET1's entries 6..9.
    /// </summary>
    public static class ScenarioEvent
    {
        public const string Trigger = "trigger", Done = "done", Failed = "failed", Destroyed = "destroyed";
        public const int MaxAny = 8;

        public static string Make(string kind, string id) => string.IsNullOrEmpty(id) ? "" : kind + ":" + id;

        /// <summary>The events of an "any of" text.</summary>
        public static List<string> Split(string ev) =>
            string.IsNullOrEmpty(ev) ? new List<string>() : ev.Split('|').Where(x => x.Length > 0).ToList();

        public static string Join(IEnumerable<string> events) => string.Join("|", events.Where(x => !string.IsNullOrEmpty(x)).Distinct());

        public static bool Parse(string ev, out string kind, out string id)
        {
            kind = id = "";
            if (string.IsNullOrEmpty(ev)) return false;
            int colon = ev.IndexOf(':');
            if (colon <= 0) return false;
            kind = ev.Substring(0, colon);
            id = ev.Substring(colon + 1);
            return true;
        }

        /// <summary>The event in words, or null when something it names no longer exists.</summary>
        public static string Describe(Scenario s, string ev)
        {
            var parts = Split(ev);
            if (parts.Count == 0) return "at once";
            var words = new List<string>();
            foreach (string part in parts)
            {
                if (!Parse(part, out string kind, out string id)) return null;
                string w = null;
                if (kind == Trigger) w = s.Trigger(id) is ScenarioTrigger t ? $"trigger \"{t.Name}\" fires" : null;
                else if (kind == Done || kind == Failed)
                    w = s.Objective(id) is ScenarioObjective o ? $"objective \"{o.Text}\" {(kind == Done ? "done" : "failed")}" : null;
                else if (kind == Destroyed) w = s.Group(id) is ScenarioGroup g ? $"group \"{g.Name}\" destroyed" : null;
                if (w == null) return null;
                words.Add(w);
            }
            return string.Join(" or ", words);
        }
    }

    /// <summary>A trigger: a condition checked every frame of the mission and the action taken when it holds.</summary>
    public sealed class ScenarioTrigger
    {
        public const string PlayerInZone = "player-in-zone", GroupDestroyed = "group-destroyed",
                            ObjectiveDone = "objective-done", ObjectiveFailed = "objective-failed", TimePassed = "time", AfterEvent = "event";
        public const string ShowMessage = "message", Victory = "victory", Defeat = "defeat", Nothing = "none";
        public string Id = "", Name = "";
        public string Condition = PlayerInZone;
        /// <summary>Zone centre and radius in metres (player-in-zone).</summary>
        public float X, Y, Z, Radius = 60f;
        /// <summary>The group whose units must all be destroyed (group-destroyed).</summary>
        public string Group = "";
        /// <summary>The objective of objective-done / objective-failed.</summary>
        public string Objective = "";
        /// <summary>Seconds of mission time for TimePassed.</summary>
        public int Seconds = 60;
        /// <summary>AfterEvent: the event (<see cref="ScenarioEvent"/>) the trigger follows.</summary>
        public string Event = "";
        /// <summary>Seconds between the condition holding and the action (BET1 entry 11: a hold of 5 s after the 3rd floor,
        /// then its voice); 0 at once.</summary>
        public int Delay;
        /// <summary>A radio voice (SNDS) played with the message, as the missions' radio (FUN_10010b21 0x10010b21); empty: none.</summary>
        public string Sound = "";
        public string Action = ShowMessage;
        public string Message = "";
        /// <summary>Fires only the first time the condition holds; otherwise again each time it becomes true.</summary>
        public bool Once = true;
    }

    /// <summary>
    /// A mission objective of the player: an entry of the player's MTBL table that the objectives screen (F12, 0x1006842b)
    /// lists and the mission result counts (Mission_CheckObjectives 0x100421e6: every required entry succeeded wins).
    /// </summary>
    public sealed class ScenarioObjective
    {
        public const string DestroyGroup = "destroy", ReachZone = "reach", ProtectGroup = "protect", DestroyStructure = "structure",
                            ProtectStructures = "protect-structures", IdentifyGroup = "identify", IdentifyStructure = "identify-structure",
                            DestroyGroups = "destroy-groups", DestroyStructures = "destroy-structures";
        /// <summary>The types about a list of structures (<see cref="Structures"/>, the zone's in the editor).</summary>
        public bool StructureList => Type == ProtectStructures || Type == DestroyStructures;
        /// <summary>DestroyGroups: every unit of these groups (BET1 "Destroy all enemy resistance").</summary>
        public readonly List<string> Groups = new List<string>();
        /// <summary>The types about one structure of the map (<see cref="Structure"/>).</summary>
        public bool OneStructure => Type == DestroyStructure || Type == IdentifyStructure;
        /// <summary>The types about a group (<see cref="Group"/>).</summary>
        public bool AboutGroup => Type == DestroyGroup || Type == ProtectGroup || Type == IdentifyGroup;
        /// <summary>ProtectStructures: the structures in the zone (GT record places), kept by the editor from the map.</summary>
        public readonly List<int> Structures = new List<int>();
        /// <summary>Listed under "Bounty:" (MTBL kind 4): optional, like a bonus.</summary>
        public bool Bounty;
        /// <summary>Radio voices (SNDS) when it succeeds / fails: MTBL entry +0x34 / +0x3F, played by FUN_10040fbe
        /// 0x10040fbe with "%s successful" / "%s failed". Empty: silent.</summary>
        public string SuccessSound = "", FailureSound = "";
        /// <summary>The objectives screen shows 32 characters a line and wraps the rest once (0x1006842b).</summary>
        public const int MaxText = 60;
        public string Id = "", Text = "";
        public string Type = DestroyGroup;
        public string Group = "";
        /// <summary>DestroyStructure: the map's structure, by its place among the mission's GT records (-1: none).</summary>
        public int Structure = -1;
        /// <summary>The zone of ReachZone (a visible nav point of the player), and the icon's place for the others.</summary>
        public float X, Y, Z, Radius = 60f;
        /// <summary>Required ('M', "Target:"): the mission is won when all required ones are done; a required protection
        /// failing loses it. Optional ones are "Bonus:".</summary>
        public bool Required = true;
        /// <summary>A required objective listed under "Return:" (MTBL kind 8, 'M'), as the way out of the shipped missions.</summary>
        public bool Return;
        /// <summary>The objective starts only after this event (<see cref="ScenarioEvent"/>); empty: at the start.</summary>
        public string After = "";
        /// <summary>With <see cref="After"/>: not on the objectives screen until it starts (no 'V', switched on by a 0x40000 entry).</summary>
        public bool Hidden;
    }

    /// <summary>A problem the author has to fix before the scenario can run; Object is the id of the object to select.</summary>
    public sealed class ScenarioProblem
    {
        public string Object, Text;
        public ScenarioProblem(string obj, string text) { Object = obj; Text = text; }
        public override string ToString() => Text;
    }

    /// <summary>
    /// A user scenario made in the scenario editor: units, groups with routes, and triggers on an existing map.
    /// It is stored as JSON (format 1) and turned into the game's own mission records by <see cref="ScenarioCompiler"/>,
    /// so it plays through the normal simulation, AI and objectives. Port addition with no counterpart in the original.
    /// </summary>
    public sealed class Scenario
    {
        public const int Format = 1;
        /// <summary>Most units in one group: an FTBL formation has at most eight slots (FUN_1006ff07 0x1006ff07).</summary>
        public const int MaxGroupUnits = 8;
        /// <summary>Teams are 0..15 (GPS +4); team 0 is the player's, so at most 15 other groups.</summary>
        public const int MaxGroups = 16;

        public string Name = "New scenario", Description = "";
        public ScenarioMapRef Map = new ScenarioMapRef();
        public readonly List<ScenarioGroup> Groups = new List<ScenarioGroup>();
        public readonly List<ScenarioUnit> Units = new List<ScenarioUnit>();
        public readonly List<ScenarioTrigger> Triggers = new List<ScenarioTrigger>();
        public readonly List<ScenarioObjective> Objectives = new List<ScenarioObjective>();
        /// <summary>Time limit of the mission in seconds (MTBL header +0xC of the player's team), 0 = none.</summary>
        public int TimeLimit;
        /// <summary>The player's team's mission success / failure voices (MTBL header +0x12 / +0x1D, Mission_Announce
        /// 0x1004127f). Empty: silent.</summary>
        public string VictorySound = "", DefeatSound = "";
        /// <summary>The period the mission starts in (INIT +8: 0 dawn, 1 day, 2 dusk, 3 night); -1 keeps the map's own.</summary>
        public int Period = -1;
        /// <summary>
        /// The mission area: a circle (metres) around (AreaX, AreaZ); 0 = none. As BET1's team 0 entries 13..15: leaving
        /// it warns (0x2000 on a nav point of that radius), going 200 m further loses the mission (0x2000, then 0x20000).
        /// </summary>
        public float AreaRadius, AreaX, AreaZ;
        /// <summary>The voices of the warning and of leaving (the entries' success sounds, as BET1's gene018S / gene019S).</summary>
        public string LeavingSound = "", LeftSound = "";
        public int NextId = 1;

        public string NewId(string prefix) => prefix + (NextId++).ToString(CultureInfo.InvariantCulture);

        public ScenarioGroup Group(string id) => Groups.FirstOrDefault(g => g.Id == id);
        public ScenarioUnit Unit(string id) => Units.FirstOrDefault(u => u.Id == id);
        public ScenarioTrigger Trigger(string id) => Triggers.FirstOrDefault(t => t.Id == id);
        public ScenarioObjective Objective(string id) => Objectives.FirstOrDefault(o => o.Id == id);
        public IEnumerable<ScenarioUnit> Members(string group) => Units.Where(u => u.Group == group);
        public ScenarioUnit PlayerUnit => Units.FirstOrDefault(u => u.Player);

        /// <summary>Everything that refers to the group (triggers and destroy points of other groups), in words.</summary>
        public List<ScenarioProblem> Dependents(string group)
        {
            var list = new List<ScenarioProblem>();
            foreach (var t in Triggers)
                if (t.Condition == ScenarioTrigger.GroupDestroyed && t.Group == group)
                    list.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for this group to be destroyed."));
            foreach (var o in Objectives)
                if (o.AboutGroup && o.Group == group)
                    list.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" is about this group."));
            foreach (var g in Groups)
                for (int i = 0; i < g.Route.Count; i++)
                    if (g.Route[i].Action == ScenarioWaypoint.Destroy && g.Route[i].TargetGroup == group)
                        list.Add(new ScenarioProblem(g.Id, $"Point {i + 1} of group \"{g.Name}\" attacks this group."));
            foreach (var g in Groups)
                if (!string.IsNullOrEmpty(g.AttackAfter) && g.AttackGroup == group)
                    list.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" attacks this group after an event."));
            foreach (var o in Objectives)
                if (o.Type == ScenarioObjective.DestroyGroups && o.Groups.Contains(group))
                    list.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" counts this group."));
            string destroyed = ScenarioEvent.Make(ScenarioEvent.Destroyed, group);
            bool Waits(string ev) => ScenarioEvent.Split(ev).Contains(destroyed);
            foreach (var o in Objectives) if (Waits(o.After)) list.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" waits for this group's end."));
            foreach (var t in Triggers) if (t.Condition == ScenarioTrigger.AfterEvent && Waits(t.Event)) list.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for this group's end."));
            foreach (var g in Groups)
                if (Waits(g.StartAfter) || Waits(g.AttackAfter)) list.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" waits for this group's end."));
            return list;
        }

        public Scenario Clone() => Parse(Write());

        // ---- checks ----

        /// <summary>
        /// The checks made before a preview, a save for playing and an export: the map, one player unit, groups and their
        /// limits, and every reference to a group. <paramref name="mapExists"/> answers whether the map can be loaded;
        /// <paramref name="mechExists"/> whether a model / configuration pair is in the game (null skips that check).
        /// </summary>
        public List<ScenarioProblem> Check(Func<ScenarioMapRef, string> mapProblem, Func<string, string, bool> mechExists = null)
        {
            var p = new List<ScenarioProblem>();
            string mapError = mapProblem?.Invoke(Map);
            if (mapError != null) p.Add(new ScenarioProblem(null, mapError));
            var players = Units.Where(u => u.Player).ToList();
            if (players.Count == 0) p.Add(new ScenarioProblem(null, "No unit is the player: open a mech's properties and set Player."));
            else if (players.Count > 1)
                foreach (var u in players.Skip(1)) p.Add(new ScenarioProblem(u.Id, $"\"{u.Name}\" is a second player unit: only one mech can be the player."));
            if (Groups.Count > MaxGroups) p.Add(new ScenarioProblem(null, $"There are {Groups.Count} groups; the game has room for {MaxGroups}."));
            foreach (var u in Units)
            {
                if (Group(u.Group) == null) p.Add(new ScenarioProblem(u.Id, $"\"{u.Name}\" belongs to no group: choose a group in its properties."));
                if (mechExists != null && !mechExists(u.Model, u.Mek))
                    p.Add(new ScenarioProblem(u.Id, $"\"{u.Name}\": the mech {u.Model} / {u.Mek} is not in the game."));
            }
            var player = players.FirstOrDefault();
            foreach (var g in Groups)
            {
                int count = Members(g.Id).Count();
                if (count > MaxGroupUnits) p.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" has {count} units; a group holds at most {MaxGroupUnits}."));
                if (player != null && player.Group == g.Id && g.Side != ScenarioGroup.Friendly)
                    p.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" holds the player, so its side must be Friendly."));
                for (int i = 0; i < g.Route.Count; i++)
                {
                    var w = g.Route[i];
                    if (w.Action != ScenarioWaypoint.Destroy) continue;
                    var target = Group(w.TargetGroup);
                    if (target == null) p.Add(new ScenarioProblem(g.Id, $"Point {i + 1} of group \"{g.Name}\" attacks a group that no longer exists: choose another target."));
                    else if (target == g) p.Add(new ScenarioProblem(g.Id, $"Point {i + 1} of group \"{g.Name}\" attacks its own group."));
                }
                CheckEvent(p, g.Id, g.StartAfter, $"The route of group \"{g.Name}\"");
                if (!string.IsNullOrEmpty(g.AttackAfter))
                {
                    CheckEvent(p, g.Id, g.AttackAfter, $"The attack of group \"{g.Name}\"");
                    var target = Group(g.AttackGroup);
                    if (target == null) p.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" attacks after an event, but the group to attack no longer exists: choose another."));
                    else if (target == g) p.Add(new ScenarioProblem(g.Id, $"Group \"{g.Name}\" attacks its own group after an event."));
                }
            }
            if (Groups.Count > MaxGroups - 1 && Triggers.Count > 0)
                p.Add(new ScenarioProblem(null, $"With triggers there is room for {MaxGroups - 1} groups (the game's last team keeps the triggers' events)."));
            foreach (var t in Triggers)
            {
                if (t.Condition == ScenarioTrigger.GroupDestroyed)
                {
                    var g = Group(t.Group);
                    if (g == null) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for a group that no longer exists: choose another group or delete the trigger."));
                    else if (!Members(g.Id).Any()) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for group \"{g.Name}\", which has no units."));
                }
                else if (t.Condition == ScenarioTrigger.PlayerInZone)
                {
                    if (t.Radius <= 0f) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\": the zone needs a radius above zero."));
                }
                else if (t.Condition == ScenarioTrigger.ObjectiveDone || t.Condition == ScenarioTrigger.ObjectiveFailed)
                {
                    if (Objective(t.Objective) == null) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for an objective that no longer exists: choose another."));
                }
                else if (t.Condition == ScenarioTrigger.TimePassed)
                {
                    if (t.Seconds < 0) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\": the time cannot be negative."));
                }
                else if (t.Condition == ScenarioTrigger.AfterEvent)
                {
                    if (string.IsNullOrEmpty(t.Event)) p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\": choose the event it follows."));
                    else if (ScenarioEvent.Split(t.Event).Contains(ScenarioEvent.Make(ScenarioEvent.Trigger, t.Id)))
                        p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\" waits for itself: choose another event."));
                    else CheckEvent(p, t.Id, t.Event, $"Trigger \"{t.Name}\"");
                }
                else p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\": unknown condition {t.Condition}."));
                if (t.Action != ScenarioTrigger.ShowMessage && t.Action != ScenarioTrigger.Victory && t.Action != ScenarioTrigger.Defeat && t.Action != ScenarioTrigger.Nothing)
                    p.Add(new ScenarioProblem(t.Id, $"Trigger \"{t.Name}\": unknown action {t.Action}."));
            }
            foreach (var o in Objectives)
            {
                if (string.IsNullOrWhiteSpace(o.Text)) p.Add(new ScenarioProblem(o.Id, "An objective has no text: the player sees it on the objectives screen (F12)."));
                if (ScenarioEvent.Parse(o.After, out _, out string afterId) && afterId == o.Id)
                    p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" waits for itself: choose another event."));
                else CheckEvent(p, o.Id, o.After, $"Objective \"{o.Text}\"");
                if (o.Type == ScenarioObjective.ReachZone)
                {
                    if (o.Radius <= 0f) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": the zone needs a radius above zero."));
                    continue;
                }
                if (o.OneStructure)
                {
                    if (o.Structure < 0) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": choose the structure."));
                    continue;
                }
                if (o.StructureList)
                {
                    if (o.Structures.Count == 0) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": there is no structure in its zone: move it or make the zone larger."));
                    continue;
                }
                if (o.Type == ScenarioObjective.DestroyGroups)
                {
                    if (o.Groups.Count == 0) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": choose the groups to destroy."));
                    else if (o.Groups.Count > 8) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": at most 8 groups (8 conditions of an MTBL entry)."));
                    foreach (string gid in o.Groups)
                        if (Group(gid) == null) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" counts a group that no longer exists: choose the groups again."));
                    continue;
                }
                if (!o.AboutGroup)
                {
                    p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\": unknown type {o.Type}."));
                    continue;
                }
                var g = Group(o.Group);
                if (g == null) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" is about a group that no longer exists: choose another group or delete it."));
                else if (!Members(g.Id).Any()) p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" is about group \"{g.Name}\", which has no units."));
                else if (player != null && player.Group == g.Id)
                    p.Add(new ScenarioProblem(o.Id, $"Objective \"{o.Text}\" is about the player's own group: choose another group."));
            }
            if (TimeLimit < 0) p.Add(new ScenarioProblem(null, "The time limit cannot be negative."));
            if (Period < -1 || Period > 3) p.Add(new ScenarioProblem(null, $"Unknown time of day {Period}."));
            if (AreaRadius < 0) p.Add(new ScenarioProblem(null, "The mission area's radius cannot be negative."));
            if (AreaRadius > 0 && player != null && new Vector2(player.X - AreaX, player.Z - AreaZ).magnitude > AreaRadius)
                p.Add(new ScenarioProblem(player.Id, "The player starts outside the mission area: move the area or the player."));
            return p;
        }

        void CheckEvent(List<ScenarioProblem> p, string obj, string ev, string what)
        {
            if (string.IsNullOrEmpty(ev)) return;
            if (ScenarioEvent.Describe(this, ev) == null)
                p.Add(new ScenarioProblem(obj, $"{what} waits for a trigger or an objective that no longer exists: choose another event."));
        }

        // ---- JSON ----

        static double F(float v) => Math.Round(v, 3);

        public string Write()
        {
            var root = new Dictionary<string, object>
            {
                ["format"] = Format,
                ["name"] = Name,
                ["description"] = Description,
                ["map"] = Map.ToJson(),
                ["nextId"] = NextId,
                ["timeLimit"] = TimeLimit,
                ["victorySound"] = VictorySound,
                ["defeatSound"] = DefeatSound,
                ["period"] = Period,
                ["area"] = new Dictionary<string, object>
                {
                    ["radius"] = F(AreaRadius), ["x"] = F(AreaX), ["z"] = F(AreaZ), ["leavingSound"] = LeavingSound, ["leftSound"] = LeftSound
                },
                ["groups"] = Groups.Select(g => (object)new Dictionary<string, object>
                {
                    ["id"] = g.Id, ["name"] = g.Name, ["side"] = g.Side, ["loop"] = g.Loop,
                    ["startAfter"] = g.StartAfter, ["attackAfter"] = g.AttackAfter, ["attackGroup"] = g.AttackGroup,
                    ["route"] = g.Route.Select(w => (object)new Dictionary<string, object>
                    {
                        ["x"] = F(w.X), ["y"] = F(w.Y), ["z"] = F(w.Z), ["radius"] = F(w.Radius), ["action"] = w.Action,
                        ["holdSeconds"] = w.HoldSeconds, ["targetGroup"] = w.TargetGroup, ["name"] = w.Name
                    }).ToList()
                }).ToList(),
                ["units"] = Units.Select(u => (object)new Dictionary<string, object>
                {
                    ["id"] = u.Id, ["name"] = u.Name, ["model"] = u.Model, ["mek"] = u.Mek, ["group"] = u.Group,
                    ["x"] = F(u.X), ["y"] = F(u.Y), ["z"] = F(u.Z), ["heading"] = F(u.Heading), ["player"] = u.Player, ["skill"] = u.Skill, ["aiStyle"] = u.AiStyle, ["inspect"] = u.Inspect
                }).ToList(),
                ["triggers"] = Triggers.Select(t => (object)new Dictionary<string, object>
                {
                    ["id"] = t.Id, ["name"] = t.Name, ["condition"] = t.Condition, ["x"] = F(t.X), ["y"] = F(t.Y), ["z"] = F(t.Z),
                    ["radius"] = F(t.Radius), ["group"] = t.Group, ["action"] = t.Action, ["message"] = t.Message, ["once"] = t.Once,
                    ["objective"] = t.Objective, ["seconds"] = t.Seconds, ["sound"] = t.Sound, ["event"] = t.Event, ["delay"] = t.Delay
                }).ToList(),
                ["objectives"] = Objectives.Select(o => (object)new Dictionary<string, object>
                {
                    ["id"] = o.Id, ["text"] = o.Text, ["type"] = o.Type, ["group"] = o.Group, ["x"] = F(o.X), ["y"] = F(o.Y), ["z"] = F(o.Z),
                    ["radius"] = F(o.Radius), ["required"] = o.Required, ["structure"] = o.Structure,
                    ["return"] = o.Return, ["after"] = o.After, ["hidden"] = o.Hidden, ["bounty"] = o.Bounty,
                    ["successSound"] = o.SuccessSound, ["failureSound"] = o.FailureSound,
                    ["structures"] = o.Structures.Select(x => (object)x).ToList(),
                    ["groups"] = o.Groups.Select(x => (object)x).ToList()
                }).ToList()
            };
            return MiniJson.Write(root);
        }

        /// <summary>Reads a scenario; throws MiniJson.Error with the reason when the text is not one.</summary>
        public static Scenario Parse(string text)
        {
            if (!(MiniJson.Parse(text) is Dictionary<string, object> root)) throw new MiniJson.Error("a scenario is a JSON object");
            int format = (int)(MiniJson.Number(root, "format") ?? 0);
            if (format < 1) throw new MiniJson.Error("not a scenario file (no \"format\")");
            if (format > Format) throw new MiniJson.Error($"made by a newer version (scenario format {format}, this version reads {Format})");
            float N(Dictionary<string, object> o, string k, float d = 0f) => (float)(MiniJson.Number(o, k) ?? d);
            string T(Dictionary<string, object> o, string k) => MiniJson.Text(o, k) ?? "";
            var s = new Scenario
            {
                Name = T(root, "name"),
                Description = T(root, "description"),
                Map = root.TryGetValue("map", out var m) && m is Dictionary<string, object> map ? ScenarioMapRef.FromJson(map) : new ScenarioMapRef(),
                NextId = (int)(MiniJson.Number(root, "nextId") ?? 1),
                TimeLimit = (int)(MiniJson.Number(root, "timeLimit") ?? 0),
                VictorySound = MiniJson.Text(root, "victorySound") ?? "",
                DefeatSound = MiniJson.Text(root, "defeatSound") ?? "",
                Period = (int)(MiniJson.Number(root, "period") ?? -1)
            };
            if (root.TryGetValue("area", out var ao) && ao is Dictionary<string, object> area)
            {
                s.AreaRadius = N(area, "radius");
                s.AreaX = N(area, "x");
                s.AreaZ = N(area, "z");
                s.LeavingSound = T(area, "leavingSound");
                s.LeftSound = T(area, "leftSound");
            }
            foreach (var item in MiniJson.List(root, "groups") ?? new List<object>())
            {
                if (!(item is Dictionary<string, object> o)) continue;
                var g = new ScenarioGroup
                {
                    Id = T(o, "id"), Name = T(o, "name"), Side = (int)N(o, "side", 1), Loop = MiniJson.Flag(o, "loop") ?? false,
                    StartAfter = T(o, "startAfter"), AttackAfter = T(o, "attackAfter"), AttackGroup = T(o, "attackGroup")
                };
                foreach (var wi in MiniJson.List(o, "route") ?? new List<object>())
                    if (wi is Dictionary<string, object> w)
                        g.Route.Add(new ScenarioWaypoint
                        {
                            X = N(w, "x"), Y = N(w, "y"), Z = N(w, "z"), Radius = N(w, "radius", 40f),
                            Action = MiniJson.Text(w, "action") ?? ScenarioWaypoint.Move,
                            HoldSeconds = (int)N(w, "holdSeconds", 30), TargetGroup = T(w, "targetGroup"), Name = T(w, "name")
                        });
                s.Groups.Add(g);
            }
            foreach (var item in MiniJson.List(root, "units") ?? new List<object>())
                if (item is Dictionary<string, object> o)
                    s.Units.Add(new ScenarioUnit
                    {
                        Id = T(o, "id"), Name = T(o, "name"), Model = T(o, "model"), Mek = T(o, "mek"), Group = T(o, "group"),
                        X = N(o, "x"), Y = N(o, "y"), Z = N(o, "z"), Heading = N(o, "heading"),
                        Player = MiniJson.Flag(o, "player") ?? false, Skill = (int)N(o, "skill", 3), AiStyle = (int)N(o, "aiStyle", 0),
                        Inspect = T(o, "inspect")
                    });
            foreach (var item in MiniJson.List(root, "triggers") ?? new List<object>())
                if (item is Dictionary<string, object> o)
                    s.Triggers.Add(new ScenarioTrigger
                    {
                        Id = T(o, "id"), Name = T(o, "name"), Condition = MiniJson.Text(o, "condition") ?? ScenarioTrigger.PlayerInZone,
                        X = N(o, "x"), Y = N(o, "y"), Z = N(o, "z"), Radius = N(o, "radius", 60f), Group = T(o, "group"),
                        Action = MiniJson.Text(o, "action") ?? ScenarioTrigger.ShowMessage, Message = T(o, "message"),
                        Once = MiniJson.Flag(o, "once") ?? true, Objective = T(o, "objective"), Seconds = (int)N(o, "seconds", 60),
                        Sound = T(o, "sound"), Event = T(o, "event"), Delay = (int)N(o, "delay", 0)
                    });
            foreach (var item in MiniJson.List(root, "objectives") ?? new List<object>())
                if (item is Dictionary<string, object> o)
                {
                    var ob = new ScenarioObjective
                    {
                        Id = T(o, "id"), Text = T(o, "text"), Type = MiniJson.Text(o, "type") ?? ScenarioObjective.DestroyGroup, Group = T(o, "group"),
                        X = N(o, "x"), Y = N(o, "y"), Z = N(o, "z"), Radius = N(o, "radius", 60f), Required = MiniJson.Flag(o, "required") ?? true,
                        Structure = Mathf.RoundToInt(N(o, "structure", -1f)),
                        Return = MiniJson.Flag(o, "return") ?? false, After = T(o, "after"), Hidden = MiniJson.Flag(o, "hidden") ?? false,
                        Bounty = MiniJson.Flag(o, "bounty") ?? false, SuccessSound = T(o, "successSound"), FailureSound = T(o, "failureSound")
                    };
                    foreach (var n in MiniJson.List(o, "structures") ?? new List<object>())
                        if (n is double d) ob.Structures.Add((int)d);
                    foreach (var n in MiniJson.List(o, "groups") ?? new List<object>())
                        if (n is string gid) ob.Groups.Add(gid);
                    s.Objectives.Add(ob);
                }
            // Ids made by hand or by an older file must not collide with new ones.
            foreach (string id in s.Groups.Select(g => g.Id).Concat(s.Units.Select(u => u.Id)).Concat(s.Triggers.Select(t => t.Id))
                         .Concat(s.Objectives.Select(o => o.Id)))
            {
                int digits = id.Length;
                while (digits > 0 && char.IsDigit(id[digits - 1])) digits--;
                if (digits < id.Length && int.TryParse(id.Substring(digits), out int n) && n >= s.NextId) s.NextId = n + 1;
            }
            return s;
        }
    }

    /// <summary>
    /// Turns a scenario into the records the game's mission loader produces (World_LoadChunks 0x10070e92), after the map's
    /// own units, nav points and orders are taken out, so the normal builder, AI and objectives run it:
    /// one team per group (the player's group is team 0), a GPS spawn per unit, a start NAVP per team at its leader with an
    /// FTBL formation whose slots are the other members' places, a NAVP per route point and an MTBL table per team:
    /// start point (0x10), then per point go to nav (0x100), hold (0x400 with the seconds as time limit) or destroy (0x2 on
    /// the target group's GPS file), each waiting for the one before it to succeed (condition 'S'), and with Loop the team
    /// reset 0x200000 once the last point succeeded.
    /// The player's own group gets its route as visible nav points only (its wingmen follow the player).
    /// </summary>
    public static class ScenarioCompiler
    {
        /// <summary>
        /// The player's objectives as entries of team 0, all active once the start point succeeded ('V' shown on the objectives screen,
        /// +0x2E group 1 "Target" when required, 2 "Bonus" when optional): destroy a group 0x2 and protect a group 0x4 on
        /// the group's GPS file, reach a zone 0x100 on a visible nav point of the player. Required destroy / reach entries
        /// are 'M', so Mission_CheckObjectives 0x100421e6 wins the mission once they all succeeded. A protection without a
        /// time limit never succeeds (Objective_Evaluate 0x1004154a), so it is not 'M' itself; a required one is followed
        /// by the end-of-game entry 0x20000 on team 0 with condition 'F' on it: losing the group loses the mission.
        /// </summary>
        static void AddObjectives(Mission m, Scenario s, Result r, TeamOrders mine)
        {
            for (int i = 0; i < s.Objectives.Count; i++)
            {
                var o = s.Objectives[i];
                var order = new MissionOrder
                {
                    // Kind 8 "Return:" is 'M' as BET1's Nav Beta; a hidden one gets its 'V' from a 0x40000 entry below.
                    Text = (o.Text ?? "").Trim(), Vital = !(o.Hidden && !string.IsNullOrEmpty(o.After)),
                    Kind = o.Return ? 8 : o.Required ? 1 : 2, Mandatory = o.Required || o.Return, TimeLimit = -1,
                    // FUN_10041469: an entry without conditions never runs (an empty OR is false); as in the shipped
                    // tables it waits for the start point (entry 0), which succeeds at once.
                    ConditionTypes = "S", ConditionA = new[] { 0 }, ConditionB = new[] { 0 }
                };
                if (o.Type == ScenarioObjective.ReachZone)
                {
                    m.NavPoints.Add(new NavPoint
                    {
                        File = ObjectiveNav(i), Name = $"OBJ {i + 1}", Position = new Vector3(o.X, o.Y, o.Z), Type = 1, Flags = 0, Team = 0,
                        Radius = Mathf.Max(1f, o.Radius)
                    });
                    order.Mask = MissionOrder.GotoNav;
                    order.Target = ObjectiveNav(i);
                }
                else if (o.OneStructure)
                {
                    // The map's GT records share their area's file name; the chosen one gets a file of its own, so the
                    // entry (matched by file and mask like the shipped ones) binds it alone. Identify is 0x8 (I key).
                    if (o.Structure < 0 || o.Structure >= m.Destructibles.Count) continue;
                    uint mask = o.Type == ScenarioObjective.IdentifyStructure ? 0x8u : MissionOrder.Destroy;
                    var gt = m.Destructibles[o.Structure];
                    gt.ObjectiveFile ??= StructureFile(i);
                    gt.ObjectiveMask = Mission.NormalizeObjectiveMask(gt.ObjectiveMask | (int)mask);
                    order.Mask = mask;
                    order.Target = gt.ObjectiveFile;
                }
                else if (o.Type == ScenarioObjective.DestroyGroups)
                {
                    // BET1 entry 5 "Destroy all enemy resistance": 0x100 to bet1gou1 at (40000, 4000, 4000), a point no
                    // one reaches, closed by entry 10 (0x100000, 'S' AND on the hidden destroy entries 6..9).
                    var parts = o.Groups.Where(g => r.GpsFile.ContainsKey(g)).Distinct().Take(8).ToList();
                    if (parts.Count == 0) continue;
                    m.NavPoints.Add(new NavPoint
                    {
                        File = ObjectiveNav(i), Name = "", Position = new Vector3(40000f, 4000f, 4000f), Type = 0, Flags = 0, Team = 0, Radius = 100f
                    });
                    order.Mask = MissionOrder.GotoNav;
                    order.Target = ObjectiveNav(i);
                    var helpers = parts.Select(g => Helper(mine, r, g)).ToList();
                    r.Closers.Add((o.Id, helpers));
                }
                else if (o.Type == ScenarioObjective.DestroyStructures)
                {
                    string own = StructureFile(i);
                    int bound = 0;
                    foreach (int k in o.Structures)
                    {
                        if (k < 0 || k >= m.Destructibles.Count || m.Destructibles[k].ObjectiveFile != null) continue;
                        m.Destructibles[k].ObjectiveFile = own;
                        m.Destructibles[k].ObjectiveMask = Mission.NormalizeObjectiveMask(m.Destructibles[k].ObjectiveMask | (int)MissionOrder.Destroy);
                        bound++;
                    }
                    // An entry without targets would succeed at once (every target down, Objective_Evaluate 0x1004154a).
                    if (bound == 0) continue;
                    order.Mask = MissionOrder.Destroy;
                    order.Target = own;
                }
                else if (o.Type == ScenarioObjective.ProtectStructures)
                {
                    // BET1 "Destroy no other Floors": 0x4 on the other floors (mask 0x4), a bonus. Here the structures of
                    // the zone that are no other objective's target share a file of their own.
                    string own = StructureFile(i);
                    int bound = 0;
                    foreach (int k in o.Structures)
                    {
                        if (k < 0 || k >= m.Destructibles.Count || m.Destructibles[k].ObjectiveFile != null) continue;
                        m.Destructibles[k].ObjectiveFile = own;
                        m.Destructibles[k].ObjectiveMask = Mission.NormalizeObjectiveMask(m.Destructibles[k].ObjectiveMask | (int)MissionOrder.Protect);
                        bound++;
                    }
                    // An entry without targets would fail at once (every target down, Objective_Evaluate 0x1004154a).
                    if (bound == 0) continue;
                    order.Mask = MissionOrder.Protect;
                    order.Target = own;
                    order.Mandatory = false;
                }
                else if (r.GpsFile.TryGetValue(o.Group ?? "", out var file))
                {
                    order.Mask = o.Type == ScenarioObjective.ProtectGroup ? MissionOrder.Protect
                        : o.Type == ScenarioObjective.IdentifyGroup ? 0x8u : MissionOrder.Destroy;
                    order.Target = file;
                    if (o.Type == ScenarioObjective.ProtectGroup) order.Mandatory = false;
                    // The group's units bind an identify entry only with 0x8 in their GPS mask (0x10070e60).
                    if (o.Type == ScenarioObjective.IdentifyGroup)
                        for (int k = 0; k < m.Spawns.Count; k++)
                            if (m.Spawns[k].File == file)
                            {
                                var sp = m.Spawns[k];
                                sp.ObjectiveMask = Mission.NormalizeObjectiveMask(sp.ObjectiveMask | 0x8);
                                m.Spawns[k] = sp;
                            }
                }
                else continue;
                if (o.Bounty && !o.Return && !o.Required) order.Kind = 4;
                order.StartSound = o.SuccessSound ?? "";
                order.FinishSound = o.FailureSound ?? "";
                // Started by an event: the entry waits on it instead of the start point (BET1 entry 3, Nav Beta,
                // 'S' on entry 2, the 3rd floor).
                if (!string.IsNullOrEmpty(o.After)) r.Waits.Add((order, o.After));
                r.ObjectiveEntry[o.Id] = mine.Orders.Count;
                mine.Orders.Add(order);
                if (!order.Vital)
                {
                    // 0x40000 toggles the target entry's 'V' when it runs (Objective_Evaluate 0x1004154a): on the
                    // objectives screen from the moment the objective starts.
                    var show = new MissionOrder { Mask = 0x40000, TargetTeam = 0, TargetOrder = mine.Orders.Count - 1, Text = "" };
                    r.Waits.Add((show, o.After));
                    mine.Orders.Add(show);
                }
                if ((o.Type == ScenarioObjective.ProtectGroup || o.Type == ScenarioObjective.ProtectStructures) && (o.Required || o.Return))
                    mine.Orders.Add(new MissionOrder
                    {
                        Mask = 0x20000, TargetTeam = 0, Text = "", ConditionTypes = "F",
                        ConditionA = new[] { r.ObjectiveEntry[o.Id] }, ConditionB = new[] { 0 }
                    });
            }
            // DestroyGroups: 0x100000 on the objective once every hidden destroy entry succeeded (BET1 entry 10).
            foreach (var (id, helpers) in r.Closers)
                if (r.ObjectiveEntry.TryGetValue(id, out int target))
                    mine.Orders.Add(new MissionOrder
                    {
                        Mask = 0x100000, TargetTeam = 0, TargetOrder = target, Text = "", AllConditions = true,
                        ConditionTypes = new string('S', helpers.Count), ConditionA = helpers.ToArray(), ConditionB = helpers.Select(_ => 0).ToArray()
                    });
            // A protection without a time limit never succeeds by itself; BET1 closes "Destroy no other Floors" with a
            // 0x100000 entry once Nav Beta succeeded (team 0 entry 16). Here: once every 'M' entry succeeded (all of
            // them, condition AND; at most 8 conditions per entry, MTBL +0xA).
            var mandatory = mine.Orders.Select((x, k) => (x, k)).Where(e => e.x.Mandatory).Select(e => e.k).ToList();
            if (mandatory.Count > 0 && mandatory.Count <= 8)
                foreach (var o in s.Objectives)
                    if ((o.Type == ScenarioObjective.ProtectGroup || o.Type == ScenarioObjective.ProtectStructures) && r.ObjectiveEntry.TryGetValue(o.Id, out int pe))
                        mine.Orders.Add(new MissionOrder
                        {
                            Mask = 0x100000, TargetTeam = 0, TargetOrder = pe, Text = "", AllConditions = true,
                            ConditionTypes = new string('S', mandatory.Count), ConditionA = mandatory.ToArray(),
                            ConditionB = mandatory.Select(_ => 0).ToArray()
                        });
        }

        public static string AreaNav(int k) => $"scn00lv{k}";

        /// <summary>
        /// The mission area as BET1 has it (team 0 entries 13..15, nav points bet1lve1 r2500 / bet1lve2 r2700 at the
        /// map's origin): 0x2000 "Leaving Mission Area" once the leader is outside the radius (Objective_Evaluate
        /// 0x1004154a: leave area succeeds when the leader is out), then 0x2000 "Left Mission Area" 200 m further
        /// ('C' on the first), then 0x20000 on team 0 ('C' on the second): the mission is lost. Their voices are the
        /// entries' success sounds; they have no 'V', so the radio says them without a line of text. Added after the
        /// objectives, so an objective stays the team's current order while there is one (0x1000ba52).
        /// The time of day is the INIT period, which the MercNet room's option sets the same way.
        /// </summary>
        static void AddArea(Mission m, Scenario s, TeamOrders mine)
        {
            if (s.Period >= 0 && s.Period <= 3) m.StartPeriod = s.Period;
            if (s.AreaRadius <= 0f) return;
            for (int k = 1; k <= 2; k++)
                m.NavPoints.Add(new NavPoint
                {
                    File = AreaNav(k), Name = "", Position = new Vector3(s.AreaX, 0f, s.AreaZ), Type = 0, Flags = 0, Team = 0,
                    Radius = s.AreaRadius + (k == 2 ? 200f : 0f)
                });
            int leaving = mine.Orders.Count;
            mine.Orders.Add(new MissionOrder
            {
                Mask = MissionOrder.LeaveArea, Target = AreaNav(1), Text = "Leaving Mission Area", StartSound = s.LeavingSound ?? "",
                ConditionTypes = "C", ConditionA = new[] { 0 }, ConditionB = new[] { 0 }
            });
            mine.Orders.Add(new MissionOrder
            {
                Mask = MissionOrder.LeaveArea, Target = AreaNav(2), Text = "Left Mission Area", StartSound = s.LeftSound ?? "",
                ConditionTypes = "C", ConditionA = new[] { leaving }, ConditionB = new[] { 0 }
            });
            mine.Orders.Add(new MissionOrder
            {
                Mask = 0x20000, TargetTeam = 0, Text = "", ConditionTypes = "C", ConditionA = new[] { leaving + 1 }, ConditionB = new[] { 0 }
            });
        }

        /// <summary>What was made for one unit: its spawn index (Mw2MechCombat.GamepieceIndex) and team.</summary>
        public struct Placed { public ScenarioUnit Unit; public int Spawn, Team; }

        /// <summary>The team whose entries stand for the triggers (entry i = trigger i); it has no units.</summary>
        public const int EventTeam = 15;

        /// <summary>
        /// The entry's condition for an event: 'S' on the trigger's entry of <see cref="EventTeam"/>, 'S' / 'F' on the
        /// objective's entry of team 0. An event that names nothing leaves no condition, so the entry never runs.
        /// </summary>
        static void Bind(MissionOrder o, string ev, Scenario s, Result r, TeamOrders mine)
        {
            string types = "";
            var a = new List<int>();
            var b = new List<int>();
            foreach (string part in ScenarioEvent.Split(ev).Take(ScenarioEvent.MaxAny))
            {
                if (!ScenarioEvent.Parse(part, out string kind, out string id)) continue;
                if (kind == ScenarioEvent.Trigger)
                {
                    int t = s.Triggers.FindIndex(x => x.Id == id);
                    if (t < 0) continue;
                    types += "S"; a.Add(t); b.Add(EventTeam);
                }
                else if ((kind == ScenarioEvent.Done || kind == ScenarioEvent.Failed) && r.ObjectiveEntry.TryGetValue(id, out int entry))
                {
                    types += kind == ScenarioEvent.Done ? "S" : "F"; a.Add(entry); b.Add(0);
                }
                else if (kind == ScenarioEvent.Destroyed && mine != null && Helper(mine, r, id) is int h && h >= 0)
                {
                    types += "S"; a.Add(h); b.Add(0);
                }
            }
            // FUN_10041469: any one of them (combine byte 0, OR); none left: the entry never runs.
            o.AllConditions = false;
            o.ConditionTypes = types;
            o.ConditionA = a.ToArray();
            o.ConditionB = b.ToArray();
        }

        /// <summary>
        /// The hidden destroy entry of team 0 on a group (no 'V', kind 0, not 'M'), made once per group: BET1's entries
        /// 6..9 ("destroy bet1ens1" .. "ens4", 'C' on the start) that other entries' conditions name. -1 without the group.
        /// </summary>
        static int Helper(TeamOrders mine, Result r, string group)
        {
            if (r.Helper.TryGetValue(group, out int at)) return at;
            if (!r.GpsFile.TryGetValue(group ?? "", out var file)) return -1;
            at = mine.Orders.Count;
            mine.Orders.Add(new MissionOrder
            {
                Mask = MissionOrder.Destroy, Target = file, Text = "", ConditionTypes = "C", ConditionA = new[] { 0 }, ConditionB = new[] { 0 }
            });
            r.Helper[group] = at;
            return at;
        }

        public sealed class Result
        {
            /// <summary>DestroyGroups objectives and the hidden entries whose success closes them.</summary>
            public readonly List<(string objective, List<int> helpers)> Closers = new List<(string, List<int>)>();
            /// <summary>Entries waiting for an event, bound once every objective has its entry.</summary>
            public readonly List<(MissionOrder order, string ev)> Waits = new List<(MissionOrder, string)>();
            /// <summary>The objective's entry in team 0.</summary>
            public readonly Dictionary<string, int> ObjectiveEntry = new Dictionary<string, int>();
            /// <summary>The hidden destroy entry of team 0 of a group (destroyed:ID events, DestroyGroups).</summary>
            public readonly Dictionary<string, int> Helper = new Dictionary<string, int>();
            public readonly Dictionary<string, int> TeamOf = new Dictionary<string, int>();
            public readonly Dictionary<string, string> GpsFile = new Dictionary<string, string>();
            public readonly List<Placed> Units = new List<Placed>();
        }

        public static string StartNav(int team) => $"scn{team:00}st";
        public static string GroupFile(int team) => $"scn{team:00}gp";
        public static string PointNav(int team, int point) => $"scn{team:00}w{point:00}";
        public static string Formation(int team) => $"SCN{team:00}";
        public static string ObjectiveNav(int index) => $"scn00o{index:00}";
        public static string StructureFile(int index) => $"scn00s{index:00}";

        /// <summary>The objective mask of every scenario unit: destroy and protect orders can bind it (normalized by 0x10070e60).</summary>
        public static readonly int UnitObjectiveMask = Mission.NormalizeObjectiveMask(0x6);

        /// <summary>
        /// Replaces the mission's units, nav points and orders with the scenario's. Teams: the player's group first (team
        /// 0), then the others in list order. Sides and paint follow the group's side (paint of the map's own teams).
        /// </summary>
        public static Result Apply(Mission m, Scenario s)
        {
            var r = new Result();
            var player = s.PlayerUnit;
            var playerGroup = player != null ? s.Group(player.Group) : null;
            var order = new List<ScenarioGroup>();
            if (playerGroup != null) order.Add(playerGroup);
            order.AddRange(s.Groups.Where(g => g != playerGroup && s.Members(g.Id).Any()));
            if (playerGroup == null) order.Insert(0, null);      // team 0 stays the player's even without a group

            // Paint of each side: the map's own team of that side (STAR +0), else the side number.
            int PaintOfSide(int side)
            {
                for (int t = 0; t < 16; t++) if (m.TeamSides[t] == side && m.Spawns.Any(sp => sp.Team == t)) return m.TeamPaint[t];
                return side == ScenarioGroup.Friendly ? m.TeamPaint[0] : m.TeamPaint[Math.Min(side, 15)];
            }
            var paint = new[] { PaintOfSide(0), PaintOfSide(1), PaintOfSide(2) };

            m.Spawns.Clear();
            m.Teams.Clear();
            m.NavPoints.Clear();
            for (int t = 0; t < 16; t++)
            {
                m.TeamSides[t] = 0;
                m.InitialFormationNames[t] = null;
            }
            m.Formations.RemoveAll(f => f.Name.StartsWith("SCN", StringComparison.OrdinalIgnoreCase));

            int teams = s.Triggers.Count > 0 ? EventTeam : Scenario.MaxGroups;
            for (int team = 0; team < order.Count && team < teams; team++)
            {
                var g = order[team];
                if (g == null) continue;
                int side = Mathf.Clamp(g.Side, 0, 2);
                m.TeamSides[team] = side;
                m.TeamPaint[team] = paint[side];
                r.TeamOf[g.Id] = team;
                r.GpsFile[g.Id] = GroupFile(team);
                var members = s.Members(g.Id).ToList();
                var leader = team == 0 && player != null ? player : members[0];
                members.Remove(leader);
                members.Insert(0, leader);

                // DoFirstObjtv 0x10040733: the team starts at the NAVP of its first order, the leader on it.
                m.NavPoints.Add(new NavPoint
                {
                    File = StartNav(team), Name = "", Position = new Vector3(leader.X, leader.Y, leader.Z), Heading = leader.Heading,
                    Type = 0, Flags = 2, Team = team, Radius = 30f
                });
                // Formation slots: the members' places in the leader's frame (inverse of SpawnUnits' rotation).
                double h = leader.Heading * Math.PI / 180.0;
                float cos = (float)Math.Cos(h), sin = (float)Math.Sin(h);
                var formation = new Formation { Name = Formation(team) };
                foreach (var u in members)
                {
                    float dx = u.X - leader.X, dz = u.Z - leader.Z;
                    formation.Slots.Add((new Vector3(dx * cos - dz * sin, 0f, dx * sin + dz * cos), u.Heading));
                }
                m.Formations.Add(formation);
                m.InitialFormationNames[team] = formation.Name;

                foreach (var u in members)
                {
                    r.Units.Add(new Placed { Unit = u, Spawn = m.Spawns.Count, Team = team });
                    m.Spawns.Add(new Spawn
                    {
                        File = GroupFile(team), ObjectiveMask = UnitObjectiveMask, Model = NetMechTable.Model8(u.Model), Loadout = u.Mek,
                        DisplayName = string.IsNullOrEmpty(u.Name) ? u.Model : u.Name, InspectText = string.IsNullOrEmpty(u.Inspect) ? g.Name ?? "" : u.Inspect,
                        Flags = 0x400, PilotSkill = Mathf.Clamp(u.Skill, 1, 6), AiStyle = Math.Max(0, u.AiStyle), Team = team, Leader = u == leader, Player = u.Player
                    });
                }

                var orders = new TeamOrders { Team = team, SuccessSound = "", FailureSound = "" };
                orders.Orders.Add(new MissionOrder { Mask = MissionOrder.StartPoint, Target = StartNav(team), Text = "" });
                // An attack after an event: a destroy entry right after the start point, as BET1's helicopter (team 1
                // entry 1, destroy userstar once the 3rd floor is down) is ahead of its patrol: the team's current order
                // is the first entry that may run (0x1000ba52), so it takes over the route while its targets stand.
                var attackTarget = team != 0 && !string.IsNullOrEmpty(g.AttackAfter) ? s.Group(g.AttackGroup) : null;
                if (attackTarget != null && attackTarget != g)
                {
                    var attack = new MissionOrder { Mask = MissionOrder.Destroy, Target = "#" + attackTarget.Id, Text = "" };
                    r.Waits.Add((attack, g.AttackAfter));
                    orders.Orders.Add(attack);
                }
                int prev = 0;
                for (int i = 0; i < g.Route.Count; i++)
                {
                    var w = g.Route[i];
                    m.NavPoints.Add(new NavPoint
                    {
                        File = PointNav(team, i), Name = !string.IsNullOrEmpty(w.Name) ? w.Name : team == 0 ? $"NAV {i + 1}" : $"{g.Name} {i + 1}",
                        Position = new Vector3(w.X, w.Y, w.Z), Type = 1, Flags = team == 0 ? 0 : 2, Team = team,
                        Radius = Mathf.Max(1f, w.Radius)
                    });
                    // The player's group: its points are the player's nav points; the wingmen follow the player.
                    if (team == 0) continue;
                    var o = new MissionOrder { Target = PointNav(team, i), Text = "" };
                    if (w.Action == ScenarioWaypoint.Hold) { o.Mask = MissionOrder.Hold; o.TimeLimit = w.HoldSeconds <= 0 ? -1 : w.HoldSeconds; }
                    else if (w.Action == ScenarioWaypoint.Destroy && s.Group(w.TargetGroup) != null)
                    {
                        // Bound later, when every group has its team: kept as the group id for now.
                        o.Mask = MissionOrder.Destroy;
                        o.Target = "#" + w.TargetGroup;
                    }
                    else o.Mask = MissionOrder.GotoNav;
                    // Chained as the shipped tables do: an order waits until the one before it succeeded (FUN_10041469),
                    // so a hold's time limit counts from the arrival, not from the start of the mission.
                    // The first point waits for the group's start event when it has one (BET1 teams 2..4 stand at
                    // their start until their destroy entry's 'S' conditions hold).
                    if (prev == 0 && !string.IsNullOrEmpty(g.StartAfter)) r.Waits.Add((o, g.StartAfter));
                    else
                    {
                        o.ConditionTypes = "S";
                        o.ConditionA = new[] { prev };
                        o.ConditionB = new[] { team };
                    }
                    orders.Orders.Add(o);
                    prev = orders.Orders.Count - 1;
                }
                if (g.Loop && team != 0 && prev > 0)
                    orders.Orders.Add(new MissionOrder
                    {
                        Mask = 0x200000, TargetTeam = team, TargetOrder = 0, Text = "",
                        ConditionTypes = "S", ConditionA = new[] { prev }, ConditionB = new[] { team }
                    });
                m.Teams.Add(orders);
            }
            // Destroy orders name the target group's GPS file.
            foreach (var t in m.Teams)
                foreach (var o in t.Orders)
                    if (o.Target != null && o.Target.StartsWith("#"))
                        o.Target = r.GpsFile.TryGetValue(o.Target.Substring(1), out var file) ? file : "";
            // TryGetStart 0x10040733 needs a team 0 table even when the player's group has no route.
            if (!m.Teams.Any(t => t.Team == 0) && player != null)
            {
                m.Teams.Insert(0, new TeamOrders { Team = 0 });
                m.Teams[0].Orders.Add(new MissionOrder { Mask = MissionOrder.StartPoint, Target = StartNav(0), Text = "" });
            }
            var mine = m.Teams.FirstOrDefault(t => t.Team == 0);
            if (mine != null)
            {
                mine.TimeLimit = Math.Max(0, s.TimeLimit);
                mine.SuccessSound = s.VictorySound ?? "";
                mine.FailureSound = s.DefeatSound ?? "";
                AddObjectives(m, s, r, mine);
                AddArea(m, s, mine);
                // No extra entry when there are no required objectives: an active entry of team 0 would become the
                // team's current order and set the wingmen's state (0x1000ba52: 0x400 -> Silent). ScenarioRun tells the
                // director instead that objectives do not decide such a mission (Mw2MissionDirector.ObjectivesDecide).
            }
            // The triggers' events: one entry each in the last team, which has no units. An entry without conditions
            // never runs by itself (FUN_10041469: an empty OR is false); ScenarioRun marks it succeeded when the trigger
            // fires (Mw2MissionDirector.SignalEvent, the state a 0x100000 entry gives its target), and the entries
            // waiting for it go on through their 'S' condition as in the shipped tables.
            if (s.Triggers.Count > 0)
            {
                var events = new TeamOrders { Team = EventTeam, SuccessSound = "", FailureSound = "" };
                foreach (var t in s.Triggers) events.Orders.Add(new MissionOrder { Mask = 0, Text = "" });
                m.Teams.Add(events);
            }
            foreach (var (o, ev) in r.Waits.ToList()) Bind(o, ev, s, r, mine);
            m.Teams.Sort((a, b) => a.Team.CompareTo(b.Team));
            return r;
        }
    }
}
