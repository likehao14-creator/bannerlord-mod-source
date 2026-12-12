using System.Collections.Generic;
using AnimusForge;

namespace AFSceneListen
{
    internal static class ListenPolicy
    {
        // AF keeps this enum on the scene session member, outside the save.
        internal const ScenePresentationParticipantState Listening = (ScenePresentationParticipantState)3;
        internal const ScenePresentationParticipantState ThoughtListener = (ScenePresentationParticipantState)4;

        internal static bool IsListening(ScenePresentationParticipantState state) =>
            state == Listening || state == ThoughtListener;

        internal static ScenePresentationParticipantState Cycle(
            ScenePresentationParticipantState current, bool isAddressee, ScenePresentationParticipantState original)
        {
            if (!isAddressee && current == ScenePresentationParticipantState.Participating)
                return Listening;
            if (current == Listening)
                return isAddressee ? ScenePresentationParticipantState.Locked : ThoughtListener;
            if (current == ThoughtListener)
                return isAddressee ? ScenePresentationParticipantState.Locked : ScenePresentationParticipantState.Excluded;
            return original;
        }

        internal static void FilterAddresseeCandidates(
            IReadOnlyList<ScenePresentationParticipantState> states, IList<bool> candidates)
        {
            for (var i = 0; i < states.Count; i++)
                if (IsListening(states[i]))
                    candidates[i] = false;
        }

        internal static void FilterSpeakers(List<NpcDataPacket> candidates, List<ScenePresentationParticipantInfo> audience)
        {
            HashSet<int> listeners = null;
            foreach (var member in audience)
            {
                if (IsListening(member.State))
                    (listeners ?? (listeners = new HashSet<int>())).Add(member.AgentIndex);
            }
            if (listeners != null)
                candidates.RemoveAll(npc => listeners.Contains(npc.AgentIndex));
        }
    }
}
