using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace BattleFormationTools
{
    internal static class EquipmentLabels
    {
        private enum Tag
        {
            Shield, Spear, Polearm, TwoHandedAxe, TwoHandedSword, TwoHandedMace,
            Bow, Crossbow, Javelin, ThrowingAxe, ThrowingKnife, Sling, Firearm,
            Sword, Axe, Mace, Dagger
        }

        private static readonly string[] Names =
        {
            "盾", "长矛", "长杆", "双手斧", "双手剑", "双手钝器",
            "弓", "弩", "标枪", "投斧", "飞刀", "投石索", "火器",
            "单手剑", "单手斧", "单手钝器", "匕首"
        };

        internal static string ForPresets(IEnumerable<Equipment> loadouts) =>
            Summarize(loadouts, (e, slot) => e[slot].Item, (_, _) => "（部分配装）");

        internal static string ForField(IEnumerable<MissionEquipment> loadouts) =>
            Summarize(loadouts, (e, slot) => e[slot].Item, (count, total) => $" {count}/{total}");

        private static string Summarize<T>(IEnumerable<T> loadouts, Func<T, EquipmentIndex, ItemObject> itemAt,
            Func<int, int, string> partialText)
        {
            var tally = new int[Names.Length];
            int total = 0;
            foreach (var loadout in loadouts)
            {
                total++;
                int carried = 0;
                for (var slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
                {
                    var weapons = itemAt(loadout, slot)?.Weapons;
                    if (weapons == null) continue;
                    foreach (var weapon in weapons)
                        if (weapon.WeaponDescriptionId == "OneHandedPolearm_JavelinAlternative") carried |= 1 << (int)Tag.Javelin;
                        else if (Classify(weapon) is Tag tag) carried |= 1 << (int)tag;
                }
                for (int i = 0; i < tally.Length; i++)
                    if ((carried & (1 << i)) != 0) tally[i]++;
            }

            var labels = new List<string>();
            for (int i = 0; i < tally.Length; i++)
                if (tally[i] > 0)
                    labels.Add(Names[i] + (tally[i] == total ? "" : partialText(tally[i], total)));
            return string.Join("、", labels);
        }

        private static Tag? Classify(WeaponComponentData weapon) => weapon.WeaponClass switch
        {
            WeaponClass.SmallShield or WeaponClass.LargeShield => Tag.Shield,
            WeaponClass.OneHandedPolearm or WeaponClass.TwoHandedPolearm or WeaponClass.LowGripPolearm =>
                weapon.ThrustDamage > 0 && weapon.SwingDamage == 0 ? Tag.Spear : Tag.Polearm,
            WeaponClass.TwoHandedAxe => Tag.TwoHandedAxe,
            WeaponClass.TwoHandedSword => Tag.TwoHandedSword,
            WeaponClass.TwoHandedMace => Tag.TwoHandedMace,
            WeaponClass.Bow => Tag.Bow,
            WeaponClass.Crossbow => Tag.Crossbow,
            WeaponClass.Javelin => Tag.Javelin,
            WeaponClass.ThrowingAxe => Tag.ThrowingAxe,
            WeaponClass.ThrowingKnife => Tag.ThrowingKnife,
            WeaponClass.Sling => Tag.Sling,
            WeaponClass.Pistol or WeaponClass.Musket => Tag.Firearm,
            WeaponClass.OneHandedSword => Tag.Sword,
            WeaponClass.OneHandedAxe => Tag.Axe,
            WeaponClass.Mace or WeaponClass.Pick => Tag.Mace,
            WeaponClass.Dagger => Tag.Dagger,
            _ => null
        };
    }
}
