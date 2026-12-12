using System.Runtime.CompilerServices;
using RTSCamera.CommandSystem.AgentComponents;
using RTSCamera.CommandSystem.Logic;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    // Invoked only when the optional RTS assembly is loaded.
    internal static class FormationRts
    {
        private static bool loaded;

        internal static void Detect() =>
            loaded = System.Linq.Enumerable.Any(System.AppDomain.CurrentDomain.GetAssemblies(),
                a => a.GetName().Name == "RTSCamera.CommandSystem");

        internal static bool IsActive(Mission mission) => loaded && HasCommandBehavior(mission);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasCommandBehavior(Mission mission) => mission.GetMissionBehavior<CommandSystemLogic>() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PrepareEmptyTarget(Formation target)
        {
            // RTS clears queued orders and volley on its own OnUnitRemoved path.
            CommandQueueLogic.FormationDefensiveHoldMode.Remove(target);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ApplyTargetModes(Formation target, Agent[] moved)
        {
            var volley = CommandQueueLogic.GetFormationVolleyMode(target);
            var defensive = CommandQueueLogic.GetFormationDefensiveHoldMode(target);
            foreach (var agent in moved)
            {
                // RTS installs the component only on agents covered by the current command system.
                var component = agent.GetComponent<CommandSystemAgentComponent>();
                if (component == null) continue;
                component.SetVolleyMode(volley);
                component.SetDefensiveHoldMode(defensive);
            }
        }
    }
}
