using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Mod API extension: tools of the port that a mod switches on and puts in the shell's menu. A mod lists a tool in a
    /// file tools/&lt;name&gt;.json:
    ///   { "tool": "scenario-editor", "menu": "Mercenary", "text": "&amp;Scenario Editor" }
    /// "tool" names a tool the port has (see <see cref="Known"/>); "menu" the popup of the menu bar (the first one when
    /// absent or unknown); "text" the item ('&amp;' marks the access letter; a language mod translates it as other menu
    /// texts). While the mod is active the item is in the menu and opens the tool; turning the mod off takes it out.
    /// A tool's code stays in the game, so a mod cannot run code of its own. Port addition with no counterpart in the
    /// original program.
    /// </summary>
    public static class Mw2ModTools
    {
        public const string Folder = "tools";

        public sealed class Tool
        {
            public string Id, Menu, Text, Mod, File;
            public int Command;
        }

        /// <summary>The tools of the port by id, with the default menu text.</summary>
        static readonly Dictionary<string, (string text, Action<Mw2Shell> open)> Known =
            new Dictionary<string, (string, Action<Mw2Shell>)>(StringComparer.OrdinalIgnoreCase)
            {
                ["scenario-editor"] = ("&Scenario Editor", ScenarioEditor.Open),
                ["mwo-mechs"] = ("&MechWarrior Online Mechs", MwoMechsTool.Open),
            };

        static readonly List<Tool> _tools = new List<Tool>();
        public static IReadOnlyList<Tool> Tools => _tools;
        public static readonly List<string> Warnings = new List<string>();

        /// <summary>Reads the tools of the active mods (first mod in the load order wins for a tool id).</summary>
        public static List<Tool> Read(ModCatalog catalog, List<string> warnings)
        {
            var list = new List<Tool>();
            foreach (var mod in catalog.Active)
                foreach (string rel in mod.Files)
                {
                    if (!rel.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase) || !rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = Path.Combine(mod.Folder, rel.Replace('/', Path.DirectorySeparatorChar));
                    try
                    {
                        if (!(MiniJson.Parse(System.IO.File.ReadAllText(path)) is Dictionary<string, object> o))
                        {
                            warnings.Add($"{mod.Name}: {rel} is not a JSON object");
                            continue;
                        }
                        string id = MiniJson.Text(o, "tool");
                        if (string.IsNullOrEmpty(id) || !Known.ContainsKey(id))
                        {
                            warnings.Add($"{mod.Name}: {rel} names an unknown tool \"{id}\"");
                            continue;
                        }
                        if (list.Any(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))) continue;
                        list.Add(new Tool
                        {
                            Id = id.ToLowerInvariant(), Mod = mod.Name, File = rel,
                            Menu = MiniJson.Text(o, "menu") ?? "Mercenary",
                            Text = MiniJson.Text(o, "text") ?? Known[id].text,
                            Command = ShellMenu.FirstTool + list.Count
                        });
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniJson.Error)
                    {
                        warnings.Add($"{mod.Name}: {rel}: {e.Message}");
                    }
                }
            return list;
        }

        /// <summary>Puts the active mods' tools in the menu again (at start and after the mods screen saved a choice).</summary>
        public static void Sync(ShellMenu menu)
        {
            Warnings.Clear();
            _tools.Clear();
            try { _tools.AddRange(Read(Mw2Mods.Catalog, Warnings)); }
            catch (Exception e) { Warnings.Add(e.Message); }
            foreach (var w in Warnings) Debug.LogWarning("MW2 mods: " + w);
            if (menu == null) return;
            menu.RemoveTools();
            foreach (var t in _tools) menu.AddToPopup(t.Menu, t.Command, t.Text);
            if (_tools.Count > 0) Debug.Log("MW2 mods: tools " + string.Join(", ", _tools.Select(t => $"{t.Id} ({t.Mod})")));
        }

        public static bool IsTool(int command) => _tools.Any(t => t.Command == command);

        public static bool Active(string id) => _tools.Any(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>Opens the tool of a menu command; false when the command is not a tool's.</summary>
        public static bool Run(int command, Mw2Shell shell)
        {
            var t = _tools.FirstOrDefault(x => x.Command == command);
            if (t == null) return false;
            Known[t.Id].open(shell);
            return true;
        }
    }
}
