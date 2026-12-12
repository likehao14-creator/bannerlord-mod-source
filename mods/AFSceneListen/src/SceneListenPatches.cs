using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using AnimusForge;
using HarmonyLib;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace AFSceneListen
{
    internal static class SceneListenPatches
    {
        private static readonly Assembly AF = typeof(ShoutBehavior).Assembly;
        private static readonly Type Controller = AF.GetType("AnimusForge.ScenePresentationController", true);
        private static readonly Type Member = Controller.GetNestedType("Member", BindingFlags.NonPublic);
        private static readonly MethodInfo FindMember = AccessTools.DeclaredMethod(Controller, "FindPresentationMember", new[] { typeof(int) });
        private static readonly FieldInfo Members = AccessTools.DeclaredField(Controller, "_presentationMembers");
        private static readonly FieldInfo State = AccessTools.DeclaredField(Member, "State");

        internal static void Install(Harmony harmony)
        {
            var policy = AF.GetType("AnimusForge.ScenePresentationPolicy", true);
            var roster = AF.GetType("AnimusForge.Refactor.Adapters.SceneRosterPromptCaptureAdapter", true);
            var row = AF.GetType("AnimusForge.DialogueUI.Scene.SceneParticipantVM", true);
            var panel = AF.GetType("AnimusForge.DialogueUI.Scene.SceneSessionVM", true);

            Patch(harmony, policy, "NextState", postfix: nameof(NextState));
            Patch(harmony, policy, "ChooseAddressee", prefix: nameof(ChooseAddressee));
            Patch(harmony, Controller, "SetAddressee", postfix: nameof(SelectAddressee));
            Patch(harmony, Controller, "EnsurePresentationSession", postfix: nameof(EnsurePresentationSession));
            Patch(harmony, Controller, "SetAllParticipants", postfix: nameof(KeepLocked));
            Patch(harmony, roster, "BuildGroupSpeakingCandidates", postfix: nameof(SpeakingCandidates));
            Patch(harmony, row, "Update", transpiler: nameof(RowStateText));
            Patch(harmony, panel, "get_DocketInstructionsText", postfix: nameof(DocketInstructions));
            ThoughtPatches.Install(harmony, AF, Controller, Member, panel, FindMember, State);
        }

        private static void Patch(Harmony harmony, Type type, string name, string prefix = null,
            string postfix = null, string transpiler = null)
        {
            var target = AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.FullName, name);
            harmony.Patch(target, prefix: Hook(prefix), postfix: Hook(postfix), transpiler: Hook(transpiler));
        }

        private static HarmonyMethod Hook(string name) =>
            name == null ? null : new HarmonyMethod(typeof(SceneListenPatches), name);

        private static void NextState(ScenePresentationParticipantState current, bool isAddressee,
            ref ScenePresentationParticipantState __result) =>
            __result = ListenPolicy.Cycle(current, isAddressee, __result);

        private static void ChooseAddressee(IReadOnlyList<ScenePresentationParticipantState> states, IReadOnlyList<bool> audience)
        {
            // ScenePresentationController supplies a fresh bool[] exclusively for this selection.
            ListenPolicy.FilterAddresseeCandidates(states, (bool[])audience);
        }

        private static void SelectAddressee(object __instance, int agentIndex, bool __result)
        {
            if (__result)
                RestoreSpeaking(__instance, agentIndex);
        }

        private static void EnsurePresentationSession(object __instance, bool __result, int ____presentationAddresseeIndex)
        {
            if (__result)
                RestoreSpeaking(__instance, ____presentationAddresseeIndex);
        }

        private static void RestoreSpeaking(object controller, int agentIndex)
        {
            var member = FindMember.Invoke(controller, new object[] { agentIndex });
            if (ListenPolicy.IsListening((ScenePresentationParticipantState)State.GetValue(member)))
                State.SetValue(member, ScenePresentationParticipantState.Participating);
        }

        private static void KeepLocked(object __instance, bool include, bool ____presentationActive)
        {
            if (include || !____presentationActive)
                return;
            foreach (var member in (IList)Members.GetValue(__instance))
                if (ListenPolicy.IsListening((ScenePresentationParticipantState)State.GetValue(member)))
                    State.SetValue(member, ScenePresentationParticipantState.Excluded);
        }

        private static void SpeakingCandidates(List<NpcDataPacket> __result)
        {
            // The returned list drives the first speaker and all relays. AF still records
            // player/NPC lines using the original full audience rather than this list.
            if (__result.Count > 0)
                ListenPolicy.FilterSpeakers(__result, ShoutBehavior.GetScenePresentationParticipantsForExternal());
        }

        private static IEnumerable<CodeInstruction> RowStateText(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var anchor = code.Single(instruction => instruction.opcode == OpCodes.Ldstr &&
                (string)instruction.operand == "StateText");
            var index = code.IndexOf(anchor);
            var loadParticipant = new CodeInstruction(OpCodes.Ldarg_1);
            loadParticipant.labels.AddRange(anchor.labels);
            anchor.labels.Clear();
            code.Insert(index, loadParticipant);
            code.Insert(index + 1, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(SceneListenPatches), nameof(ResolveStateText))));
            return code;
        }

        private static string ResolveStateText(string original, ScenePresentationParticipantInfo participant) =>
            participant.State == ListenPolicy.ThoughtListener
                ? new TextObject("{=AFSceneListen_ThoughtState}Thoughts").ToString()
                : participant.State == ListenPolicy.Listening
                    ? new TextObject("{=AFSceneListen_State}Listening").ToString()
                    : original;

        private static void DocketInstructions(ref string __result) =>
            __result = new TextObject(
                "{=AFSceneListen_Instructions}Nameplate = address · seal = participate / listen / thoughts / hide / lock").ToString();
    }
}
