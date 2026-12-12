using System.Collections.Generic;
using System.Linq;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    internal static class ShieldTransferSelection
    {
        internal static Agent[] First(List<Agent> eligible, int count) => eligible.Take(count).ToArray();

        internal static bool StillEligible(Agent[] selected, IEnumerable<Agent> eligible) =>
            new HashSet<Agent>(eligible).IsSupersetOf(selected);

        internal static List<Agent> Exclude(IEnumerable<Agent> source, Agent[] selected)
        {
            var allowed = new HashSet<Agent>(selected);
            return source.Where(agent => !allowed.Contains(agent)).ToList();
        }
    }
}
