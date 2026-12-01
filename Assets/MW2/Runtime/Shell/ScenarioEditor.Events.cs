using System.Collections.Generic;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The choice of an event in the dialogs: what an objective, a group's route or a group's attack waits for (a trigger
    /// firing, an objective done or failed). The scenario keeps it as a ScenarioEvent text; ScenarioCompiler turns it
    /// into the MTBL condition on the entry that stands for it. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        /// <summary>The events one can wait for, the given objective left out (it cannot wait for itself).</summary>
        List<(string ev, string text)> EventChoices(string none, string exceptObjective)
        {
            var list = new List<(string, string)> { ("", Mw2Lang.Tr(none)) };
            foreach (var t in S.Triggers)
                list.Add((ScenarioEvent.Make(ScenarioEvent.Trigger, t.Id), Mw2Lang.Format("trigger \"%s\" fires", t.Name)));
            foreach (var o in S.Objectives)
            {
                if (o.Id == exceptObjective) continue;
                list.Add((ScenarioEvent.Make(ScenarioEvent.Done, o.Id), Mw2Lang.Format("objective \"%s\" done", o.Text)));
                list.Add((ScenarioEvent.Make(ScenarioEvent.Failed, o.Id), Mw2Lang.Format("objective \"%s\" failed", o.Text)));
            }
            return list;
        }

        /// <summary>One "&lt; event &gt;" row; an event whose trigger or objective is gone shows as such until changed.</summary>
        string EventCycle(string label, string ev, string none = "at once", string exceptObjective = null)
        {
            var list = EventChoices(none, exceptObjective);
            int i = list.FindIndex(x => x.ev == (ev ?? ""));
            // Several events (an imported mission, "any of"): in words; a step picks one of the single events.
            string several = ScenarioEvent.Split(ev).Count > 1 ? ScenarioEvent.Describe(S, ev) : null;
            string shown = i >= 0 ? list[i].text : several != null ? Mw2Lang.Format("any of %d events", ScenarioEvent.Split(ev).Count)
                : Mw2Lang.Tr("(a deleted trigger or objective)");
            int step = Cycle(label, shown);
            if (several != null)
            {
                // Under the value, as the radio rows' "used in".
                GUILayout.BeginHorizontal();
                GUILayout.Space(LabelColumn);
                GUILayout.Label(Fit(several, _ui.GreyText, _ui.FontSize * 32f), _ui.GreyText);
                GUILayout.EndHorizontal();
            }
            if (step != 0) ev = list[Wrap(Mathf.Max(0, i) + (i < 0 ? 0 : step), list.Count)].ev;
            return ev ?? "";
        }

        /// <summary>An event in words for the lists, or empty when it is "at once".</summary>
        string EventText(string ev)
        {
            if (string.IsNullOrEmpty(ev)) return "";
            return ScenarioEvent.Describe(S, ev) ?? Mw2Lang.Tr("(a deleted trigger or objective)");
        }
    }
}
