using DooDesch.Compat;

namespace RVRepairVan.Compat
{
    /// <summary>
    /// Floating text bubble over an NPC for a few seconds. 0.4.7 has the networked NPC.SendWorldSpaceDialogue, so every
    /// player sees the line. 0.4.8 removed it and has no networked replacement: DialogueHandler.ShowRawWorldspaceText
    /// shows plain text on this client only.
    /// </summary>
    internal static class WorldSpaceLine
    {
        internal static bool Show(NPC npc, string line, float seconds = 5f)
        {
            if (npc == null) return false;
            if (!GameCompat.Is048)
            {
                GameCompat.Call(npc, new[] { "SendWorldSpaceDialogue" }, line, seconds);
                return true;
            }
            DialogueHandler handler = npc.DialogueHandler;
            if (handler == null)
            {
                Core.Log.Warning("[Say] " + npc.FirstName + " has no dialogue handler: " + line);
                return false;
            }
            GameCompat.Call(handler, new[] { "ShowRawWorldspaceText" }, line, seconds);
            return true;
        }
    }
}
