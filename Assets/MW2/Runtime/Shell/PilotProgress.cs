using System;
using System.Collections.Generic;
using System.Text;
using MW2.Formats;

namespace MW2.Shell
{
    /// <summary>
    /// Pilot progression, a mod option (file career/pilot-progress.json; without it nothing changes). In the original a
    /// hired MechWarrior keeps the eight AI values of his PILT record (+0x28, FUN_1006aecc) for the whole career: no code of
    /// MW2SHELL.DLL writes them after hiring. Two of them act in a mission: gunnery (+0x28, GPS body +0x08 -> fire check
    /// divisor +0x186, 0x10007f35: a check fires at 1 / (gunnery + 1) and waits up to gunnery x 0x16 ticks) and pilot skill
    /// (+0x30, GPS body +0x10 -> +0x187, AI_InitManeuvers 0x1006280a: 1 opens every maneuver, 6 none and no torso twist).
    /// For both 1 is the best value; UserStar (FUN_10052540) copies them into userstar.bwd, so a changed value reaches the
    /// next mission through the original path.
    /// Experience is earned by every launched wingman who comes back (mission, win, kills of enemy units) and stored in the
    /// unused tail of the pilot record: +0x2060 u16 experience, +0x2062 u8 promotions, +0x2063 u8 kills. The dossier
    /// (+100, DSSR) ends far before it (the longest stock dossier ends at +0x3d6). A promotion lowers the worse of the two
    /// values by one and may raise the salary (+0x3c, Unit_Expenses 0x1001b6ff).
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class PilotProgress
    {
        public const string File = "career/pilot-progress.json";
        public const int ExperienceOffset = 0x2060, PromotionsOffset = 0x2062, KillsOffset = 0x2063;
        public const int GunneryOffset = 0x28, SkillOffset = 0x30, SalaryOffset = 0x3c;
        const int Worst = 6;

        public bool Enabled = true;
        public int MissionXp = 1, WinXp = 1, MechKillXp = 2, OtherKillXp = 1;
        /// <summary>The n-th promotion costs StepXp x n experience (spent when taken).</summary>
        public int StepXp = 4;
        public int SalaryRaisePercent = 10;
        public int BestGunnery = 1, BestSkill = 1;
        public readonly List<string> Warnings = new List<string>();

        /// <summary>What one launched wingman did in a mission.</summary>
        public struct Result
        {
            public bool Survived, Won;
            public int MechKills, OtherKills;
        }

        /// <summary>Promotion lines of the last mission for the debriefing text (empty without the mod).</summary>
        public static string LastNotes = "";

        public static PilotProgress Parse(string text)
        {
            var p = new PilotProgress();
            if (!(MiniJson.Parse(text) is Dictionary<string, object> root))
                throw new MiniJson.Error("the file must hold one { ... } object");
            foreach (var pair in root)
            {
                string key = pair.Key.ToLowerInvariant();
                if (key == "comment") continue;
                if (key == "enabled")
                {
                    if (pair.Value is bool b) p.Enabled = b;
                    else p.Warnings.Add("enabled: expected true or false");
                    continue;
                }
                int Int(int min, int max, int fallback)
                {
                    if (pair.Value is double || pair.Value is long || pair.Value is int)
                    {
                        double v = Convert.ToDouble(pair.Value, System.Globalization.CultureInfo.InvariantCulture);
                        return (int)Math.Max(min, Math.Min(max, Math.Round(v)));
                    }
                    p.Warnings.Add(pair.Key + ": expected a number");
                    return fallback;
                }
                switch (key)
                {
                    case "missionxp": p.MissionXp = Int(0, 100, p.MissionXp); break;
                    case "winxp": p.WinXp = Int(0, 100, p.WinXp); break;
                    case "mechkillxp": p.MechKillXp = Int(0, 100, p.MechKillXp); break;
                    case "otherkillxp": p.OtherKillXp = Int(0, 100, p.OtherKillXp); break;
                    case "stepxp": p.StepXp = Int(1, 1000, p.StepXp); break;
                    case "salaryraisepercent": p.SalaryRaisePercent = Int(0, 100, p.SalaryRaisePercent); break;
                    case "bestgunnery": p.BestGunnery = Int(1, Worst, p.BestGunnery); break;
                    case "bestskill": p.BestSkill = Int(1, Worst, p.BestSkill); break;
                    default:
                        p.Warnings.Add($"unknown name \"{pair.Key}\" (known: enabled, missionXp, winXp, mechKillXp, otherKillXp, " +
                                       "stepXp, salaryRaisePercent, bestGunnery, bestSkill)");
                        break;
                }
            }
            return p;
        }

        /// <summary>The value the mission uses: UserStar replaces a negative one with DAT_100b78b0 (1 for both).</summary>
        public static int Effective(PilotRecord pilot, int offset)
        {
            int v = pilot.I16(offset);
            return v < 0 ? 1 : v;
        }

        public static int Experience(PilotRecord p) => p.I16(ExperienceOffset) & 0xffff;
        public static int Promotions(PilotRecord p) => p.Data[PromotionsOffset];
        public static int Kills(PilotRecord p) => p.Data[KillsOffset];


        /// <summary>
        /// Rank by the two values the mission uses (BattleTech experience levels): gunnery + piloting 2 ELITE, 3 VETERAN,
        /// 4..5 REGULAR, else GREEN. Stock pilots start between GREEN (Nasya Thane 3 / 4) and ELITE (Daniel Wilks 1 / 1).
        /// </summary>
        public static string Rank(PilotRecord p)
        {
            int sum = Effective(p, GunneryOffset) + Effective(p, SkillOffset);
            return sum <= 2 ? "ELITE" : sum == 3 ? "VETERAN" : sum <= 5 ? "REGULAR" : "GREEN";
        }

        /// <summary>
        /// A dossier-style letter grade for a value (1 best). The stock dossiers grade by hand and only roughly follow the
        /// values (1: A- .. A+ but B / B for one pilot, 2: B- .. B+, 3: C .. C+ and once B, 4: C), so this is a fit to them, used only
        /// after a promotion changed the value the dossier text was written for.
        /// </summary>
        public static string Grade(int value) =>
            value <= 1 ? "A" : value == 2 ? "B" : value == 3 ? "C+" : value == 4 ? "C" : value == 5 ? "D" : "F";

        /// <summary>Experience the next promotion costs in all (StepXp x n), or -1 when both values are at their best.</summary>
        public int NextCost(PilotRecord p) => NeededForNext(p) < 0 ? -1 : StepXp * (Promotions(p) + 1);

        /// <summary>One line for the original personnel biography (ShellTextPage escapes).</summary>
        public string BioLine(PilotRecord p)
        {
            int cost = NextCost(p);
            // One short line: the biography page (font 11, 144 pixels) holds no more without pushing the dossier off it.
            return $"{Rank(p)}  XP {Experience(p)}{(cost < 0 ? " MAX" : "/" + cost)}  K {Kills(p)}\\n";
        }

        /// <summary>The biography for the original personnel page: the progress line first, unless it would push a
        /// dossier that fits the first page (PersonnelScreen.ShowBio has no further pages) past its end.</summary>
        public string Biography(PilotRecord p, Func<string, bool> fitsOnePage)
        {
            string plain = p.Str(100, 0x2000), with = BioLine(p) + plain;
            return fitsOnePage(with) || !fitsOnePage(plain) ? with : plain;
        }

        /// <summary>Experience still needed for the next promotion, or -1 when both values are at their best.</summary>
        public int NeededForNext(PilotRecord p)
        {
            if (Effective(p, GunneryOffset) <= BestGunnery && Effective(p, SkillOffset) <= BestSkill) return -1;
            return Math.Max(0, StepXp * (Promotions(p) + 1) - Experience(p));
        }

        /// <summary>Adds one mission's experience and takes every promotion it pays for. Returns the debriefing lines.</summary>
        public string Apply(PilotRecord pilot, Result r)
        {
            if (!Enabled || pilot == null || pilot.Player || !r.Survived) return "";
            int gained = MissionXp + (r.Won ? WinXp : 0) + r.MechKills * MechKillXp + r.OtherKills * OtherKillXp;
            pilot.Data[KillsOffset] = (byte)Math.Min(255, Kills(pilot) + r.MechKills + r.OtherKills);
            int xp = Math.Min(0xffff, Experience(pilot) + gained);
            var notes = new StringBuilder();
            while (true)
            {
                int gunnery = Effective(pilot, GunneryOffset), skill = Effective(pilot, SkillOffset);
                bool canGunnery = gunnery > BestGunnery, canSkill = skill > BestSkill;
                if (!canGunnery && !canSkill) break;
                int cost = StepXp * (Promotions(pilot) + 1);
                if (xp < cost) break;
                xp -= cost;
                // The worse value first; gunnery on a tie (it acts in every engagement).
                bool pickGunnery = canGunnery && (!canSkill || gunnery >= skill);
                int offset = pickGunnery ? GunneryOffset : SkillOffset, before = pickGunnery ? gunnery : skill;
                pilot.SetI16(offset, (short)(before - 1));
                pilot.Data[PromotionsOffset] = (byte)Math.Min(255, Promotions(pilot) + 1);
                int salary = pilot.I32(SalaryOffset);
                if (SalaryRaisePercent > 0 && salary > 0)
                    pilot.SetI32(SalaryOffset, salary + Math.Max(1, (int)Math.Round(salary * SalaryRaisePercent / 100.0)));
                notes.Append($"{pilot.Name} promoted: {(pickGunnery ? "gunnery" : "piloting")} {before} -> {before - 1}");
                if (SalaryRaisePercent > 0 && salary > 0) notes.Append($", salary {pilot.I32(SalaryOffset)}");
                notes.Append("\\n");
            }
            pilot.SetI16(ExperienceOffset, (short)xp);
            return notes.ToString();
        }

        /// <summary>
        /// After a career mission (before Career.ReturnFromMission clears the launch marks +0x9cb): every non-player
        /// pilot whose unit mech was launched gets the result recorded under that mech's MEK name.
        /// </summary>
        public string ApplyMission(Career career, Func<string, Result?> resultOf)
        {
            if (!Enabled || career == null || (career.Mode != 0 && career.Mode != 1)) return "";
            var notes = new StringBuilder();
            foreach (var pilot in career.UnitPilots)
            {
                if (pilot.Player || pilot.MechId == -1) continue;
                var mech = career.UnitMechs.Find(m => m.MechId == pilot.MechId);
                if (mech == null || !mech.Custom) continue;
                var r = resultOf(mech.MekName);
                if (r.HasValue) notes.Append(Apply(pilot, r.Value));
            }
            return notes.ToString();
        }
    }
}
