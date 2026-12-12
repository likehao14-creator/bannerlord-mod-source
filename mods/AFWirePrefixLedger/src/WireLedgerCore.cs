using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AFWirePrefixLedger
{
    public sealed class RewriteOutcome
    {
        public bool Rewritten { get; set; }
        public string Json { get; set; }
        public string State { get; set; }
        public string ShortKey { get; set; }
        public int MsgCount { get; set; }
        public int PrefixChars { get; set; }
        public int TailChars { get; set; }
        public int SnapIndex { get; set; }
        public int EstimatedTokens { get; set; }

        public string ToLogLine()
        {
            return string.Format(
                "key={0} state={1} msgs={2} prefix_chars={3} tail_chars={4} snap={5} est_tokens={6}",
                ShortKey,
                State,
                MsgCount,
                PrefixChars,
                TailChars,
                SnapIndex,
                EstimatedTokens);
        }
    }

    public sealed class WireLedgerEngine
    {
        public const int MaxLedgers = 8;
        public const int MaxSnapshots = 12;
        public const int MaxEstimatedTokens = 100000;
        public const int MaxAddedRequestBytes = 4096;
        public const double TtlSeconds = 300.0;
        public const double CharsPerTokenEstimate = 1.5;

        private static readonly Regex SpeakerRegex = new Regex(
            @"请只以([^\r\n，。：:]{1,32}?)的身份回复",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private sealed class LedgerTurnState
        {
            public readonly JArray WireMsgs;
            public readonly JArray HistView;
            public readonly int Snap;

            public LedgerTurnState(JArray wireMsgs, JArray histView, int snap)
            {
                WireMsgs = wireMsgs;
                HistView = histView;
                Snap = snap;
            }
        }

        private sealed class LedgerEntry
        {
            public string FullKey;
            public string ShortKey;
            public DateTime LastUsedUtc;
            public LedgerTurnState Committed;
            public LedgerTurnState Pending;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, LedgerEntry> _ledgers = new Dictionary<string, LedgerEntry>(StringComparer.Ordinal);

        public static bool IsChatCompletionsEndpoint(Uri endpoint)
        {
            if (endpoint == null)
            {
                return false;
            }
            string path = endpoint.AbsolutePath.TrimEnd('/');
            return path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase);
        }

        public static JObject ParseJsonObjectNoDate(string json)
        {
            using (var sr = new StringReader(json))
            using (var reader = new JsonTextReader(sr) { DateParseHandling = DateParseHandling.None })
            {
                return JObject.Load(reader);
            }
        }

        public RewriteOutcome TryRewrite(Uri endpoint, string json, DateTime utcNow)
        {
            if (!IsChatCompletionsEndpoint(endpoint) || string.IsNullOrWhiteSpace(json))
            {
                return Passthrough(json, "non_chat");
            }

            JObject root;
            try
            {
                root = ParseJsonObjectNoDate(json);
            }
            catch (JsonException)
            {
                return Passthrough(json, "non_json");
            }

            JArray messages = root["messages"] as JArray;
            if (messages == null || messages.Count < 4)
            {
                return Passthrough(json, "too_few_messages");
            }

            if (!TryExtractTailAndSpeaker(messages, out JObject[] tail, out string speakerTag))
            {
                return Passthrough(json, "no_read_user_input_triple");
            }

            int sysCount = CountLeadingSystemMessages(messages);
            int histEndExclusive = messages.Count - 3;
            if (sysCount < 1 || sysCount > histEndExclusive)
            {
                return Passthrough(json, "invalid_system_layout");
            }

            JArray systemMsgs = CloneSlice(messages, 0, sysCount);
            string model = root["model"] != null ? root["model"].ToString() : string.Empty;
            string endpointNorm = endpoint.GetLeftPart(UriPartial.Path).TrimEnd('/');
            string systemJson = systemMsgs.ToString(Formatting.None);
            JToken toolsToken = root["tools"];
            string toolsJson = toolsToken != null ? toolsToken.ToString(Formatting.None) : string.Empty;

            string fullKey = ComputeSha256Hex(
                endpointNorm + "\0" + model + "\0" + systemJson + "\0" + toolsJson + "\0" + speakerTag);
            string shortKey = fullKey.Substring(0, 12) + ":" + speakerTag;

            lock (_gate)
            {
                int tailBytes = Encoding.UTF8.GetByteCount(new JArray(tail).ToString(Formatting.None));
                if (tailBytes > MaxAddedRequestBytes)
                {
                    _ledgers.Remove(fullKey);
                    RewriteOutcome skipped = Passthrough(json, "tail_budget");
                    skipped.ShortKey = shortKey;
                    skipped.MsgCount = messages.Count;
                    return skipped;
                }

                JArray histView = CloneSlice(messages, sysCount, histEndExclusive - sysCount);
                int originalBytes = Encoding.UTF8.GetByteCount(json);
                LedgerEntry entry;
                if (!_ledgers.TryGetValue(fullKey, out entry))
                {
                    EvictIfFull();
                    entry = new LedgerEntry
                    {
                        FullKey = fullKey,
                        ShortKey = shortKey,
                        LastUsedUtc = utcNow
                    };
                    _ledgers[fullKey] = entry;
                    return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Baseline");
                }

                if ((utcNow - entry.LastUsedUtc).TotalSeconds > TtlSeconds)
                {
                    return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:ttl_expired");
                }

                LedgerTurnState pending = entry.Pending;
                if (pending == null)
                {
                    return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Baseline");
                }

                if (!StartsWithMessages(histView, pending.HistView))
                {
                    return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:hist_mismatch");
                }

                int extraCount = histView.Count - pending.HistView.Count;
                if (extraCount == 0)
                {
                    // Retry / cancelled previous pending turn
                    if (entry.Committed == null)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Retry");
                    }

                    int retrySnap = entry.Committed.Snap + 1;
                    if (retrySnap > MaxSnapshots)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:max_snapshots");
                    }

                    JArray retryTail = StampTail(tail, retrySnap);
                    JArray retryWire = CloneArray(entry.Committed.WireMsgs);
                    AppendArray(retryWire, retryTail);

                    int retryEst = EstimateTokens(retryWire, toolsToken, out int retryPrefixChars, out int retryTailChars);
                    if (retryEst > MaxEstimatedTokens)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:max_tokens");
                    }

                    root["messages"] = retryWire;
                    string retryJson = root.ToString(Formatting.None);
                    if (Encoding.UTF8.GetByteCount(retryJson) - originalBytes > MaxAddedRequestBytes)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:added_bytes");
                    }

                    entry.Pending = new LedgerTurnState(retryWire, CloneArray(histView), retrySnap);
                    entry.LastUsedUtc = utcNow;
                    return new RewriteOutcome
                    {
                        Rewritten = true,
                        Json = retryJson,
                        State = "Retry",
                        ShortKey = entry.ShortKey,
                        MsgCount = retryWire.Count,
                        PrefixChars = retryPrefixChars,
                        TailChars = retryTailChars,
                        SnapIndex = retrySnap,
                        EstimatedTokens = retryEst
                    };
                }

                if (extraCount >= 2 &&
                    IsRole(histView[pending.HistView.Count], "user") &&
                    IsRole(histView[pending.HistView.Count + 1], "assistant"))
                {
                    // Previous pending turn succeeded and entered AF history:
                    // extra[0] is the stripped user message already captured inside pending's last tool output.
                    int nextSnap = pending.Snap + 1;
                    if (nextSnap > MaxSnapshots)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:max_snapshots");
                    }

                    JArray newCommittedWire = CloneArray(pending.WireMsgs);
                    for (int i = pending.HistView.Count + 1; i < histView.Count; i++)
                    {
                        newCommittedWire.Add(histView[i].DeepClone());
                    }

                    JArray stampedTail = StampTail(tail, nextSnap);
                    JArray candidateWire = CloneArray(newCommittedWire);
                    AppendArray(candidateWire, stampedTail);

                    int estTokens = EstimateTokens(candidateWire, toolsToken, out int prefixChars, out int tailChars);
                    if (estTokens > MaxEstimatedTokens)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:max_tokens");
                    }

                    root["messages"] = candidateWire;
                    string candidateJson = root.ToString(Formatting.None);
                    if (Encoding.UTF8.GetByteCount(candidateJson) - originalBytes > MaxAddedRequestBytes)
                    {
                        return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:added_bytes");
                    }

                    entry.Committed = new LedgerTurnState(newCommittedWire, CloneArray(histView), pending.Snap);
                    entry.Pending = new LedgerTurnState(candidateWire, CloneArray(histView), nextSnap);
                    entry.LastUsedUtc = utcNow;
                    return new RewriteOutcome
                    {
                        Rewritten = true,
                        Json = candidateJson,
                        State = "Append",
                        ShortKey = entry.ShortKey,
                        MsgCount = candidateWire.Count,
                        PrefixChars = prefixChars,
                        TailChars = tailChars,
                        SnapIndex = nextSnap,
                        EstimatedTokens = estTokens
                    };
                }

                return ApplyBaseline(root, json, entry, systemMsgs, histView, tail, toolsToken, utcNow, "Reset:hist_mismatch");
            }
        }

        private RewriteOutcome ApplyBaseline(
            JObject root,
            string originalJson,
            LedgerEntry entry,
            JArray systemMsgs,
            JArray histView,
            JObject[] tail,
            JToken toolsToken,
            DateTime utcNow,
            string state)
        {
            const int snap = 1;
            JArray stampedTail = StampTail(tail, snap);
            JArray wire = CloneArray(systemMsgs);
            AppendArray(wire, histView);
            AppendArray(wire, stampedTail);

            root["messages"] = wire;
            string baselineJson = root.ToString(Formatting.None);
            if (Encoding.UTF8.GetByteCount(baselineJson) - Encoding.UTF8.GetByteCount(originalJson) > MaxAddedRequestBytes)
            {
                _ledgers.Remove(entry.FullKey);
                return Passthrough(originalJson, "added_bytes");
            }

            int estTokens = EstimateTokens(wire, toolsToken, out int prefixChars, out int tailChars);
            entry.Committed = null;
            entry.Pending = new LedgerTurnState(wire, CloneArray(histView), snap);
            entry.LastUsedUtc = utcNow;

            return new RewriteOutcome
            {
                Rewritten = true,
                Json = baselineJson,
                State = state,
                ShortKey = entry.ShortKey,
                MsgCount = wire.Count,
                PrefixChars = prefixChars,
                TailChars = tailChars,
                SnapIndex = snap,
                EstimatedTokens = estTokens
            };
        }

        private void EvictIfFull()
        {
            while (_ledgers.Count >= MaxLedgers)
            {
                string oldestKey = null;
                DateTime oldestTime = DateTime.MaxValue;
                foreach (KeyValuePair<string, LedgerEntry> kv in _ledgers)
                {
                    if (oldestKey == null || kv.Value.LastUsedUtc < oldestTime)
                    {
                        oldestKey = kv.Key;
                        oldestTime = kv.Value.LastUsedUtc;
                    }
                }

                if (oldestKey == null)
                {
                    break;
                }
                _ledgers.Remove(oldestKey);
            }
        }

        private static bool TryExtractTailAndSpeaker(JArray messages, out JObject[] tail, out string speakerTag)
        {
            tail = null;
            speakerTag = "single";

            int n = messages.Count;
            JObject mInstr = messages[n - 3] as JObject;
            JObject mCall = messages[n - 2] as JObject;
            JObject mTool = messages[n - 1] as JObject;
            if (mInstr == null || mCall == null || mTool == null)
            {
                return false;
            }

            if (!IsRole(mInstr, "user") || !IsStringToken(mInstr["content"]))
            {
                return false;
            }

            if (!IsRole(mCall, "assistant"))
            {
                return false;
            }

            JArray toolCalls = mCall["tool_calls"] as JArray;
            if (toolCalls == null || toolCalls.Count < 1)
            {
                return false;
            }

            JObject firstCall = toolCalls[0] as JObject;
            JObject funcObj = firstCall != null ? firstCall["function"] as JObject : null;
            string callId = firstCall != null && IsStringToken(firstCall["id"]) ? firstCall["id"].Value<string>() : null;
            string funcName = funcObj != null && IsStringToken(funcObj["name"]) ? funcObj["name"].Value<string>() : null;
            if (string.IsNullOrEmpty(callId) || !string.Equals(funcName, "read_user_input", StringComparison.Ordinal))
            {
                return false;
            }

            if (!IsRole(mTool, "tool"))
            {
                return false;
            }

            string toolCallId = IsStringToken(mTool["tool_call_id"]) ? mTool["tool_call_id"].Value<string>() : null;
            if (!string.Equals(toolCallId, callId, StringComparison.Ordinal) || !IsStringToken(mTool["content"]))
            {
                return false;
            }

            string toolContentStr = mTool["content"].Value<string>();
            JObject toolContentObj;
            try
            {
                toolContentObj = ParseJsonObjectNoDate(toolContentStr);
            }
            catch (JsonException)
            {
                return false;
            }

            if (!IsStringToken(toolContentObj["source"]) ||
                !string.Equals(toolContentObj["source"].Value<string>(), "user_input", StringComparison.Ordinal) ||
                !IsStringToken(toolContentObj["text"]))
            {
                return false;
            }

            string userText = toolContentObj["text"].Value<string>();
            Match m = SpeakerRegex.Match(userText);
            if (m.Success)
            {
                speakerTag = "speaker:" + m.Groups[1].Value.Trim();
            }

            tail = new[]
            {
                (JObject)mInstr.DeepClone(),
                (JObject)mCall.DeepClone(),
                (JObject)mTool.DeepClone()
            };
            return true;
        }

        private static JArray StampTail(JObject[] rawTail, int snap)
        {
            JObject instr = (JObject)rawTail[0].DeepClone();
            JObject call = (JObject)rawTail[1].DeepClone();
            JObject tool = (JObject)rawTail[2].DeepClone();

            string origInstr = instr["content"].Value<string>();
            instr["content"] = origInstr +
                "\n（注：本轮 read_user_input 返回的快照 #" + snap +
                " 为当前唯一有效状态；历史更早快照仅为过去记录，冲突时以最新为准。）";

            JObject toolPayload = ParseJsonObjectNoDate(tool["content"].Value<string>());
            string origText = toolPayload["text"].Value<string>();
            toolPayload["text"] = "〔快照 #" + snap + "〕\n" + origText;
            tool["content"] = toolPayload.ToString(Formatting.None);

            return new JArray(instr, call, tool);
        }

        private static int CountLeadingSystemMessages(JArray messages)
        {
            int count = 0;
            for (int i = 0; i < messages.Count; i++)
            {
                if (!IsRole(messages[i], "system"))
                {
                    break;
                }
                count++;
            }
            return count;
        }

        private static bool StartsWithMessages(JArray target, JArray prefix)
        {
            if (target.Count < prefix.Count)
            {
                return false;
            }
            for (int i = 0; i < prefix.Count; i++)
            {
                if (!JToken.DeepEquals(target[i], prefix[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private static int EstimateTokens(JArray wireMsgs, JToken toolsToken, out int prefixChars, out int tailChars)
        {
            prefixChars = 0;
            tailChars = 0;
            int tailStart = Math.Max(0, wireMsgs.Count - 3);
            for (int i = 0; i < wireMsgs.Count; i++)
            {
                int len = wireMsgs[i].ToString(Formatting.None).Length;
                if (i < tailStart)
                {
                    prefixChars += len;
                }
                else
                {
                    tailChars += len;
                }
            }
            int toolsChars = toolsToken != null ? toolsToken.ToString(Formatting.None).Length : 0;
            return (int)Math.Ceiling((prefixChars + tailChars + toolsChars) / CharsPerTokenEstimate);
        }

        private static JArray CloneSlice(JArray source, int start, int count)
        {
            var result = new JArray();
            for (int i = 0; i < count; i++)
            {
                result.Add(source[start + i].DeepClone());
            }
            return result;
        }

        private static JArray CloneArray(JArray source)
        {
            var result = new JArray();
            for (int i = 0; i < source.Count; i++)
            {
                result.Add(source[i].DeepClone());
            }
            return result;
        }

        private static void AppendArray(JArray target, JArray items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                target.Add(items[i].DeepClone());
            }
        }

        private static bool IsRole(JToken token, string expectedRole)
        {
            var obj = token as JObject;
            return obj != null &&
                IsStringToken(obj["role"]) &&
                string.Equals(obj["role"].Value<string>(), expectedRole, StringComparison.Ordinal);
        }

        private static bool IsStringToken(JToken token)
        {
            return token != null && token.Type == JTokenType.String;
        }

        private static string ComputeSha256Hex(string input)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(input);
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static RewriteOutcome Passthrough(string json, string reason)
        {
            return new RewriteOutcome
            {
                Rewritten = false,
                Json = json,
                State = "Passthrough:" + reason,
                ShortKey = "-",
                MsgCount = 0,
                PrefixChars = 0,
                TailChars = 0,
                SnapIndex = 0,
                EstimatedTokens = 0
            };
        }
    }
}
