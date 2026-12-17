// dnlib 分析器：规范化被混淆的 DLL + 导出外部引用表 + 列出 Harmony 补丁目标
// 用法：dotnet run -- <源DLL> <规范化输出DLL> <引用表输出txt>
// 依赖：dotnet add package dnlib --version 4.4.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.WriteLine("usage: <src.dll> <normalized.dll> <refs.txt>");
            return 1;
        }

        string src = args[0];
        string outDll = args[1];
        string refsOut = args[2];

        var mod = ModuleDefMD.Load(src);
        Console.WriteLine("Loaded: " + mod.Assembly.FullName);
        Console.WriteLine("Types: " + mod.GetTypes().Count());

        // 收集外部类型引用
        var externals = new HashSet<string>();
        foreach (var tr in mod.GetTypeRefs())
        {
            if (string.IsNullOrEmpty(tr.Namespace)) continue;
            externals.Add(tr.Namespace + "." + tr.Name);
        }

        // 收集被引用的成员，按声明类型分组
        var members = new Dictionary<string, HashSet<string>>();
        foreach (var mr in mod.GetMemberRefs())
        {
            string decl = mr.DeclaringType?.FullName ?? "?";
            if (!members.TryGetValue(decl, out var set))
            {
                set = new HashSet<string>();
                members[decl] = set;
            }
            set.Add(mr.Name);
        }

        // 收集 Harmony 补丁目标
        var patches = new List<string>();
        foreach (var t in mod.GetTypes())
        {
            foreach (var m in t.Methods)
            {
                foreach (var ca in m.CustomAttributes)
                {
                    if (!ca.AttributeType.Name.Contains("HarmonyPatch")) continue;
                    var vals = ca.ConstructorArguments
                        .Select(x => x.Value == null ? "null" : x.Value.ToString())
                        .ToList();
                    patches.Add($"{t.FullName}.{m.Name}  ->  {string.Join(" | ", vals)}");
                }
            }
        }

        using (var sw = new StreamWriter(refsOut))
        {
            sw.WriteLine("##### " + mod.Assembly.FullName + " #####");

            sw.WriteLine();
            sw.WriteLine("### HARMONY PATCH TARGETS (" + patches.Count + ") ###");
            foreach (var p in patches.OrderBy(x => x)) sw.WriteLine(p);

            sw.WriteLine();
            sw.WriteLine("### EXTERNAL TYPE REFERENCES (" + externals.Count + ") ###");
            foreach (var t in externals.OrderBy(x => x)) sw.WriteLine(t);

            sw.WriteLine();
            sw.WriteLine("### REFERENCED MEMBERS BY TYPE (" + members.Count + ") ###");
            foreach (var kv in members.OrderBy(x => x.Key))
            {
                sw.WriteLine(kv.Key);
                foreach (var m in kv.Value.OrderBy(x => x)) sw.WriteLine("    " + m);
            }
        }

        // 重新写出标准化 DLL，供 ilspycmd 反编译
        if (File.Exists(outDll)) File.Delete(outDll);
        var wo = new dnlib.DotNet.Writer.ModuleWriterOptions(mod);
        wo.MetadataOptions.Flags |= dnlib.DotNet.Writer.MetadataFlags.KeepOldMaxStack;
        wo.Logger = dnlib.DotNet.DummyLogger.NoThrowInstance;
        mod.Write(outDll, wo);

        Console.WriteLine("patches: " + patches.Count);
        Console.WriteLine("external types: " + externals.Count);
        Console.WriteLine("member types: " + members.Count);
        Console.WriteLine("refs -> " + refsOut);
        Console.WriteLine("normalized -> " + outDll);
        return 0;
    }
}
