using System;
using System.Linq;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    internal static class ShieldTransferGcm
    {
        private delegate bool GearTest(Agent agent, out EquipmentIndex spear, out EquipmentIndex shield);
        private static GearTest gear;

        internal static bool IsAvailable => gear != null;

        internal static bool Bind()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .SingleOrDefault(candidate => candidate.GetName().Name == "GroundedCombatMechanics.ShieldThrust");
            if (assembly == null) return false; // GCM is optional for the other formation features.
            var host = assembly.GetType("ShieldThrustProbe.ShieldWallThrustAI", true);
            var signature = new[] { typeof(Agent), typeof(EquipmentIndex).MakeByRefType(), typeof(EquipmentIndex).MakeByRefType() };
            var method = host.GetMethod("Gear", BindingFlags.NonPublic | BindingFlags.Static, null, signature, null);
            if (method == null) throw new MissingMethodException(host.FullName, "Gear(Agent, out EquipmentIndex, out EquipmentIndex)");
            gear = (GearTest)method.CreateDelegate(typeof(GearTest));
            return true;
        }

        internal static bool Matches(Agent agent) => gear(agent, out _, out _);
    }
}
