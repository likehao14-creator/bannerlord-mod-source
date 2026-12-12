using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;

namespace AFTailSlimPatch
{
    internal static class PromptCacheHook
    {
        public const string Owner = "AFTailSlimPatch.v0_1";

        private static readonly Harmony Patcher = new Harmony(Owner);
        private static readonly TailSlimEngine Engine = new TailSlimEngine();
        private static readonly ConcurrentDictionary<Type, Func<object, string>[]> Accessors =
            new ConcurrentDictionary<Type, Func<object, string>[]>();

        private static Action<string> _log;
        private static MethodInfo _patchedBeginMethod;

        public static void Install(Assembly afAssembly, Action<string> log)
        {
            if (afAssembly == null)
            {
                throw new ArgumentNullException(nameof(afAssembly));
            }
            _log = log ?? throw new ArgumentNullException(nameof(log));

            Type cacheType = afAssembly.GetType("AnimusForge.ConversationPromptCache", throwOnError: false);
            if (cacheType == null)
            {
                throw new InvalidOperationException("未在 AnimusForge 程序集中找到类型：AnimusForge.ConversationPromptCache");
            }

            MethodInfo beginMethod = cacheType.GetMethod(
                "Begin",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                null,
                new[] { typeof(List<object>), typeof(string), typeof(long), typeof(int), typeof(string) },
                null);

            if (beginMethod == null || beginMethod.ReturnType == typeof(void))
            {
                throw new InvalidOperationException("AnimusForge.ConversationPromptCache.Begin 签名不符合契约。");
            }

            Patches existing = Harmony.GetPatchInfo(beginMethod);
            if (existing == null || !HasOwner(existing.Prefixes, Owner))
            {
                var prefix = new HarmonyMethod(typeof(PromptCacheHook), nameof(BeginPrefix))
                {
                    priority = Priority.First
                };
                Patcher.Patch(beginMethod, prefix: prefix);
            }

            _patchedBeginMethod = beginMethod;
            _log("hook_installed target=ConversationPromptCache.Begin");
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

        private static void BeginPrefix(ref List<object> messages, string channel, long generation, int sessionId, string actor)
        {
            if (messages == null || messages.Count < 2)
            {
                return;
            }

            if (!TailSlimEngine.IsSupportedChannel(channel))
            {
                return;
            }

            var input = new List<TailSlimInputMessage>(messages.Count);
            for (int i = 0; i < messages.Count; i++)
            {
                object item = messages[i];
                if (!TryReadRoleAndContent(item, out string role, out string content))
                {
                    throw new InvalidOperationException("ConversationPromptCache.Begin 消息元素无法读取 role/content，索引=" + i);
                }
                input.Add(new TailSlimInputMessage(role, content, item));
            }

            TailSlimOutcome outcome = Engine.Process(input, channel, generation, sessionId, actor, DateTime.UtcNow);
            if (outcome.Modified)
            {
                messages = outcome.Messages;
            }

            _log(string.Format(
                "channel={0} session={1} actor={2} mode={3} orig_tail_B={4} slim_tail_B={5} hoisted_B={6} saved_B={7} msgs_in={8} msgs_out={9}",
                channel,
                sessionId,
                actor ?? string.Empty,
                outcome.Mode,
                outcome.OriginalTailBytes,
                outcome.SlimTailBytes,
                outcome.HoistedBytes,
                outcome.RemovedBytes,
                input.Count,
                outcome.Messages.Count));
        }

        private static bool TryReadRoleAndContent(object message, out string role, out string content)
        {
            role = null;
            content = null;
            if (message == null)
            {
                return false;
            }

            if (message is SlimMessage slim)
            {
                role = slim.role;
                content = slim.content;
                return true;
            }

            if (message is IDictionary<string, object> dict)
            {
                if (!dict.TryGetValue("role", out object rObj) || !dict.TryGetValue("content", out object cObj))
                {
                    return false;
                }
                role = rObj as string;
                content = cObj as string;
                return role != null && content != null;
            }

            Func<object, string>[] pair = Accessors.GetOrAdd(message.GetType(), BuildAccessors);
            if (pair[0] == null || pair[1] == null)
            {
                return false;
            }
            role = pair[0](message);
            content = pair[1](message);
            return role != null && content != null;
        }

        private static Func<object, string>[] BuildAccessors(Type type)
        {
            var result = new Func<object, string>[2];
            string[][] names =
            {
                new[] { "role", "Role" },
                new[] { "content", "Content" }
            };

            for (int i = 0; i < 2; i++)
            {
                PropertyInfo prop = type.GetProperty(names[i][0]) ?? type.GetProperty(names[i][1]);
                if (prop != null && prop.PropertyType == typeof(string))
                {
                    ParameterExpression param = Expression.Parameter(typeof(object), "m");
                    result[i] = Expression.Lambda<Func<object, string>>(
                        Expression.Property(Expression.Convert(param, type), prop),
                        param).Compile();
                    continue;
                }

                FieldInfo field = type.GetField(names[i][0]) ?? type.GetField(names[i][1]);
                if (field != null && field.FieldType == typeof(string))
                {
                    ParameterExpression param = Expression.Parameter(typeof(object), "m");
                    result[i] = Expression.Lambda<Func<object, string>>(
                        Expression.Field(Expression.Convert(param, type), field),
                        param).Compile();
                }
            }

            return result;
        }
    }
}
