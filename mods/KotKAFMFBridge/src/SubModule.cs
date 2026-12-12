using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace KotKAFMFBridge
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string HarmonyId = "KotKAFMFBridge";
        private static readonly ConditionalWeakTable<object, object> Forwarded = new ConditionalWeakTable<object, object>();
        private static FieldInfo lady, source, town;
        private static Action<Hero, string> append;
        private static MethodInfo record;
        private static MethodInfo target;
        private static readonly Dictionary<string, object> Kinds = new Dictionary<string, object>();
        private Harmony harmony;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (harmony != null) return;
            Assembly kotk = FindAssembly("KotKFlavor");
            Assembly af = FindAssembly("AnimusForge");
            Assembly mf = FindAssembly("MarriageFertility");
            Type arena = kotk.GetType("KotKFlavor.KotKArenaBehavior", true);
            Type pending = arena.GetNestedType("PendingRite", BindingFlags.NonPublic) ?? throw new MissingMemberException(arena.FullName, "PendingRite");
            MethodInfo resolve = RequireMethod(arena, "Resolve", BindingFlags.Instance | BindingFlags.NonPublic, typeof(bool), pending, typeof(string));
            target = resolve;
            lady = RequireField(pending, "Lady", typeof(Hero));
            source = RequireField(pending, "SceneSource", typeof(string));
            town = RequireField(pending, "Town", typeof(string));
            MethodInfo appendMethod = RequireMethod(af.GetType("AnimusForge.MyBehavior", true), "AppendExternalNpcFact", BindingFlags.Static | BindingFlags.Public, typeof(void), typeof(Hero), typeof(string));
            append = (Action<Hero, string>)appendMethod.CreateDelegate(typeof(Action<Hero, string>));
            Type kind = mf.GetType("MarriageFertility.DataType.IntimateActKind", true);
            record = RequireMethod(mf.GetType("MarriageFertility.Behaviors.HeroIntimacyBehavior", true), "TryRecordExternalEncounter", BindingFlags.Static | BindingFlags.Public, typeof(bool), typeof(Hero), typeof(Hero), kind, typeof(bool), typeof(string), typeof(string));
            foreach (string name in new[] { "Vaginal", "Anal", "Oral" }) Kinds.Add(name, Enum.Parse(kind, name));
            var instance = new Harmony(HarmonyId);
            instance.Patch(resolve, postfix: new HarmonyMethod(typeof(SubModule), nameof(AfterResolve)));
            harmony = instance;
        }

        protected override void OnSubModuleUnloaded()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            Kinds.Clear();
            base.OnSubModuleUnloaded();
        }

        private static void AfterResolve(object __0, string __1, bool __result)
        {
            if (!__result || __0 == null || Campaign.Current == null) return;
            try
            {
                var existing = Harmony.GetPatchInfo(target)?.Postfixes.FirstOrDefault(p => p.PatchMethod.DeclaringType?.FullName == "CrossModBridgeHub.Features.KotKIntimacyBridge.KotKIntimacyBridgeFeature");
                if (existing != null)
                {
                    Type settings = existing.PatchMethod.DeclaringType.Assembly.GetType("CrossModBridgeHub.Settings.CrossModBridgeHubSettings", true);
                    object current = settings.GetProperty("Current", BindingFlags.Public | BindingFlags.Static).GetValue(null);
                    if ((bool)settings.GetProperty("EnableKotKIntimacyBridge").GetValue(current)) return;
                }
                Hero player = Hero.MainHero;
                Hero npc = (Hero)lady.GetValue(__0);
                if (npc == player || !IsAdult(player) || !IsAdult(npc) || string.IsNullOrEmpty(npc.StringId)) return;
                string scene;
                switch ((string)source.GetValue(__0))
                {
                    case "arena": scene = "竞技大赛赛后"; break;
                    case "quest": scene = "完成交托的任务后"; break;
                    default: return;
                }
                string kind;
                switch (__1)
                {
                    case "vaginal": kind = "Vaginal"; break;
                    case "anal": kind = "Anal"; break;
                    case "oral":
                    case "worship": kind = "Oral"; break;
                    default: return;
                }
                lock (Forwarded)
                {
                    if (Forwarded.TryGetValue(__0, out _)) return;
                    Forwarded.Add(__0, __0);
                }
                string location = (string)town.GetValue(__0);
                string place = string.IsNullOrWhiteSpace(location) ? "" : "在" + location.Trim();
                string fact = $"已经{place}和{player.Name}完成过一次亲密互动。当时的场合是{scene}。";
                string eventId = Guid.NewGuid().ToString("N");
                try { append(npc, fact); }
                catch (Exception ex) { InformationManager.DisplayMessage(new InformationMessage("女兵桥接：AF 记忆写入失败。")); Debug.Print(ex.ToString()); }
                try
                {
                    if (!(bool)record.Invoke(null, new[] { (object)player, npc, Kinds[kind], false, "KotK", eventId }))
                        InformationManager.DisplayMessage(new InformationMessage("女兵桥接：婚育档案未接受该互动。"));
                }
                catch (Exception ex) { InformationManager.DisplayMessage(new InformationMessage("女兵桥接：婚育档案写入失败。")); Debug.Print(ex.ToString()); }
            }
            catch (Exception ex) { InformationManager.DisplayMessage(new InformationMessage("女兵桥接：处理互动失败。")); Debug.Print(ex.ToString()); }
        }

        private static bool IsAdult(Hero hero) => hero != null && hero.IsAlive && !hero.IsChild && hero.Age >= Math.Max(18f, Campaign.Current.Models.AgeModel.HeroComesOfAge);

        private static Assembly FindAssembly(string name)
        {
            Assembly[] matches = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == name).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException($"Expected exactly one loaded {name} assembly, found {matches.Length}.");
            return matches[0];
        }

        private static MethodInfo RequireMethod(Type type, string name, BindingFlags flags, Type result, params Type[] args)
        {
            MethodInfo method = type.GetMethod(name, flags | BindingFlags.DeclaredOnly, null, args, null);
            return method != null && method.ReturnType == result ? method : throw new MissingMethodException(type.FullName, name);
        }

        private static FieldInfo RequireField(Type type, string name, Type fieldType)
        {
            FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            return field != null && field.FieldType == fieldType ? field : throw new MissingFieldException(type.FullName, name);
        }
    }
}
