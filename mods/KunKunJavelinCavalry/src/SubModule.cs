using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KunKunEditor.Data;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace KunKunJavelinCavalry
{
    public sealed class SubModule : MBSubModuleBase
    {
        [CommandLineFunctionality.CommandLineArgumentFunction("preview", "javelin_cavalry")]
        public static string Preview(List<string> args)
        {
            if (Campaign.Current == null || Mission.Current != null)
                return "请在战役大地图运行此命令。";

            var targets = Candidates().ToArray();
            return Format(targets, "待改");
        }

        [CommandLineFunctionality.CommandLineArgumentFunction("apply", "javelin_cavalry")]
        public static string Apply(List<string> args)
        {
            if (Campaign.Current == null || Mission.Current != null)
                return "请在战役大地图运行此命令。";

            var applyClass = (Action<CharacterObject, FormationClass>)typeof(KunKunTroopEditData)
                .GetMethod("ApplyFormationClass", BindingFlags.Static | BindingFlags.NonPublic,
                    null, new[] { typeof(CharacterObject), typeof(FormationClass) }, null)
                .CreateDelegate(typeof(Action<CharacterObject, FormationClass>));
            var targets = Candidates().ToArray();
            var snapshot = KunKunTroopEditStore.GetSnapshot();
            var existing = snapshot.CreatedUnits.Concat(snapshot.OverridedUnits)
                .ToDictionary(edit => edit.TroopId, StringComparer.OrdinalIgnoreCase);
            foreach (var troop in targets)
            {
                var edit = existing.TryGetValue(troop.StringId, out var saved)
                    ? saved : KunKunTroopEditData.FromTroop(troop);
                edit.DefaultFormationClass = nameof(FormationClass.HorseArcher);
                KunKunTroopEditStore.SaveEdit(edit, troop);
                applyClass(troop, FormationClass.HorseArcher);
            }
            return Format(targets, "已改") + "\n另存战役后，改动即随新存档保留。";
        }

        private static IEnumerable<CharacterObject> Candidates()
        {
            return CharacterObject.All.Where(troop =>
                !troop.IsHero && !troop.IsTemplate
                && (troop.Occupation == Occupation.Soldier || troop.Occupation == Occupation.Mercenary
                    || troop.Occupation == Occupation.Bandit)
                && (troop.GetFormationClass() == FormationClass.Cavalry
                    || troop.GetFormationClass() == FormationClass.LightCavalry
                    || troop.GetFormationClass() == FormationClass.HeavyCavalry)
                && troop.BattleEquipments.Any(HasMountedJavelin)
            ).OrderBy(troop => troop.StringId, StringComparer.Ordinal);
        }

        private static bool HasMountedJavelin(Equipment equipment)
        {
            if (equipment[EquipmentIndex.Horse].Item?.HasHorseComponent != true)
                return false;

            for (var slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
            {
                var item = equipment[slot].Item;
                if (item != null && item.HasWeaponComponent
                    && item.Weapons.Any(weapon => weapon.WeaponClass == WeaponClass.Javelin))
                    return true;
            }
            return false;
        }

        private static string Format(CharacterObject[] troops, string action)
        {
            return $"{action} {troops.Length} 种兵。\n" + string.Join("\n",
                troops.Select(troop => $"{troop.Name}  T{troop.Tier}  ({troop.StringId})"));
        }
    }
}
