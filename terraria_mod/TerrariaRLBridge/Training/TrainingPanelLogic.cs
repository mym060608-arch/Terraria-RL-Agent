using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
namespace TerrariaRLBridge.Training;

// 与 UI 共用的状态判断和列表查询；不依赖游戏、不读取模型。
public static class TrainingPanelLogic
{
    // 图表和无游戏测试共用同一解析入口；steps 是绘图坐标，实时曲线使用回合序号。
    public static JsonElement[] ChartPoints(JsonElement data) => data.ValueKind == JsonValueKind.Array
        ? data.EnumerateArray().Where(p => Number(p,"steps").HasValue).ToArray() : Array.Empty<JsonElement>();
    public static string StatusActionKind(bool evaluation, string state, bool saving) =>
        saving ? "wait" : Busy(state) ? "stop" : evaluation ? "evaluation_config" : "resume";
    public const int ServiceVersion = 8;
    public static string ServiceBlock(int version, string updateState) => version < ServiceVersion
        ? "训练服务版本过旧：请更新本地仓库并运行 training/install-service.cmd"
        : version > ServiceVersion ? "Mod 版本过旧：请更新并重新构建加载 Mod"
        : updateState is not ("" or "current") ? "服务等待更新或需检查，请查看训练状态页" : null;
    public const int MaxAdditionalSteps = 10_000_000;
    public static bool TrySeconds(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 10 and <= 600;
    public static bool TrySteps(string text, out int steps) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out steps) && steps is >= 1 and <= MaxAdditionalSteps;

    public static bool Busy(string state) => state is "connecting" or "awaiting_authorization" or "running" or "waiting_game" or "saving";
    public static string StateName(string state) => state switch {
        "idle" => "待命", "connecting" => "连接中", "awaiting_authorization" => "等待授权", "running" => "训练中",
        "waiting_game" => "等待游戏", "saving" => "正在保存", "paused" => "已暂停", "stopped" => "已停止",
        "completed" => "已完成", "error" => "错误", "offline" => "未连接",
        "interrupted_or_active" => "上次未正常结束", "created" => "已创建", "invalid" => "无效档案", "legacy" => "旧版目录",
        "rejected" => "请求被拒绝", _ => state ?? "未知" };
    public static string StartReason(string state, bool owned, string pending, string command, string id, IEnumerable<JsonElement> archives, bool current)
    {
        if (state is "unknown" or "offline") return "训练服务尚未连接";
        if (Busy(state) || owned) return state == "saving" ? "正在保存，请等待已暂停/已停止" : "已有训练任务，请先暂停或停止";
        if (pending != null && pending is not ("status" or "archives")) return "操作请求处理中";
        if (command != "new") {
            if (string.IsNullOrEmpty(id)) return "请先选择档案";
            // 当前档案以服务返回的 ID 为准，不能因列表未刷新而禁止恢复。
            if (!current) {
                var item = archives.FirstOrDefault(a => Text(a,"id") == id);
                if (item.ValueKind == JsonValueKind.Undefined) return "所选档案不在列表，请刷新";
                if ((command is "branch" or "evaluate") && Child(item,"checkpoints") is { ValueKind: JsonValueKind.Array } choices && choices.EnumerateArray().Any(c => Text(c,"error")=="")) return null;
                if (!Flag(item,"compatible")) return "不可加载：" + Text(item,"incompatibility");
            }
        }
        return null;
    }
    public static string Text(JsonElement row, string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : "";
    public static bool Flag(JsonElement row,string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var v) && v.ValueKind == JsonValueKind.True;
    public static JsonElement Child(JsonElement row,string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var v) ? v : default;
    // TryGetDouble 对 null/字符串会抛 InvalidOperationException；必须先限定 Number 类型。
    public static double? Number(JsonElement row,string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n) && double.IsFinite(n) ? n : null;
    // 列表只显示四个可操作状态；只有当前活动档案传入实时服务状态时才算训练中/保存中。
    // 档案自身残留的 running/connecting 不能当成正在训练，否则崩溃后旧档案会一直显示训练中。
    public static string ListState(JsonElement row, string liveState = null)
    {
        if (liveState != null) {
            if (liveState is "connecting" or "awaiting_authorization" or "running" or "waiting_game") return "训练中";
            if (liveState == "saving") return "保存中";
        }
        if (!Flag(row, "compatible") || Number(row, "model_steps") == null) return "不可续训";
        return "可续训";
    }
    public static string ListStateReason(JsonElement row)
    {
        if (!Flag(row, "compatible")) {
            string reason = Text(row, "incompatibility");
            return string.IsNullOrEmpty(reason) ? "档案不兼容" : reason;
        }
        if (Number(row, "model_steps") == null) return "目录中没有可恢复的 last.zip";
        return "";
    }
    // 详情显示上次结束方式；列表不展示这个细分状态。
    public static string EndReason(JsonElement row)
    {
        string state = Text(row, "state"), error = Text(row, "error");
        return state switch {
            "paused" => "用户暂停，检查点已保存",
            "stopped" => "用户停止，检查点已保存",
            "completed" => "训练完成，检查点已保存",
            "error" => "异常中断" + (string.IsNullOrEmpty(error) ? "" : "：" + error),
            "interrupted_or_active" => "上次未正常结束，不能确认最新检查点",
            "created" => "尚未开始训练",
            "legacy" => "旧版档案（T06/T07 契约）",
            "invalid" => "档案元数据无效",
            _ => "未知（" + (string.IsNullOrEmpty(state) ? "无状态" : state) + "）"
        };
    }
    public static string SourceLabel(JsonElement row)
    {
        var source = Child(row, "source");
        if (source.ValueKind == JsonValueKind.Object)
            return "分支自 " + Text(source, "id") + "（继承 " + Text(source, "model_steps") + " 步）";
        return Flag(row, "legacy") ? "旧版目录（无 archive.json）" : "本机新建";
    }
    // 按像素宽度截断并补省略号；不依赖字体，方便测试。
    public static string Fit(string text, float width, float scale, Func<string, float> measure)
    {
        text ??= "";
        if (width <= 0 || measure == null) return text;
        if (measure(text) * scale <= width) return text;
        const string ellipsis = "…";
        int end = text.Length;
        while (end > 0) {
            end--;
            if (end > 0 && char.IsLowSurrogate(text[end])) end--;
            string candidate = text[..end] + ellipsis;
            if (measure(candidate) * scale <= width) return candidate;
        }
        return ellipsis;
    }
    public static List<JsonElement> Query(IEnumerable<JsonElement> rows, string search, string boss, string weapon, bool favorites, string state, string sort, bool descending)
    {
        var query = rows.Where(a => Text(a,"name").Contains(search ?? "",StringComparison.OrdinalIgnoreCase)
            && (boss == "" || Text(Child(a,"config"),"boss_id") == boss)
            && (weapon == "" || Text(Child(a,"config"),"loadout_id") == weapon)
            && (!favorites || Flag(a,"favorite")) && (state == "" || Text(a,"state") == state));
        double? Score(JsonElement a) => sort switch {
            "steps" => Number(a,"model_steps"), "win_rate" => Number(Child(a,"stats"),"win_rate"),
            "reward" => Number(Child(a,"stats"),"recent_reward"),
            _ => DateTimeOffset.TryParse(Text(a,sort == "created" ? "created_at" : "last_trained"),out var date) ? date.UtcTicks : null };
        // 缺失值始终置后，未知胜率绝不当零。
        var ordered = query.OrderBy(a => !Score(a).HasValue);
        return (descending ? ordered.ThenByDescending(Score) : ordered.ThenBy(Score)).ThenBy(a=>Text(a,"id"),StringComparer.Ordinal).ToList();
    }
}

public sealed record PanelIntent(string Command, string ArchiveId, string Name = "", bool Current = false, int Steps = 0, string Checkpoint = "last.zip", string RewardVersion = null, string TimeOfDay = null, string Weather = null, int? BossInitialHpPercent = null, int? Seconds = null);
public sealed class PanelIntentQueue
{
    public PanelIntent Pending { get; private set; }
    public bool Enqueue(PanelIntent intent) { if (Pending != null) return false; Pending = intent; return true; }
    public PanelIntent Take() { var value = Pending; Pending = null; return value; }
    public void Clear() => Pending = null;
}

// 输入框共享的草稿/取消/Unicode 光标模型；IME 组合文本不进入此对象。
public sealed class TrainingTextBuffer
{
    public string Text { get; private set; } = "";
    public int Cursor { get; private set; }
    private string original = "";
    public void Set(string value) {
        // 服务端名称上限 80 字符；预填值（如分支名）同样截断，避免提交必被拒绝的名称。
        value ??= "";
        if (value.Length > 80) value = value[..80];
        if (value.Length > 0 && char.IsHighSurrogate(value[^1])) value = value[..^1];
        Text = value; Cursor = Text.Length;
    }
    public void Begin() => original = Text;
    public void Cancel() => Set(original);
    public void Move(int direction) {
        int[] edges = StringInfo.ParseCombiningCharacters(Text).Append(Text.Length).ToArray();
        Cursor = direction < 0 ? edges.LastOrDefault(i=>i<Cursor) : edges.FirstOrDefault(i=>i>Cursor,Text.Length);
    }
    public void Home() => Cursor=0;
    public void End() => Cursor=Text.Length;
    public void Delete() { int old=Cursor; Move(1); int next=Cursor; Cursor=old; Text=Text.Remove(old,next-old); }
    public string Prefix => Text[..Cursor];
    public string Suffix => Text[Cursor..];
    public void ReplacePrefix(string value) {
        value = new string(value.Where(c=>!char.IsControl(c)).ToArray());
        string suffix=Suffix;
        int limit=Math.Max(0,80-suffix.Length);
        if (value.Length>limit) value=value[..limit];
        if(value.Length>0 && char.IsHighSurrogate(value[^1])) value=value[..^1];
        Text=value+suffix; Cursor=value.Length;
    }
}

// 恢复查询最多每分钟一次、连续三次；稳定在线一分钟后重新允许恢复。
public sealed class ServiceRecoveryGate
{
    private DateTime next, onlineSince;
    private int attempts;
    public bool TryBegin(DateTime now, bool visible, bool offline, bool inFlight) {
        if (!offline) {
            if (onlineSince == default) onlineSince = now;
            if (now - onlineSince >= TimeSpan.FromMinutes(1)) attempts = 0;
            return false;
        }
        onlineSince = default;
        if (!visible || inFlight || attempts >= 3 || now < next) return false;
        attempts++; next = now.AddMinutes(1); return true;
    }
}

// UI 刷新和单次连接拒绝不结束启动等待；只有连通或完整期限到达才结束。
public sealed class ServiceStartupWait
{
    private DateTime until;
    public void Begin(DateTime now) => until = now.AddSeconds(60);
    public bool Waiting(DateTime now) => until != default && now < until;
    public void Connected() => until = default;
    public bool Expire(DateTime now) {
        if (until == default || now < until) return false;
        until = default; return true;
    }
}

// 只在响应明确携带曲线时替换。结束、停止及不带曲线的响应保留已收到的数据。
public sealed class LiveRewardTrend
{
    public JsonElement Points { get; private set; }
    public string Label { get; private set; } = "奖励 · 训练回合序号";
    public bool Apply(JsonElement response) {
        if (!response.TryGetProperty("trend",out var trend) || trend.ValueKind != JsonValueKind.Array) return false;
        Points=trend.Clone();
        Label=TrainingPanelLogic.Text(response,"mode")=="evaluation" ? "奖励 · 评估回合序号" : "奖励 · 训练回合序号";
        return true;
    }
}
