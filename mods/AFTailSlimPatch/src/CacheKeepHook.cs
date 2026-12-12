using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;

namespace AFTailSlimPatch
{
    internal enum CacheKeepInstallStatus
    {
        Installed,
        AlreadyInstalled,
        DisabledByOff,
        SkippedLegacyMounted,
        SkippedContractMismatch
    }

    /// <summary>单轮诊断信息，供 Prefix/Postfix 合并成一行日志。</summary>
    internal sealed class Diag
    {
        internal string Actor;
        internal bool HadSession;
        internal bool RevisionChanged;
        internal bool HistoryNotSubset;
        internal int PrevHistoryCount;
        internal int SysLen;
        internal int PrevSysLen;
        internal string SysHash;
        internal bool SystemChanged;
        internal bool Applied;
    }

    /// <summary>
    /// AF 前缀缓存保活补丁（迁移自 AFCacheKeepPatch v1.0.0）
    ///
    /// 在 ConversationPromptCacheStore.Begin 执行前，仅处理已提交历史的 actor：
    /// 把 Revisions 对齐成本轮 revision、清空上一轮历史集合（令子集判定恒真）、LastUse 续期（绕过 TTL 淘汰），
    /// 从而在日内记忆压缩/滑窗裁剪后仍走 snapshot_replace 复用冻结的 system 消息。
    /// </summary>
    internal static class CacheKeepHook
    {
        public const string Owner = "AFTailSlimPatch.CacheKeep.v1_0";
        public const string LegacyOwner = "afcachekeeppatch";

        private static readonly Harmony Patcher = new Harmony(Owner);
        private static Action<string> _log;
        private static MethodInfo _patchedBeginMethod;

        public static CacheKeepInstallStatus Install(Assembly afAssembly, Action<string> log)
        {
            if (afAssembly == null)
            {
                throw new ArgumentNullException(nameof(afAssembly));
            }
            _log = log ?? throw new ArgumentNullException(nameof(log));

            Type storeType = afAssembly.GetType("AnimusForge.ConversationPromptCacheStore", throwOnError: false);
            if (storeType == null)
            {
                Log("[CacheKeep] [SKIP] AnimusForge.ConversationPromptCacheStore 未找到（AF 版本可能已变动）");
                return CacheKeepInstallStatus.SkippedContractMismatch;
            }

            Type msgType = afAssembly.GetType("AnimusForge.PromptCacheMessage", throwOnError: false);
            Type textType = afAssembly.GetType("AnimusForge.PromptCacheText", throwOnError: false);
            Type leaseType = afAssembly.GetType("AnimusForge.ConversationPromptCacheStore+Lease", throwOnError: false);
            if (msgType == null || textType == null || leaseType == null)
            {
                Log("[CacheKeep] [SKIP] AnimusForge 缓存契约类型（PromptCacheMessage / PromptCacheText / Lease）缺失");
                return CacheKeepInstallStatus.SkippedContractMismatch;
            }

            Type listMsgType = typeof(List<>).MakeGenericType(msgType);
            Type[] expectedParams =
            {
                typeof(long),
                typeof(string),
                typeof(string),
                listMsgType,
                typeof(string),
                textType,
                typeof(int),
                typeof(int),
                typeof(DateTime),
                typeof(bool)
            };

            MethodInfo beginMethod = storeType.GetMethod(
                "Begin",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                expectedParams,
                null);

            if (beginMethod == null || beginMethod.ReturnType != leaseType)
            {
                Log("[CacheKeep] [SKIP] ConversationPromptCacheStore.Begin 十参数签名不符合现役契约");
                return CacheKeepInstallStatus.SkippedContractMismatch;
            }

            Patches existing = Harmony.GetPatchInfo(beginMethod);
            if (existing != null && (HasOwner(existing.Prefixes, LegacyOwner) || HasOwner(existing.Postfixes, LegacyOwner)))
            {
                Log("[CacheKeep] [SKIP] 检测到旧版 AFCacheKeepPatch (owner=" + LegacyOwner + ") 已挂载，跳过本版挂载以避免双挂，且卸载时不移除旧版补丁");
                return CacheKeepInstallStatus.SkippedLegacyMounted;
            }

            bool hasPrefix = existing != null && HasOwner(existing.Prefixes, Owner);
            bool hasPostfix = existing != null && HasOwner(existing.Postfixes, Owner);
            if (hasPrefix && hasPostfix)
            {
                _patchedBeginMethod = beginMethod;
                Log("[CacheKeep] hook_already_installed target=ConversationPromptCacheStore.Begin owner=" + Owner);
                return CacheKeepInstallStatus.AlreadyInstalled;
            }

            HarmonyMethod prefix = hasPrefix ? null : new HarmonyMethod(typeof(CacheKeepHook), nameof(Prefix));
            HarmonyMethod postfix = hasPostfix ? null : new HarmonyMethod(typeof(CacheKeepHook), nameof(Postfix));
            Patcher.Patch(beginMethod, prefix: prefix, postfix: postfix);
            _patchedBeginMethod = beginMethod;

            Log("[CacheKeep] hook_installed target=ConversationPromptCacheStore.Begin owner=" + Owner);
            return CacheKeepInstallStatus.Installed;
        }

        public static void Uninstall()
        {
            MethodInfo target = _patchedBeginMethod;
            _patchedBeginMethod = null;
            if (target != null)
            {
                Patcher.Unpatch(target, HarmonyPatchType.All, Owner);
            }
        }

        private static bool HasOwner(IEnumerable<Patch> patches, string owner)
        {
            if (patches == null)
            {
                return false;
            }
            foreach (Patch p in patches)
            {
                if (string.Equals(p.owner, owner, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        internal static void Prefix(object __instance, object[] __args, out Diag __state)
        {
            __state = null;
            try
            {
                if (__instance == null || __args == null || __args.Length != 10
                    || !(__args[0] is long generation) || !(__args[1] is string key)
                    || !(__args[2] is string actor) || !(__args[8] is DateTime now)
                    || !(__args[9] is bool sceneTranscript))
                {
                    throw new InvalidOperationException("ConversationPromptCacheStore.Begin 参数与保活契约不符。");
                }

                if (!(__args[3] is IList list) || list.Count < 2) return;
                object first = list[0];
                object last = list[list.Count - 1];
                if (first == null || last == null
                    || ReadStr(first.GetType(), "Role", first) != "system"
                    || ReadStr(last.GetType(), "Role", last) != "user") return;

                string content = ReadStr(first.GetType(), "Content", first);
                string revision = ReadStr(first.GetType(), "Revision", first);
                if (content == null || revision == null)
                {
                    throw new InvalidOperationException("PromptCacheMessage 缺少有效的 Content 或 Revision。");
                }
                var d = new Diag { Actor = actor, SysLen = content.Length, SysHash = ShortHash(content) };
                __state = d;
                string globalRule = __args[4] as string;
                bool shared = sceneTranscript
                    && !string.IsNullOrWhiteSpace(globalRule)
                    && content.IndexOf(globalRule, StringComparison.Ordinal) >= 0;
                if (sceneTranscript && !shared) key = key + "\nactor:" + actor;

                Type storeType = __instance.GetType();
                object gate = ReadField(storeType, "_gate", __instance);
                if (gate == null)
                {
                    throw new MissingFieldException(storeType.FullName, "_gate");
                }

                lock (gate)
                {
                    if (!(ReadField(storeType, "_generation", __instance) is long currentGeneration)
                        || !(ReadField(storeType, "_sessions", __instance) is IDictionary sessions))
                    {
                        throw new InvalidOperationException("ConversationPromptCacheStore 的世代或会话表与保活契约不符。");
                    }
                    if (currentGeneration != generation || !sessions.Contains(key)) return;
                    object session = sessions[key];
                    Type sessionType = session.GetType();
                    d.HadSession = true;

                    if (!(ReadField(sessionType, "Revisions", session) is IDictionary revisions)
                        || !(ReadField(sessionType, "Histories", session) is IDictionary histories))
                    {
                        throw new InvalidOperationException("会话的 Revisions 或 Histories 与保活契约不符。");
                    }

                    // 首轮 Begin 已建会话时，角色的两条记录仍要等 Commit 一起写入。
                    if (!revisions.Contains(actor) && !histories.Contains(actor)) return;
                    if (!(revisions[actor] is string stored) || !(histories[actor] is IEnumerable history))
                    {
                        throw new InvalidOperationException("该角色的 Revisions 与 Histories 未成对提交。");
                    }

                    Type historyType = history.GetType();
                    MethodInfo clear = historyType.GetMethod("Clear", Type.EmptyTypes);
                    PropertyInfo count = historyType.GetProperty("Count");
                    FieldInfo lastUse = sessionType.GetField("LastUse",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (clear == null || count?.PropertyType != typeof(int) || lastUse?.FieldType != typeof(DateTime))
                    {
                        throw new InvalidOperationException("历史集合或会话 LastUse 与保活契约不符。");
                    }

                    object core = ReadField(sessionType, "Core", session);
                    string prevSystem = core == null ? null : ReadStr(core.GetType(), "SourceSystem", core);
                    d.PrevSysLen = prevSystem?.Length ?? 0;
                    d.SystemChanged = !string.Equals(prevSystem, content, StringComparison.Ordinal);
                    d.RevisionChanged = !string.Equals(stored, revision, StringComparison.Ordinal);
                    d.PrevHistoryCount = (int)count.GetValue(history);
                    d.HistoryNotSubset = !IsSubsetOfCurrentTurn(history, list);

                    clear.Invoke(history, null);
                    revisions[actor] = revision;
                    lastUse.SetValue(session, now);
                    d.Applied = true;
                }
            }
            catch (Exception e)
            {
                Log("[CacheKeep] [PREFIX-ERROR] " + e.Message);
            }
        }

        internal static void Postfix(object __result, Diag __state)
        {
            try
            {
                Diag d = __state;
                if (__result == null) return;

                Type lt = __result.GetType();
                string reason = ReadStr(lt, "Reason", __result) ?? "?";
                object warmObj = ReadField(lt, "Warm", __result);
                object sharedObj = ReadField(lt, "SharedChars", __result);
                object charsObj = ReadField(lt, "Chars", __result);

                string line = (d != null && !string.IsNullOrEmpty(d.Actor) ? d.Actor : "?")
                    + " reason=" + reason
                    + " warm=" + (warmObj is bool w && w ? "T" : "F")
                    + " shared=" + (sharedObj is int sc ? sc.ToString() : "?")
                    + " chars=" + (charsObj is int cc ? cc.ToString() : "?")
                    + " sys=" + (d != null ? d.SysLen + "B/" + d.SysHash : "?");

                if (d != null && d.HadSession)
                {
                    line += " rev_fix=" + (d.RevisionChanged ? "T" : "F")
                         + " hist_fix=" + (d.HistoryNotSubset ? "T" : "F")
                         + " sys_chg=" + (d.SystemChanged ? "T" : "F")
                         + " prevSys=" + d.PrevSysLen
                         + " prevHist=" + d.PrevHistoryCount
                         + " applied=" + (d.Applied ? "T" : "F");
                }

                Log("[CacheKeep] " + line);
            }
            catch { }
        }

        private static void Log(string message)
        {
            try
            {
                _log?.Invoke(message);
            }
            catch { }
        }

        private static bool IsSubsetOfCurrentTurn(IEnumerable prevSet, IList original)
        {
            var current = new HashSet<object>();
            for (int i = 0; i < original.Count; i++)
            {
                object m = original[i];
                if (m == null) continue;
                object hg = ReadField(m.GetType(), "HistoryGroup", m);
                if (hg is int group && group > 0)
                {
                    current.Add(m);
                }
            }

            foreach (object o in prevSet)
            {
                if (!current.Contains(o)) return false;
            }
            return true;
        }

        private static object ReadField(Type type, string name, object instance)
        {
            if (type == null || instance == null) return null;
            FieldInfo f = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return f?.GetValue(instance);
        }

        private static string ReadStr(Type type, string name, object instance)
        {
            return ReadField(type, name, instance) as string;
        }

        private static string ShortHash(string text)
        {
            if (string.IsNullOrEmpty(text)) return "empty";
            try
            {
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                    var sb = new StringBuilder(8);
                    for (int i = 0; i < 4; i++) sb.Append(hash[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "hash_error"; }
        }
    }
}
