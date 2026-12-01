using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MW2.Formats
{
    /// <summary>
    /// How a mech of MW2 maps to one of MechWarrior Online: which MWO mech shows it and which MW2 skeleton node drives
    /// each MWO bone. Port addition with no counterpart in the original program.
    /// </summary>
    public static class MwoMechMap
    {
        /// <summary>
        /// The MWO mech for an MW2 one: the chassis name of the mech table (MTAB "MECH" +0x10) without spaces and
        /// punctuation ("Timber Wolf" -> timberwolf, "Jenner IIC" -> jenneriic), else its other name in MWO (Aliases),
        /// else the MW2 model name.
        /// </summary>
        public static string Default(string model, string name, Func<string, bool> exists)
        {
            Aliases.TryGetValue(Simple(name) ?? "", out string alias);
            foreach (string candidate in new[] { Simple(name), alias, Simple(model) })
                if (!string.IsNullOrEmpty(candidate) && exists(candidate)) return candidate;
            return null;
        }

        /// <summary>
        /// Chassis that MWO knows by their other name (Clan and Inner Sphere names of one design), keyed by the
        /// simplified MW2 name.
        /// </summary>
        public static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>
        {
            ["cauldronborn"] = "ebonjaguar",
        };

        /// <summary>MWO component of each MEK section (MekLoadout.SectionNames order).</summary>
        public static readonly string[] Components =
            { "head", "right_torso", "centre_torso", "left_torso", "right_arm", "left_arm", "right_leg", "left_leg" };

        /// <summary>
        /// MWO weapon of an MW2 weapon by its table name (WeaponDef.Name, case ignored); weapons MWO lacks take the
        /// nearest one of the same kind (the nuke and the torpedo a launcher, the inferno SRMs the SRM 6).
        /// </summary>
        public static readonly Dictionary<string, string> Weapons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cLRM20"] = "ClanLRM20", ["cLRM15"] = "ClanLRM15", ["cLRM10"] = "ClanLRM10", ["cLRM5"] = "ClanLRM5",
            ["cSRM6"] = "ClanSRM6", ["cSRM4"] = "ClanSRM4", ["cSRM2"] = "ClanSRM2",
            ["cSSRM6"] = "ClanStreakSRM6", ["cSSRM4"] = "ClanStreakSRM4", ["cSSRM2"] = "ClanStreakSRM2",
            ["cMGun"] = "ClanMachineGun", ["cGAUSS"] = "ClanGaussRifle",
            ["cLBAC2"] = "ClanLBXAutoCannon2", ["cLBAC5"] = "ClanLBXAutoCannon5", ["cLBAC10"] = "ClanLBXAutoCannon10", ["cLBAC20"] = "ClanLBXAutoCannon20",
            ["cuAC2"] = "ClanUltraAutoCannon2", ["cuAC5"] = "ClanUltraAutoCannon5", ["cuAC10"] = "ClanUltraAutoCannon10", ["cuAC20"] = "ClanUltraAutoCannon20",
            ["cFLAMER"] = "ClanFlamer", ["cerPPC"] = "ClanERPPC",
            ["cerLLAS"] = "ClanERLargeLaser", ["cerMLAS"] = "ClanERMediumLaser", ["cerSLAS"] = "ClanERSmallLaser",
            ["cLPLAS"] = "ClanLargePulseLsr", ["cMPLAS"] = "ClanMediumPulseLaser", ["cSPLAS"] = "ClanSmallPulseLaser",
            ["cNARC"] = "ClanNarcBeacon", ["cAMS"] = "ClanAntiMissileSystem", ["cNUKE"] = "ClanArrowIV",
            ["cInfSRM"] = "ClanSRM6", ["cTorpedo"] = "ClanLRM10", ["cInfSSRM"] = "ClanStreakSRM6", ["cArrowIV"] = "ClanArrowIV",
            ["LRM20"] = "LRM20", ["LRM15"] = "LRM15", ["LRM10"] = "LRM10", ["LRM5"] = "LRM5",
            ["SRM6"] = "SRM6", ["SRM4"] = "SRM4", ["SRM2"] = "SRM2", ["SSRM2"] = "StreakSRM2",
            ["MGun"] = "MachineGun", ["GAUSS"] = "GaussRifle",
            ["AC2"] = "AutoCannon2", ["AC5"] = "AutoCannon5", ["AC10"] = "AutoCannon10", ["AC20"] = "AutoCannon20",
            ["uAC5"] = "UltraAutoCannon5", ["LBAC10"] = "LBXAutoCannon10", ["FLAMER"] = "Flamer",
            ["erPPC"] = "ERPPC", ["PPC"] = "PPC", ["erLLAS"] = "ERLargeLaser", ["LLAS"] = "LargeLaser",
            ["MLAS"] = "MediumLaser", ["SLAS"] = "SmallLaser",
            ["LPLAS"] = "LargePulseLaser", ["MPLAS"] = "MediumPulseLaser", ["SPLAS"] = "SmallPulseLaser",
            ["NARC"] = "NarcBeacon", ["AMS"] = "AntiMissileSystem", ["Inf SRM"] = "SRM6", ["InfSSRM"] = "StreakSRM2",
            ["ArrowIV"] = "ArrowIV",
        };

        /// <summary>
        /// The MWO weapon for an MW2 one: by name, else by its projectile type (WeaponDef +0x10: 0..2 lasers, 3 SRM,
        /// 4 LRM, 5 autocannon, 6 PPC, 7 gauss, 8 flamer, 9 torpedo, 10 Arrow IV, 12 NARC) for a renamed weapon of a mod.
        /// </summary>
        public static string Weapon(string name, int projectileType, bool ams)
        {
            if (name != null && Weapons.TryGetValue(name.Trim(), out string w)) return w;
            if (ams) return "AntiMissileSystem";
            switch (projectileType)
            {
                case 0: return "LargeLaser";
                case 1: return "MediumLaser";
                case 2: return "SmallLaser";
                case 3: return "SRM6";
                case 4: case 9: return "LRM10";
                case 5: return "AutoCannon10";
                case 6: return "PPC";
                case 7: return "GaussRifle";
                case 8: return "Flamer";
                case 10: return "ArrowIV";
                case 12: return "NarcBeacon";
                default: return null;
            }
        }

        /// <summary>
        /// An MW2 loadout (weapon and MEK section) as MWO weapons by component, each with the index of its MW2 weapon in
        /// the sequence given.
        /// </summary>
        public static List<(string component, string weapon, int source)> Loadout(IEnumerable<(string name, int projectileType, bool ams, int section)> weapons)
        {
            var r = new List<(string, string, int)>();
            int i = 0;
            foreach (var w in weapons)
            {
                string mwo = Weapon(w.name, w.projectileType, w.ams);
                if (mwo != null && w.section >= 0 && w.section < Components.Length) r.Add((Components[w.section], mwo, i));
                i++;
            }
            return r;
        }

        public static string Simple(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var sb = new StringBuilder();
            foreach (char c in text.ToLowerInvariant()) if (c >= 'a' && c <= 'z' || c >= '0' && c <= '9') sb.Append(c);
            return sb.ToString();
        }

        /// <summary>
        /// The MW2 part that drives an MWO bone, by the part name after its three-letter model prefix (IJ1LULEG ->
        /// LULEG); the first part present wins. A bone with no part follows its parent bone.
        /// </summary>
        public static readonly (string bone, string[] parts)[] Bones =
        {
            ("Bip01 Pelvis", new[] { "_HIPS", "_HEAD" }),
            ("Bip01 Pitch", new[] { "_HEAD" }),
            ("Bip01 L Thigh", new[] { "LULEG" }),
            ("Bip01 L Calf", new[] { "LLLEG" }),
            ("Bip01 L Foot", new[] { "LFOOT", "LANKL", "LFTOE", "LRTOE" }),
            ("Bip01 R Thigh", new[] { "RULEG" }),
            ("Bip01 R Calf", new[] { "RLLEG" }),
            ("Bip01 R Foot", new[] { "RFOOT", "RANKL", "RFTOE", "RRTOE" }),
            ("Bip01 L UpperArm", new[] { "_LARM" }),
            ("Bip01 R UpperArm", new[] { "_RARM" }),
        };

        /// <summary>The part name without the model prefix (the first three characters).</summary>
        public static string Role(string part) => part != null && part.Length > 3 ? part.Substring(3).ToUpperInvariant() : "";

        /// <summary>For each MWO bone the MW2 part name driving it, given the parts of the MW2 mech.</summary>
        public static Dictionary<string, string> Drivers(IEnumerable<string> mw2Parts)
        {
            var byRole = new Dictionary<string, string>();
            foreach (string p in mw2Parts)
            {
                string role = Role(p);
                if (role.Length > 0 && !byRole.ContainsKey(role)) byRole[role] = p;
            }
            var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (bone, parts) in Bones)
            {
                string hit = parts.Select(x => byRole.TryGetValue(x, out var p) ? p : null).FirstOrDefault(p => p != null);
                if (hit != null) r[bone] = hit;
            }
            return r;
        }
    }
}
