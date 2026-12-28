using System;
using System.Linq;
using Il2CppScheduleOne.Messaging;
using Il2CppScheduleOne.NPCs;

namespace RVRepairVan.Base
{
    /// <summary>
    /// Sends Marco's text through the game itself, for when S1API's call does not fit the running game: the message's
    /// constructor and SendMessage changed their parameters after 0.4.7, so both are picked at run time.
    /// </summary>
    internal static class MarcoPhone
    {
        internal static bool Send(string npcId, string text)
        {
            var registry = NPCManager.NPCRegistry;
            if (registry == null) return false;
            NPC npc = null;
            for (int i = 0; i < registry.Count && npc == null; i++)
                if (registry[i] != null && string.Equals(registry[i].ID, npcId, StringComparison.OrdinalIgnoreCase))
                    npc = registry[i];
            MSGConversation conversation = npc?.MSGConversation;
            if (conversation == null) return false;

            var make = typeof(Message).GetConstructors().FirstOrDefault(c =>
            {
                var p = c.GetParameters();
                return p.Length >= 2 && p[0].ParameterType == typeof(string) && p[1].ParameterType == typeof(Message.ESenderType)
                    && p.Skip(2).All(x => x.HasDefaultValue);
            });
            var send = typeof(MSGConversation).GetMethods().FirstOrDefault(m =>
            {
                var p = m.GetParameters();
                return m.Name == "SendMessage" && p.Length >= 1 && p[0].ParameterType == typeof(Message)
                    && p.Skip(1).All(x => x.HasDefaultValue);
            });
            if (make == null || send == null) return false;

            object message = make.Invoke(Args(make.GetParameters(), text, Message.ESenderType.Other));
            send.Invoke(conversation, Args(send.GetParameters(), message));
            return true;
        }

        private static object[] Args(System.Reflection.ParameterInfo[] parameters, params object[] first) =>
            parameters.Select((p, i) => i < first.Length ? first[i] : p.DefaultValue).ToArray();
    }
}
