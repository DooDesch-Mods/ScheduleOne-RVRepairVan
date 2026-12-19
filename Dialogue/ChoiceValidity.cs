using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppScheduleOne.Dialogue;

namespace RVRepairVan.Dialogue
{
    /// <summary>
    /// Greys a dialogue choice out with a reason, the way the game shows Marco's "Pimp my ride" while no vehicle is in
    /// the shop. The choice stays on the list, so the player sees it exists and why it cannot be picked right now.
    ///
    /// The game's own hook is <c>DialogueChoice.isValidCheck</c>, but its delegate takes <c>out string</c>, which
    /// Il2CppInterop cannot build from a managed delegate ("System.String&amp; may not be used as a type argument").
    /// So the reason is answered in <see cref="CheckChoicePatch"/>, where the game asks the controller about a shown
    /// choice. S1API has no API for this yet (upstream issue drafted, not filed); this patch stands in until it does.
    /// </summary>
    internal static class ChoiceValidity
    {
        private sealed class Entry
        {
            public Func<string> Blocked;
            public string Tag;
        }

        private static readonly Dictionary<IntPtr, Entry> Choices = new Dictionary<IntPtr, Entry>();

        /// <summary><paramref name="blocked"/> returns the reason the choice cannot be picked, or null when it can.</summary>
        internal static void Set(DialogueController.DialogueChoice choice, Func<string> blocked, string tag)
        {
            if (choice == null || blocked == null) { Core.Log.Warning("[Marco] grey-out for '" + tag + "' not registered: no choice."); return; }
            Choices[choice.Pointer] = new Entry { Blocked = blocked, Tag = tag };
        }

        /// <summary>A new scene builds new choices; the old pointers mean nothing there.</summary>
        internal static void Reset() => Choices.Clear();

        /// <summary>The reason for a shown choice, or null when it is not ours or can be picked.</summary>
        internal static string ReasonFor(DialogueController.DialogueChoice choice)
        {
            if (choice == null || !Choices.TryGetValue(choice.Pointer, out Entry e)) return null;
            try { return e.Blocked(); }
            catch (Exception ex) { Core.Swallowed("ChoiceValidity." + e.Tag, ex); return null; }
        }

        internal static bool Any => Choices.Count > 0;
    }

    /// <summary>
    /// The dialogue canvas asks the handler, the handler asks the controller, and the controller asks the shown choice
    /// behind a "GENERIC_CHOICE_n" label. After the game's own answer, a choice of ours with a reason turns invalid.
    /// </summary>
    [HarmonyPatch(typeof(DialogueController), nameof(DialogueController.CheckChoice))]
    internal static class CheckChoicePatch
    {
        private const string Generic = "GENERIC_CHOICE_";

        private static void Postfix(DialogueController __instance, string choiceLabel, ref string invalidReason, ref bool __result)
        {
            try
            {
                if (!__result || !ChoiceValidity.Any || choiceLabel == null || !choiceLabel.StartsWith(Generic)) return;
                if (!int.TryParse(choiceLabel.Substring(Generic.Length), out int n)) return;
                var shown = __instance._shownChoices;
                if (shown == null || n < 0 || n >= shown.Count) return;
                string why = ChoiceValidity.ReasonFor(shown[n]);
                if (string.IsNullOrEmpty(why)) return;
                invalidReason = why;
                __result = false;
            }
            catch (Exception e) { Core.Swallowed("CheckChoicePatch", e); }
        }
    }
}
