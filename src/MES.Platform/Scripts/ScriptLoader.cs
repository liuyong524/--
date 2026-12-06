using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MES.Platform.Scripts;

public class ScriptLoader
{
    public IReadOnlyList<Type> ScanForStnTypes(string pluginDir)
    {
        if (!Directory.Exists(pluginDir))
            return new List<Type>();

        var result = new List<Type>();
        foreach (var dll in Directory.EnumerateFiles(pluginDir, "*.dll"))
        {
            try
            {
                var asm = Assembly.LoadFrom(dll);
                foreach (var type in asm.GetTypes())
                {
                    if (!type.IsAbstract && IsAssignableToGenericStnProcess(type))
                        result.Add(type);
                }
            }
            catch
            {
                // 单个 dll 加载异常忽略，不阻断其余插件扫描
            }
        }
        return result;
    }

    private bool IsAssignableToGenericStnProcess(Type type)
    {
        var current = type.BaseType;
        while (current != null)
        {
            if (current.FullName == "MES.Platform.Stations.StnProcess")
                return true;
            current = current.BaseType;
        }
        return false;
    }
}