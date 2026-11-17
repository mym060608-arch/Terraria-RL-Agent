using System.Text.Json;
using TerrariaRLBridge.Transport;
using TerrariaRLBridge.Players;
using Terraria.ModLoader;
using TMain = Terraria.Main;
using Keys = TerrariaRLBridge.TerrariaRLBridge;
int count=0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
string Field(object o,string key) => JsonSerializer.SerializeToElement(o).GetProperty(key).ToString();
double now=0;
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
Arm(); a.Submit(World(),1,false,3); a.Safety(false); Check(!a.Tick(out _,out _),"unsafe cancellation");
Arm(); a.Submit(World(),1,false,3); a.Disable("disconnected"); Check(!a.Enabled && !a.Tick(out _,out _),"disconnect revokes");
Arm(); string old=World(); a.NewWorld(); Check(!a.Enabled && old!=World(),"world resets authorization");
Arm(); now+=251; Check(Field(a.Submit(World(),1,false,1),"reason")=="unsafe_context","stale main thread heartbeat");
Arm(); a.Submit(World(),1,false,1); a.Stop(World()); Check(!a.Enabled && !a.Tick(out _,out _),"stop cancels before application");
await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Task.Run(()=>{for(int i=0;i<10000;i++){a.Safety(true); a.Info("s"); a.Disable("race"); a.Tick(out var v,out var b);}})));
Check(!a.Enabled,"concurrent safety and cancellation");
var p=new RLControlPlayer(); var remote=ModContent.GetInstance<BridgeSystem>().Actions;
void Frame() { p.ProcessTriggers(new()); p.SetControls(); }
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
Console.WriteLine($"TOTAL {count} passed, 0 failed, 0 skipped");
