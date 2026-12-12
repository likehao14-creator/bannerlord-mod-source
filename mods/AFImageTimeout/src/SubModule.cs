using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AFImageTimeout
{
    public sealed class SubModule : MBSubModuleBase
    {
        private const string PatchId = "AFImageTimeout";
        private const int TimeoutSeconds = 300;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            try
            {
                var af = AppDomain.CurrentDomain.GetAssemblies()
                    .Single(assembly => assembly.GetName().Name == "AnimusForge");
                Install(af);
                InformationManager.DisplayMessage(new InformationMessage("AF 生图等待上限已设为 300 秒。"));
            }
            catch (Exception error)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "AF 生图超时补丁加载失败：" + error.GetBaseException().Message, Colors.Red));
            }
        }

        protected override void OnSubModuleUnloaded()
        {
            new Harmony(PatchId).UnpatchAll(PatchId);
            base.OnSubModuleUnloaded();
        }

        internal static void Install(Assembly af)
        {
            var settings = af.GetType("AnimusForge.Illustrator.IllustratorSettings", true);
            var options = af.GetType("AnimusForge.Illustrator.Core.IllustrationOptions", true);
            var constructor = AccessTools.Constructor(options,
                new[] { settings, typeof(string), typeof(string), typeof(string) })
                ?? throw new MissingMethodException(options.FullName, ".ctor");

            if (Harmony.GetPatchInfo(constructor)?.Owners.Contains(PatchId) == true)
                return;

            var harmony = new Harmony(PatchId);
            try
            {
                harmony.Patch(constructor, transpiler: new HarmonyMethod(
                    typeof(SubModule), nameof(OverrideTimeout)));
            }
            catch
            {
                harmony.UnpatchAll(PatchId);
                throw;
            }
        }

        private static IEnumerable<CodeInstruction> OverrideTimeout(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.ToList();
            var settings = original.GetParameters()[0].ParameterType;
            var readTimeout = AccessTools.PropertyGetter(settings, "ImageGenerationTimeoutSeconds")
                ?? throw new MissingMethodException(settings.FullName, "get_ImageGenerationTimeoutSeconds");
            var matches = code.Where(instruction => instruction.Calls(readTimeout)).ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException("AF 生图选项没有唯一的超时读取指令。");

            // Replace the getter's receiver and result before AF clamps the timeout.
            var index = code.IndexOf(matches[0]);
            matches[0].opcode = OpCodes.Pop;
            matches[0].operand = null;
            code.Insert(index + 1, new CodeInstruction(OpCodes.Ldc_I4, TimeoutSeconds));
            return code;
        }
    }
}
