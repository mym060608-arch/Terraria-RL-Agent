using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.WorldBuilding;
using TerrariaRLBridge.Training;

int count=0;
void Check(bool condition,string name) { if(!condition) throw new Exception(name); count++; Console.WriteLine("PASS "+name); }
var system=ModContent.GetInstance<TrainingWorldSystem>();
var negative=new string[] { null,""," ","12345","normal-world","rltraining-arena-v1-extra","xrltraining-arena-v1",
 "rltraining-arena-v","rltraining arena v1","getfixedboi","get fixed boi","fortheworthy","for the worthy",
 "not the bees","notTheBees","05162020","5162020","celebrationmk10","05162021","05162011",
 "constant","theconstant","the constant","eye4aneye","eyeforaneye","dontdigup","don't dig up",
 "n traps","no traps","notraps","getfixedboi rltraining-arena-v1","rltraining-arena-v1,fortheworthy" };
foreach(var seed in new[]{TrainingWorldLayout.Seed,"RLTRAINING-ARENA-V1"," \trlTraining-arena-v1\r\n"})
 Check(TrainingWorldLayout.Matches(seed),"exact normalized match "+seed.Trim());
var reset=new FakePass("Reset",7); var terrain=new FakePass("Terrain",42); var cleanup=new FakePass("Final Cleanup",3);
WorldGen.VanillaGenPasses=new Dictionary<string,GenPass>{{"Reset",reset},{"Terrain",terrain},{"Final Cleanup",cleanup}};
List<GenPass> Native() { foreach(var p in WorldGen.VanillaGenPasses.Values) p.Reset(); return [reset,terrain,cleanup]; }
foreach(var seed in negative) {
 Main.ActiveWorldFileData.SeedText=seed;
 var tasks=Native(); var foreign=new FakePass("OtherMod",19); tasks.Insert(1,foreign);
 var before=tasks.ToArray(); double weight=71; Main.spawnTileX=123; WorldGen.gen=false;
 system.PreWorldGen(); system.ModifyWorldGenTasks(tasks,ref weight); system.PostWorldGen();
 Check(!TrainingWorldLayout.Matches(seed) && tasks.SequenceEqual(before) && tasks.All(p=>p.Enabled) &&
       tasks.Select(p=>p.Weight).SequenceEqual(new double[]{7,19,42,3}) && weight==71 && Main.spawnTileX==123 && !WorldGen.gen && !system.IsTrainingWorld,
       "ordinary seed untouched: "+(seed??"null"));
}
foreach(var size in new[]{(4200,1200),(6400,1800),(8400,2400)}) {
 Main.maxTilesX=size.Item1; Main.maxTilesY=size.Item2; Main.tile.Reset();
 Main.ActiveWorldFileData.SeedText=TrainingWorldLayout.Seed; system.PreWorldGen();
 var tasks=Native(); double weight=52; system.ModifyWorldGenTasks(tasks,ref weight);
 Check(tasks[0]==reset && reset.Enabled && !terrain.Enabled && !cleanup.Enabled && tasks.Count==4 && weight==107,
       "required Reset preserved and terrain disabled "+size);
 WorldGen.gen=WorldGen.noTileActions=WorldGen.generatingWorld=true;
 foreach(var pass in tasks) pass.Apply(); system.PostWorldGen();
 var l=system.Layout;
 Check(l!=null && Main.spawnTileX==l.SpawnX && Main.spawnTileY==l.GroundY && !WorldGen.gen && !WorldGen.noTileActions && WorldGen.generatingWorld,
       "generation metadata and flags "+size);
 bool flat=true;
 for(int x=0;x<l.Width;x++) for(int y=0;y<l.Height;y++) {
  var t=Main.tile[x,y]; if(t.HasTile!=l.IsGround(x,y) || t.LiquidAmount!=0 || t.WallType!=0 || (t.HasTile && t.TileType!=38)) flat=false;
 }
 Check(flat,"entire map empty except continuous 32 tile ground "+size);
 int px=l.SpawnX*16+8, bx=l.BossX*16+8, floor=l.GroundY*16;
 Check(bx-px==608 && px-10>32 && bx+160<l.Width*16-32 && floor-256>32 && l.GroundY+32<l.Height-32 &&
       Main.tile[l.SpawnX,l.GroundY].HasTile && !Main.tile[l.SpawnX,l.GroundY-1].HasTile &&
       Main.tile[l.BossX,l.GroundY].HasTile && !Main.tile[l.BossX,l.GroundY-16].HasTile,
       "player and Boss clearance and support "+size);
 var tag=new TagCompound(); system.SaveWorldData(tag); system.OnWorldUnload();
 Check(!system.IsTrainingWorld,"world unload clears marker "+size);
 Main.spawnTileX=321; Main.tile[l.SpawnX,l.GroundY].WallType=17; system.LoadWorldData(tag);
 Check(system.Layout==l && Main.spawnTileX==321 && Main.tile[l.SpawnX,l.GroundY].WallType==17,
       "marker roundtrip does not rewrite edited terrain or spawn "+size);
 int rate=600,max=5; new TrainingWorldSpawns().EditSpawnRate(new(),ref rate,ref max);
 Check(rate==int.MaxValue && max==0,"natural spawn gate "+size);
 system.LoadWorldData(new()); rate=600;max=5; new TrainingWorldSpawns().EditSpawnRate(new(),ref rate,ref max);
 Check(!system.IsTrainingWorld && rate==600 && max==5,"old ordinary world load clears gate "+size);
 tag["training_world_version"]=99; system.LoadWorldData(tag); Check(!system.IsTrainingWorld,"unknown marker rejected "+size);
 tag["training_world_version"]=1; tag["boss_x"]=-1; system.LoadWorldData(tag); Check(!system.IsTrainingWorld,"invalid coordinate rejected "+size);
 Main.ActiveWorldFileData.SeedText="ordinary-after-training"; system.PreWorldGen(); tasks=Native(); weight=52;
 system.ModifyWorldGenTasks(tasks,ref weight);
 Check(tasks.All(p=>p.Enabled) && tasks.Count==3 && weight==52,"next native generation restored by engine Reset "+size);
}
Main.ActiveWorldFileData.SeedText=TrainingWorldLayout.Seed; system.PreWorldGen();
var bad=Native(); bad.Add(new FakePass("UnknownMod",1)); double w=53; bool rejected=false;
try { system.ModifyWorldGenTasks(bad,ref w); } catch(InvalidOperationException){rejected=true;}
Check(rejected && bad.All(p=>p.Enabled) && w==53,"foreign pipeline rejected before mutation");
system.PreWorldGen(); bad=Native(); bad.RemoveAt(0); w=45; rejected=false;
try { system.ModifyWorldGenTasks(bad,ref w); } catch(InvalidOperationException){rejected=true;}
Check(rejected && bad.All(p=>p.Enabled) && w==45,"missing required Reset rejected before mutation");
system.PreWorldGen(); bad=Native(); bad.Add(reset); w=59; rejected=false;
try { system.ModifyWorldGenTasks(bad,ref w); } catch(InvalidOperationException){rejected=true;}
Check(rejected && bad.All(p=>p.Enabled) && w==59,"duplicate Reset rejected before mutation");
system.PreWorldGen(); var good=Native(); w=52; system.ModifyWorldGenTasks(good,ref w); WorldGen.FailFrame=true;
WorldGen.generatingWorld=true; rejected=false;
try { good.Last().Apply(); } catch(InvalidOperationException){rejected=true;}
Check(rejected && WorldGen.generatingWorld && !WorldGen.gen && !WorldGen.noTileActions && !system.IsTrainingWorld,"generation failure restores flags and invalidates marker");
WorldGen.FailFrame=false;
var layout=TrainingWorldLayout.Create(Main.maxTilesX,Main.maxTilesY);
var saved=new TagCompound { ["is_training_world"]=true,["training_world_version"]=1,["width"]=layout.Width,["height"]=layout.Height,
 ["ground_y"]=layout.GroundY,["spawn_x"]=layout.SpawnX,["boss_x"]=layout.BossX };
system.LoadWorldData(saved);
var maintenance=new TrainingWorldMaintenance(); var tomb=Main.tile[layout.SpawnX,layout.GroundY]; tomb.TileType=85;tomb.HasTile=true;
var furniture=Main.tile[layout.SpawnX+1,layout.GroundY];furniture.TileType=21;furniture.HasTile=true;
var brick=Main.tile[layout.SpawnX+2,layout.GroundY];brick.TileType=38;brick.HasTile=true;
Main.dayTime=false;Main.time=100; maintenance.PreUpdateWorld();
Check(!tomb.HasTile && furniture.HasTile && furniture.TileType==21 && brick.HasTile && brick.TileType==38,"only tombstone tiles cleared, furniture and floor preserved");
Main.time++;maintenance.PostUpdateWorld();Check(!Main.dayTime && Main.time==101,"idle training world time flows normally");
var environment = new TrainingEnvironmentSystem();
foreach (string tod in new[]{"day", "night"}) foreach (string weather in new[]{"clear", "rain"}) {
 Main.dayTime=false; Main.time=123; Main.raining=true; Main.rainTime=987; Main.maxRaining=.3f;
 environment.Begin(tod, weather);
 for(int round=0;round<4;round++) {
  Main.time=0; Main.raining=false; Main.rainTime=0; Main.maxRaining=0;
  environment.PreUpdateTime(); environment.PostUpdateTime(); environment.PreUpdateWorld(); environment.PostUpdateWorld();
  Check(Main.dayTime==(tod=="day") && Main.time==(tod=="day"?27000:16200) && Main.raining==(weather=="rain") && Main.maxRaining==(weather=="rain"?.6f:0), "environment held " + tod + weather + round);
 }
 environment.End(); environment.End();
 Check(!Main.dayTime && Main.time==123 && Main.raining && Main.rainTime==987 && Main.maxRaining==.3f,"session restores snapshot " + tod + weather);
 Main.time++; environment.PreUpdateTime(); Check(Main.time==124,"time unlocked after stop");
}
environment.Begin("night","rain"); environment.OnWorldUnload(); Check(Main.time==124,"unload releases environment");
var arena=ModContent.GetInstance<BossArenaSystem>();arena.Active=true;var blocker=new TrainingTombstones();
foreach(int type in new[]{43,201,202,203,204,205,527,528,529,530,531}) {
 var proj=new Projectile{type=type};blocker.OnSpawn(proj,null);Check(!proj.active,"death tombstone projectile suppressed "+type);
}
var other=new Projectile{type=1};blocker.OnSpawn(other,null);Check(other.active,"ordinary projectile preserved");
Main.LocalPlayer.name="normal";var normalDeath=new Projectile{type=43};blocker.OnSpawn(normalDeath,null);Check(normalDeath.active,"other character tombstone preserved");Main.LocalPlayer.name="RLTraining";
arena.Active=false;
var outsideRound=new Projectile{type=43};blocker.OnSpawn(outsideRound,null);Check(!outsideRound.active,"tombstone blocked outside active round");
var far=Main.tile[10,10];far.HasTile=true;far.TileType=85;
maintenance.ClearWorld();
for(int i=0;i<4;i++) maintenance.PreUpdateWorld();
Check(!far.HasTile,"incremental cleanup reaches far tombstone");
system.ClearWorld(); Main.time=99;Main.dayTime=false;tomb.HasTile=true;tomb.TileType=85;maintenance.ClearWorld();maintenance.PreUpdateWorld();maintenance.PostUpdateWorld();
var normalWorld=new Projectile{type=43};blocker.OnSpawn(normalWorld,null);
environment.Begin("day","rain"); environment.PreUpdateTime();
Check(Main.time==99 && !Main.dayTime && tomb.HasTile && normalWorld.active,"ordinary world time tiles and tombstones untouched");
Console.WriteLine($"TOTAL {count} passed, 0 failed; game APIs are stubs");

sealed class FakePass(string name,double weight):GenPass(name,weight) {
 protected override void ApplyPass(GenerationProgress p,Terraria.IO.GameConfiguration c) {}
}
