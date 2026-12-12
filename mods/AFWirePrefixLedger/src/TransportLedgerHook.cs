using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AFWirePrefixLedger
{
    internal static class TransportLedgerHook
    {
        public const string Owner = "AFWirePrefixLedger.v0_1";
        public const string ReplyToolOwner = "AnimusForge.ReplyTool.v0_1";

        private static readonly Harmony Patcher = new Harmony(Owner);
        private static readonly WireLedgerEngine Engine = new WireLedgerEngine();
        private static readonly object OrderCheckGate = new object();

        private static readonly MethodInfo[] Targets = new MethodInfo[2];
        private static readonly int[] VerifiedPrefixCounts = new int[2] { -1, -1 };

        private static Action<string> _log;

        public static void Install(Assembly afAssembly, Action<string> log)
        {
            if (afAssembly == null)
            {
                throw new ArgumentNullException(nameof(afAssembly));
            }
            _log = log ?? throw new ArgumentNullException(nameof(log));

            string[] typeNames =
            {
                "AnimusForge.LlmNonStreamingTransport",
                "AnimusForge.LlmStreamingTransport"
            };

            MethodInfo[] resolved = new MethodInfo[typeNames.Length];
            for (int i = 0; i < typeNames.Length; i++)
            {
                Type type = afAssembly.GetType(typeNames[i], throwOnError: false);
                if (type == null)
                {
                    throw new InvalidOperationException("未在 AnimusForge 程序集中找到传输类型：" + typeNames[i]);
                }

                MethodInfo method = type.GetMethod("SendAsync", BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null || !MatchesSendAsyncSignature(method))
                {
                    throw new InvalidOperationException("传输方法签名不符合契约：" + typeNames[i] + ".SendAsync");
                }
                resolved[i] = method;
            }

            HarmonyMethod prefix = new HarmonyMethod(typeof(TransportLedgerHook), nameof(Prefix));
            for (int i = 0; i < resolved.Length; i++)
            {
                Targets[i] = resolved[i];
                Patches existing = Harmony.GetPatchInfo(resolved[i]);
                if (existing == null || !existing.Owners.Contains(Owner))
                {
                    Patcher.Patch(resolved[i], prefix: prefix);
                }
                VerifyPatchOrderMetadata(i, resolved[i], out bool replyToolDetected);
                _log(string.Format(
                    "hook_installed target={0}.{1} reply_tool_detected={2}",
                    resolved[i].DeclaringType.Name,
                    resolved[i].Name,
                    replyToolDetected));
            }
        }

        public static void Uninstall()
        {
            Patcher.UnpatchAll(Owner);
            lock (OrderCheckGate)
            {
                Targets[0] = null;
                Targets[1] = null;
                VerifiedPrefixCounts[0] = -1;
                VerifiedPrefixCounts[1] = -1;
            }
        }

        private static bool MatchesSendAsyncSignature(MethodInfo method)
        {
            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Length >= 5 &&
                   parameters[0].ParameterType == typeof(string) &&
                   parameters[1].ParameterType == typeof(string) &&
                   parameters[2].ParameterType == typeof(string) &&
                   parameters[3].Name == "sender" &&
                   parameters[3].ParameterType == typeof(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>) &&
                   parameters[4].ParameterType == typeof(CancellationToken) &&
                   method.ReturnType.IsGenericType &&
                   method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>);
        }

        private static bool VerifyPatchOrderMetadata(int slotIndex, MethodBase target, out bool replyToolDetected)
        {
            Patches patchInfo = Harmony.GetPatchInfo(target);
            if (patchInfo == null)
            {
                throw new InvalidOperationException("Harmony.GetPatchInfo 返回 null：" + target.DeclaringType.FullName + "." + target.Name);
            }

            Patch myPatch = patchInfo.Prefixes.FirstOrDefault(p => p.owner == Owner);
            if (myPatch == null)
            {
                throw new InvalidOperationException("未在 Harmony Prefixes 中找到自身补丁：" + Owner);
            }

            Patch rtPatch = patchInfo.Prefixes.FirstOrDefault(p => p.owner == ReplyToolOwner);
            replyToolDetected = rtPatch != null;

            lock (OrderCheckGate)
            {
                if (VerifiedPrefixCounts[slotIndex] == patchInfo.Prefixes.Count)
                {
                    return replyToolDetected;
                }

                if (rtPatch != null)
                {
                    bool myBeforeRt = myPatch.before != null && myPatch.before.Contains(ReplyToolOwner);
                    bool rtBeforeMe = rtPatch.before != null && rtPatch.before.Contains(Owner);
                    bool myAfterRt = myPatch.after != null && myPatch.after.Contains(ReplyToolOwner);
                    if (rtBeforeMe || myAfterRt || rtPatch.priority > myPatch.priority ||
                        (rtPatch.priority == myPatch.priority && !myBeforeRt))
                    {
                        throw new InvalidOperationException(string.Format(
                            "Harmony Prefix 顺序契约失效 ({0}): AFWirePrefixLedger(prio={1}) 必须先于 ReplyTool(prio={2}) 执行以包在内侧。",
                            target.DeclaringType.Name,
                            myPatch.priority,
                            rtPatch.priority));
                    }
                }

                VerifiedPrefixCounts[slotIndex] = patchInfo.Prefixes.Count;
            }

            return replyToolDetected;
        }

        [HarmonyPriority(Priority.First)]
        [HarmonyBefore(ReplyToolOwner)]
        private static void Prefix(MethodBase __originalMethod, ref Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sender)
        {
            if (sender == null)
            {
                throw new InvalidOperationException("SendAsync sender 委托为空：" + __originalMethod.DeclaringType.FullName);
            }

            int slotIndex = (__originalMethod == Targets[1]) ? 1 : 0;
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> original = sender;
            sender = (request, token) => SendWithLedgerAsync(slotIndex, __originalMethod, original, request, token);
        }

        private static async Task<HttpResponseMessage> SendWithLedgerAsync(
            int slotIndex,
            MethodBase targetMethod,
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> original,
            HttpRequestMessage request,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            bool replyToolActive = VerifyPatchOrderMetadata(slotIndex, targetMethod, out bool detected) && detected;

            if (request.Method != HttpMethod.Post ||
                request.Content == null ||
                !WireLedgerEngine.IsChatCompletionsEndpoint(request.RequestUri))
            {
                return await original(request, token).ConfigureAwait(false);
            }

            string json = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            if (replyToolActive)
            {
                VerifyRuntimeReplyToolAlreadyRan(json);
            }

            RewriteOutcome outcome = Engine.TryRewrite(request.RequestUri, json, DateTime.UtcNow);
            if (outcome.Rewritten)
            {
                HttpContent oldContent = request.Content;
                var newContent = new StringContent(outcome.Json, Encoding.UTF8, "application/json");
                foreach (KeyValuePair<string, IEnumerable<string>> header in oldContent.Headers)
                {
                    if (!header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                        !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        newContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }
                request.Content = newContent;
                oldContent.Dispose();
            }
            if (outcome.Rewritten || outcome.State == "Passthrough:tail_budget")
            {
                _log?.Invoke(outcome.ToLogLine());
            }

            return await original(request, token).ConfigureAwait(false);
        }

        private static void VerifyRuntimeReplyToolAlreadyRan(string wireJson)
        {
            if (string.IsNullOrWhiteSpace(wireJson))
            {
                return;
            }

            JObject root;
            try
            {
                root = WireLedgerEngine.ParseJsonObjectNoDate(wireJson);
            }
            catch (JsonException)
            {
                return;
            }

            JToken modelToken = root["model"];
            string model = modelToken != null && modelToken.Type == JTokenType.String ? modelToken.Value<string>() : string.Empty;
            if (model.IndexOf("gemini", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            JArray messages = root["messages"] as JArray;
            if (messages == null || messages.Count == 0)
            {
                return;
            }

            // ReplyTool transforms every Gemini /chat/completions request that has no pre-existing tools/functions/response_format and n == null or "1".
            // If ReplyTool ran before us (wrapping outside us), root["tools"] MUST already be present when we receive the request.
            if (root["tools"] == null &&
                root["functions"] == null &&
                root["tool_choice"] == null &&
                root["function_call"] == null &&
                root["response_format"] == null &&
                (root["n"] == null || root["n"].ToString() == "1"))
            {
                throw new InvalidOperationException(
                    "运行时顺序契约失效：检测到 AnimusForge.ReplyTool 已挂载，但进入 AFWirePrefixLedger 时的 Gemini 请求尚未完成 output_reply/read_user_input 改写（账本未处于 ReplyTool 内侧）。");
            }
        }
    }
}
