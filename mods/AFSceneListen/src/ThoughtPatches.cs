using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using AnimusForge;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace AFSceneListen
{
    internal static class ThoughtPatches
    {
        private static readonly Type Shout = typeof(ShoutBehavior);
        private static readonly MethodInfo CurrentShout = AccessTools.PropertyGetter(Shout, "CurrentInstance");
        private static readonly MethodInfo Presentation = AccessTools.PropertyGetter(Shout, "Presentation");
        private static readonly FieldInfo MainThreadActions = AccessTools.DeclaredField(Shout, "_mainThreadActions");
        private static readonly Func<int, List<ScenePresentationHistoryLine>> ReadPublicHistory =
            ShoutBehavior.GetScenePresentationHistoryForExternal;
        private static readonly Action<ScenePresentationHistoryLine, string> SetSpeaker = CreateLineSetter("Speaker");
        private static readonly Action<ScenePresentationHistoryLine, string> SetText = CreateLineSetter("Text");
        private static readonly Action<ScenePresentationHistoryLine, string> SetKind = CreateLineSetter("Kind");
        private static MethodInfo _findMember, _isAudience, _isCurrent, _bumpPresentation;
        private static Func<long> _captureGeneration;
        private static FieldInfo _state, _agent, _mission, _roundTask, _roundEpoch, _pendingSince;
        // The existing scene dispatcher calls the hooks on the game thread.
        private static Round _round;

        internal static void Install(Harmony harmony, Assembly af, Type controller, Type member, Type panel,
            MethodInfo findMember, FieldInfo state)
        {
            ThoughtSceneContext.Bind();
            var runtime = af.GetType("AnimusForge.SceneConversationSessionRuntime", true);
            _findMember = findMember;
            _state = state;
            _agent = AccessTools.DeclaredField(member, "Agent");
            _mission = AccessTools.DeclaredField(controller, "_presentationMission");
            _roundTask = AccessTools.DeclaredField(controller, "_presentationRoundTask");
            _roundEpoch = AccessTools.DeclaredField(controller, "_presentationRoundEpoch");
            _pendingSince = AccessTools.DeclaredField(controller, "_presentationRoundPendingSince");
            _isAudience = AccessTools.DeclaredMethod(controller, "IsPresentationAudience", new[] { member });
            _isCurrent = AccessTools.DeclaredMethod(runtime, "IsSceneRequestSourceCurrent");
            _captureGeneration = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>),
                AccessTools.DeclaredMethod(af.GetType("AnimusForge.SaveRuntimeGuard", true), "CaptureGeneration"));
            _bumpPresentation = AccessTools.DeclaredMethod(controller, "BumpPresentation");

            harmony.Patch(AccessTools.DeclaredMethod(runtime, "HandleGroupResponse"), prefix: Hook(nameof(Capture)));
            harmony.Patch(AccessTools.DeclaredMethod(runtime, "QueueSceneMainReplyOnMainThreadAsync"), postfix: Hook(nameof(TrackPublicReply)));
            harmony.Patch(AccessTools.DeclaredMethod(controller, "IsRoundActive"), prefix: Hook(nameof(ReadingRound)),
                postfix: Hook(nameof(RoundSettled)));
            harmony.Patch(AccessTools.DeclaredMethod(controller, "BeginRound"), prefix: Hook(nameof(ClearForController)));
            harmony.Patch(AccessTools.DeclaredMethod(controller, "EndPresentationSession"), prefix: Hook(nameof(ClearForController)));
            harmony.Patch(AccessTools.DeclaredMethod(runtime, "BeginNewPlayerDrivenSceneConversationEpoch"), prefix: Hook(nameof(ClearForRuntime)));
            harmony.Patch(AccessTools.DeclaredMethod(panel, "RefreshHistory"), transpiler: Hook(nameof(UsePanelHistory)));
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(ThoughtPatches), name);

        private static void Capture(object __instance, string playerText, List<NpcDataPacket> allNpcData,
            Dictionary<int, Hero> resolvedHeroes, int conversationEpoch, object receipt)
        {
            if (receipt != null || !ShoutBehavior.IsScenePresentationActiveForExternal)
                return;

            var owner = CurrentShout.Invoke(null, null);
            var controller = Presentation.Invoke(owner, null);
            if ((float)_pendingSince.GetValue(controller) < 0f || _round != null)
                return;

            var listeners = new List<Listener>();
            foreach (var npc in allNpcData)
            {
                var member = FindThoughtListener(controller, npc.AgentIndex);
                if (member != null)
                {
                    resolvedHeroes.TryGetValue(npc.AgentIndex, out var hero);
                    listeners.Add(new Listener(npc, (Agent)_agent.GetValue(member), hero));
                }
            }
            if (listeners.Count != 0)
                _round = new Round(owner, controller, __instance, conversationEpoch, listeners, playerText, allNpcData);
        }

        private static object FindThoughtListener(object controller, int index)
        {
            var member = _findMember.Invoke(controller, new object[] { index });
            return member != null && (ScenePresentationParticipantState)_state.GetValue(member) == ListenPolicy.ThoughtListener
                && (bool)_isAudience.Invoke(controller, new[] { member }) ? member : null;
        }

        private static void TrackPublicReply(object __instance, int conversationEpoch, Task<bool> __result)
        {
            var round = _round;
            if (round != null && round.Runtime == __instance && round.Epoch == conversationEpoch)
                round.Replies.Add(__result);
        }

        private static void ReadingRound(object __instance, int epoch, out Round __state)
        {
            var round = _round;
            __state = round != null && round.Controller == __instance && round.Epoch == epoch && !round.Started
                && (int)_roundEpoch.GetValue(__instance) == epoch
                && ((Task)_roundTask.GetValue(__instance))?.Status == TaskStatus.RanToCompletion ? round : null;
        }

        private static void RoundSettled(bool __result, Round __state)
        {
            var round = __state;
            if (__result || round == null || !round.Replies.Any(reply => reply.Status == TaskStatus.RanToCompletion && reply.Result)
                || !IsCurrent(round))
                return;

            round.Started = true;
            string rules;
            try
            {
                rules = ThoughtPrompt.ReadRules();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Text.DecoderFallbackException)
            {
                ReportFailure("could not read ThoughtPrompt.txt");
                return;
            }

            var work = new List<ThoughtWork>();
            for (var i = 0; i < round.Listeners.Count; i++)
            {
                var listener = round.Listeners[i];
                if (!IsCurrentListener(round, listener))
                    continue;

                var heard = ThoughtSceneContext.ReadHeard(round.Owner, listener.Index);
                if (heard.Count == 0)
                    continue;
                var persona = ThoughtSceneContext.ReadPersona(listener.Npc, listener.Hero, round.Audience);
                var memory = ThoughtSceneContext.ReadMemoryAsync(round.Owner, listener.Index, listener.Hero, round.PlayerText);
                var name = listener.Npc.Name;
                var role = listener.Npc.RoleDesc;
                work.Add(new ThoughtWork(i, memory, text => ThoughtPrompt.Messages(rules, name, role, persona, text, heard)));
            }
            if (work.Count == 0)
                return;

            var queue = (ConcurrentQueue<Action>)MainThreadActions.GetValue(round.Owner);
            round.Cancellation = new CancellationTokenSource();
            var token = round.Cancellation.Token;
            _ = RunAndQueueAsync(work, token, queue, round);
        }

        private static async Task RunAndQueueAsync(List<ThoughtWork> work, CancellationToken token,
            ConcurrentQueue<Action> queue, Round round)
        {
            try
            {
                var results = await ThoughtWork.GenerateAsync(work, Request, token).ConfigureAwait(false);
                if (!token.IsCancellationRequested)
                    queue.Enqueue(() => Publish(round, results));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The owner no longer wants these results.
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    queue.Enqueue(() =>
                    {
                        if (IsCurrent(round))
                            ReportFailure("generation failed (" + error.GetType().Name + ")");
                    });
                }
            }
        }

        private static Task<string> Request(List<object> messages, CancellationToken token) =>
            ShoutNetwork.CallApiWithMessages(messages, 800, recordTokenStats: false, cancellationToken: token);

        private static bool IsCurrent(Round round) =>
            _round == round && Mission.Current == round.Mission && ShoutBehavior.IsScenePresentationActiveForExternal
            && ReferenceEquals(CurrentShout.Invoke(null, null), round.Owner)
            && (bool)_isCurrent.Invoke(round.Runtime, new object[] { round.Generation, round.Session, round.Epoch });

        private static bool IsCurrentListener(Round round, Listener listener)
        {
            var member = FindThoughtListener(round.Controller, listener.Index);
            return member != null && ReferenceEquals(_agent.GetValue(member), listener.Agent);
        }

        private static void Publish(Round round, List<ThoughtResult> results)
        {
            if (!IsCurrent(round))
                return;

            var invalid = false;
            foreach (var result in results)
            {
                var listener = round.Listeners[result.Index];
                if (!IsCurrentListener(round, listener))
                    continue;
                invalid |= !result.Valid;
                if (result.Valid && result.Text.Length != 0)
                    round.Lines.Add(NewLine(listener.Npc.Name, result.Text));
            }
            if (invalid)
                ReportFailure("invalid thought response, expected one <thought>...</thought> block, up to 600 characters");
            if (round.Lines.Count != 0)
                _bumpPresentation.Invoke(null, null);
        }

        private static void ReportFailure(string reason)
        {
            AnimusForge.Logger.Log("AFSceneListen", reason);
            InformationManager.DisplayMessage(new InformationMessage(new TextObject(
                "{=AFSceneListen_ThoughtFailed}A private thought could not be generated. See the AF log.").ToString()));
        }

        private static ScenePresentationHistoryLine NewLine(string name, string thought)
        {
            var line = new ScenePresentationHistoryLine();
            SetSpeaker(line, name + " · " + new TextObject("{=AFSceneListen_ThoughtLabel}Private thought").ToString());
            SetText(line, thought);
            SetKind(line, "afscenelisten_private_display");
            return line;
        }

        private static Action<ScenePresentationHistoryLine, string> CreateLineSetter(string name) =>
            (Action<ScenePresentationHistoryLine, string>)Delegate.CreateDelegate(
                typeof(Action<ScenePresentationHistoryLine, string>),
                AccessTools.PropertySetter(typeof(ScenePresentationHistoryLine), name));

        private static IEnumerable<CodeInstruction> UsePanelHistory(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var read = code.Single(instruction => instruction.Calls(ReadPublicHistory.Method));
            read.operand = AccessTools.DeclaredMethod(typeof(ThoughtPatches), nameof(ReadPanelHistory));
            return code;
        }

        private static List<ScenePresentationHistoryLine> ReadPanelHistory(int maxLines)
        {
            var history = ReadPublicHistory(maxLines);
            var round = _round;
            return round != null && round.Lines.Count != 0 && IsCurrent(round)
                ? ThoughtWork.PanelLines(history, round.Lines) : history;
        }

        private static void ClearForRuntime(object __instance)
        {
            if (_round?.Runtime == __instance)
                Clear();
        }

        private static void ClearForController(object __instance)
        {
            if (_round?.Controller == __instance)
                Clear();
        }

        internal static void Clear()
        {
            var round = _round;
            _round = null;
            if (round?.Cancellation != null)
            {
                round.Cancellation.Cancel();
                round.Cancellation.Dispose();
            }
            if (round != null && round.Lines.Count != 0)
                _bumpPresentation.Invoke(null, null);
        }

        private sealed class Listener
        {
            internal readonly Agent Agent;
            internal readonly int Index;
            internal readonly NpcDataPacket Npc;
            internal readonly Hero Hero;

            internal Listener(NpcDataPacket npc, Agent agent, Hero hero)
            {
                Agent = agent;
                Index = npc.AgentIndex;
                Npc = npc;
                Hero = hero;
            }
        }

        private sealed class Round
        {
            internal readonly object Owner, Controller, Runtime;
            internal readonly Mission Mission;
            internal readonly int Epoch, Session;
            internal readonly long Generation;
            internal readonly List<Listener> Listeners;
            internal readonly string PlayerText;
            internal readonly List<NpcDataPacket> Audience;
            internal readonly List<Task<bool>> Replies = new List<Task<bool>>();
            internal readonly List<ScenePresentationHistoryLine> Lines = new List<ScenePresentationHistoryLine>();
            internal CancellationTokenSource Cancellation;
            internal bool Started;

            internal Round(object owner, object controller, object runtime, int epoch, List<Listener> listeners,
                string playerText, List<NpcDataPacket> audience)
            {
                Owner = owner;
                Controller = controller;
                Runtime = runtime;
                Mission = (Mission)_mission.GetValue(controller);
                Session = ShoutBehavior.GetCurrentSceneHistorySessionIdForExternal();
                Generation = _captureGeneration();
                Epoch = epoch;
                Listeners = listeners;
                PlayerText = playerText;
                Audience = audience;
            }
        }
    }
}
