using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using AnimusForge;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace AFSceneListen
{
    // Capture the same persona, runtime and memory data used by scene dialogue,
    // without attaching the spoken-reply task or its gameplay instructions.
    internal static class ThoughtSceneContext
    {
        private delegate string PersonaBlock(NpcDataPacket npc, Hero hero, IEnumerable<NpcDataPacket> audience,
            bool inventory, bool pricing, bool partyTransfer, MentionedWorldEntities mentions);

        private static readonly Type Shout = typeof(ShoutBehavior);
        private static readonly PersonaBlock StablePersona = BindDelegate<PersonaBlock>("BuildSceneStablePromptIntroForSingle");
        private static readonly PersonaBlock RuntimeContext = BindDelegate<PersonaBlock>("BuildSceneUserRuntimeContextForSingle");
        private static readonly Func<ShoutBehavior, int, int, List<string>> SceneHistory =
            BindDelegate<Func<ShoutBehavior, int, int, List<string>>>("CaptureAuxiliarySceneDialogueHistoryLines");
        private static readonly MethodInfo AwaitMemory =
            AccessTools.DeclaredMethod(Shout, "AwaitPrecomputedPersistedHistoryContextAsync");
        private static readonly FieldInfo MemoryContext =
            AccessTools.DeclaredField(AwaitMemory.ReturnType.GetGenericArguments()[0], "Context");
        private static readonly FieldInfo RecentMessages =
            AccessTools.DeclaredField(AwaitMemory.ReturnType.GetGenericArguments()[0], "UncompressedMessages");

        // Bind the version-specific methods and snapshot fields during Harmony installation.
        static ThoughtSceneContext() { }

        internal static void Bind() { }

        internal static string ReadPersona(NpcDataPacket npc, Hero hero, List<NpcDataPacket> audience) =>
            StablePersona(npc, hero, audience, false, false, false, null) + "\n\n" +
            RuntimeContext(npc, hero, audience, false, false, false, null);

        internal static List<string> ReadHeard(object owner, int agentIndex) =>
            SceneHistory((ShoutBehavior)owner, agentIndex, 12);

        internal static async Task<string> ReadMemoryAsync(object owner, int agentIndex, Hero hero, string playerText)
        {
            var heroes = hero == null ? null : new Dictionary<int, Hero> { [agentIndex] = hero };
            // Null precompute arguments select AF's normal direct snapshot path, with no shared round cache.
            var task = (Task)AwaitMemory.Invoke(owner, new object[] { agentIndex, playerText, heroes, null, null, "private_thought" });
            await task.ConfigureAwait(false);
            var snapshot = task.GetType().GetProperty("Result").GetValue(task);
            if (snapshot == null)
                return "";

            var context = (string)MemoryContext.GetValue(snapshot);
            var recent = (List<ConversationMessage>)RecentMessages.GetValue(snapshot);
            if (recent == null || recent.Count == 0)
                return context ?? "";

            var lines = new List<string>(recent.Count + 2) { context, "[Recent remembered conversations]" };
            foreach (var message in recent)
            {
                var name = string.IsNullOrWhiteSpace(message.SpeakerName) ? message.Role : message.SpeakerName;
                lines.Add(name + ": " + message.Content);
            }
            return string.Join("\n", lines).Trim();
        }

        private static T BindDelegate<T>(string name) where T : Delegate =>
            (T)Delegate.CreateDelegate(typeof(T), AccessTools.DeclaredMethod(Shout, name));
    }
}
