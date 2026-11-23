using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Training;

// 只在单人训练会话持有环境；不改原版冻结开关、风力或事件标志。
public sealed class TrainingEnvironmentSystem : ModSystem
{
    private bool held, day, rain, oldDay, oldRain;
    private double oldTime;
    private double oldRainTime;
    private float oldMaxRain;
    public void Begin(string timeOfDay, string weather)
    {
        if (held || Main.netMode != NetmodeID.SinglePlayer ||
            !ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld) return;
        oldDay = Main.dayTime; oldTime = Main.time;
        oldRain = Main.raining; oldRainTime = Main.rainTime; oldMaxRain = Main.maxRaining;
        day = timeOfDay == "day"; rain = weather == "rain"; held = true;
        Apply();
    }
    private void Apply()
    {
        if (!held) return;
        if (Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer ||
            !ModContent.GetInstance<TrainingWorldSystem>().IsTrainingWorld) { End(); return; }
        Main.dayTime = day; Main.time = day ? 27000 : 16200;
        Main.raining = rain; Main.rainTime = rain ? 3600 : 0; Main.maxRaining = rain ? .6f : 0f;
    }
    // 时间更新前后都锁定，避免跨昼夜；世界更新后覆盖原版随机雨量变化。
    public override void PreUpdateTime() => Apply();
    public override void PostUpdateTime() => Apply();
    public override void PreUpdateWorld() => Apply();
    public override void PostUpdateWorld() => Apply();
    public void End()
    {
        if (!held) return;
        held = false;
        Main.dayTime = oldDay; Main.time = oldTime;
        Main.raining = oldRain; Main.rainTime = oldRainTime; Main.maxRaining = oldMaxRain;
    }
    public override void OnWorldUnload() => End();
    public override void ClearWorld() => End();
    public override void Unload() => End();
}
