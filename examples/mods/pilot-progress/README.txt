PILOT PROGRESS 1.1

Enable in Options -> Mods -> Pilot Progress -> ACCEPT. Works in a career
(regular and novice); instant action and network games are unchanged.

In the original game a hired MechWarrior keeps the values of his record for
the whole career. With this mod every wingman you launch who comes back earns
experience:
  missionXp    for the mission
  winXp        when the mission is won
  mechKillXp   for each enemy mech he destroyed
  otherKillXp  for each other enemy unit or structure he destroyed
A wingman whose mech is destroyed dies as in the original and earns nothing.

The n-th promotion costs stepXp x n experience. A promotion improves the worse
of the two values the original AI really uses, by one step (1 is the best):
  gunnery   how often the pilot gets a chance to fire (1 / (gunnery + 1) per
            check, with shorter pauses between checks)
  piloting  which attack manoeuvres he may use (1 opens all of them, 6 none
            and no torso twist)
bestGunnery / bestSkill stop promotions at a chosen value. Every promotion
raises the salary by salaryRaisePercent (0 keeps the pay).

Rank follows the two values (gunnery + piloting): 2 ELITE, 3 VETERAN,
4..5 REGULAR, 6 and more GREEN.

Personnel shows every MechWarrior's rank, experience towards the next
promotion ("XP 6/12", MAX at the best values) and kills. With COMMAND UI the
dossier card has a RANK / EXPERIENCE / KILLS / GUN / PILOT strip under the
portrait and the lists show the rank under each name. On the original screen
the line opens the biography, unless it would push a dossier that fits the
page past its end.

Promotions are listed on the debriefing page after the deaths. The values go
into the next mission the same way the original passes them (userstar.bwd).

Experience, promotions and kills are kept in an unused tail of the pilot record
(+0x2060..+0x2063), so saves stay readable by the original game; there the
improved values simply stay in effect. Disabling the mod stops further progress
and keeps what was earned.

career/pilot-progress.json:
  enabled             true/false
  missionXp, winXp, mechKillXp, otherKillXp   0..100
  stepXp              1..1000
  salaryRaisePercent  0..100
  bestGunnery, bestSkill  1..6
