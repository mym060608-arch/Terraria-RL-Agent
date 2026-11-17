using System.Collections.Generic;
using Terraria;

namespace TerrariaRLBridge.Training;

// 归属不存于会被原生 SetDefaults 重建的 GlobalNPC；按当前槽位与对象引用核对。
public sealed class ArenaNpcRegistry
{
    private readonly Dictionary<int, NPC> owned = new();
    public void Spawned(NPC npc, bool training)
    {
        owned.Remove(npc.whoAmI);
        if (training && !npc.friendly && !npc.townNPC) owned[npc.whoAmI] = npc;
    }
    public bool Contains(NPC npc) => !npc.townNPC &&
        owned.TryGetValue(npc.whoAmI, out var entity) && ReferenceEquals(entity, npc);
    public void Cleanup(IEnumerable<NPC> npcs)
    {
        foreach (var npc in npcs)
            if (npc.active && Contains(npc)) npc.active = false; // 不 Kill，不触发掉落/击败事件。
        owned.Clear();
    }
}
