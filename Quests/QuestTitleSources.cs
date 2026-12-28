using System;
using System.Linq;
using UnityEngine;
using VanillaQuest = Il2CppScheduleOne.Quests.Quest;

namespace RVRepairVan.Quests
{
    /// <summary>
    /// From game 0.4.8 on, the game's Quest.GetQuest reads the localized title source of every quest it passes, and an
    /// S1API quest has none: the lookup throws and the story's own quests stop moving. The source given here names an
    /// entry that the game's quest table does not hold, so it answers without matching any quest. The lookup is inlined
    /// into its callers, so a patch cannot reach it. Game 0.4.7 has no such source, so this does nothing there.
    /// </summary>
    internal static class QuestTitleSources
    {
        private static float _next;

        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            try
            {
                Give(RepairQuest.Title);
                Give(BuildOutQuest.Title);
            }
            catch (Exception e) { Core.Swallowed("quest title source", e); }
        }

        private static void Give(string title)
        {
            VanillaQuest quest = QuestSteps.FindGameQuest(title);
            object holder = quest == null ? null : TitleHolder(quest);
            var source = holder?.GetType().GetProperty("_stringSource");
            if (source == null || source.GetValue(holder) != null) return;
            object table = StoryTable();
            if (table == null) return;
            object made = Activator.CreateInstance(source.PropertyType);
            var set = source.PropertyType.GetMethods().First(m => m.Name == "SetReference" && m.GetParameters().Length == 2);
            var key = set.GetParameters()[1].ParameterType.GetMethod("op_Implicit", new[] { typeof(string) });
            set.Invoke(made, new[] { table, key.Invoke(null, new object[] { "rv_repair_van " + title }) });
            source.SetValue(holder, made);
            Core.Log.Msg("[Quest] '" + title + "' got a title source.");
        }

        private static object TitleHolder(VanillaQuest quest) => typeof(VanillaQuest).GetProperty("_localizedTitle")?.GetValue(quest);

        // The table the titles of the story's quests come from.
        private static object StoryTable()
        {
            var quests = VanillaQuest.Quests;
            for (int i = 0; i < quests.Count; i++)
            {
                VanillaQuest quest = quests[i];
                if (quest == null || string.IsNullOrEmpty(quest.StaticGUID)) continue;
                object holder = TitleHolder(quest);
                object source = holder?.GetType().GetProperty("_stringSource")?.GetValue(holder);
                object table = source?.GetType().GetProperty("TableReference")?.GetValue(source);
                if (table != null) return table;
            }
            return null;
        }
    }
}
