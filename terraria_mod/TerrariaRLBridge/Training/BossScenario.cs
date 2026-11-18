using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.DataStructures;

namespace TerrariaRLBridge.Training;

// 竞技场负责通用角色重置/安全清理；场景负责每轮生成和终态奖励。
public interface IBossScenario
{
    string Id { get; }
    int NpcType { get; }
    int Spawn(Vector2 bottom, int target);
    bool Advance(BossEpisode episode, bool dead, bool killed, bool present);
}

public sealed class KingSlimeScenario : IBossScenario
{
    public string Id => "king_slime";
    public int NpcType => NPCID.KingSlime;
    public int Spawn(Vector2 bottom, int target) => NPC.NewNPC(new EntitySource_Misc("RLTraining"),
        (int)bottom.X, (int)bottom.Y, NpcType, Target: target);
    public bool Advance(BossEpisode episode, bool dead, bool killed, bool present) =>
        episode.Advance(dead, killed, present);
}
