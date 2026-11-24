using System.Collections.Generic;

namespace TerrariaRLBridge.Training;

// 在 tML 完成输入配置加载后，每个配置对象仅补一次缺失默认值。
public sealed class TrainingKeyDefaults
{
    // 绑定配置与运行时 Triggers 是两张表；注册完成不等于本帧可读取 JustPressed。
    // 由 tML 的下一次输入更新初始化触发器，不手动重置全局输入或改写用户绑定。
    public static bool CanRead(bool gameMenu, Dictionary<string, bool> triggers, string name) =>
        !gameMenu && triggers != null && triggers.ContainsKey(name);

    private readonly HashSet<Dictionary<string, List<string>>> initialized = new();
    public bool Apply(Dictionary<string, List<string>> keys, string name)
    {
        if (!initialized.Add(keys)) return false;
        if (keys.TryGetValue(name, out var assigned) && assigned.Count > 0) return false;
        keys[name] = new List<string> { "P" };
        return true;
    }
}
