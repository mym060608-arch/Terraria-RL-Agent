using System.Collections.Generic;

namespace TerrariaRLBridge.Training;

// 在 tML 完成输入配置加载后，每个配置对象仅补一次缺失默认值。
public sealed class TrainingKeyDefaults
{
    private readonly HashSet<Dictionary<string, List<string>>> initialized = new();
    public bool Apply(Dictionary<string, List<string>> keys, string name)
    {
        if (!initialized.Add(keys)) return false;
        if (keys.TryGetValue(name, out var assigned) && assigned.Count > 0) return false;
        keys[name] = new List<string> { "P" };
        return true;
    }
}
