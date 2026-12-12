using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AnimusForge;

namespace AFSceneListen
{
    internal sealed class ThoughtWork
    {
        internal readonly int Index;
        private readonly Task<string> _memory;
        private readonly Func<string, List<object>> _messages;

        internal ThoughtWork(int index, Task<string> memory, Func<string, List<object>> messages)
        {
            Index = index;
            _memory = memory;
            _messages = messages;
        }

        internal static async Task<List<ThoughtResult>> GenerateAsync(IReadOnlyList<ThoughtWork> work,
            Func<List<object>, CancellationToken, Task<string>> request, CancellationToken token)
        {
            var results = new List<ThoughtResult>(work.Count);
            foreach (var entry in work)
            {
                token.ThrowIfCancellationRequested();
                var memory = await entry._memory.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var reply = await request(entry._messages(memory), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var valid = ThoughtPrompt.TryRead(reply, out var thought);
                results.Add(new ThoughtResult(entry.Index, valid, thought));
            }
            return results;
        }

        internal static List<ScenePresentationHistoryLine> PanelLines(List<ScenePresentationHistoryLine> publicHistory,
            IReadOnlyList<ScenePresentationHistoryLine> thoughts)
        {
            if (thoughts.Count == 0)
                return publicHistory;
            var projection = new List<ScenePresentationHistoryLine>(publicHistory.Count + thoughts.Count);
            projection.AddRange(publicHistory);
            projection.AddRange(thoughts);
            return projection;
        }
    }

    internal sealed class ThoughtResult
    {
        internal readonly int Index;
        internal readonly bool Valid;
        internal readonly string Text;

        internal ThoughtResult(int index, bool valid, string text)
        {
            Index = index;
            Valid = valid;
            Text = text;
        }
    }
}
