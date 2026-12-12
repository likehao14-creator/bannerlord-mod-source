using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AFTailSlimPatch
{
    public sealed class SlimMessage
    {
        public string role { get; }
        public string content { get; }

        public SlimMessage(string role, string content)
        {
            this.role = role ?? string.Empty;
            this.content = content ?? string.Empty;
        }
    }

    public sealed class TailSlimInputMessage
    {
        public string Role { get; }
        public string Content { get; }
        public object OriginalObject { get; }

        public TailSlimInputMessage(string role, string content, object originalObject)
        {
            Role = role ?? string.Empty;
            Content = content ?? string.Empty;
            OriginalObject = originalObject;
        }
    }

    public sealed class TailSlimOutcome
    {
        public bool Modified { get; set; }
        public string Mode { get; set; }
        public List<object> Messages { get; set; }
        public int OriginalTailBytes { get; set; }
        public int SlimTailBytes { get; set; }
        public int HoistedBytes { get; set; }
        public int RemovedBytes => Math.Max(0, OriginalTailBytes - SlimTailBytes - HoistedBytes);
    }

    public sealed class TailSlimEngine
    {
        public const int MaxSessions = 16;
        public const int MinTailBytesToOptimize = 1024;
        // AFStatusLite's native history renderer normalizes whitespace and clips each quote to this length.
        private const int StatusLiteQuoteLength = 260;
        public const string HoistedHeader =
            "以下为本次对话已载入并持续有效的背景记忆、过往事实与基础档案（后续仅在发生新增或变更时于末尾附带增量更新）：";
        public const string HoistedAssistantAck = "已确认并记住以上背景记忆与过往事实。";

        private static readonly Regex BracketHeaderRegex = new Regex(
            @"^【[^】\r\n]{1,60}】",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DateLineRegex = new Regex(
            @"^\[\d+年[^\]\r\n]{1,60}\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RecallItemTitleRegex = new Regex(
            @"^\d+#标题：",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DailySummaryLineRegex = new Regex(
            @"^-\s*第\d+日：[^：:\r\n]{1,60}：",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NumberedSubItemStartRegex = new Regex(
            @"^\d+\.\s",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NumberedPrefixStripRegex = new Regex(
            @"^\d+\.\s*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MatchMetaStripRegex = new Regex(
            @"（匹配分：[^）\r\n]*）",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RecentDialogueLineRegex = new Regex(
            @"^-\s*(?:-\s*)?第\d+日：[^：:\r\n]{1,60}：\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FactQuotePrefixRegex = new Regex(
            @"^-\s*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly string[] AlwaysKeepTailPrefixes =
        {
            "【当前动作】",
            "[AFSOCIAL",
            "[PLAYER_REPLIES]",
            "[/PLAYER_REPLIES]",
            "【附加规则:",
            "【信任动态提示】",
            "【资产交易",
            "【固定资产",
            "【说明】",
            "【当前招募",
            "【你当前可转移",
            "【由于你对阿卡戎",
            "【本地可征召者",
            "【朱蒂拉携带",
            "【婚姻规则】",
            "【婚姻身份事实】",
            "【阿卡戎家族可婚配",
            "【对方家族可婚配",
            "【你们两家的现有婚姻",
            "【回忆的较早对话】",
            "【场景行为规则】",
            "【带路与传唤",
            "【场景跟随】",
            "【队内资源共享",
            "【上下级关系】"
        };

        private static readonly string[] NumberedHoistablePrefixes =
        {
            "【人物】",
            "【家族】",
            "【地点】",
            "【附近可见部队】",
            "【王国】"
        };

        private sealed class Section
        {
            public string Header;
            public string Body;
        }

        private sealed class SessionBaseline
        {
            public string Key;
            public string HoistedText;
            public int HoistedBytes;
            public int BaselineHistCount;
            public string BaselineHistFingerprint;
            public bool HistoryAdvanced;
            public HashSet<string> HoistedSectionNorms;
            public Dictionary<string, HashSet<string>> HoistedSubItems;
            public HashSet<string> HoistedRuntimeLineNorms;
            public HashSet<string> HoistedLines;
            public DateTime LastUsedUtc;
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, SessionBaseline> _sessions = new Dictionary<string, SessionBaseline>(StringComparer.Ordinal);

        public static bool IsSupportedChannel(string channel)
        {
            return string.Equals(channel, "native", StringComparison.Ordinal) ||
                   string.Equals(channel, "native_chat_only", StringComparison.Ordinal) ||
                   string.Equals(channel, "scene", StringComparison.Ordinal);
        }

        public TailSlimOutcome Process(
            IReadOnlyList<TailSlimInputMessage> input,
            string channel,
            long generation,
            int sessionId,
            string actor,
            DateTime utcNow)
        {
            if (input == null)
            {
                throw new ArgumentNullException(nameof(input));
            }

            if (!IsSupportedChannel(channel) ||
                input.Count < 2 ||
                !string.Equals(input[0].Role, "system", StringComparison.Ordinal) ||
                !string.Equals(input[input.Count - 1].Role, "user", StringComparison.Ordinal))
            {
                return Passthrough(input, "unsupported");
            }

            int lastAsstIdx = -1;
            for (int i = input.Count - 1; i >= 1; i--)
            {
                if (string.Equals(input[i].Role, "assistant", StringComparison.Ordinal))
                {
                    lastAsstIdx = i;
                    break;
                }
            }

            int tailStart = lastAsstIdx >= 0 ? lastAsstIdx + 1 : 1;
            if (tailStart >= input.Count)
            {
                return Passthrough(input, "no_tail");
            }

            for (int i = tailStart; i < input.Count; i++)
            {
                if (!string.Equals(input[i].Role, "user", StringComparison.Ordinal))
                {
                    return Passthrough(input, "non_user_tail");
                }
            }

            var tailBuilder = new StringBuilder();
            int originalTailBytes = 0;
            for (int i = tailStart; i < input.Count; i++)
            {
                string part = (input[i].Content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                originalTailBytes += Encoding.UTF8.GetByteCount(input[i].Content ?? string.Empty);
                if (part.Length > 0)
                {
                    if (tailBuilder.Length > 0)
                    {
                        tailBuilder.Append("\n\n");
                    }
                    tailBuilder.Append(part);
                }
            }

            bool smallTail = originalTailBytes < MinTailBytesToOptimize;
            List<Section> sections = smallTail ? null : ParseSections(tailBuilder.ToString());
            string skipReason = smallTail ? "small_tail" : sections.Count < 2 ? "single_block" : null;
            int histCount = tailStart - 1;

            string systemSha = ComputeSha256Hex(input[0].Content ?? string.Empty);
            string sessionKey = string.Concat(
                channel ?? string.Empty, "\0",
                generation.ToString(), "\0",
                sessionId.ToString(), "\0",
                actor ?? string.Empty, "\0",
                systemSha);

            lock (_gate)
            {
                SessionBaseline baseline;
                bool hasBaseline = _sessions.TryGetValue(sessionKey, out baseline);
                if (!hasBaseline && skipReason != null)
                {
                    return Passthrough(input, skipReason, originalTailBytes);
                }

                string histFingerprint = !hasBaseline ||
                    (!baseline.HistoryAdvanced && histCount == baseline.BaselineHistCount)
                    ? GetHistoryFingerprint(input, tailStart)
                    : null;
                bool isBaselineTurn = !hasBaseline ||
                    (!baseline.HistoryAdvanced && histFingerprint != null &&
                     string.Equals(histFingerprint, baseline.BaselineHistFingerprint, StringComparison.Ordinal));

                if (skipReason != null)
                {
                    if (isBaselineTurn)
                    {
                        _sessions.Remove(sessionKey);
                    }
                    TailSlimOutcome result = Passthrough(input, skipReason, originalTailBytes);
                    if (!isBaselineTurn)
                    {
                        baseline.HistoryAdvanced = true;
                        baseline.LastUsedUtc = utcNow;
                        if (baseline.HoistedBytes > 0)
                        {
                            result.Mode = "PrefixOnly:" + skipReason;
                            result.Modified = true;
                            result.HoistedBytes = baseline.HoistedBytes;
                            InsertHoistedPair(result.Messages, baseline.HoistedText);
                        }
                    }
                    return result;
                }

                var history = new List<object>(histCount);
                var historyLines = new HashSet<string>(StringComparer.Ordinal);
                var clippedHistory = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 1; i < tailStart; i++)
                {
                    TailSlimInputMessage message = input[i];
                    history.Add(message.OriginalObject ?? new SlimMessage(message.Role, message.Content));
                    AddComparableLines(historyLines, message.Content, clippedHistory);
                }
                if (isBaselineTurn)
                {
                    baseline = BuildBaseline(sessionKey, sections, historyLines, clippedHistory, histCount, histFingerprint, utcNow, out string slimTailText);
                    _sessions[sessionKey] = baseline;
                    TrimSessions(sessionKey);
                    return AssembleResult(input[0], baseline.HoistedText, baseline.HoistedBytes, history, slimTailText, originalTailBytes, hasBaseline ? "BaselineRetry" : "Baseline");
                }
                else
                {
                    baseline.HistoryAdvanced = true;
                    baseline.LastUsedUtc = utcNow;
                    string slimTailText = BuildDeltaTail(baseline, sections, historyLines, clippedHistory);
                    return AssembleResult(input[0], baseline.HoistedText, baseline.HoistedBytes, history, slimTailText, originalTailBytes, "Delta");
                }
            }
        }

        private static TailSlimOutcome AssembleResult(
            TailSlimInputMessage systemMsg,
            string hoistedText,
            int hoistedBytes,
            List<object> historyObjs,
            string slimTailText,
            int originalTailBytes,
            string mode)
        {
            var result = new List<object>(historyObjs.Count + 4);
            result.Add(systemMsg.OriginalObject ?? new SlimMessage(systemMsg.Role, systemMsg.Content));

            if (!string.IsNullOrWhiteSpace(hoistedText))
            {
                InsertHoistedPair(result, hoistedText);
            }

            for (int i = 0; i < historyObjs.Count; i++)
            {
                result.Add(historyObjs[i]);
            }

            string finalTail = string.IsNullOrWhiteSpace(slimTailText) ? " " : slimTailText;
            result.Add(new SlimMessage("user", finalTail));

            return new TailSlimOutcome
            {
                Modified = true,
                Mode = mode,
                Messages = result,
                OriginalTailBytes = originalTailBytes,
                SlimTailBytes = Encoding.UTF8.GetByteCount(finalTail),
                HoistedBytes = hoistedBytes
            };
        }

        private static void InsertHoistedPair(List<object> messages, string hoistedText)
        {
            messages.Insert(1, new SlimMessage("user", hoistedText));
            messages.Insert(2, new SlimMessage("assistant", HoistedAssistantAck));
        }

        private static string GetHistoryFingerprint(IReadOnlyList<TailSlimInputMessage> input, int tailStart)
        {
            var fingerprint = new StringBuilder();
            for (int i = 1; i < tailStart; i++)
            {
                TailSlimInputMessage message = input[i];
                fingerprint.Append(message.Role).Append(':').Append(message.Content.Length).Append(':')
                    .Append(ComputeSha256Hex(message.Content)).Append(';');
            }
            return fingerprint.ToString();
        }

        private static SessionBaseline BuildBaseline(
            string sessionKey,
            List<Section> sections,
            HashSet<string> historyLines,
            HashSet<string> clippedHistory,
            int histCount,
            string histFingerprint,
            DateTime utcNow,
            out string slimTailText)
        {
            var hoistedSectionNorms = new HashSet<string>(StringComparer.Ordinal);
            var hoistedSubItems = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var hoistedRuntimeLines = new HashSet<string>(StringComparer.Ordinal);
            var seenInTurn = new HashSet<string>(StringComparer.Ordinal);
            var hoistedLines = new HashSet<string>(StringComparer.Ordinal);

            var hoistParts = new List<string>();
            var tailParts = new List<string>();
            var deferredRecent = new List<Section>();
            var deferredFacts = new List<Section>();

            for (int i = 0; i < sections.Count; i++)
            {
                Section sec = sections[i];
                if (string.IsNullOrWhiteSpace(sec.Body))
                {
                    continue;
                }

                if (sec.Header.StartsWith("【最近对话】", StringComparison.Ordinal))
                {
                    deferredRecent.Add(sec);
                    continue;
                }

                if (sec.Header.StartsWith("【任务/约定/秘密/冲突】", StringComparison.Ordinal))
                {
                    deferredFacts.Add(sec);
                    continue;
                }

                // Standalone AF runtime memory header without body is dropped; its sub-blocks are handled individually
                if (string.Equals(sec.Body.Trim(), "【AF运行时记忆与语义召回】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "【记忆包】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "【AF_STATUS_LITE_END】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "你想起之前的对话与互动", StringComparison.Ordinal))
                {
                    continue;
                }

                string norm = NormalizeWhitespace(sec.Body);
                if (!seenInTurn.Add(norm))
                {
                    continue;
                }

                // Check if this is a daily summary line repeating an already-seen recall item body
                if (DailySummaryLineRegex.IsMatch(sec.Header))
                {
                    string bodyNoPrefix = DailySummaryLineRegex.Replace(sec.Body, string.Empty).Trim();
                    string line = NormalizeWhitespace(bodyNoPrefix);
                    if (line.Length >= 16 && (hoistedLines.Contains(line) || historyLines.Contains(line)))
                    {
                        continue;
                    }
                }

                // Runtime context block starting with "你身上穿着常服" or "现在的时间是"
                if (IsRuntimeContextHeader(sec.Header))
                {
                    SplitRuntimeContextLines(sec.Body, out List<string> rtHoist, out List<string> rtTail);
                    if (rtHoist.Count > 0)
                    {
                        for (int r = 0; r < rtHoist.Count; r++)
                        {
                            hoistedRuntimeLines.Add(NormalizeWhitespace(rtHoist[r]));
                        }
                        string joinedHoist = string.Join("\n", rtHoist);
                        hoistParts.Add(joinedHoist);
                        AddComparableLines(hoistedLines, joinedHoist);
                    }
                    if (rtTail.Count > 0)
                    {
                        tailParts.Add(string.Join("\n", rtTail));
                    }
                    continue;
                }

                if (ShouldAlwaysKeepTail(sec.Header))
                {
                    tailParts.Add(sec.Body);
                    continue;
                }

                if (IsNumberedHoistable(sec.Header))
                {
                    SplitNumberedBlock(sec.Body, out string blockHdr, out List<string> items);
                    if (items.Count > 0)
                    {
                        HashSet<string> set;
                        if (!hoistedSubItems.TryGetValue(blockHdr, out set))
                        {
                            set = new HashSet<string>(StringComparer.Ordinal);
                            hoistedSubItems[blockHdr] = set;
                        }
                        for (int j = 0; j < items.Count; j++)
                        {
                            set.Add(NormalizeNumberedSubItem(items[j]));
                        }
                        hoistParts.Add(sec.Body);
                        AddComparableLines(hoistedLines, sec.Body);
                        continue;
                    }
                }

                hoistedSectionNorms.Add(norm);
                hoistParts.Add(sec.Body);
                AddComparableLines(hoistedLines, sec.Body);
            }

            historyLines.UnionWith(hoistedLines);

            for (int i = 0; i < deferredRecent.Count; i++)
            {
                string filtered = FilterRecentDialogue(deferredRecent[i].Body, historyLines, clippedHistory);
                if (!string.IsNullOrWhiteSpace(filtered))
                {
                    string norm = NormalizeWhitespace(filtered);
                    if (hoistedSectionNorms.Add(norm))
                    {
                        hoistParts.Add(filtered);
                        AddComparableLines(hoistedLines, filtered);
                    }
                }
            }

            historyLines.UnionWith(hoistedLines);
            for (int i = 0; i < deferredFacts.Count; i++)
            {
                string filtered = FilterFactMemory(deferredFacts[i].Body, historyLines, clippedHistory);
                if (!string.IsNullOrWhiteSpace(filtered))
                {
                    string norm = NormalizeWhitespace(filtered);
                    if (hoistedSectionNorms.Add(norm))
                    {
                        hoistParts.Add(filtered);
                        AddComparableLines(hoistedLines, filtered);
                    }
                }
            }

            string hoistedText = hoistParts.Count > 0
                ? HoistedHeader + "\n\n" + string.Join("\n\n", hoistParts)
                : string.Empty;

            slimTailText = string.Join("\n\n", tailParts);

            return new SessionBaseline
            {
                Key = sessionKey,
                HoistedText = hoistedText,
                HoistedBytes = Encoding.UTF8.GetByteCount(hoistedText),
                BaselineHistCount = histCount,
                BaselineHistFingerprint = histFingerprint,
                HoistedSectionNorms = hoistedSectionNorms,
                HoistedSubItems = hoistedSubItems,
                HoistedRuntimeLineNorms = hoistedRuntimeLines,
                HoistedLines = hoistedLines,
                LastUsedUtc = utcNow
            };
        }

        private static string BuildDeltaTail(
            SessionBaseline baseline,
            List<Section> sections,
            HashSet<string> historyLines,
            HashSet<string> clippedHistory)
        {
            historyLines.UnionWith(baseline.HoistedLines);
            var seenInTurn = new HashSet<string>(StringComparer.Ordinal);
            var tailParts = new List<string>();

            for (int i = 0; i < sections.Count; i++)
            {
                Section sec = sections[i];
                if (string.IsNullOrWhiteSpace(sec.Body))
                {
                    continue;
                }

                if (sec.Header.StartsWith("【最近对话】", StringComparison.Ordinal))
                {
                    string filtered = FilterRecentDialogue(sec.Body, historyLines, clippedHistory);
                    if (!string.IsNullOrWhiteSpace(filtered))
                    {
                        tailParts.Add(filtered);
                    }
                    continue;
                }

                if (sec.Header.StartsWith("【任务/约定/秘密/冲突】", StringComparison.Ordinal))
                {
                    string filtered = FilterFactMemory(sec.Body, historyLines, clippedHistory);
                    if (!string.IsNullOrWhiteSpace(filtered))
                    {
                        tailParts.Add(filtered);
                    }
                    continue;
                }

                if (string.Equals(sec.Body.Trim(), "【AF运行时记忆与语义召回】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "【记忆包】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "【AF_STATUS_LITE_END】", StringComparison.Ordinal) ||
                    string.Equals(sec.Body.Trim(), "你想起之前的对话与互动", StringComparison.Ordinal))
                {
                    continue;
                }

                string norm = NormalizeWhitespace(sec.Body);
                if (!seenInTurn.Add(norm))
                {
                    continue;
                }

                if (DailySummaryLineRegex.IsMatch(sec.Header))
                {
                    string bodyNoPrefix = DailySummaryLineRegex.Replace(sec.Body, string.Empty).Trim();
                    string line = NormalizeWhitespace(bodyNoPrefix);
                    if (line.Length >= 16 && historyLines.Contains(line))
                    {
                        continue;
                    }
                }

                if (IsRuntimeContextHeader(sec.Header))
                {
                    string[] lines = sec.Body.Split('\n');
                    var rtTail = new List<string>();
                    for (int r = 0; r < lines.Length; r++)
                    {
                        string line = lines[r].TrimEnd();
                        if (string.IsNullOrWhiteSpace(line))
                        {
                            continue;
                        }
                        if (!baseline.HoistedRuntimeLineNorms.Contains(NormalizeWhitespace(line)))
                        {
                            rtTail.Add(line);
                        }
                    }
                    if (rtTail.Count > 0)
                    {
                        tailParts.Add(string.Join("\n", rtTail));
                    }
                    continue;
                }

                if (ShouldAlwaysKeepTail(sec.Header))
                {
                    tailParts.Add(sec.Body);
                    AddComparableLines(historyLines, sec.Body);
                    continue;
                }

                if (baseline.HoistedSectionNorms.Contains(norm))
                {
                    continue;
                }

                if (IsNumberedHoistable(sec.Header))
                {
                    SplitNumberedBlock(sec.Body, out string blockHdr, out List<string> items);
                    HashSet<string> known;
                    if (items.Count > 0 && baseline.HoistedSubItems.TryGetValue(blockHdr, out known))
                    {
                        var diffItems = new List<string>();
                        for (int j = 0; j < items.Count; j++)
                        {
                            if (!known.Contains(NormalizeNumberedSubItem(items[j])))
                            {
                                diffItems.Add(items[j]);
                            }
                        }
                        if (diffItems.Count > 0)
                        {
                            tailParts.Add(blockHdr + "\n" + string.Join("\n", diffItems));
                            AddComparableLines(historyLines, string.Join("\n", diffItems));
                        }
                        continue;
                    }
                }

                tailParts.Add(sec.Body);
                AddComparableLines(historyLines, sec.Body);
            }

            return string.Join("\n\n", tailParts);
        }

        private static List<Section> ParseSections(string text)
        {
            string[] lines = text.Split('\n');
            var sections = new List<Section>();
            string currentHeader = string.Empty;
            var currentLines = new List<string>();

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                string trimmed = line.TrimStart();
                bool insideBulletSection =
                    currentHeader.StartsWith("【最近对话】", StringComparison.Ordinal) ||
                    currentHeader.StartsWith("【任务/约定/秘密/冲突】", StringComparison.Ordinal);

                if (IsSectionBoundary(trimmed, allowDailySummaryBoundary: !insideBulletSection))
                {
                    if (currentLines.Count > 0)
                    {
                        string body = string.Join("\n", currentLines).Trim();
                        if (body.Length > 0)
                        {
                            sections.Add(new Section { Header = currentHeader, Body = body });
                        }
                    }
                    currentHeader = trimmed;
                    currentLines = new List<string> { line };
                }
                else
                {
                    currentLines.Add(line);
                }
            }

            if (currentLines.Count > 0)
            {
                string body = string.Join("\n", currentLines).Trim();
                if (body.Length > 0)
                {
                    sections.Add(new Section { Header = currentHeader, Body = body });
                }
            }

            return sections;
        }

        private static bool IsSectionBoundary(string trimmedLine, bool allowDailySummaryBoundary)
        {
            if (string.IsNullOrEmpty(trimmedLine))
            {
                return false;
            }
            if (trimmedLine.StartsWith("你想起之前的对话与互动", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("[以下为系统附带", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("[AFSOCIAL", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("[PLAYER_REPLIES]", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("[/PLAYER_REPLIES]", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("你身上穿着常服", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("现在的时间是", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("你未率领部队", StringComparison.Ordinal))
            {
                return true;
            }

            if (BracketHeaderRegex.IsMatch(trimmedLine) ||
                DateLineRegex.IsMatch(trimmedLine) ||
                RecallItemTitleRegex.IsMatch(trimmedLine))
            {
                return true;
            }

            if (allowDailySummaryBoundary && DailySummaryLineRegex.IsMatch(trimmedLine))
            {
                return true;
            }

            return false;
        }

        private static bool IsRuntimeContextHeader(string header)
        {
            return header.StartsWith("你身上穿着常服", StringComparison.Ordinal) ||
                   header.StartsWith("现在的时间是", StringComparison.Ordinal) ||
                   header.StartsWith("你未率领部队", StringComparison.Ordinal);
        }

        private static void SplitRuntimeContextLines(string body, out List<string> hoistLines, out List<string> tailLines)
        {
            hoistLines = new List<string>();
            tailLines = new List<string>();
            string[] lines = body.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                if (line.StartsWith("现在的时间是", StringComparison.Ordinal) ||
                    line.StartsWith("你面前站着", StringComparison.Ordinal) ||
                    line.IndexOf("私人好感", StringComparison.Ordinal) >= 0 ||
                    line.IndexOf("综合信任", StringComparison.Ordinal) >= 0)
                {
                    tailLines.Add(line);
                }
                else
                {
                    hoistLines.Add(line);
                }
            }
        }

        private static bool ShouldAlwaysKeepTail(string header)
        {
            if (DateLineRegex.IsMatch(header))
            {
                // AFEF facts inside [1084年...｜AFEF] are past events; keep only non-AFEF (real dialogue lines) in tail
                return header.IndexOf("｜AFEF]", StringComparison.Ordinal) < 0;
            }
            for (int i = 0; i < AlwaysKeepTailPrefixes.Length; i++)
            {
                if (header.StartsWith(AlwaysKeepTailPrefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsNumberedHoistable(string header)
        {
            for (int i = 0; i < NumberedHoistablePrefixes.Length; i++)
            {
                if (header.StartsWith(NumberedHoistablePrefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void SplitNumberedBlock(string body, out string header, out List<string> items)
        {
            string[] lines = body.Split('\n');
            header = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            items = new List<string>();
            var cur = new List<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (NumberedSubItemStartRegex.IsMatch(line.TrimStart()))
                {
                    if (cur.Count > 0)
                    {
                        items.Add(string.Join("\n", cur).Trim());
                    }
                    cur = new List<string> { line };
                }
                else if (cur.Count > 0)
                {
                    cur.Add(line);
                }
            }
            if (cur.Count > 0)
            {
                items.Add(string.Join("\n", cur).Trim());
            }
        }

        private static string NormalizeNumberedSubItem(string item)
        {
            string[] lines = item.Split('\n');
            if (lines.Length == 0)
            {
                return string.Empty;
            }
            string first = NumberedPrefixStripRegex.Replace(lines[0], string.Empty);
            first = MatchMetaStripRegex.Replace(first, string.Empty).Trim();
            lines[0] = first;
            return NormalizeWhitespace(string.Join("\n", lines));
        }

        private static string FilterRecentDialogue(string body, HashSet<string> knownLines, HashSet<string> clippedHistory)
        {
            string[] lines = body.Split('\n');
            if (lines.Length <= 1)
            {
                return string.Empty;
            }

            var kept = new List<string>();
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                Match m = RecentDialogueLineRegex.Match(line);
                if (m.Success)
                {
                    string quote = NormalizeWhitespace(m.Groups[1].Value);
                    if (quote.Length >= 8 && (knownLines.Contains(quote) || clippedHistory.Contains(quote)))
                    {
                        continue;
                    }
                }
                kept.Add(line);
            }

            if (kept.Count == 0)
            {
                return string.Empty;
            }
            return lines[0].Trim() + "\n" + string.Join("\n", kept);
        }

        private static string FilterFactMemory(string body, HashSet<string> knownLines, HashSet<string> clippedHistory)
        {
            string[] lines = body.Split('\n');
            if (lines.Length <= 1)
            {
                return string.Empty;
            }

            var outLines = new List<string> { lines[0].Trim() };
            string curCat = null;
            var catLines = new List<string>();

            void FlushCat()
            {
                if (curCat != null && catLines.Count > 0)
                {
                    outLines.Add(curCat);
                    outLines.AddRange(catLines);
                }
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                if (line == "任务：" || line == "约定：" || line == "秘密：" || line == "冲突：")
                {
                    FlushCat();
                    curCat = line;
                    catLines.Clear();
                    continue;
                }

                Match datedQuote = RecentDialogueLineRegex.Match(line);
                string quote = NormalizeWhitespace(datedQuote.Success
                    ? datedQuote.Groups[1].Value
                    : FactQuotePrefixRegex.Replace(line, string.Empty));
                if (quote.Length >= 12 && (knownLines.Contains(quote) || (datedQuote.Success && clippedHistory.Contains(quote))))
                {
                    continue;
                }
                if (curCat == null)
                {
                    outLines.Add(line);
                }
                else
                {
                    catLines.Add(line);
                }
            }

            FlushCat();
            return outLines.Count > 1 ? string.Join("\n", outLines) : string.Empty;
        }

        private void TrimSessions(string keepKey)
        {
            while (_sessions.Count > MaxSessions)
            {
                string oldestKey = null;
                DateTime oldestTime = DateTime.MaxValue;
                foreach (KeyValuePair<string, SessionBaseline> kv in _sessions)
                {
                    if (!string.Equals(kv.Key, keepKey, StringComparison.Ordinal) && kv.Value.LastUsedUtc < oldestTime)
                    {
                        oldestTime = kv.Value.LastUsedUtc;
                        oldestKey = kv.Key;
                    }
                }
                if (oldestKey == null)
                {
                    break;
                }
                _sessions.Remove(oldestKey);
            }
        }

        private static TailSlimOutcome Passthrough(IReadOnlyList<TailSlimInputMessage> input, string reason, int tailBytes = 0)
        {
            var list = new List<object>(input.Count);
            for (int i = 0; i < input.Count; i++)
            {
                list.Add(input[i].OriginalObject ?? new SlimMessage(input[i].Role, input[i].Content));
            }
            return new TailSlimOutcome
            {
                Modified = false,
                Mode = "Passthrough:" + reason,
                Messages = list,
                OriginalTailBytes = tailBytes,
                SlimTailBytes = tailBytes,
                HoistedBytes = 0
            };
        }

        private static void AddComparableLines(HashSet<string> knownLines, string text, HashSet<string> clippedHistory = null)
        {
            foreach (string rawLine in text.Split('\n'))
            {
                string line = NormalizeWhitespace(rawLine);
                if (line.Length == 0)
                {
                    continue;
                }
                knownLines.Add(line);
                Match quote = RecentDialogueLineRegex.Match(line);
                if (quote.Success)
                {
                    knownLines.Add(quote.Groups[1].Value);
                }
                Match date = DateLineRegex.Match(line);
                if (date.Success && date.Length < line.Length)
                {
                    string content = line.Substring(date.Length).TrimStart();
                    knownLines.Add(content);
                    if (clippedHistory == null)
                    {
                        continue;
                    }

                    int separator = date.Value.LastIndexOf('｜');
                    if (separator < 0)
                    {
                        continue;
                    }

                    string speaker = date.Value.Substring(separator + 1, date.Length - separator - 2);
                    string label = speaker == "AFEF" ? "【过往行为】" : "【" + speaker + "本轮言行】";
                    if (content.StartsWith(label, StringComparison.Ordinal))
                    {
                        content = content.Substring(label.Length).TrimStart();
                        knownLines.Add(content);
                    }
                    if (content.Length > StatusLiteQuoteLength && speaker != "AFEF")
                    {
                        clippedHistory.Add(content.Substring(0, StatusLiteQuoteLength).TrimEnd());
                    }
                }
            }
        }

        private static string NormalizeWhitespace(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(text.Length);
            bool inSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!inSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }
                    inSpace = true;
                }
                else
                {
                    sb.Append(c);
                    inSpace = false;
                }
            }
            if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
            {
                sb.Length--;
            }
            return sb.ToString();
        }

        private static string ComputeSha256Hex(string input)
        {
            using (SHA256 sha = SHA256.Create())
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
    }
}
