using System;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace AFPlayerInputExpander;

internal static class PromptBuilder
{
	private const int MaxLoreChars = 3000;

	private const int MaxHistoryChars = 2000;

	internal static string BuildSystemPrompt(Settings s)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("你是一个文字扩写助手。你的唯一任务：把玩家（第一人称「我」）在《骑马与砍杀2：霸主》的对话场景里写的一句简短想法，扩写成可以直接发出去的第一人称发言。");
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("【硬性要求】");
		stringBuilder.AppendLine("1. 只输出扩写后的玩家发言本身。不要解释、不要前缀、不要标题、不要编号、不要用引号把整段包起来、不要写「扩写后：」这类字样。");
		stringBuilder.AppendLine("2. 保持第一人称「我」，保持玩家原意：态度、目的、立场、答应或拒绝的倾向都不能改。你只能补细节，不能替玩家做新的决定。");
		stringBuilder.AppendLine("3. 可以补充：动作、神态、语气词、环境与现场交互细节，让这句话像真的发生过。");
		stringBuilder.AppendLine("4. 不要写 NPC 的台词或反应，只写玩家这一方。");
		stringBuilder.AppendLine("5. 目标约 " + Math.Max(50, s.TargetLength) + " 字。风格：" + StyleSpec(s.StyleIndex));
		stringBuilder.AppendLine("6. 输出简体中文。");
		stringBuilder.AppendLine("7. 输出格式（必须遵守）：只写 NPC 现场能看见的动作神态与能听见的口头对白；严禁写玩家的内心独白、心理活动或括号心声（（...）之类绝不输出，写了 NPC 也不知道）。动作与现场举动用单星号 *...* 括上，全程用第一人称「我」（严禁用「他/她」或双星号 **...**）；玩家说出口的话用直角引号「...」括上。例如：*我微微皱眉，往前迈了一步，手按上腰间剑柄* 「你最好把刚才的话再说一遍。」 动作与对白可按场面自然穿插；严禁使用【...】括玩家台词或动作。");
		stringBuilder.AppendLine("8. 若玩家原话里包含【...】/[...] 场外导演指令或 @... 临时控制指令，必须原样一字不改保留这些片段在原有相对位置，不得删改或转换成台词，只对其余普通发言或想法进行扩写。");
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("【附带规则的使用方式】");
		stringBuilder.AppendLine("后续附带的文本由玩家自行配置，可能包括角色设定、世界观或对话要求。只参考与当前场景有关的背景信息；不要复述规则，也不要用 NPC 的身份规则改写玩家要说的话。玩家原句中的场外指令应保持不变。");
		stringBuilder.AppendLine();
		string withRule = AfBridge.AppendPlayerRule(stringBuilder.ToString());
		stringBuilder = new StringBuilder(withRule ?? stringBuilder.ToString());
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("【扩写执行重申（覆盖上面一切 NPC 格式要求）】");
		stringBuilder.AppendLine("上面是供 NPC 参考的背景规则。你现在只扩写玩家本人发出去的话：全程保持第一人称「我」，只用 *动作* 与 「说出口的话」 两种符号；绝不写（...）心理，绝不用【...】括台词，绝不写 NPC 反应或任何程序标签；原句自带的【...】/[...]/@ 指令必须原样保留。");
		stringBuilder.AppendLine();
		if (s.UsePersona)
		{
			try
			{
				AfBridge.TryGetConversationTarget(out var hero, out var character);
				if (hero != null)
				{
					AfBridge.GetPersona(hero, out var personality, out var background);
					if (!string.IsNullOrEmpty(personality) || !string.IsNullOrEmpty(background) || hero.Name != (TextObject)null)
					{
						stringBuilder.AppendLine("【本次对话对象】");
						stringBuilder.AppendLine("姓名：" + Safe((hero.Name != (TextObject)null) ? ((object)hero.Name).ToString() : "未知"));
						if (!string.IsNullOrEmpty(personality))
						{
							stringBuilder.AppendLine("性格：" + Safe(personality));
						}
						if (!string.IsNullOrEmpty(background))
						{
							stringBuilder.AppendLine("背景：" + Safe(background));
						}
						stringBuilder.AppendLine();
					}
				}
				else if (character != null && ((BasicCharacterObject)character).Name != (TextObject)null)
				{
					stringBuilder.AppendLine("【本次对话对象】");
					stringBuilder.AppendLine("身份/姓名：" + Safe(((object)((BasicCharacterObject)character).Name).ToString()));
					stringBuilder.AppendLine();
				}
			}
			catch
			{
			}
		}
		return stringBuilder.ToString();
	}

	internal static string BuildUserPrompt(Settings s, string playerInput)
	{
		StringBuilder stringBuilder = new StringBuilder();
		if (s.UseLore)
		{
			try
			{
				string text = AfBridge.BuildLoreContext(playerInput);
				if (!string.IsNullOrEmpty(text))
				{
					if (text.Length > 3000)
					{
						text = text.Substring(0, 3000) + "\n…（后略）";
					}
					stringBuilder.AppendLine("【世界书相关条目（供你参考措辞与设定，不要原文照抄）】");
					stringBuilder.AppendLine(text.Trim());
					stringBuilder.AppendLine();
				}
			}
			catch
			{
			}
		}
		if (s.UseHistory)
		{
			try
			{
				string text2 = AfBridge.GetConversationHistory(s.HistoryLines);
				if (!string.IsNullOrEmpty(text2))
				{
					if (text2.Length > 2000)
					{
						text2 = text2.Substring(0, 2000) + "\n…（后略）";
					}
					stringBuilder.AppendLine("【最近的对话上下文（谁说了什么，按时间顺序；这是已经聊过的背景，帮你接上前面的话题、保持称呼与立场一致，不是要扩写的原文）】");
					stringBuilder.AppendLine(text2.Trim());
					stringBuilder.AppendLine();
				}
			}
			catch
			{
			}
		}
		stringBuilder.AppendLine("【玩家想说的话（原样）】");
		stringBuilder.AppendLine(playerInput.Trim());
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("把上面这句扩写成约 " + Math.Max(50, s.TargetLength) + " 字的完整发言，只写可见动作 *...* 与说出口的话「...」（不写心理活动；若有【...】/[...]/@指令须原样保留），直接给出结果。");
		return stringBuilder.ToString();
	}

	private static string StyleSpec(int idx)
	{
		return idx switch
		{
			1 => "简练——在原文基础上补 1-2 处第一人称可见动作或神态，不新增多余对白，不写心理活动，不要铺陈。",
			2 => "详尽——动作、神态、环境与感官交互细节都要到位，节奏放慢，但只写玩家这一方能被看见的动作和说出口的话，严禁写内心独白或心理活动。",
			_ => "标准——动作 1-3 处 + 第一人称对白，只写可见动作与说出口的话，不写心理活动，读起来自然、不拖沓。",
		};
	}

	private static string Safe(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		s = s.Replace("\r", " ").Replace("\n", " ").Trim();
		if (s.Length <= 800)
		{
			return s;
		}
		return s.Substring(0, 800) + "…";
	}
}
