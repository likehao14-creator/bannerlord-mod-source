using System.Collections.Generic;
using System.Linq;

namespace BattleFormationTools
{
    internal static class FormationBoardDraft
    {
        internal const int Pool = 8;

        internal static int[] Project(FormationPreset rule, int count)
        {
            var result = new int[Pool + 1];
            if (rule != null)
            {
                foreach (var quota in rule.Quotas)
                {
                    int take = System.Math.Min(count, quota.Value);
                    result[quota.Key] += take;
                    count -= take;
                }
            }

            result[rule?.RemainderSlot ?? Pool] += count;
            return result;
        }

        internal static FormationPreset Move(FormationPreset rule, int[] current, int source, int target, int count)
        {
            var amounts = (int[])current.Clone();
            amounts[source] -= count;
            amounts[target] += count;

            // A returned soldier must stay unassigned, even if the old rule had overflow.
            int? remainder = target == Pool ? null : rule?.RemainderSlot;
            var previous = rule?.Quotas;
            var order = previous == null ? Enumerable.Range(0, Pool) :
                previous.Select(quota => quota.Key).Concat(Enumerable.Range(0, Pool)).Distinct();
            var unfilled = new int[Pool];
            if (previous != null && amounts[Pool] == 0)
                foreach (var quota in previous)
                    unfilled[quota.Key] = System.Math.Max(0, quota.Value -
                        (quota.Key == target ? amounts[quota.Key] : current[quota.Key]));

            if (remainder is int rest)
            {
                int priority = previous.FirstOrDefault(quota => quota.Key == rest).Value;
                // With unmet quotas, place the current overflow seats explicitly first.
                if (!unfilled.Any(missing => missing > 0))
                    amounts[rest] = System.Math.Min(priority, amounts[rest]);
            }

            // A short roster can reach only one partially filled quota. Preserve the
            // first applicable one after the other occupied teams, then the empty teams.
            int partial = -1;
            foreach (int slot in order)
                if (amounts[slot] > 0 && unfilled[slot] > 0)
                {
                    partial = slot;
                    break;
                }

            var quotas = new List<KeyValuePair<int, int>>();
            foreach (int slot in order)
            {
                if (slot != partial && amounts[slot] > 0) quotas.Add(new KeyValuePair<int, int>(slot, amounts[slot]));
            }
            if (partial >= 0) quotas.Add(new KeyValuePair<int, int>(partial, amounts[partial] + unfilled[partial]));
            foreach (int slot in order)
                if (amounts[slot] == 0 && unfilled[slot] > 0)
                    quotas.Add(new KeyValuePair<int, int>(slot, unfilled[slot]));
            return quotas.Count != 0 || remainder.HasValue ? new FormationPreset(quotas, remainder) : null;
        }
    }
}
