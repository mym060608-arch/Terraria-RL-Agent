using System.Text.Json;
using TerrariaRLBridge.Transport;
using TerrariaRLBridge.Players;
using Terraria.ModLoader;
using TMain = Terraria.Main;
using Keys = TerrariaRLBridge.TerrariaRLBridge;
int count=0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
string Field(object o,string key) => JsonSerializer.SerializeToElement(o).GetProperty(key).ToString();
// 模拟 ModKeybind.JustPressed 的真实索引访问；菜单/重载帧必须先通过同一读取门控。
const string pendingKey = "TerrariaRLBridge/TrainingPanel";
var pendingTriggers = new Dictionary<string, bool>();
bool ReadPress(bool menu) => TerrariaRLBridge.Training.TrainingKeyDefaults.CanRead(menu, pendingTriggers, pendingKey)
    && pendingTriggers[pendingKey];
Check(!ReadPress(true), "menu reload frame must not read uninitialized ModKeybind.JustPressed");
Check(!ReadPress(false), "world entry waits for native trigger initialization without throwing");
pendingTriggers[pendingKey] = false;
Check(!ReadPress(false), "initialized released key does not toggle panel");
pendingTriggers[pendingKey] = true;
Check(ReadPress(false), "initialized press toggles panel");
Check(!ReadPress(true), "menu never consumes panel hotkey even when trigger is ready");
pendingTriggers.Clear();
Check(!ReadPress(false), "mod reload missing trigger is deferred again");
pendingTriggers[pendingKey] = true;
Check(ReadPress(false), "native reinitialization restores normal reading");

double now=0;
var defaults = new TerrariaRLBridge.Training.TrainingKeyDefaults();
const string panelKey = "TerrariaRLBridge/TrainingPanel";
var profile = new Dictionary<string, List<string>> { [panelKey] = new() };
Check(defaults.Apply(profile, panelKey) && profile[panelKey].SequenceEqual(new[] { "P" }), "empty new mod binding gets P after profile load");
profile[panelKey].Clear();
Check(!defaults.Apply(profile, panelKey) && profile[panelKey].Count == 0, "user unbind is not overwritten during session");
var customProfile = new Dictionary<string, List<string>> { [panelKey] = new() { "O" } };
Check(!defaults.Apply(customProfile, panelKey) && customProfile[panelKey][0] == "O", "saved custom key survives initialization");
var a=new RemoteActions(()=>now);
string World() => Field(a.Info("s"), "action_world_id");
void Arm() { a.Enable(); a.Safety(true); }
Check(Field(a.Submit(World(),1,false,1),"reason")=="unauthorized","default disabled");
Arm(); Check(Field(a.Submit("old",1,false,1),"reason")=="world_mismatch","world identity");
Check(Field(a.Submit(World(),2,false,1),"reason")=="invalid_parameters","invalid direction");
Check(Field(a.Submit(World(),1,false,31),"reason")=="invalid_parameters","bounded duration");
a.Submit(World(),-1,true,2); Check(Field(a.Info("s"),"state")=="received","receipt is not application");
Check(Field(a.Submit(World(),1,false,2),"reason")=="busy","no queue");
Check(a.Tick(out var x,out var j) && x==-1 && j,"first native input");
Check(a.Tick(out _,out _) && !a.Tick(out _,out _) && Field(a.Info("s"),"state")=="completed","finite ticks without requests");
a.Submit(World(),1,false,30); now=751; Check(!a.Tick(out _,out _) && Field(a.Info("s"),"reason")=="timeout","wall clock expiry");
Check(double.Parse(Field(a.Info("s"), "main_thread_age_ms")) == 751, "window stall age reported without refreshing heartbeat from network");
Check(a.Enabled, "action expiry does not revoke training authorization");
Arm(); a.Submit(World(),1,false,3); a.Safety(false); Check(!a.Tick(out _,out _),"unsafe cancellation");
Arm(); a.Submit(World(),1,false,3); a.Disable("disconnected"); Check(!a.Enabled && !a.Tick(out _,out _),"disconnect revokes");
Arm(); string old=World(); a.NewWorld(); Check(!a.Enabled && old!=World(),"world resets authorization");
Arm(); now+=251; Check(Field(a.Submit(World(),1,false,1),"reason")=="unsafe_context","stale main thread heartbeat");
Arm(); a.Submit(World(),1,false,1); a.Stop(World()); Check(!a.Enabled && !a.Tick(out _,out _),"stop cancels before application");
Arm();
a.ConfigureRound("episode", 0, true);
Check(Field(a.RequestRound(World(), "wrong", 0), "state")=="rejected", "reset rejects stale session");
Check(Field(a.RequestRound(World(), "episode", 0), "state")=="received" && a.ConsumeReset() && !a.ConsumeReset(), "reset consumed exactly once");
a.ConfigureRound("episode", 1, false);
Check(Field(a.RequestRound(World(), "episode", 0), "state")=="rejected", "reset rejects old round");
a.Submit(World(),1,true,4,true,true,-1,true);
Check(a.Tick(out _,out _) && a.CombatTick(out var fire,out var aim,out var dash,out var ct) && fire && aim==-1 && dash && ct==1, "combat combinations");
a.Disable("emergency_stop");
Check(!a.CombatTick(out _,out _,out _,out _), "combat revoked on stop");
Arm();
var combatPayload = JsonSerializer.SerializeToUtf8Bytes(new { transport_instance_id="s", action_world_id=World(), move_x=1, jump=true, ticks=4, shoot=true, aim=0, dash=true });
Check(JsonDocument.Parse(ActionProtocol.Handle(14,combatPayload,a,"s")).RootElement.GetProperty("state").GetString()=="received", "combat protocol accepted");
Check(JsonDocument.Parse(ActionProtocol.Handle(11,combatPayload,a,"s")).RootElement.GetProperty("reason").GetString()=="invalid_parameters", "legacy protocol still strict");
a.Disable("done");
await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Task.Run(()=>{for(int i=0;i<10000;i++){a.Safety(true); a.Info("s"); a.Disable("race"); a.Tick(out var v,out var b);}})));
Check(!a.Enabled,"concurrent safety and cancellation");
var p=new RLControlPlayer(); var remote=ModContent.GetInstance<BridgeSystem>().Actions;
void Frame() { p.ProcessTriggers(new()); p.SetControls(); }
remote.Enable(); remote.Safety(true);
remote.Submit(Field(remote.Info("s"),"action_world_id"),1,true,4,true,true,0,true);
Frame(); Check(p.Player.controlUseItem && p.Player.controlJump && !p.Player.controlRight, "combat dash release phase");
Frame(); Check(p.Player.controlRight && p.Player.controlUseItem, "combat dash first press with fire");
Frame(); Check(!p.Player.controlRight, "combat dash second release");
Frame(); Check(p.Player.controlRight, "combat dash second press");
remote.Disable("disconnected"); Frame();
Check(!p.Player.controlUseItem && !p.CombatActive && !p.Player.controlRight, "combat disconnect clears firing and movement");
// 连续悬停面板时原生 delayUseItem 每帧重新置位，不能吞掉已授权的 shoot。
foreach (bool hover in new[] { false, true }) {
 remote.Enable(); remote.Safety(true);
 remote.Submit(Field(remote.Info("s"),"action_world_id"),1,false,4,true,true,0,false);
 p.Player.mouseInterface = hover; p.Player.delayUseItem = hover;
 for (int tick=0; tick<4; tick++) {
  Frame(); p.Player.ApplyNativeItemInputGate();
  Check(p.Player.controlRight && p.Player.controlUseItem, $"native shoot survives panel hover={hover} tick={tick}");
 }
 remote.Disable("disconnected"); Frame(); p.Player.ApplyNativeItemInputGate();
 Check(!p.Player.controlUseItem && !p.Player.controlRight, "panel cannot retain remote inputs after disconnect");
}
p.Player.mouseInterface = false; p.Player.delayUseItem = false;
foreach (string context in new[] { "no_shoot", "movement_only", "inventory", "text", "background", "stop" }) {
 remote.Enable(); remote.Safety(true);
 remote.Submit(Field(remote.Info("s"),"action_world_id"),1,false,4,context!="movement_only",context!="no_shoot",0,false);
 p.Player.mouseInterface = true; p.Player.delayUseItem = true;
 TMain.playerInventory = context=="inventory";
 Terraria.GameInput.PlayerInput.WritingText = context=="text";
 TMain.hasFocus = context!="background";
 RLControlPlayer.BackgroundPermission = () => context=="background";
 Keys.StopAutoMove.JustPressed = context=="stop";
 Frame(); p.Player.ApplyNativeItemInputGate();
 Check(p.Player.controlUseItem == (context=="background"), "panel input gate respects " + context);
 Check(p.Player.mouseInterface, "remote input retains manual UI capture " + context);
 TMain.playerInventory = false; Terraria.GameInput.PlayerInput.WritingText = false; TMain.hasFocus = true;
 RLControlPlayer.BackgroundPermission = () => false; Keys.StopAutoMove.JustPressed = false;
 remote.Disable("test_done"); Frame();
}
// 停止后物理鼠标仍必须通过原生 UI 防连点保护。
p.Player.controlUseItem = true; p.Player.ApplyNativeItemInputGate();
Check(!p.Player.controlUseItem, "manual click remains blocked over panel after training stops");
p.Player.mouseInterface = false; p.Player.delayUseItem = false;
Keys.AutoLeft.JustPressed=true; Frame(); Keys.AutoLeft.JustPressed=false;
Check(p.AutoActive && p.Player.controlLeft,"Phase01 left");
Keys.AutoRight.JustPressed=true; Frame(); Keys.AutoRight.JustPressed=false;
Check(p.AutoActive && p.Player.controlRight && !p.Player.controlLeft,"Phase01 right");
Keys.StopAutoMove.JustPressed=true; Keys.AutoLeft.JustPressed=true; Frame(); Keys.StopAutoMove.JustPressed=false; Keys.AutoLeft.JustPressed=false;
Check(!p.AutoActive,"Phase01 stop priority");
remote.Enable(); remote.Safety(true); remote.Submit(Field(remote.Info("s"),"action_world_id"),1,true,30); Frame();
Check(p.Player.controlRight && p.Player.controlJump,"remote native controls");
remote.Disable("new_connection"); Frame();
Check(!p.Player.controlRight && !p.Player.controlJump && !remote.Enabled,"new connection releases native input on main thread");
remote.Enable(); remote.Safety(true); remote.Submit(Field(remote.Info("s"),"action_world_id"),1,true,30); Frame();
Keys.AutoLeft.JustPressed=true; Frame(); Keys.AutoLeft.JustPressed=false; Check(!p.AutoActive,"ownership conflict");
Keys.StopAutoMove.JustPressed=true; Frame(); Keys.StopAutoMove.JustPressed=false;
Check(!remote.Enabled && !p.Player.controlRight && !p.Player.controlJump,"emergency release");
p.Player.controlLeft=true; Frame(); Check(p.Player.controlLeft,"manual restored");
foreach(string field in new[]{"gamePaused","playerInventory","drawingPlayerChat","blockInput","gameMenu","ingameOptionsWindow","inFancyUI","mapFullscreen","editSign","editChest"}) {
 remote.Enable(); remote.Safety(true); remote.Submit(Field(remote.Info("s"),"action_world_id"),1,true,30); Frame();
 typeof(TMain).GetField(field).SetValue(null,true); Frame(); Check(!p.Player.controlRight && !p.Player.controlJump,"release "+field); typeof(TMain).GetField(field).SetValue(null,false);
}
foreach(string context in new[]{"death","focus","text","npc","multiplayer"}) {
 remote.Enable(); remote.Safety(true); remote.Submit(Field(remote.Info("s"),"action_world_id"),1,true,30); Frame();
 p.Player.dead=context=="death"; TMain.hasFocus=context!="focus"; Terraria.GameInput.PlayerInput.WritingText=context=="text"; p.Player.talkNPC=context=="npc"?0:-1; TMain.netMode=context=="multiplayer"?1:0;
 Frame(); Check(!p.Player.controlRight && !p.Player.controlJump,"release "+context);
 p.Player.dead=false; TMain.hasFocus=true; Terraria.GameInput.PlayerInput.WritingText=false; p.Player.talkNPC=-1; TMain.netMode=0;
}
Arm(); a.Submit(World(),1,true,1);
bool wrote=false;
a.Tick(out _,out _, (x,j)=> { Check(Field(a.Info("s"),"state")=="received", "application ACK follows write"); wrote=x==1 && j; });
Check(wrote && Field(a.Info("s"),"state")=="applied","application publication");
foreach (int percent in new[] { 1, 30, 60, 100 })
    Check(TerrariaRLBridge.Training.BossEpisode.InitialLife(2000, percent) == 20 * percent, "initial HP percentage " + percent);
Check(TerrariaRLBridge.Training.BossEpisode.InitialLife(1, 1) == 1, "minimum initial HP");
var episode = new TerrariaRLBridge.Training.BossEpisode();
Check(!episode.Active && !episode.Advance(false, true, false), "arena defaults off");
episode.Arm(2); episode.Begin(); episode.Begin();
Check(episode.Round == 1, "arena cannot double begin");
Check(!episode.Advance(false, false, true), "arena alive before deadline");
Check(episode.Advance(false, false, true) && episode.Result == "timeout" && episode.Reward == -1, "arena timeout");
Check(!episode.Advance(true, true, false) && episode.Losses == 1, "arena terminal exactly once");
episode.Begin(); episode.Advance(false, true, false);
Check(episode.Wins == 1 && episode.TotalReward == 0, "arena verified victory rewards");
episode.Begin(); episode.Advance(true, true, false);
Check(episode.Result == "death" && episode.Wins == 1, "arena death wins simultaneous tie");
episode.Begin(); episode.Advance(false, false, false);
Check(episode.Result == "despawn" && episode.Wins == 1, "arena disappearance is not victory");
episode.Stop("emergency_stop"); int rounds = episode.Round; episode.Begin();
Check(!episode.Active && episode.Round == rounds, "arena stop cannot restart");
long generation = a.Revocation; a.Disable("disconnected"); a.Enable();
Check(a.Revocation != generation, "arena sees revocation even after reauthorization");
Arm(); a.Submit(World(), 1, false, 5); a.CancelPending("arena_reset");
Check(a.Enabled && !a.Tick(out _, out _), "arena reset cancels old input without granting authority");
p.Player.dead = true;
Check(p.CanArenaUpdate() && !p.CanRemoteControl(), "arena can reset dead player without remote death bypass");
TMain.hasFocus = false;
Check(!p.CanArenaUpdate(), "arena death does not bypass focus safety");
 p.Player.dead = false;
 TerrariaRLBridge.Players.RLControlPlayer.BackgroundPermission = () => true;
 Check(p.CanRemoteControl(), "dedicated background permission permits unfocused native controls");
 remote.Enable(); remote.Safety(true);
 remote.Submit(Field(remote.Info("s"), "action_world_id"), 1, true, 10);
 Frame();
 Check(p.Player.controlRight && p.Player.controlJump, "background action uses player controls");
 remote.Disable("disconnected"); Frame();
 Check(!p.Player.controlRight && !p.Player.controlJump, "background disconnect releases inputs");
 TMain.playerInventory = true;
 Check(!p.CanRemoteControl(), "background permission preserves inventory safety");
 TMain.playerInventory = false;
 TerrariaRLBridge.Players.RLControlPlayer.BackgroundPermission = () => false;
 Check(!p.CanRemoteControl(), "ending background permission restores focus safety");
 TMain.hasFocus = true;
var trainee = new Terraria.Player { ConsumedLifeCrystals = 15, ConsumedLifeFruit = 20,
    ConsumedManaCrystals = 9, statLife = 470, statMana = 180 };
trainee.inventory[30].SetDefaults(9999); trainee.miscEquips[0].SetDefaults(9999);
TerrariaRLBridge.Training.BossLoadout.Apply(trainee);
Check(trainee.statLife == 100 && trainee.statLifeMax == 100 && trainee.statLifeMax2 == 100 &&
      trainee.statMana == 20 && trainee.statManaMax == 20 && trainee.statManaMax2 == 20,
      "musket reset normalizes upgraded player to 100 life and 20 mana");
Terraria.ModLoader.PlayerLoader.ResetMaxStatsToVanilla(trainee);
Check(trainee.statLifeMax == 100 && trainee.statManaMax == 20,
      "musket reset clears permanent upgrade sources");
Check(trainee.inventory[0].type == Terraria.ID.ItemID.Musket && trainee.inventory[54].stack == 999 &&
      trainee.inventory[54].type == Terraria.ID.ItemID.MusketBall && trainee.armor[0].type == Terraria.ID.ItemID.GoldHelmet &&
      trainee.inventory[30].type == 0 && trainee.miscEquips[0].type == 0,
      "musket preset replaces old equipment and ammo");
trainee.statLife = 1; trainee.statMana = 0; trainee.inventory[54].stack = 5;
TerrariaRLBridge.Training.BossLoadout.Apply(trainee);
Check(trainee.statLife == 100 && trainee.statMana == 20 && trainee.inventory[54].stack == 999 &&
      trainee.inventory.Count(item => item.type == Terraria.ID.ItemID.Musket) == 1 &&
      trainee.inventory.Count(item => item.type != 0) == 2, "musket repeated reset refills without accumulation");
Check(trainee.armor.Take(8).Select(i=>i.type).SequenceEqual(new[]{92,83,79,54,159,2423,3097,857}) &&
      trainee.armor.All(i=>i.prefix==0) && trainee.inventory[0].prefix==0, "fixed armor and five unprefixed movement accessories");
trainee.armor[3].prefix=4; trainee.armor[7].TurnToAir(); TerrariaRLBridge.Training.BossLoadout.Apply(trainee);
Check(trainee.armor.Count(i=>i.type!=0)==8 && trainee.armor[3].prefix==0 && trainee.armor[7].type==857,
      "round reset restores missing accessories and removes prefixes without accumulation");
foreach(var cause in new[]{"death","timeout","victory","emergency_stop"}) {
 var registry=new TerrariaRLBridge.Training.ArenaNpcRegistry();
 var slime=new Terraria.NPC{whoAmI=1}; var existing=new Terraria.NPC{whoAmI=2}; var town=new Terraria.NPC{whoAmI=3,townNPC=true};
 registry.Spawned(slime,true); registry.Spawned(town,true);
 slime.Globals=new(); // 原生 NewNPC 后 SetDefaults 的 GlobalNPC 重建模式。
 Check(registry.Contains(slime),"ownership survives GlobalNPC recreation "+cause);
 registry.Cleanup(new[]{slime,existing,town});
 Check(!slime.active && existing.active && town.active && !registry.Contains(slime),"cleanup isolated "+cause);
}
var slots=new TerrariaRLBridge.Training.ArenaNpcRegistry(); var oldNpc=new Terraria.NPC{whoAmI=4};
slots.Spawned(oldNpc,true); var replacement=new Terraria.NPC{whoAmI=4};
Check(!slots.Contains(replacement),"slot reuse does not inherit ownership");
slots.Spawned(replacement,false); slots.Cleanup(new[]{replacement});
Check(replacement.active,"nontraining spawn preserved");
// T08：第二套枪械每轮重置，不影响默认火枪路径。
TerrariaRLBridge.Training.BossLoadout.Apply(trainee, TerrariaRLBridge.Training.BossLoadout.Undertaker);
Check(trainee.inventory[0].type == Terraria.ID.ItemID.TheUndertaker && trainee.inventory[54].stack == 999,
    "undertaker preset equips weapon and bullets");
trainee.inventory[54].stack = 0; trainee.statLife = 1; trainee.armor[3].TurnToAir();
TerrariaRLBridge.Training.BossLoadout.Apply(trainee, TerrariaRLBridge.Training.BossLoadout.Undertaker);
Check(trainee.statLife == 100 && trainee.inventory[54].stack == 999 && trainee.armor[3].type == Terraria.ID.ItemID.HermesBoots &&
    trainee.inventory.Count(i => i.type != 0) == 2, "undertaker reset restores health ammo accessories without accumulation");
TerrariaRLBridge.Training.BossLoadout.Apply(trainee);
Check(trainee.inventory[0].type == Terraria.ID.ItemID.Musket, "default arena still uses musket");
Console.WriteLine($"TOTAL {count} passed, 0 failed, 0 skipped");
