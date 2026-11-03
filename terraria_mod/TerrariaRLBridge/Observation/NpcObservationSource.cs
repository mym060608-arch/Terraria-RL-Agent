using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

// 只维护观测私有标记，不修改 NPC 游戏状态；SetDefaults 也覆盖对象重用/变形。
public sealed class ObservationGlobalNpc : GlobalNPC
{
	public override bool InstancePerEntity => true;
	internal object LifetimeToken { get; private set; } = new();
	public override void SetDefaults(NPC npc) => LifetimeToken = new();
	public override void OnSpawn(NPC npc, IEntitySource source)
	{
		LifetimeToken = new();
		ModContent.GetInstance<PlayerObservationSystem>().NpcIdentities.Spawn(npc.whoAmI, LifetimeToken);
	}
}

internal sealed class NpcObservationSource : INpcObservationSource
{
	private readonly NpcIdentityRegistry identities;
	public NpcObservationSource(NpcIdentityRegistry identities) => this.identities = identities;
	public int Count => Main.maxNPCs;
	public NpcObservationInput Read(int slot, ulong session)
	{
		NPC npc = Main.npc[slot] ?? throw new InvalidOperationException("NPC slot missing");
		if (!npc.active) return default;
		var token = npc.GetGlobalNPC<ObservationGlobalNpc>().LifetimeToken;
		var identity = new TargetIdentity(session, npc.whoAmI, identities.Observe(slot, token));
		var center = npc.Center;
		return new(npc.whoAmI, npc.active, npc.life, npc.lifeMax, npc.friendly, npc.townNPC,
			npc.CanBeChasedBy(), center.X, center.Y, npc.velocity.X, npc.velocity.Y, identity);
	}
	public bool IsCurrent(TargetIdentity identity)
	{
		NPC npc = Main.npc[identity.WhoAmI];
		return npc != null && npc.active && npc.whoAmI == identity.WhoAmI &&
			identities.Matches(identity.WhoAmI, npc.GetGlobalNPC<ObservationGlobalNpc>().LifetimeToken, identity.SpawnSequence);
	}
}
