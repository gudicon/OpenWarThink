COMMAND / HD INTERFACE 2.2.4

You remember the 1995 hangar: 640x480, chunky pixel buttons, a Timber Wolf you could
only see in a still picture. COMMAND keeps the game you played and rebuilds the
screens around it for a modern widescreen monitor.

TURN IT ON
Options -> Mods -> COMMAND / HD Interface -> ACCEPT.

WHAT YOU GET
- A cinematic hangar main menu: a battle-scarred mech under repair, clean vertical
  navigation, one highlighted main action. Up/Down arrows and Enter work too.
- Real 3D mechs instead of flat pictures. Drag to turn, mouse wheel to zoom,
  double-click to reset. Walk/run speed, engine, armor and heat sinks at a glance.
- A Mech Lab you can actually work in: sections, installed gear and the full catalog
  side by side, search by name, tonnage / limit / free tons / engine always in view.
  In a career it shows the refit cost and what's left in the bank.
- Personnel with dossier cards: a portrait for every MechWarrior and AeroTech pilot,
  gunnery and piloting as meters, salary, profile and service record.
- Briefings, contract offers and ComStar news laid out as readable pages, mission
  data and objectives as tables.
- Repair and Rearm with a damage diagram per section, the cost and your balance.
- The same clean look on the hangar, office, terminal, mech bay, drop ship, Instant
  Action, Mission Conditions, Options -> Mods, Save / Load and the in-mission menu.
  The scenario editor and the Options pages use the same font.

WHAT STAYS THE SAME
The game underneath. Every button runs the original game's own action, and every
install, repair, purchase and drop goes through the original checks. Prices,
rules, AI and missions are untouched. This is a new coat of paint, not a new game.

REQUIREMENTS
A game build with the modern shell layer (ShellModernUI); this folder alone does not
change an older build. The texts are English; a separate language mod translates
them. Movies, the cockpit and the combat HUD are handled by other parts of the game.

MECH LAB AND MODEL INSPECTION
The Mech Lab is laid out anew: the model, the section choice, the installed
components and the catalog. Search by name (case ignored), a scrolling catalog,
details of the selected component; mass, limit, free mass and engine on a line of
their own. Installing and removing components go through the game's own checks; the
detailed armor, engine and summary panels open through the game's own actions. In a
career the refit cost, the remaining balance and the stock counts are shown, and the
previous/next mech controls stay for rosters of several mechs.

Drag the model to turn it and use the mouse wheel to zoom; a double click resets the
view. The preview's materials and studio light do not change how the mech looks in a
mission. Instant Action shows walk/run speed, engine, armor and heat sinks. Escape
closes a drop-down menu; in the search field it clears the query and leaves the field.

FILES
shell/modern-ui.json   the switch of the HD layer, the button labels (English; a
                       language mod translates them like the game's own texts) and
                       "font", the interface font file beside it
shell/fonts/           the interface font (Bank Gothic Md BT; the system font is used
                       when the file is missing, and for letters it lacks, such as
                       Cyrillic)
shell/art/hangar.png   the hangar backdrop (a red mech under repair)
Buttons, text, panels and animation are drawn by the game; the picture holds only the
hangar.

Note: Bank Gothic Md BT is a commercial Bitstream font and is not shipped with the
public copy of this mod. If you own it, put bankgothicmdbt_medium.otf into
shell/fonts/; without the file the mod uses the system font (Segoe UI). Do not
redistribute the mod with the font unless you hold a license.

CHECKS
--command-ui-check <folder> runs the built-in check of the screen transitions and
saves captures from the game (run it with a visible window: blank captures fail).
Verified at 1440x900 and 1024x768. preview.png, preview-mechlab.png and
preview-inspection.png are captures from the game.

HISTORY
2.1    Mech Lab and model inspection.
2.1.1  The 3D preview's shader loads in the Windows build (it is always included,
       with a fallback renderer).
2.1.2  Steady 3D inspection: no idle camera sway or far-origin jitter; the view
       redraws on a new model, turning and zooming.
2.1.3  Menu previews use the MechWarrior Online replacement models of the mwo-mechs
       mod with their textures and paint; the game's models remain the fallback.
2.1.4  Button labels in English. Between two screens only the backdrop and the last
       screen's frame are drawn, never the click regions as bare boxes.
2.1.5  The interface font comes with the mod. Texts of the original screens sit on
       their original rows, uncut; letters a screen draws one by one (the news
       terminal) are joined into words.

2.1.6  Interface scale also follows window width. Long navigation menus scroll
       within the window; dismissing a menu does not click the screen beneath it.
2.1.7  Repair and Rearm has a layout of its own: a section diagram colored by
       damage with integrity per section, the selected section's armor, internals
       and critical slots (replaceable / no spare), funds, repair cost and balance,
       and the 3D model. Every action still goes through the game's own repair bay.
2.1.8  The other shell screens get HD layouts too: Mech Factory, Arms Dealer,
       Personnel, Duty Roster, Weapon Groups, Inventory, Financial, Contracts and
       News. Lists become tables in panels with selectable rows, funds / price /
       balance a strip of figures, the shown mech a 3D model, and the buttons sit
       under the list they act on. The game still draws and checks everything.
2.1.9  Options -> Mods gets its own layout: the mods folder with counts, the load order
       as rows with ON / OFF switches and UP / DOWN, the chosen mod in a details
       panel with its file conflicts, and Abort / Language template / Test range /
       Accept at the bottom.
2.1.10 Arrows on buttons are drawn and sit in the middle. Contract offers and ComStar
       news are laid out again as readable pages (headings, paragraphs, a table of
       the contract evaluation) beside the employer's mark / the ComStar logo.
       Registration gets its own layout with the ComStar animation.
2.2.0  Personnel gets a dossier card: a portrait of every MechWarrior and AeroTech
       pilot (shell/portraits, 42 AI-generated paintings made for this mod after
       each dossier), the call sign, gunnery and piloting grades as meters, the
       monthly salary, and the profile and career history as readable sections.
       The unit and hiring lists show a small portrait, call sign and grades.
       A person without a portrait gets a monogram.
2.2.1  Briefing gets its own layout: the briefing as a readable page (mission data
       and objectives as tables, page 1 / 2), the step picture or ComStar news in a
       side panel with View news, Back and Launch mission at the bottom.
2.2.2  One type scale on every screen: captions, small text, body, list rows,
       subheads and titles each have one size, so tables, pages and cards match.
2.2.4  The Centurion, Highlander, Trebuchet, Vindicator and Whitworth show in the mech previews (their
       table names are nine letters, the archive keeps eight). Mission loading: a COMMAND screen with the
       mission's name and the real progress of the loading, step by step, in a smaller type. In the mission
       the main menu (Esc) and the systems status window are drawn in the COMMAND look; the mouse picks a
       row, a click opens it or steps its value (right button: down).
2.2.3  Inventory: a press on any mech row picks that mech (it picked the one above).
       Save / Load: the slot name field uses the interface font and size.
