using System;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base;
using MCM.Abstractions.Base.Global;

namespace AFPlayerInputExpander;

public sealed class Settings : AttributeGlobalSettings<Settings>
{
	private bool _enabled = true;

	private int _targetLength = 200;

	private int _styleIndex;

	private bool _useLore = true;

	private bool _usePersona = true;

	private bool _useHistory = true;

	private int _historyLines = 20;

	private int _hotkeyIndex;

	private string _apiBaseUrl = "";

	private string _apiKey = "";

	private string _modelName = "";

	private bool _debug;

	private int _timeoutSeconds = 30;

	public override string Id => "AFPlayerInputExpander";

	public override string DisplayName => "AF 玩家输入扩写";

	public override string FolderName => "AFPlayerInputExpander";

	public override string FormatType => "json2";

	[SettingPropertyGroup("扩写")]
	[SettingPropertyBool("启用扩写", Order = 0, RequireRestart = false, HintText = "按热键时把对话输入框里的短句扩写成完整描述；关闭后热键不生效。")]
	public bool Enabled
	{
		get
		{
			return _enabled;
		}
		set
		{
			if (_enabled != value)
			{
				_enabled = value;
				((BaseSettings)this).OnPropertyChanged("Enabled");
			}
		}
	}

	[SettingPropertyGroup("扩写")]
	[SettingPropertyInteger("扩写字数", 50, 1000, "0", Order = 1, RequireRestart = false, HintText = "扩写结果的目标字数，建议 150-300。")]
	public int TargetLength
	{
		get
		{
			return _targetLength;
		}
		set
		{
			if (_targetLength != value)
			{
				_targetLength = value;
				((BaseSettings)this).OnPropertyChanged("TargetLength");
			}
		}
	}

	[SettingPropertyInteger("扩写风格", 0, 2, "0", Order = 2, RequireRestart = false, HintText = "0=标准（动作+对白）；1=简练（只补动作）；2=详尽（加动作、神态与感官交互细节，不写心理）。")]
	[SettingPropertyGroup("扩写")]
	public int StyleIndex
	{
		get
		{
			return _styleIndex;
		}
		set
		{
			if (value < 0 || value > 2)
			{
				value = 0;
			}
			if (_styleIndex != value)
			{
				_styleIndex = value;
				((BaseSettings)this).OnPropertyChanged("StyleIndex");
			}
		}
	}

	[SettingPropertyBool("带入世界书", Order = 3, RequireRestart = false, HintText = "用 AF 已导入的世界书检索与这句话相关的词条，一并交给辅助模型。")]
	[SettingPropertyGroup("扩写")]
	public bool UseLore
	{
		get
		{
			return _useLore;
		}
		set
		{
			if (_useLore != value)
			{
				_useLore = value;
				((BaseSettings)this).OnPropertyChanged("UseLore");
			}
		}
	}

	[SettingPropertyBool("带入 NPC 人设", Order = 4, RequireRestart = false, HintText = "把当前对话 NPC 的性格与背景交给辅助模型，让扩写贴合对话对象。")]
	[SettingPropertyGroup("扩写")]
	public bool UsePersona
	{
		get
		{
			return _usePersona;
		}
		set
		{
			if (_usePersona != value)
			{
				_usePersona = value;
				((BaseSettings)this).OnPropertyChanged("UsePersona");
			}
		}
	}

	[SettingPropertyGroup("扩写")]
	[SettingPropertyBool("带入对话历史", Order = 5, RequireRestart = false, HintText = "把和当前 NPC 最近聊过的内容交给模型，让扩写接得上前文。")]
	public bool UseHistory
	{
		get
		{
			return _useHistory;
		}
		set
		{
			if (_useHistory != value)
			{
				_useHistory = value;
				((BaseSettings)this).OnPropertyChanged("UseHistory");
			}
		}
	}

	[SettingPropertyGroup("扩写")]
	[SettingPropertyInteger("历史条数", 0, 50, "0", Order = 6, RequireRestart = false, HintText = "带入最近多少条对话（玩家/NPC 各算一条），0=不带，建议 10-30。")]
	public int HistoryLines
	{
		get
		{
			return _historyLines;
		}
		set
		{
			if (value < 0 || value > 50)
			{
				value = 20;
			}
			if (_historyLines != value)
			{
				_historyLines = value;
				((BaseSettings)this).OnPropertyChanged("HistoryLines");
			}
		}
	}

	[SettingPropertyInteger("扩写热键", 0, 4, "0", Order = 0, RequireRestart = false, HintText = "对话界面里按下即扩写输入框内容。0=F9，1=F10，2=F11，3=Alt+G，4=Alt+H。")]
	[SettingPropertyGroup("按键")]
	public int HotkeyIndex
	{
		get
		{
			return _hotkeyIndex;
		}
		set
		{
			if (value < 0 || value > 4)
			{
				value = 0;
			}
			if (_hotkeyIndex != value)
			{
				_hotkeyIndex = value;
				((BaseSettings)this).OnPropertyChanged("HotkeyIndex");
			}
		}
	}

	[SettingPropertyButton("测试模型连通", -1, true, "", Order = 0, RequireRestart = false, HintText = "点击后用下面配置的地址/Key/模型发一条测试，结果弹窗提示。")]
	[SettingPropertyGroup("模型与调试")]
	public Action TestConnection
	{
		get
		{
			return SubModule.OnTestButton;
		}
		set
		{
		}
	}

	[SettingPropertyGroup("模型与调试")]
	[SettingPropertyButton("拉取模型列表", -1, true, "", Order = 1, RequireRestart = false, HintText = "用下面的地址和 Key 向中转站要模型清单，弹窗选一个自动填进「模型名」。")]
	public Action FetchModels
	{
		get
		{
			return SubModule.OnFetchModelsButton;
		}
		set
		{
		}
	}

	[SettingPropertyGroup("模型与调试")]
	[SettingPropertyText("API 地址", -1, true, "", Order = 2, RequireRestart = false, HintText = "OpenAI 兼容 API 根地址，可按服务提供方说明填写。")]
	public string ApiBaseUrl
	{
		get
		{
			return _apiBaseUrl;
		}
		set
		{
			if (_apiBaseUrl != value)
			{
				_apiBaseUrl = value;
				((BaseSettings)this).OnPropertyChanged("ApiBaseUrl");
			}
		}
	}

	[SettingPropertyText("API Key", -1, true, "", Order = 3, RequireRestart = false, HintText = "该 API 的密钥（sk- 开头），只存本机 MCM 配置里。")]
	[SettingPropertyGroup("模型与调试")]
	public string ApiKey
	{
		get
		{
			return _apiKey;
		}
		set
		{
			if (_apiKey != value)
			{
				_apiKey = value;
				((BaseSettings)this).OnPropertyChanged("ApiKey");
			}
		}
	}

	[SettingPropertyText("模型名", -1, true, "", Order = 4, RequireRestart = false, HintText = "要用的模型完整名，例如 gpt-6.1-sol 或 [次][抗截断]gemini-3.8-flash。")]
	[SettingPropertyGroup("模型与调试")]
	public string ModelName
	{
		get
		{
			return _modelName;
		}
		set
		{
			if (_modelName != value)
			{
				_modelName = value;
				((BaseSettings)this).OnPropertyChanged("ModelName");
			}
		}
	}

	[SettingPropertyGroup("模型与调试")]
	[SettingPropertyBool("显示调试信息", Order = 5, RequireRestart = false, HintText = "把每次扩写的耗时、字数、错误信息打到屏幕与日志。")]
	public bool Debug
	{
		get
		{
			return _debug;
		}
		set
		{
			if (_debug != value)
			{
				_debug = value;
				((BaseSettings)this).OnPropertyChanged("Debug");
			}
		}
	}

	[SettingPropertyGroup("模型与调试")]
	[SettingPropertyInteger("扩写超时", 5, 120, "0", Order = 6, RequireRestart = false, HintText = "超过这个时间（秒）还没返回就放弃本次扩写。")]
	public int TimeoutSeconds
	{
		get
		{
			return _timeoutSeconds;
		}
		set
		{
			if (_timeoutSeconds != value)
			{
				_timeoutSeconds = value;
				((BaseSettings)this).OnPropertyChanged("TimeoutSeconds");
			}
		}
	}
}
