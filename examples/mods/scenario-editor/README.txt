Scenario Editor 2.2 for OpenWarThink

Make your own scenarios on the maps of MechWarrior 2: Mercenaries and play them at once.

Install: unzip into the Mods folder next to MW2Mercs.exe, so that Mods/scenario-editor/mod.json
exists. In the game: Options -> Mods, RELOAD, make sure it is ON, ACCEPT. The menu bar (move the
mouse to the top of the screen) then has Mercenary -> Scenario Editor.

The editor
  Choose NEW SCENARIO ON THE MAP and a map (the MercNet maps first, then the missions of the game);
  the map is shown from above with its roads, buildings and named structures.
  Modes (the tabs at the top, or keys 1 to 5):
    UNITS     double-click free ground: add a mech (model, configuration, group, heading, floor,
              pilot skill, player). The heading is a compass dial: click or drag in the circle
              (Shift: by 1 degree). Drag to move, Q / E turn, Delete removes, double-click: properties.
    GROUPS    click a unit or a group in the list on the left: the group's units and route light up.
              Double-click a unit: the group's name, side (friendly / enemy / neutral), repeat route.
    ROUTES    select a group, then double-click the ground: a route point. At each point the group
              moves on, holds for some seconds, or attacks another group. Drag points to move them.
    TRIGGERS  double-click the ground: a trigger. When the player enters its zone, a group is
              destroyed, an objective is done or fails, or some mission time has passed: show a
              message, do nothing (only an event), or end the mission with victory or defeat.
              Once by default.
  Events: objectives, a group's route and a group's attack can wait for an event - a trigger that
  fires, an objective done or failed. Objective: Starts (and Hidden until then); Section Target,
  Bonus or Return (the way out, listed under Return). Group: Route starts, and Attack (after an
  event the group attacks the chosen group first, then goes on with its route). As in BET1: the
  enemies wait and attack once the 3rd floor is down; Nav Beta (Return) starts after it.
    OBJECTIVES double-click the ground: a mission objective the player sees on the objectives
              screen (F12) - destroy a group, destroy a structure (double-click by its label, e.g. the
              bank's "3rd Floor" on BET1), reach a zone (a nav point on the radar), protect a group,
              protect the structures in a zone (all but other objectives' targets), identify a group
              or a structure (the player inspects it with I). Sections: Target, Bonus, Return, Bounty.
              Required objectives are "Target": all done wins the mission, a protected group lost
              loses it. Optional ones are "Bonus". The time limit is set under the objectives list.
  Pan with the right or middle mouse button or W A S D, zoom with the wheel.
  One mech must be the player (in a friendly group). A group holds up to 8 mechs.

  PREVIEW   plays the scenario as it is now, in the cockpit of the player's mech. Leave the mission
            from the cockpit menu (or win / lose it): the editor comes back as it was.
  SAVE      keeps the scenario for editing (opened again from the editor's first page).
  EXPORT    checks the scenario and writes it for playing: Mercenary -> Play Scenario lists it, and
            it plays without this mod. CHECK lists what has to be fixed (left panel, click to go there).

The files are in the game's user-data folder: Scenarios/Editor/<name>.json (saved) and
Scenarios/<name>.mw2scenario (exported). The scenario names its map apart from its contents, so a
map published by a mod can be used the same way once map mods exist.

Changes
  1.1  A cleaner look: framed panels and buttons, PREVIEW and OK as the main buttons, mode tabs with
       their keys (1 to 5), list captions, long list entries shortened with "...", map labels on plates
       that no longer pile up on each other or on the mechs (the selected object's label always shows).
       Colours follow the game: red, or amber with the COMMAND interface.
  1.2  Groups on the map: dashed links from the leader to each mech of the group, the group's name
       (and the length of its route) over its leader, arrows along the route: the whole group follows it.
       In ROUTES a click on a mech chooses its group (the mode stays ROUTES); the bottom line names the
       group that gets the next points. UNDO / REDO buttons and Ctrl+Z / Ctrl+Y (kept through a preview).
       New mechs get numbered names (Commando, Commando 2...).
  1.3  Several mechs at once (UNITS): drag on free ground to select in a box, Shift+click to add or
       remove; dragging one moves all, Delete and Q / E act on all. A handle at the nose of the chosen mech
       turns it with the mouse (5 degree steps, Shift: 1), the other selected mechs by the same angle.
       Ctrl+C / Ctrl+V copy and paste mechs at the mouse, Ctrl+D duplicates them beside. A whole copied
       group becomes a new group with its route moved along; part of a group joins it while it has room.
       Pasted mechs are never the player and get free names (Raider 1 -> Raider 3).
  1.4  ROUTES: double-click a route line to insert a point there; right-click a point to delete it.
       Formations: with two mechs or more selected, LINE, WEDGE or COLUMN (left panel) places them around
       the chosen mech at the spacing set there, all facing its heading. The map list names the missions
       of the game by their first target (Solaris: the arena) with the briefing's sender below; the game
       itself has no titles for them. MercNet maps and missions are listed apart.
  1.5  DELETE beside each saved scenario (press it twice: DELETE, then DELETE?), and beside each
       exported scenario in Mercenary -> Play Scenario.
  1.6  Objective "destroy a structure": a named structure of the map (floors of the BET1 bank, hangars,
       towers). A double-click by its label makes it; in the dialog < > go through the structures from the
       nearest. Of structures on one spot the map's own target comes first.
  1.7  Events: objectives start after a trigger or another objective (hidden until then if wanted);
       Return objectives; groups whose route starts after an event and that attack a group on an
       event; triggers on an objective done / failed and on mission time, and triggers that only
       give an event. With triggers there is room for 15 groups (the last team holds the events).
  1.8  Objectives: protect the structures in a zone (as BET1's "Destroy no other Floors"; done when every
       required objective is), identify a group or a structure (key I), the Bounty section.
  1.9  Vehicles: in the unit dialog Kind "vehicle, aircraft or turret" offers every unit the game's
       missions place outside the mech table (tanks, hover trucks, helicopters, fighters, drop ships,
       turrets, SAM sites, mines - read from the game files), by type, with the AI style the missions
       give it. The player is always a mech.
  2.0  Radio: a trigger's message can go out with a radio voice of the game; objectives have their
       "done" and "failed" voices (the game says "... successful" / "... failed"); the mission's end
       has a victory and a defeat voice (left panel). The voices are the ones the game's missions use,
       this map's first, each with where it is used and a PLAY button. New scenarios and objectives
       start with the voices the missions use most.
  2.1  Time of day (the map's, dawn, day, dusk, night) and a mission area (left panel): leaving the
       circle warns on the radio ("Leaving Mission Area"), 200 m further the mission is lost, as in
       the game's missions. CENTRE ON VIEW puts the circle's centre at the middle of the view.
  2.2  A mission of the game as a scenario: on the start page switch "WITH THE MISSION'S UNITS AND
       ORDERS" on and choose a mission - its units, groups, routes, objectives (with their sections,
       voices and the events they start on), radio messages, mission area and end voices come in, to
       play or change. What the scenario cannot say yet is listed at the bottom of the left panel
       (BET1: only two entries that cancel a radio message). New: events "group destroyed" and "any
       of several events", objectives "destroy several groups" and "destroy the structures in the
       zone", triggers "an event happens" with a delay, holds "to the end", nav point names.
