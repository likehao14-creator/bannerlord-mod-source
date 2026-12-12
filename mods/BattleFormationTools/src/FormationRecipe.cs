using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    internal enum FormationEquipmentRole { Other, ShieldInfantry, ShieldlessPike }

    internal sealed class FormationRecipe
    {
        internal FormationRecipe(int shields, int pikes)
        {
            if ((uint)shields > 9999 || (uint)pikes > 9999 || (shields == 0 && pikes == 0))
                throw new ArgumentException("编组补员目标须为 0–9999，且至少指定一类兵员。");
            Shields = shields;
            Pikes = pikes;
        }

        internal int Shields { get; }
        internal int Pikes { get; }

        internal static int TroopClass(bool mounted, bool ranged) => (mounted ? 2 : 0) + (ranged ? 1 : 0);

        internal static FormationEquipmentRole CampaignRole(bool mounted, bool ranged, IEnumerable<Equipment> loadouts)
        {
            if (mounted || ranged) return FormationEquipmentRole.Other;
            var roles = loadouts.Select(loadout => ReadGear(slot => loadout[slot].Item)).Distinct().ToArray();
            // Use only guaranteed gear in the campaign preview. A mixed loadout is resolved per soldier in the field.
            return roles.Length == 1 ? roles[0] : FormationEquipmentRole.Other;
        }

        internal static FormationEquipmentRole FieldRole(Agent agent) =>
            agent.HasMount || agent.IsRangedCached ? FormationEquipmentRole.Other :
                ReadGear(slot => agent.Equipment[slot].Item);

        private static FormationEquipmentRole ReadGear(Func<EquipmentIndex, ItemObject> itemAt)
        {
            bool pike = false;
            for (var slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
            {
                var item = itemAt(slot);
                if (item == null) continue;
                foreach (var weapon in item.Weapons)
                {
                    if (weapon.WeaponClass is WeaponClass.SmallShield or WeaponClass.LargeShield)
                        return FormationEquipmentRole.ShieldInfantry;
                    if (weapon.IsPolearm && weapon.IsMeleeWeapon && weapon.IsTwoHanded &&
                        weapon.ThrustDamage > 0 && weapon.SwingDamage == 0 && weapon.GetRealWeaponLength() >= 1.2f &&
                        weapon.WeaponDescriptionId != "OneHandedPolearm_JavelinAlternative")
                        pike = true;
                }
            }
            return pike ? FormationEquipmentRole.ShieldlessPike : FormationEquipmentRole.Other;
        }

        internal string Summary(int shields, int pikes)
        {
            var lines = new List<string>(2);
            if (Shields > 0) lines.Add($"盾 {shields}/{Shields}" + (shields < Shields ? $"（缺 {Shields - shields}）" : ""));
            if (Pikes > 0) lines.Add($"枪 {pikes}/{Pikes}" + (pikes < Pikes ? $"（缺 {Pikes - pikes}）" : ""));
            return string.Join("  ·  ", lines);
        }

        // Slot -1 is available for a recipe; a fixed quota or a remainder route has priority.
        internal static void Fill<T>(IEnumerable<(T Unit, int Slot, FormationEquipmentRole Role, int Count)> roster,
            IReadOnlyDictionary<int, FormationRecipe> recipes, Action<T, int, int> assign)
        {
            var counts = new int[8, 3];
            var available = new List<(T Unit, FormationEquipmentRole Role, int Count)>();
            foreach (var (unit, slot, role, count) in roster)
            {
                if (role == FormationEquipmentRole.Other || count == 0) continue;
                if (slot >= 0) counts[slot, (int)role] += count;
                else available.Add((unit, role, count));
            }

            foreach (var entry in recipes.OrderBy(pair => pair.Key))
            {
                int slot = entry.Key;
                int shields = Math.Max(0, entry.Value.Shields - counts[slot, (int)FormationEquipmentRole.ShieldInfantry]);
                int pikes = Math.Max(0, entry.Value.Pikes - counts[slot, (int)FormationEquipmentRole.ShieldlessPike]);
                for (int i = 0; i < available.Count && (shields > 0 || pikes > 0); i++)
                {
                    var (unit, role, count) = available[i];
                    bool shield = role == FormationEquipmentRole.ShieldInfantry;
                    int take = Math.Min(count, shield ? shields : pikes);
                    if (take == 0) continue;
                    assign(unit, slot, take);
                    available[i] = (unit, role, count - take);
                    if (shield) shields -= take;
                    else pikes -= take;
                }
            }
        }
    }
}
