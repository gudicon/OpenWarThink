using System;
using System.Collections.Generic;
using System.IO;
using MW2.Formats;
using MW2.Shell;

namespace MW2.Autopilot
{
    /// <summary>
    /// Test tooling: one generated contract for a test run, made by the shell's own generator (FUN_1004f490 0x1004f490) the way
    /// FUN_1006adab 0x1006adab runs it, with ran0wld1.bwd renamed to randwld1.bwd (FUN_1006ad2f 0x1006ad2f). The template is
    /// chosen by trying seeds upwards from the run's seed until the generator picks the wanted scene ("mis3scn2").
    /// </summary>
    public sealed class RandomContract
    {
        public const string Mission = "RAN0";
        public uint Seed;
        public string Log;
        Dictionary<string, byte[]> _files;

        /// <summary>"SCENE" or "SCENE:DIFFICULTY" (1..3, 2 when absent).</summary>
        public static RandomContract Generate(PrjArchive prj, string gameFolder, string request, uint seed, ShellTables tables = null)
        {
            var parts = request.Split(':');
            string scene = parts[0].Trim().ToLowerInvariant();
            int difficulty = parts.Length > 1 ? int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 2;
            if (difficulty < 1 || difficulty > 3) throw new ArgumentException("Random contract difficulty must be 1..3");
            if (tables == null) tables = ShellTables.FromStore(gameFolder);
            // The first rand() after srand() hardly differs between neighbouring seeds, hence the wide step.
            for (int attempt = 0; attempt < 2000; attempt++)
            {
                uint s = unchecked(seed + (uint)attempt * 4099u);
                var data = new ShellData(prj, tables, gameFolder);
                data.Random.Srand(s);
                var generator = new RandomMissionGenerator(data.Tables, data.Random.Rand, data.ReadRmg);
                int result = generator.Generate(new RandomMissionParams { Number = 0, Date = 3044 + (int)(s % 10), Seed = s, Difficulty = difficulty });
                if (result != 0) throw new InvalidOperationException("Random mission generator failed: " + RandomMissionGenerator.ErrorText(result, data.Tables));
                string log = generator.Log.ToString();
                if (log.IndexOf(scene, StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (var file in generator.Files) data.Files[file.Key] = file.Value;
                Career.RenameWorld(Mission, data);
                return new RandomContract { Seed = s, Log = log, _files = data.Files };
            }
            throw new InvalidOperationException("No seed generates " + scene + "; scenes with three objectives are never picked");
        }

        public byte[] ReadLoose(string name) => _files.TryGetValue(name + ".bwd", out var data) ? data : null;

        public void Save(string folder)
        {
            File.WriteAllText(Path.Combine(folder, "contract.txt"), "seed " + Seed + "\n" + Log);
        }
    }
}
