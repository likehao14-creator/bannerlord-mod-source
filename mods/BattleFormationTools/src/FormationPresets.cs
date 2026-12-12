using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using TaleWorlds.CampaignSystem;

namespace BattleFormationTools
{
    internal sealed class FormationPreset
    {
        internal FormationPreset(IEnumerable<KeyValuePair<int, int>> quotas, int? remainderSlot)
        {
            var ordered = quotas.ToArray();
            if (ordered.Any(quota => (uint)quota.Key >= 8 || quota.Value < 1))
                throw new ArgumentException("编组配额需要有效的队号和正人数。", nameof(quotas));
            if (ordered.Select(quota => quota.Key).Distinct().Count() != ordered.Length)
                throw new ArgumentException("同一队只能有一项固定配额。", nameof(quotas));
            if (remainderSlot.HasValue && (uint)remainderSlot.Value >= 8)
                throw new ArgumentOutOfRangeException(nameof(remainderSlot));
            if (ordered.Length == 0 && !remainderSlot.HasValue)
                throw new ArgumentException("编组预设需要配额或余兵队。", nameof(quotas));
            Quotas = Array.AsReadOnly(ordered);
            RemainderSlot = remainderSlot;
        }

        internal IReadOnlyList<KeyValuePair<int, int>> Quotas { get; }
        internal int? RemainderSlot { get; }

        internal int TargetForOrdinal(int ordinal)
        {
            foreach (var quota in Quotas)
            {
                if (ordinal < quota.Value) return quota.Key;
                ordinal -= quota.Value;
            }
            return RemainderSlot ?? -1;
        }
    }

    internal static class FormationPresetStore
    {
        private sealed class Plan
        {
            internal Dictionary<string, FormationPreset> Rules { get; } =
                new Dictionary<string, FormationPreset>(StringComparer.Ordinal);
            internal Dictionary<int, string> Names { get; } = new Dictionary<int, string>();
            internal Dictionary<int, FormationRecipe> Recipes { get; } = new Dictionary<int, FormationRecipe>();
        }

        private static readonly ConditionalWeakTable<Campaign, Plan> Plans = new ConditionalWeakTable<Campaign, Plan>();
        private static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "Configs", "BattleFormationTools", "FormationPresets.xml");

        private static Plan ForCampaign => Plans.GetValue(Campaign.Current, campaign => ReadPlan(PathName, campaign.UniqueGameId));

        internal static IReadOnlyDictionary<string, FormationPreset> GetAll() => ForCampaign.Rules;
        internal static IReadOnlyDictionary<int, string> GetNames() => ForCampaign.Names;
        internal static IReadOnlyDictionary<int, FormationRecipe> GetRecipes() => ForCampaign.Recipes;

        internal static FormationPreset Get(string troopId)
        {
            ForCampaign.Rules.TryGetValue(troopId, out var rule);
            return rule;
        }

        internal static void SaveAll(IReadOnlyDictionary<string, FormationPreset> rules, IReadOnlyDictionary<int, string> names,
            IReadOnlyDictionary<int, FormationRecipe> recipes)
        {
            var campaign = Campaign.Current;
            var plan = new Plan();
            foreach (var rule in rules) plan.Rules.Add(rule.Key, rule.Value);
            foreach (var name in names) plan.Names.Add(name.Key, name.Value);
            foreach (var recipe in recipes) plan.Recipes.Add(recipe.Key, recipe.Value);
            WritePlan(PathName, campaign.UniqueGameId, plan.Rules, plan.Names, plan.Recipes);
            Plans.Remove(campaign);
            Plans.Add(campaign, plan);
        }

        private static Plan ReadPlan(string path, string campaignId)
        {
            var campaign = FindCampaign(ReadDocument(path), campaignId);
            var plan = new Plan();
            if (campaign == null) return plan;
            foreach (var entry in campaign.Elements("Troop"))
            {
                int? remainder = entry.Attribute("remainder") == null ? (int?)null : Parse(entry, "remainder") - 1;
                var quotas = entry.Attribute("target") == null
                    ? entry.Elements("Quota").Select(quota => Quota(Parse(quota, "slot"), Parse(quota, "count")))
                    : new[] { Quota(Parse(entry, "target"), Parse(entry, "count")) };
                plan.Rules.Add((string)entry.Attribute("id"), new FormationPreset(quotas, remainder));
            }
            foreach (var entry in campaign.Elements("Team"))
                plan.Names.Add(Parse(entry, "slot") - 1, (string)entry.Attribute("name"));
            foreach (var entry in campaign.Elements("Recipe"))
            {
                int slot = Parse(entry, "slot") - 1;
                if ((uint)slot >= 8) throw new InvalidDataException("编组补员队号须为 1–8。");
                plan.Recipes.Add(slot, new FormationRecipe(Parse(entry, "shields"), Parse(entry, "pikes")));
            }
            return plan;
        }

        private static void WritePlan(string path, string campaignId, IReadOnlyDictionary<string, FormationPreset> rules,
            IReadOnlyDictionary<int, string> names, IReadOnlyDictionary<int, FormationRecipe> recipes)
        {
            var document = ReadDocument(path);
            var previous = FindCampaign(document, campaignId);
            if (rules.Count == 0 && names.Count == 0 && recipes.Count == 0)
            {
                if (previous == null) return;
                previous.Remove();
            }
            else
            {
                var campaign = new XElement("Campaign", new XAttribute("id", campaignId));
                foreach (var name in names.OrderBy(pair => pair.Key))
                    campaign.Add(new XElement("Team", new XAttribute("slot", name.Key + 1), new XAttribute("name", name.Value)));
                foreach (var pair in rules.OrderBy(rule => rule.Key, StringComparer.Ordinal))
                {
                    var entry = new XElement("Troop", new XAttribute("id", pair.Key));
                    if (pair.Value.RemainderSlot is int remainder) entry.Add(new XAttribute("remainder", remainder + 1));
                    foreach (var quota in pair.Value.Quotas)
                        entry.Add(new XElement("Quota", new XAttribute("slot", quota.Key + 1), new XAttribute("count", quota.Value)));
                    campaign.Add(entry);
                }
                foreach (var entry in recipes.OrderBy(pair => pair.Key))
                    campaign.Add(new XElement("Recipe", new XAttribute("slot", entry.Key + 1),
                        new XAttribute("shields", entry.Value.Shields), new XAttribute("pikes", entry.Value.Pikes)));
                if (previous == null) document.Root.Add(campaign);
                else previous.ReplaceWith(campaign);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var pending = path + ".new";
            document.Save(pending);
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
        }

        private static KeyValuePair<int, int> Quota(int oneBasedSlot, int count) =>
            new KeyValuePair<int, int>(oneBasedSlot - 1, count);

        private static int Parse(XElement entry, string key) =>
            int.Parse((string)entry.Attribute(key), NumberStyles.None, CultureInfo.InvariantCulture);

        private static XDocument ReadDocument(string path)
        {
            if (!File.Exists(path)) return new XDocument(new XElement("FormationPresets"));
            var document = XDocument.Load(path);
            if (document.Root.Name != "FormationPresets") throw new InvalidDataException("编队预设文件的根元素无效：" + path);
            return document;
        }

        private static XElement FindCampaign(XDocument document, string campaignId)
        {
            if (string.IsNullOrWhiteSpace(campaignId)) throw new InvalidOperationException("当前战役没有可用的战役编号。");
            return document.Root.Elements("Campaign").SingleOrDefault(entry => (string)entry.Attribute("id") == campaignId);
        }
    }
}
