using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ObjectSystem;

namespace AFPlayerInputExpander;

internal static class AfBridge
{
	private static bool _initSucceeded;

	private static DateTime _lastInitAttemptUtc = DateTime.MinValue;

	private static bool _available;

	private static string _initError = "";

	private static Type _overlayType;

	private static FieldInfo _activeOverlayField;

	private static FieldInfo _dataSourceField;

	private static FieldInfo _layerField;

	private static PropertyInfo _inputTextProp;

	private static PropertyInfo _inputFocusVersionProp;

	private static PropertyInfo _isOpenProp;

	private static PropertyInfo _realTextProp;

	private static Type _behaviorType;

	private static PropertyInfo _behaviorInstanceProp;

	private static MethodInfo _getPersona;

	private static MethodInfo _appendPlayerRule;

	private static MethodInfo _getPlayerFacingHistory;

	private static Type _shoutBehaviorType;

	private static MethodInfo _tryGetNativeTarget;

	private static MethodInfo _getNativeSessionHistory;

	private static Type _loreType;

	private static PropertyInfo _loreInstanceProp;

	private static MethodInfo _buildLoreByHero;

	private static MethodInfo _buildLoreByCharacter;

	private const BindingFlags AnyFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	internal static bool Available
	{
		get
		{
			EnsureInit();
			return _available;
		}
	}

	internal static string InitError
	{
		get
		{
			EnsureInit();
			return _initError;
		}
	}

	private static void EnsureInit()
	{
		if (_initSucceeded || (DateTime.UtcNow - _lastInitAttemptUtc).TotalSeconds < 5.0)
		{
			return;
		}
		_lastInitAttemptUtc = DateTime.UtcNow;
		try
		{
			Assembly assembly = null;
			Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
			foreach (Assembly assembly2 in assemblies)
			{
				string name = assembly2.GetName().Name;
				if ((name == "AnimusForge" || name == "AnimusForge.Bootstrap") && assembly2.GetType("AnimusForge.MyBehavior", throwOnError: false) != null)
				{
					assembly = assembly2;
					break;
				}
			}
			if (assembly == null)
			{
				_initError = "未找到已加载的 AnimusForge 程序集";
				return;
			}
			_overlayType = assembly.GetType("AnimusForge.AnimusForgeNativeConversationOverlay", throwOnError: false);
			if (_overlayType != null)
			{
				_activeOverlayField = _overlayType.GetField("_activeOverlay", AnyFlags);
				_dataSourceField = _overlayType.GetField("_dataSource", AnyFlags);
				_layerField = _overlayType.GetField("_layer", AnyFlags);
				_isOpenProp = _overlayType.GetProperty("IsOpen", AnyFlags);
			}
			_behaviorType = assembly.GetType("AnimusForge.MyBehavior", throwOnError: false);
			if (_behaviorType != null)
			{
				_behaviorInstanceProp = _behaviorType.GetProperty("Instance", AnyFlags);
				_appendPlayerRule = _behaviorType.GetMethod("AppendPlayerCustomPromptRuleToSystemPromptForExternal", AnyFlags);
				_getPersona = _behaviorType.GetMethod("GetNpcPersonaForExternal", AnyFlags);
				MethodInfo[] methods = _behaviorType.GetMethods(AnyFlags);
				foreach (MethodInfo methodInfo in methods)
				{
					if (methodInfo.Name != "GetPlayerFacingDialogueHistoryEntriesForExternal")
					{
						continue;
					}
					ParameterInfo[] parameters = methodInfo.GetParameters();
					if (parameters.Length == 2 && parameters[0].ParameterType.Name == "Hero" && parameters[1].ParameterType == typeof(int))
					{
						_getPlayerFacingHistory = methodInfo;
						break;
					}
				}
			}
			_shoutBehaviorType = assembly.GetType("AnimusForge.ShoutBehavior", throwOnError: false);
			if (_shoutBehaviorType != null)
			{
				_tryGetNativeTarget = _shoutBehaviorType.GetMethod("TryGetNativeConversationLinkTargetForExternal", AnyFlags);
				MethodInfo[] methods2 = _shoutBehaviorType.GetMethods(AnyFlags);
				foreach (MethodInfo m in methods2)
				{
					if (m.Name != "GetCurrentNativeConversationHistoryEntriesForExternal")
					{
						continue;
					}
					ParameterInfo[] ps = m.GetParameters();
					if (ps.Length == 1 && ps[0].ParameterType == typeof(int))
					{
						_getNativeSessionHistory = m;
						break;
					}
				}
			}
			_loreType = assembly.GetType("AnimusForge.KnowledgeLibraryBehavior", throwOnError: false);
			if (_loreType != null)
			{
				_loreInstanceProp = _loreType.GetProperty("Instance", AnyFlags);
				MethodInfo[] methods3 = _loreType.GetMethods(AnyFlags);
				foreach (MethodInfo methodInfo2 in methods3)
				{
					if (methodInfo2.Name != "BuildLoreContext")
					{
						continue;
					}
					ParameterInfo[] parameters2 = methodInfo2.GetParameters();
					if (parameters2.Length == 3 && parameters2[0].ParameterType == typeof(string) && parameters2[1].ParameterType.Name == "Hero" && parameters2[2].ParameterType == typeof(string))
					{
						_buildLoreByHero = methodInfo2;
					}
					else if (parameters2.Length == 4 && parameters2[0].ParameterType == typeof(string) && parameters2[1].ParameterType.Name == "CharacterObject" && parameters2[2].ParameterType == typeof(string) && parameters2[3].ParameterType == typeof(string))
					{
						_buildLoreByCharacter = methodInfo2;
					}
				}
			}
			_available = _overlayType != null && (_appendPlayerRule != null || _getPersona != null);
			if (_available)
			{
				_initSucceeded = true;
			}
			else
			{
				_initError = "找到 AnimusForge 但缺少原生对话或外部接口（将延迟重试）";
			}
		}
		catch (Exception ex)
		{
			_initError = ex.GetType().Name + ": " + ex.Message;
			_available = false;
		}
	}

	private static object GetBehaviorInstance()
	{
		if (_behaviorInstanceProp != null)
		{
			try
			{
				object v = _behaviorInstanceProp.GetValue(null);
				if (v != null)
				{
					return v;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	private static object GetLoreInstance()
	{
		if (_loreInstanceProp != null)
		{
			try
			{
				object v = _loreInstanceProp.GetValue(null);
				if (v != null)
				{
					return v;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	private static object GetOverlayVm()
	{
		EnsureInit();
		if (_overlayType == null || _activeOverlayField == null || _dataSourceField == null)
		{
			return null;
		}
		try
		{
			object value = _activeOverlayField.GetValue(null);
			if (value == null)
			{
				return null;
			}
			return _dataSourceField.GetValue(value);
		}
		catch
		{
			return null;
		}
	}

	private static Widget GetInputWidget()
	{
		EnsureInit();
		if (_overlayType == null || _activeOverlayField == null || _layerField == null)
		{
			return null;
		}
		try
		{
			object value = _activeOverlayField.GetValue(null);
			if (value == null)
			{
				return null;
			}
			object value2 = _layerField.GetValue(value);
			GauntletLayer val = value2 as GauntletLayer;
			if (val == null || val.UIContext == null || val.UIContext.Root == null)
			{
				return null;
			}
			return FindWidget(val.UIContext.Root, "AFDialogueInputEditor");
		}
		catch
		{
			return null;
		}
	}

	private static Widget FindWidget(Widget w, string id)
	{
		if (w == null)
		{
			return null;
		}
		if (w.Id == id)
		{
			return w;
		}
		List<Widget> children = w.Children;
		if (children == null)
		{
			return null;
		}
		for (int i = 0; i < children.Count; i++)
		{
			Widget val = FindWidget(children[i], id);
			if (val != null)
			{
				return val;
			}
		}
		return null;
	}

	private static string GetRealText(Widget widget)
	{
		if (widget == null)
		{
			return null;
		}
		try
		{
			if (_realTextProp == null)
			{
				_realTextProp = ((object)widget).GetType().GetProperty("RealText", AnyFlags);
			}
			if (_realTextProp == null)
			{
				return null;
			}
			return _realTextProp.GetValue(widget) as string;
		}
		catch
		{
			return null;
		}
	}

	private static bool SetRealText(Widget widget, string text)
	{
		if (widget == null)
		{
			return false;
		}
		try
		{
			if (_realTextProp == null)
			{
				_realTextProp = ((object)widget).GetType().GetProperty("RealText", AnyFlags);
			}
			if (_realTextProp == null || !_realTextProp.CanWrite)
			{
				return false;
			}
			_realTextProp.SetValue(widget, text);
			return true;
		}
		catch
		{
			return false;
		}
	}

	internal static bool IsConversationInputOpen()
	{
		EnsureInit();
		if (_overlayType == null || _activeOverlayField == null)
		{
			return false;
		}
		try
		{
			object value = _activeOverlayField.GetValue(null);
			if (value == null)
			{
				return false;
			}
			if (_isOpenProp != null)
			{
				object value2 = _isOpenProp.GetValue(value);
				if (!(value2 is bool) || !(bool)value2)
				{
					return false;
				}
			}
			return _dataSourceField.GetValue(value) != null;
		}
		catch
		{
			return false;
		}
	}

	internal static bool TryGetInputText(out string text)
	{
		text = null;
		Widget inputWidget = GetInputWidget();
		if (inputWidget != null)
		{
			string realText = GetRealText(inputWidget);
			if (realText != null)
			{
				text = realText;
				return true;
			}
		}
		object overlayVm = GetOverlayVm();
		if (overlayVm == null)
		{
			return false;
		}
		try
		{
			if (_inputTextProp == null)
			{
				_inputTextProp = overlayVm.GetType().GetProperty("InputText", AnyFlags);
			}
			if (_inputTextProp == null)
			{
				return false;
			}
			text = _inputTextProp.GetValue(overlayVm) as string;
			return true;
		}
		catch
		{
			return false;
		}
	}

	internal static bool TrySetInputText(string text)
	{
		Widget inputWidget = GetInputWidget();
		if (inputWidget != null && SetRealText(inputWidget, text))
		{
			SyncVmInputText(text);
			return true;
		}
		object overlayVm = GetOverlayVm();
		if (overlayVm == null)
		{
			return false;
		}
		try
		{
			if (_inputTextProp == null)
			{
				_inputTextProp = overlayVm.GetType().GetProperty("InputText", AnyFlags);
			}
			if (_inputTextProp == null || !_inputTextProp.CanWrite)
			{
				return false;
			}
			_inputTextProp.SetValue(overlayVm, text);
			if (_inputFocusVersionProp == null)
			{
				_inputFocusVersionProp = overlayVm.GetType().GetProperty("InputFocusVersion", AnyFlags);
			}
			if (_inputFocusVersionProp != null && _inputFocusVersionProp.CanRead && _inputFocusVersionProp.CanWrite)
			{
				object value = _inputFocusVersionProp.GetValue(overlayVm);
				int num = ((value is int) ? ((int)value) : 0);
				_inputFocusVersionProp.SetValue(overlayVm, num + 1);
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void SyncVmInputText(string text)
	{
		object overlayVm = GetOverlayVm();
		if (overlayVm == null)
		{
			return;
		}
		try
		{
			if (_inputTextProp == null)
			{
				_inputTextProp = overlayVm.GetType().GetProperty("InputText", AnyFlags);
			}
			if (_inputTextProp != null && _inputTextProp.CanWrite)
			{
				_inputTextProp.SetValue(overlayVm, text);
			}
			if (_inputFocusVersionProp == null)
			{
				_inputFocusVersionProp = overlayVm.GetType().GetProperty("InputFocusVersion", AnyFlags);
			}
			if (_inputFocusVersionProp != null && _inputFocusVersionProp.CanRead && _inputFocusVersionProp.CanWrite)
			{
				object value = _inputFocusVersionProp.GetValue(overlayVm);
				int num = ((value is int) ? ((int)value) : 0);
				_inputFocusVersionProp.SetValue(overlayVm, num + 1);
			}
		}
		catch
		{
		}
	}

	internal static object GetActiveOverlayToken()
	{
		EnsureInit();
		if (_overlayType == null || _activeOverlayField == null)
		{
			return null;
		}
		try
		{
			return _activeOverlayField.GetValue(null);
		}
		catch
		{
			return null;
		}
	}

	internal static string GetConversationTargetKey()
	{
		TryGetConversationTarget(out var hero, out var character);
		if (hero != null)
		{
			return "hero:" + ((MBObjectBase)hero).StringId;
		}
		if (character != null)
		{
			return "char:" + ((MBObjectBase)character).StringId;
		}
		return "";
	}

	internal static bool TryGetConversationTarget(out Hero hero, out CharacterObject character)
	{
		hero = null;
		character = null;
		EnsureInit();
		if (_tryGetNativeTarget != null)
		{
			try
			{
				object[] args = new object[2] { null, null };
				object ret = _tryGetNativeTarget.Invoke(null, args);
				if (ret is bool ok && ok)
				{
					hero = args[0] as Hero;
					character = args[1] as CharacterObject;
					if (hero == null && character != null && ((BasicCharacterObject)character).IsHero)
					{
						hero = character.HeroObject;
					}
					if (hero != null || character != null)
					{
						return true;
					}
				}
			}
			catch
			{
			}
		}
		try
		{
			CharacterObject convChar = CharacterObject.OneToOneConversationCharacter;
			if (convChar != null)
			{
				character = convChar;
				if (((BasicCharacterObject)convChar).IsHero)
				{
					hero = convChar.HeroObject;
				}
				return true;
			}
		}
		catch
		{
		}
		try
		{
			PartyBase encounteredParty = PlayerEncounter.EncounteredParty;
			if (encounteredParty != null && encounteredParty.Owner != null && encounteredParty.Owner != Hero.MainHero)
			{
				hero = encounteredParty.Owner;
				character = hero.CharacterObject;
				return true;
			}
		}
		catch
		{
		}
		return false;
	}

	internal static Hero GetConversationHero()
	{
		TryGetConversationTarget(out var hero, out _);
		return hero;
	}

	internal static string GetConversationHistory(int maxLines)
	{
		EnsureInit();
		if (maxLines <= 0)
		{
			return null;
		}
		if (_getNativeSessionHistory != null)
		{
			try
			{
				object obj = _getNativeSessionHistory.Invoke(null, new object[1] { maxLines });
				string formatted = FormatHistoryEntries(obj);
				if (!string.IsNullOrEmpty(formatted))
				{
					return formatted;
				}
			}
			catch
			{
			}
		}
		if (_getPlayerFacingHistory == null)
		{
			return null;
		}
		try
		{
			Hero conversationHero = GetConversationHero();
			if (conversationHero == null)
			{
				return null;
			}
			object target = _getPlayerFacingHistory.IsStatic ? null : GetBehaviorInstance();
			object obj = _getPlayerFacingHistory.Invoke(target, new object[2] { conversationHero, maxLines });
			return FormatHistoryEntries(obj);
		}
		catch
		{
			return null;
		}
	}

	private static string FormatHistoryEntries(object obj)
	{
		if (obj == null || !(obj is IEnumerable enumerable))
		{
			return null;
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (object item in enumerable)
		{
			if (item == null)
			{
				continue;
			}
			string speaker = null;
			string text = null;
			try
			{
				Type type = item.GetType();
				PropertyInfo property = type.GetProperty("Speaker", AnyFlags);
				PropertyInfo property2 = type.GetProperty("Text", AnyFlags);
				if (property != null)
				{
					speaker = property.GetValue(item) as string;
				}
				if (property2 != null)
				{
					text = property2.GetValue(item) as string;
				}
			}
			catch
			{
				continue;
			}
			if (!string.IsNullOrEmpty(text))
			{
				stringBuilder.AppendLine((string.IsNullOrEmpty(speaker) ? "?" : speaker) + "：" + text);
			}
		}
		string result = stringBuilder.ToString().Trim();
		return (result.Length == 0) ? null : result;
	}

	internal static string BuildLoreContext(string input)
	{
		EnsureInit();
		if (!_available || string.IsNullOrEmpty(input))
		{
			return null;
		}
		object loreInstance = GetLoreInstance();
		if (loreInstance == null)
		{
			return null;
		}
		try
		{
			TryGetConversationTarget(out var hero, out var character);
			if (hero != null && _buildLoreByHero != null)
			{
				return _buildLoreByHero.Invoke(loreInstance, new object[3] { input, hero, null }) as string;
			}
			if (character != null && _buildLoreByCharacter != null)
			{
				return _buildLoreByCharacter.Invoke(loreInstance, new object[4] { input, character, null, null }) as string;
			}
			if (_buildLoreByHero != null)
			{
				return _buildLoreByHero.Invoke(loreInstance, new object[3] { input, Hero.MainHero, null }) as string;
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	internal static void GetPersona(Hero hero, out string personality, out string background)
	{
		personality = null;
		background = null;
		EnsureInit();
		if (_getPersona == null || hero == null)
		{
			return;
		}
		try
		{
			object target = _getPersona.IsStatic ? null : GetBehaviorInstance();
			if (!_getPersona.IsStatic && target == null)
			{
				return;
			}
			object[] array = new object[3] { hero, null, null };
			_getPersona.Invoke(target, array);
			personality = array[1] as string;
			background = array[2] as string;
		}
		catch
		{
		}
	}

	internal static string AppendPlayerRule(string systemPrompt)
	{
		EnsureInit();
		if (_appendPlayerRule == null)
		{
			return systemPrompt;
		}
		try
		{
			object target = _appendPlayerRule.IsStatic ? null : GetBehaviorInstance();
			if (!_appendPlayerRule.IsStatic && target == null)
			{
				return systemPrompt;
			}
			string text = _appendPlayerRule.Invoke(target, new object[1] { systemPrompt }) as string;
			return string.IsNullOrEmpty(text) ? systemPrompt : text;
		}
		catch
		{
			return systemPrompt;
		}
	}
}
