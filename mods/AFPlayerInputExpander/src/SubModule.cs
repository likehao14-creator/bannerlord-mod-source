using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MCM.Abstractions;
using MCM.Abstractions.Base;
using MCM.Abstractions.Base.Global;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ImageIdentifiers;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AFPlayerInputExpander;

public class SubModule : MBSubModuleBase
{
	private sealed class DirectorToken
	{
		internal string Text;

		internal bool IsAtOrBeforeSpeech;
	}

	private static readonly object _lock = new object();

	private static bool _hasResult;

	private static long _resultSeq;

	private static string _resultText;

	private static string _resultError;

	private static bool _busy;

	private static DateTime _busySinceUtc;

	private static long _requestSeq;

	private static string _lastInput;

	private static string _pendingTargetKey;

	private static object _pendingOverlayToken;

	private static List<DirectorToken> _pendingDirectorTokens;

	private static bool _testPending;

	private static bool _fetchPending;

	private static bool _fetching;

	private static bool _modelsReady;

	private static string[] _models;

	private static string _modelsError;

	private static string _logPath;

	private static bool _announcedInit;

	private static readonly Regex BracketDirectorRegex = new Regex(@"[@＠]?(?:【[^【】]*】|\[[^\[\]]*\])", RegexOptions.Compiled);

	private static readonly Regex BareAtLineRegex = new Regex(@"(?:^|(?<=[\s。！？，；：]))[@＠][^\r\n]+", RegexOptions.Multiline | RegexOptions.Compiled);

	private static readonly Regex FenceLangRegex = new Regex(@"^(?:text|txt|md|markdown|plain|plaintext|json|yaml|xml)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	protected override void OnSubModuleLoad()
	{
		base.OnSubModuleLoad();
		try
		{
			Log("=== AFPlayerInputExpander v1.0.7 载入 ===");
			Log("AF 可用: " + AfBridge.Available + (AfBridge.Available ? "" : (" / 原因: " + AfBridge.InitError)));
		}
		catch (Exception ex)
		{
			Log("OnSubModuleLoad 异常: " + ex);
		}
	}

	protected override void OnSubModuleUnloaded()
	{
		Log("=== AFPlayerInputExpander 卸载 ===");
		base.OnSubModuleUnloaded();
	}

	protected override void OnApplicationTick(float dt)
	{
		base.OnApplicationTick(dt);
		try
		{
			Settings instance = GlobalSettings<Settings>.Instance;
			if (instance == null)
			{
				return;
			}
			if (!_announcedInit)
			{
				_announcedInit = true;
				if (instance.Debug)
				{
					Info("AF 玩家输入扩写已就绪" + (AfBridge.Available ? "" : ("（AF 未就绪：" + AfBridge.InitError + "）")));
				}
			}
			DrainResult();
			if (_testPending)
			{
				_testPending = false;
				RunConnectionTest();
			}
			if (_fetchPending)
			{
				TryRunFetchModels();
			}
			DrainModels();
			bool inputOpen = Campaign.Current != null && AfBridge.IsConversationInputOpen();
			if (_busy && !inputOpen)
			{
				_busy = false;
				_requestSeq++;
				Log("aborted in-flight expand: conversation input closed");
			}
			if (_busy && (DateTime.UtcNow - _busySinceUtc).TotalSeconds > (double)Math.Max(5, instance.TimeoutSeconds))
			{
				_busy = false;
				_requestSeq++;
				Info("扩写超时（" + instance.TimeoutSeconds + " 秒），已放弃");
				Log("timeout after " + instance.TimeoutSeconds + "s, input=" + Shorten(_lastInput));
			}
			if (instance.Enabled && !_busy && inputOpen && HotkeyPressed(instance.HotkeyIndex))
			{
				BeginExpand(instance);
			}
		}
		catch (Exception ex)
		{
			Log("OnApplicationTick 异常: " + ex);
		}
	}

	private static bool HotkeyPressed(int idx)
	{
		try
		{
			return idx switch
			{
				0 => Input.IsKeyPressed((InputKey)67),
				1 => Input.IsKeyPressed((InputKey)68),
				2 => Input.IsKeyPressed((InputKey)87),
				3 => Input.IsKeyDown((InputKey)56) && Input.IsKeyPressed((InputKey)34),
				4 => Input.IsKeyDown((InputKey)56) && Input.IsKeyPressed((InputKey)35),
				_ => Input.IsKeyPressed((InputKey)67),
			};
		}
		catch
		{
			return false;
		}
	}

	private static void AnalyzeDirectorTokens(string text, out bool isPureDirector, out List<DirectorToken> tokens)
	{
		tokens = new List<DirectorToken>();
		if (text == "." || text == "..." || text == "……" || text == "暂停扮演" || text == "继续扮演" || text == "再一次试试吧" || text == "解除@" || text == "解除＠" || text == "结束控制" || text.StartsWith("暂停扮演") || text.StartsWith("继续扮演"))
		{
			isPureDirector = true;
			return;
		}
		List<(int index, int length, string value)> rawHits = new List<(int, int, string)>();
		string masked = BracketDirectorRegex.Replace(text, delegate(Match m)
		{
			if (!string.IsNullOrWhiteSpace(m.Value))
			{
				rawHits.Add((m.Index, m.Length, m.Value));
			}
			return new string(' ', m.Length);
		});
		string rest = BareAtLineRegex.Replace(masked, delegate(Match m)
		{
			if (!string.IsNullOrWhiteSpace(m.Value))
			{
				rawHits.Add((m.Index, m.Length, m.Value));
			}
			return new string(' ', m.Length);
		});
		isPureDirector = string.IsNullOrWhiteSpace(rest);
		if (isPureDirector || rawHits.Count == 0)
		{
			return;
		}
		rawHits.Sort((a, b) => a.index.CompareTo(b.index));
		int firstSpeechIdx = -1;
		for (int i = 0; i < rest.Length; i++)
		{
			if (!char.IsWhiteSpace(rest[i]))
			{
				firstSpeechIdx = i;
				break;
			}
		}
		foreach (var hit in rawHits)
		{
			tokens.Add(new DirectorToken
			{
				Text = hit.value,
				IsAtOrBeforeSpeech = (firstSpeechIdx < 0 || hit.index < firstSpeechIdx)
			});
		}
	}

	private static string EnsureDirectorTokensPreserved(string expanded, List<DirectorToken> tokens)
	{
		if (tokens == null || tokens.Count == 0 || string.IsNullOrEmpty(expanded))
		{
			return expanded;
		}
		int cursor = 0;
		List<string> missingPrefix = new List<string>();
		List<string> missingSuffix = new List<string>();
		foreach (DirectorToken tok in tokens)
		{
			int found = expanded.IndexOf(tok.Text, cursor, StringComparison.Ordinal);
			if (found >= 0)
			{
				cursor = found + tok.Text.Length;
				continue;
			}
			if (tok.IsAtOrBeforeSpeech)
			{
				missingPrefix.Add(tok.Text);
			}
			else
			{
				missingSuffix.Add(tok.Text);
			}
		}
		if (missingPrefix.Count == 0 && missingSuffix.Count == 0)
		{
			return expanded;
		}
		Log("restored missing/reordered director tokens: pre=" + missingPrefix.Count + " post=" + missingSuffix.Count);
		string result = expanded;
		if (missingPrefix.Count > 0)
		{
			result = string.Join(" ", missingPrefix) + " " + result;
		}
		if (missingSuffix.Count > 0)
		{
			result = result + " " + string.Join(" ", missingSuffix);
		}
		return result;
	}

	private static void BeginExpand(Settings s)
	{
		if (!AfBridge.TryGetInputText(out var text))
		{
			Info("没找到对话输入框，先进入和 NPC 的对话");
			return;
		}
		text = (text ?? "").Trim();
		if (text.Length == 0)
		{
			Info("输入框是空的，先写点什么再按热键");
			return;
		}
		AnalyzeDirectorTokens(text, out var isPureDirector, out var directorTokens);
		if (isPureDirector)
		{
			Info("这是导演/控制指令，无需扩写");
			return;
		}
		if (text.Length > 600)
		{
			Info("原文已经够长了（" + text.Length + " 字），不用扩写");
			return;
		}
		if (string.IsNullOrWhiteSpace(s.ApiBaseUrl) || string.IsNullOrWhiteSpace(s.ApiKey) || string.IsNullOrWhiteSpace(s.ModelName))
		{
			Info("请先在 MCM 里配置「API 地址 / API Key / 模型名」");
			return;
		}
		long seq = ++_requestSeq;
		string targetKey = AfBridge.GetConversationTargetKey();
		object overlayToken = AfBridge.GetActiveOverlayToken();
		string text2 = PromptBuilder.BuildSystemPrompt(s);
		string text3 = PromptBuilder.BuildUserPrompt(s, text);
		Task<string> task = ModelClient.Call(s.ApiBaseUrl, s.ApiKey, s.ModelName, text2, text3, s.TimeoutSeconds);
		_busy = true;
		_busySinceUtc = DateTime.UtcNow;
		_lastInput = text;
		_pendingTargetKey = targetKey;
		_pendingOverlayToken = overlayToken;
		_pendingDirectorTokens = directorTokens;
		Info("扩写中…（" + s.TargetLength + " 字 / " + StyleName(s.StyleIndex) + "）");
		if (s.Debug)
		{
			Log("begin expand seq=" + seq + " target=" + targetKey + " input=" + text.Length + " chars, sys=" + text2.Length + ", user=" + text3.Length);
		}
		task.ContinueWith(delegate(Task<string> t)
		{
			try
			{
				string text4 = null;
				string text5 = null;
				if (t.IsFaulted)
				{
					Exception ex = ((t.Exception != null) ? t.Exception.GetBaseException() : null);
					text5 = ((ex != null) ? ex.Message : "未知错误");
				}
				else if (t.IsCanceled)
				{
					text5 = "调用被取消";
				}
				else
				{
					text4 = t.Result;
				}
				if (text5 == null && string.IsNullOrEmpty(text4))
				{
					text5 = "模型返回空文本";
				}
				lock (_lock)
				{
					if (seq == _requestSeq)
					{
						_resultSeq = seq;
						_resultText = text4;
						_resultError = text5;
						_hasResult = true;
					}
				}
			}
			catch (Exception ex2)
			{
				lock (_lock)
				{
					if (seq == _requestSeq)
					{
						_resultSeq = seq;
						_resultError = ex2.Message;
						_hasResult = true;
					}
				}
			}
		});
	}

	private static void DrainResult()
	{
		string raw = null;
		string text = null;
		long seq = 0;
		bool hasResult;
		lock (_lock)
		{
			hasResult = _hasResult;
			if (hasResult)
			{
				seq = _resultSeq;
				raw = _resultText;
				text = _resultError;
				_hasResult = false;
				_resultText = null;
				_resultError = null;
			}
		}
		if (!hasResult)
		{
			return;
		}
		if (seq != _requestSeq)
		{
			Log("discarded stale result seq=" + seq + " current=" + _requestSeq);
			return;
		}
		_busy = false;
		if (!string.IsNullOrEmpty(text))
		{
			Info("扩写失败：" + text);
			Log("expand failed: " + text);
			return;
		}
		if (!AfBridge.IsConversationInputOpen())
		{
			Log("discarded result: conversation input closed");
			return;
		}
		object currentOverlay = AfBridge.GetActiveOverlayToken();
		if (currentOverlay == null || !object.ReferenceEquals(currentOverlay, _pendingOverlayToken))
		{
			Log("discarded result: conversation overlay instance changed");
			return;
		}
		string currentTarget = AfBridge.GetConversationTargetKey();
		if (!string.Equals(currentTarget, _pendingTargetKey, StringComparison.Ordinal))
		{
			Info("对话对象已切换，丢弃旧扩写结果");
			Log("discarded result: target changed from " + _pendingTargetKey + " to " + currentTarget);
			return;
		}
		if (!AfBridge.TryGetInputText(out var currentInput))
		{
			Log("discarded result: failed to read current input");
			return;
		}
		string trimmedCurrent = (currentInput ?? "").Trim();
		if (!string.Equals(trimmedCurrent, _lastInput, StringComparison.Ordinal))
		{
			if (trimmedCurrent.Length > 0)
			{
				Info("检测到输入框草稿已改动，保留当前内容");
			}
			Log("discarded result: draft cleared/edited/sent during request");
			return;
		}
		raw = Clean(raw);
		raw = EnsureDirectorTokensPreserved(raw, _pendingDirectorTokens);
		if (string.IsNullOrEmpty(raw))
		{
			Info("扩写结果为空，保持原文");
		}
		else if (AfBridge.TrySetInputText(raw))
		{
			Info("已扩写（" + raw.Length + " 字），检查后回车发送");
			Log("applied: " + _lastInput.Length + " -> " + raw.Length + " chars");
		}
		else
		{
			Info("扩写完成但写回输入框失败（对话可能已关闭）");
			Log("TrySetInputText failed");
		}
	}

	internal static void OnTestButton()
	{
		_testPending = true;
	}

	private static void RunConnectionTest()
	{
		Settings instance = GlobalSettings<Settings>.Instance;
		try
		{
			if (string.IsNullOrWhiteSpace(instance.ApiBaseUrl) || string.IsNullOrWhiteSpace(instance.ApiKey) || string.IsNullOrWhiteSpace(instance.ModelName))
			{
				Info("测试失败：请先在 MCM 里配置 API 地址、Key、模型名");
				return;
			}
			Task<string> task = ModelClient.Call(instance.ApiBaseUrl, instance.ApiKey, instance.ModelName, "你是一个连通性测试助手。", "只回复两个字：正常", instance.TimeoutSeconds);
			Info("正在测试模型连通（" + instance.ModelName + "）…");
			task.ContinueWith(delegate(Task<string> t)
			{
				string text;
				if (t.IsFaulted)
				{
					Exception ex2 = ((t.Exception != null) ? t.Exception.GetBaseException() : null);
					text = "模型连通测试失败：" + ((ex2 != null) ? ex2.Message : "未知错误");
				}
				else if (t.IsCanceled)
				{
					text = "模型连通测试被取消";
				}
				else
				{
					string text2 = (t.Result ?? "").Trim();
					if (text2.Length > 60)
					{
						text2 = text2.Substring(0, 60) + "…";
					}
					text = ((text2.Length == 0) ? "模型返回空，可能模型名或额度有问题" : ("模型连通正常，返回：" + text2));
				}
				Log("test: " + text);
				try
				{
					InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
				}
				catch
				{
				}
			});
		}
		catch (Exception ex)
		{
			Log("test 异常: " + ex);
		}
	}

	internal static void OnFetchModelsButton()
	{
		_fetchPending = true;
		Log("fetch models requested");
		try
		{
			TryRunFetchModels();
		}
		catch (Exception ex)
		{
			Log("OnFetchModelsButton 异常: " + ex);
		}
	}

	private static void TryRunFetchModels()
	{
		Settings instance = GlobalSettings<Settings>.Instance;
		if (instance == null)
		{
			return;
		}
		_fetchPending = false;
		if (_fetching)
		{
			Info("模型列表正在拉取，稍等一下");
			return;
		}
		if (string.IsNullOrWhiteSpace(instance.ApiBaseUrl))
		{
			Info("拉取失败：请先在 MCM 里填「API 地址」");
			return;
		}
		_fetching = true;
		Info("正在拉取模型列表…");
		Log("GET models from " + instance.ApiBaseUrl);
		Task<string[]> task = ModelClient.FetchModels(instance.ApiBaseUrl, instance.ApiKey, instance.TimeoutSeconds);
		task.ContinueWith(delegate(Task<string[]> t)
		{
			string modelsError = null;
			string[] array = null;
			try
			{
				if (t.IsFaulted)
				{
					Exception ex = ((t.Exception != null) ? t.Exception.GetBaseException() : null);
					modelsError = ((ex != null) ? ex.Message : "未知错误");
				}
				else if (t.IsCanceled)
				{
					modelsError = "请求被取消";
				}
				else
				{
					array = t.Result;
					if (array == null || array.Length == 0)
					{
						modelsError = "接口没返回模型";
					}
				}
			}
			catch (Exception ex2)
			{
				modelsError = ex2.Message;
			}
			lock (_lock)
			{
				_models = array;
				_modelsError = modelsError;
				_modelsReady = true;
				_fetching = false;
			}
		});
	}

	private static void DrainModels()
	{
		string[] array = null;
		string text = null;
		bool modelsReady;
		lock (_lock)
		{
			modelsReady = _modelsReady;
			if (modelsReady)
			{
				array = _models;
				text = _modelsError;
				_modelsReady = false;
				_models = null;
				_modelsError = null;
			}
		}
		if (modelsReady)
		{
			if (!string.IsNullOrEmpty(text))
			{
				Info("拉取模型失败：" + text);
				Log("fetch models failed: " + text);
			}
			else if (array == null || array.Length == 0)
			{
				Info("拉取模型：接口没返回任何模型");
			}
			else
			{
				Log("fetched " + array.Length + " models");
				ShowModelPicker(array);
			}
		}
	}

	private static void ShowModelPicker(string[] models)
	{
		try
		{
			string b = ((GlobalSettings<Settings>.Instance != null) ? GlobalSettings<Settings>.Instance.ModelName : null);
			List<InquiryElement> list = new List<InquiryElement>();
			foreach (string text in models)
			{
				bool flag = string.Equals(text, b, StringComparison.OrdinalIgnoreCase);
				string text2 = (flag ? "★ " : "") + text;
				list.Add(new InquiryElement((object)text, text2, (ImageIdentifier)new EmptyImageIdentifier(), true, flag ? "当前正在用这个" : "选中后自动写入「模型名」"));
			}
			Action<List<InquiryElement>> action = delegate(List<InquiryElement> selected)
			{
				if (selected != null && selected.Count != 0)
				{
					string text3 = selected[0].Identifier as string;
					if (!string.IsNullOrEmpty(text3))
					{
						Settings instance = GlobalSettings<Settings>.Instance;
						if (instance != null)
						{
							instance.ModelName = text3;
							SaveSettingsNow();
							Info("已选用模型：" + ((text3.Length > 42) ? (text3.Substring(0, 42) + "…") : text3));
							Log("model picked: " + text3);
						}
					}
				}
			};
			MultiSelectionInquiryData val = new MultiSelectionInquiryData("选择模型", "共 " + models.Length + " 个可用模型，选一个写入「模型名」。", list, true, 1, 1, "用这个", "算了", action, (Action<List<InquiryElement>>)delegate
			{
			}, (string)null, models.Length > 12);
			bool flag2 = false;
			try
			{
				flag2 = Campaign.Current != null;
			}
			catch
			{
			}
			MBInformationManager.ShowMultiSelectionInquiry(val, flag2, true);
			Info("模型列表已拉取（" + models.Length + " 个），挑一个吧");
		}
		catch (Exception ex)
		{
			Log("ShowModelPicker 异常: " + ex);
			Info("弹不出模型选择窗口：" + ex.Message);
		}
	}

	private static void SaveSettingsNow()
	{
		try
		{
			Settings instance = GlobalSettings<Settings>.Instance;
			if (instance != null)
			{
				BaseSettingsProvider.Instance.SaveSettings((BaseSettings)(object)instance);
			}
		}
		catch (Exception ex)
		{
			Log("SaveSettings 失败: " + ex.Message);
		}
	}

	private static string StyleName(int idx)
	{
		return idx switch
		{
			1 => "简练",
			2 => "详尽",
			_ => "标准",
		};
	}

	private static string Clean(string raw)
	{
		if (raw == null)
		{
			return null;
		}
		string text = raw.Trim();
		if (text.StartsWith("```") && text.EndsWith("```") && text.Length > 6)
		{
			string inner = text.Substring(3, text.Length - 6).Replace("\r\n", "\n");
			int nl = inner.IndexOf('\n');
			if (nl >= 0)
			{
				string firstLine = inner.Substring(0, nl).Trim();
				if (firstLine.Length == 0 || FenceLangRegex.IsMatch(firstLine))
				{
					inner = inner.Substring(nl + 1);
				}
			}
			text = inner.Trim();
		}
		string[] array = new string[6] { "扩写后：", "扩写：", "结果：", "输出：", "玩家发言：", "发言：" };
		foreach (string text2 in array)
		{
			if (text.StartsWith(text2))
			{
				text = text.Substring(text2.Length).Trim();
			}
		}
		if (text.Length > 1)
		{
			char c = text[0];
			char c2 = text[text.Length - 1];
			if ((c == '“' && c2 == '”') || (c == '"' && c2 == '"'))
			{
				text = text.Substring(1, text.Length - 2).Trim();
			}
		}
		return text;
	}

	private static string Shorten(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		if (s.Length > 40)
		{
			return s.Substring(0, 40) + "…";
		}
		return s;
	}

	internal static void Info(string msg)
	{
		try
		{
			InformationManager.DisplayMessage(new InformationMessage(msg, Colors.Yellow));
		}
		catch
		{
		}
	}

	internal static void Log(string msg)
	{
		try
		{
			if (_logPath == null)
			{
				string location = Assembly.GetExecutingAssembly().Location;
				string directoryName = Path.GetDirectoryName(location);
				directoryName = Path.GetDirectoryName(directoryName);
				directoryName = Path.GetDirectoryName(directoryName);
				_logPath = Path.Combine(directoryName, "log.txt");
			}
			string contents = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine;
			File.AppendAllText(_logPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch
		{
		}
	}
}
