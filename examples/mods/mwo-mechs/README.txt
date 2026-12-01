MechWarrior Online Mechs 1.3.1
============================

Shows the mechs of an installed MechWarrior Online in place of the original models.
Nothing is copied or changed in the MechWarrior Online folder: the game reads its
archives (Game\mechs\*.pak) while a mission loads.

Setup
-----
1. Put this folder into Mods and turn the mod on in Options -> Mods.
2. Mercenary -> MechWarrior Online Mechs: FIND looks for the game in your Steam
   libraries, or type the folder that holds Game\mechs. CHECK lists the mechs that
   have a model, SAVE keeps the folder.
3. Start a mission.

Only the look changes: collisions, hits, damage, the AI and the movement are the
original game's. The model is scaled to the original hip height.

Walking: the mech plays its own MechWarrior Online clips - standing, turning on the
spot, walking and running forward and back, and the flight clip in the air. The step
follows the ground the original mech covers, so the feet do not slide; walk and run
blend by speed. The torso twists and the arms aim as the original's do. A falling
mech and a wreck go back to the original's pose.

Weapons: the barrels follow the weapons of the mech in the mission, section by
section. The variant whose hardpoints take the most of them is shown (an omnimech
takes the best pod set for each section, as in MechWarrior Online); each hardpoint
is a group of weapon slots, one weapon each, and each slot shows the part for its
weapon (an LRM 20 rack, an AC/20 barrel), empty slots their closed covers. Weapons
with no slot of their kind in that section are not drawn. Without weapons the
variant's stock loadout is shown. Shots leave from the muzzles of the parts (a
missile rack's tubes in turn) while the MechWarrior Online model is shown. Weapons
built into a MechWarrior Online part are always shown, and the mech's weapon of that
kind moves there (the Naga's Arrow IV launchers are in its arms); a hardpoint left
empty shows its cover.

Cockpit: from inside your own mech you sit in its MechWarrior Online cockpit (the
canopy frame, the consoles, the stick and the throttle) instead of the original's
cockpit frame; the screens are dark (MechWarrior Online draws them with its own
interface) and the canopy glass is left out.

Parts shot off disappear with the original part. The infrared view keeps the original
model.

mwo/mechs.json
--------------
folder           MechWarrior Online folder when none is saved by the tool
textureSize      largest texture side loaded (MWO has up to 4096; 2048 saves memory)
brightness       brightness under the original lighting (without a lighting mod)
paintBrightness  brightness of the paint colours
paints           colour schemes [primary, secondary, tertiary]; the first is used for
                 units without team paint, the others by team paint in turn
mechs            original model -> MWO mech, e.g. "isjenner": "jenner"; null turns a
                 mech off. Without an entry the chassis name is used ("Timber Wolf" ->
                 timberwolf).
variants         MWO mech -> variant (.mdf name), e.g. "jenner": "jr7-d"; a variant named
                 here is always shown, whatever the weapons
scale            original model -> size factor on top of the hip-height scale
