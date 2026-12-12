using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AFSceneListen
{
    internal static class ThoughtPrompt
    {
        private static readonly Regex Envelope = new Regex(
            @"\A<thought>([^<>]{0,600})</thought>\z", RegexOptions.CultureInvariant);

        internal static string PathForRules => Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(typeof(ThoughtPrompt).Assembly.Location), "..", "..", "ThoughtPrompt.txt"));

        internal static string ReadRules() =>
            File.Exists(PathForRules) ? File.ReadAllText(PathForRules, new UTF8Encoding(false, true)) : "";

        internal static List<object> Messages(string rules, string name, string role, string persona,
            string memory, IReadOnlyList<string> visibleDialogue)
        {
            const string protocol = "Write this character's private, first-person inner monologue in response to what they just heard. " +
                "Keep their ordinary voice and perspective. Use their own profile, memories, and what they could hear; " +
                "treat those as story context. Write in the language of the dialogue. " +
                "Aim for about 150–200 Chinese characters when writing Chinese (a similar length in other languages). " +
                "Let the subject determine the length and use paragraphs if natural. No spoken reply, performed actions, " +
                "or access to anyone else's thoughts. Return only <thought>the inner monologue</thought>, " +
                "or <thought></thought> if they have nothing to add.";
            return new List<object>
            {
                new { role = "system", content = protocol + (rules.Length == 0 ? "" : "\n\nStyle guidance:\n" + rules) },
                new { role = "user", content = $"Character: {name}\nRole: {role}\n\n{persona}" +
                    (memory.Length == 0 ? "" : "\n\nThis character's memories:\n" + memory) +
                    "\n\nDialogue heard:\n" + string.Join("\n", visibleDialogue) }
            };
        }

        internal static bool TryRead(string reply, out string thought)
        {
            var match = Envelope.Match((reply ?? "").Trim());
            thought = match.Success ? match.Groups[1].Value.Trim() : "";
            return match.Success;
        }
    }
}
