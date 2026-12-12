using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AFPlayerInputExpander;

internal static class ModelClient
{
	internal static Task<string> Call(string baseUrl, string apiKey, string modelName, string systemPrompt, string userPrompt, int timeoutSec)
	{
		return Task.Factory.StartNew(() => CallSync(baseUrl, apiKey, modelName, systemPrompt, userPrompt, timeoutSec));
	}

	private static string CallSync(string baseUrl, string apiKey, string modelName, string systemPrompt, string userPrompt, int timeoutSec)
	{
		string text = BuildUrl(baseUrl);
		if (text == null)
		{
			throw new Exception("API 地址为空，请先在 MCM 里配置");
		}
		try
		{
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
		}
		catch
		{
		}
		HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(text);
		httpWebRequest.Method = "POST";
		httpWebRequest.ContentType = "application/json";
		int readWriteTimeout = (httpWebRequest.Timeout = Math.Max(5, timeoutSec) * 1000);
		httpWebRequest.ReadWriteTimeout = readWriteTimeout;
		httpWebRequest.KeepAlive = true;
		if (!string.IsNullOrEmpty(apiKey))
		{
			httpWebRequest.Headers["Authorization"] = "Bearer " + apiKey;
		}
		string s = BuildBody(modelName, systemPrompt, userPrompt);
		byte[] bytes = Encoding.UTF8.GetBytes(s);
		httpWebRequest.ContentLength = bytes.Length;
		using (Stream stream = httpWebRequest.GetRequestStream())
		{
			stream.Write(bytes, 0, bytes.Length);
		}
		try
		{
			using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
			using Stream stream2 = httpWebResponse.GetResponseStream();
			using StreamReader streamReader = new StreamReader(stream2, Encoding.UTF8);
			string json = streamReader.ReadToEnd();
			string text2 = ExtractContent(json);
			return string.IsNullOrEmpty(text2) ? "" : text2;
		}
		catch (WebException ex)
		{
			if (ex.Response != null)
			{
				using (Stream stream3 = ex.Response.GetResponseStream())
				{
					using StreamReader streamReader2 = new StreamReader(stream3, Encoding.UTF8);
					string json2 = streamReader2.ReadToEnd();
					string text3 = ExtractError(json2);
					int num2 = 0;
					try
					{
						num2 = (int)((HttpWebResponse)ex.Response).StatusCode;
					}
					catch
					{
					}
					throw new Exception(text3 ?? ("HTTP " + num2));
				}
			}
			throw new Exception(ex.Message);
		}
	}

	private static string BuildUrl(string baseUrl)
	{
		return BuildApiUrl(baseUrl, "/chat/completions");
	}

	private static string BuildApiUrl(string baseUrl, string tail)
	{
		if (string.IsNullOrEmpty(baseUrl))
		{
			return null;
		}
		string text = baseUrl.Trim().TrimEnd('/');
		if (text.Length == 0)
		{
			return null;
		}
		if (!text.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
		{
			text += "/v1";
		}
		return text + tail;
	}

	internal static Task<string[]> FetchModels(string baseUrl, string apiKey, int timeoutSec)
	{
		return Task.Factory.StartNew(() => FetchModelsSync(baseUrl, apiKey, timeoutSec));
	}

	private static string[] FetchModelsSync(string baseUrl, string apiKey, int timeoutSec)
	{
		string text = BuildApiUrl(baseUrl, "/models");
		if (text == null)
		{
			throw new Exception("API 地址为空，请先在 MCM 里配置");
		}
		try
		{
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
		}
		catch
		{
		}
		HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(text);
		httpWebRequest.Method = "GET";
		httpWebRequest.Accept = "application/json";
		int num = Math.Max(5, Math.Min(timeoutSec, 25));
		int readWriteTimeout = (httpWebRequest.Timeout = num * 1000);
		httpWebRequest.ReadWriteTimeout = readWriteTimeout;
		httpWebRequest.KeepAlive = false;
		httpWebRequest.UserAgent = "AFPlayerInputExpander/1.0";
		if (!string.IsNullOrEmpty(apiKey))
		{
			httpWebRequest.Headers["Authorization"] = "Bearer " + apiKey;
		}
		string json;
		try
		{
			using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
			using Stream stream = httpWebResponse.GetResponseStream();
			using StreamReader streamReader = new StreamReader(stream, Encoding.UTF8);
			json = streamReader.ReadToEnd();
		}
		catch (WebException ex)
		{
			if (ex.Response != null)
			{
				using (Stream stream2 = ex.Response.GetResponseStream())
				{
					using StreamReader streamReader2 = new StreamReader(stream2, Encoding.UTF8);
					string json2 = streamReader2.ReadToEnd();
					string text2 = ExtractError(json2);
					int num3 = 0;
					try
					{
						num3 = (int)((HttpWebResponse)ex.Response).StatusCode;
					}
					catch
					{
					}
					throw new Exception((text2 != null) ? text2 : ("HTTP " + num3));
				}
			}
			throw new Exception(ex.Message);
		}
		string[] array = ParseModelIds(json);
		if (array.Length == 0)
		{
			throw new Exception("接口没返回模型（可能不支持 /v1/models）：" + ShortJson(json));
		}
		return array;
	}

	private static string[] ParseModelIds(string json)
	{
		List<string> list = new List<string>();
		if (string.IsNullOrEmpty(json))
		{
			return list.ToArray();
		}
		string input = json;
		Match match = Regex.Match(json, "\"data\"\\s*:\\s*\\[");
		if (match.Success)
		{
			input = json.Substring(match.Index);
		}
		MatchCollection matchCollection = Regex.Matches(input, "\"id\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
		for (int i = 0; i < matchCollection.Count; i++)
		{
			string text = UnJs(matchCollection[i].Groups[1].Value).Trim();
			if (text.Length == 0)
			{
				continue;
			}
			if (text.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(7);
			}
			bool flag = false;
			for (int j = 0; j < list.Count; j++)
			{
				if (string.Equals(list[j], text, StringComparison.OrdinalIgnoreCase))
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				list.Add(text);
			}
		}
		string[] array = list.ToArray();
		Array.Sort(array, StringComparer.OrdinalIgnoreCase);
		return array;
	}

	private static string ShortJson(string json)
	{
		if (string.IsNullOrEmpty(json))
		{
			return "(空响应)";
		}
		string text = json.Replace("\r", " ").Replace("\n", " ").Trim();
		if (text.Length > 160)
		{
			return text.Substring(0, 160) + "…";
		}
		return text;
	}

	private static string BuildBody(string model, string sys, string user)
	{
		return "{\"model\":\"" + Js(model) + "\",\"messages\":[{\"role\":\"system\",\"content\":\"" + Js(sys) + "\"},{\"role\":\"user\",\"content\":\"" + Js(user) + "\"}],\"stream\":false}";
	}

	private static string ExtractContent(string json)
	{
		Match match = Regex.Match(json, "\"content\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
		if (!match.Success)
		{
			return null;
		}
		return UnJs(match.Groups[1].Value);
	}

	private static string ExtractError(string json)
	{
		Match match = Regex.Match(json, "\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
		if (!match.Success)
		{
			return null;
		}
		return UnJs(match.Groups[1].Value);
	}

	private static string Js(string s)
	{
		if (s == null)
		{
			return "";
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length + 16);
		foreach (char c in s)
		{
			switch (c)
			{
			case '"':
				stringBuilder.Append("\\\"");
				continue;
			case '\\':
				stringBuilder.Append("\\\\");
				continue;
			case '\n':
				stringBuilder.Append("\\n");
				continue;
			case '\r':
				stringBuilder.Append("\\r");
				continue;
			case '\t':
				stringBuilder.Append("\\t");
				continue;
			case '\b':
				stringBuilder.Append("\\b");
				continue;
			case '\f':
				stringBuilder.Append("\\f");
				continue;
			}
			if (c < ' ')
			{
				StringBuilder stringBuilder2 = stringBuilder.Append("\\u");
				int num = c;
				stringBuilder2.Append(num.ToString("x4"));
			}
			else
			{
				stringBuilder.Append(c);
			}
		}
		return stringBuilder.ToString();
	}

	private static string UnJs(string s)
	{
		if (s == null)
		{
			return "";
		}
		StringBuilder stringBuilder = new StringBuilder(s.Length);
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (c == '\\' && i + 1 < s.Length)
			{
				i++;
				char c2 = s[i];
				switch (c2)
				{
				case 'n':
					stringBuilder.Append('\n');
					break;
				case 'r':
					stringBuilder.Append('\r');
					break;
				case 't':
					stringBuilder.Append('\t');
					break;
				case 'b':
					stringBuilder.Append('\b');
					break;
				case 'f':
					stringBuilder.Append('\f');
					break;
				case '"':
					stringBuilder.Append('"');
					break;
				case '\\':
					stringBuilder.Append('\\');
					break;
				case '/':
					stringBuilder.Append('/');
					break;
				case 'u':
					if (i + 4 < s.Length)
					{
						string s2 = s.Substring(i + 1, 4);
						if (int.TryParse(s2, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
						{
							stringBuilder.Append((char)result);
							i += 4;
						}
						else
						{
							stringBuilder.Append(c2);
						}
					}
					else
					{
						stringBuilder.Append(c2);
					}
					break;
				default:
					stringBuilder.Append(c2);
					break;
				}
			}
			else
			{
				stringBuilder.Append(c);
			}
		}
		return stringBuilder.ToString();
	}
}
