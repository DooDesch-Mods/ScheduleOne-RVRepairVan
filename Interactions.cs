using Il2CppScheduleOne.Interaction;
using UnityEngine;

namespace RVRepairVan;

internal static class Interactions
{
    // On game 0.4.8 InteractableObject.Awake throws for a component added at runtime, because its default message is
    // empty, and Unity leaves it disabled: no prompt. Every caller sets a message right away, which also keeps Awake
    // from throwing where it has not run yet.
    internal static InteractableObject AddInteraction(this GameObject target)
    {
        var interaction = target.AddComponent<InteractableObject>();
        if (!interaction.enabled)
        {
            interaction.enabled = true;
            Core.Log.Msg("Interaction on '" + target.name + "' switched back on after its Awake failed.");
        }
        return interaction;
    }
}
