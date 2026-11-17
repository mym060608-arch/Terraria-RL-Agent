using Terraria;
using TerrariaRLBridge.Observation;

int passed = 0;
var source = new EnvironmentObservationSource();
Player P() => Main.player[0];
void Check(bool ok) { if (!ok) throw new Exception("assertion failed"); }
void Reset() {
    Main.maxTilesX = Main.maxTilesY = 100; Main.tile = new();
    Main.player = new[] { new Player { Center = new(808,808), height = 32 } };
    Main.myPlayer = 0; Main.gameMenu = Main.gamePaused = Main.dedServ = false; Main.netMode = 0;
    Main.tileSolid = new bool[1000]; Main.tileSolidTop = new bool[1000]; Main.tileFrameImportant = new bool[1000];
    Main.tileSolid[0] = Main.tileSolid[1] = Main.tileSolid[37] = true;
}
void Test(string name, Action body) { Reset(); body(); Console.WriteLine("PASS " + name); passed++; }
Tile Brick(int type) => new() { HasTile = true, TileType = (ushort)type };
void Put(int r, int c, Tile t) => Main.tile.Cells[42+c,44+r] = t;
Test("three fields in contract order and 579 scalars", () => {
    var names=typeof(EnvironmentObservationFields).GetProperties().Select(p=>p.Name).ToArray();
    Check(names.SequenceEqual(new[]{"environment_contact_hazard","environment_hazard_known","environment_breath_ratio"}));
    var f=source.Capture().Fields;
    Check(f.environment_contact_hazard.GetLength(0)==17 && f.environment_contact_hazard.GetLength(1)==17);
    Check(f.environment_hazard_known.GetLength(0)==17 && f.environment_hazard_known.GetLength(1)==17);
    Check(f.environment_contact_hazard.Length+f.environment_hazard_known.Length+1==579);
});
Test("air including background walls and stale tile type is known", () => {
    Put(6,8,new Tile { WallType=99, TileType=999 }); var r=source.Capture();
    Check(r.Valid && r.Fields.environment_hazard_known.Cast<bool>().All(v=>v) && !r.Fields.environment_contact_hazard.Cast<bool>().Any(v=>v));
});
Test("dirt stone wooden platform slopes halfblocks and actuation", () => {
    foreach(int type in new[]{0,1,19}) foreach(int slope in Enumerable.Range(0,5)) foreach(bool actuated in new[]{false,true}) {
        var t=Brick(type); t.Slope=slope; t.IsHalfBlock=true; t.IsActuated=actuated; Put(6,8,t);
        var r=source.Capture(); Check(r.Valid && r.Fields.environment_hazard_known[6,8] && !r.Fields.environment_contact_hazard[6,8]);
    }
});
Test("training gray brick is known harmless solid terrain", () => {
    Put(6,8,Brick(38)); var r=source.Capture();
    Check(r.Valid && r.Fields.environment_hazard_known[6,8] && !r.Fields.environment_contact_hazard[6,8]);
});
Test("all other types unknown including hazards furniture and mods", () => {
    foreach(int type in new[]{3,4,10,11,21,32,37,48,53,58,69,80,232,999}) foreach(bool actuated in new[]{false,true}) {
        var t=Brick(type); t.IsActuated=actuated; Put(6,8,t); var r=source.Capture();
        Check(!r.Valid && !r.Fields.environment_hazard_known[6,8] && !r.Fields.environment_contact_hazard[6,8]);
        Check(r.Fields.environment_hazard_known[6,7] && r.UnknownCells.Single().Contains("TileType="+type));
    }
});
Test("unverified platform style and invalid frames or slopes unknown", () => {
    foreach(var t in new[]{new Tile{HasTile=true,TileType=19,TileFrameY=18},new Tile{HasTile=true,TileType=19,TileFrameX=-18},new Tile{HasTile=true,TileType=19,TileFrameX=1},new Tile{HasTile=true,Slope=5}}) {
        Put(6,8,t); Check(!source.Capture().Valid);
    }
});
Test("breath full empty partial recovery and death read actual values", () => {
    foreach(bool dead in new[]{false,true}) foreach(int b in new[]{200,100,0,3,200}) {
        P().dead=dead; P().breath=b; var r=source.Capture(); Check(r.Valid && r.Fields.environment_breath_ratio==b/200f);
    }
});
Test("illegal breath never clamped and known cells retained", () => {
    foreach(var pair in new[]{(-1f,200f),(201f,200f),(0f,0f),(0f,-1f),(float.NaN,200f),(0f,float.NaN),(float.PositiveInfinity,200f),(0f,float.PositiveInfinity)}) {
        var r=EnvironmentObservationMapper.Capture(true,808,808,pair.Item1,pair.Item2,source);
        Check(!r.Valid && r.InvalidReason=="environment_breath_invalid" && r.Fields.environment_breath_ratio==0 && r.Fields.environment_hazard_known[6,8]);
    }
});
Test("production reads breathMax and rejects invalid raw range", () => {
    P().breathMax=400; P().breath=100; Check(source.Capture().Fields.environment_breath_ratio==0.25f);
    P().breathMax=0; Check(!source.Capture().Valid);
    P().breathMax=50; Check(!source.Capture().Valid);
});
Test("grid and orientation align with accepted terrain across boundaries", () => {
    Main.tile.Cells[51,52]=Brick(999);
    foreach(float x in new[]{815.75f,816.25f}) foreach(int facing in new[]{-1,1}) {
        P().Center=new(x,x); P().direction=facing;
        var e=source.Capture(); var t=new TerrainObservationSource().Capture();
        Check(e.CenterTileX==t.CenterTileX && e.CenterTileY==t.CenterTileY);
        int row=52-e.CenterTileY+6,col=51-e.CenterTileX+8;
        Check(!e.Fields.environment_hazard_known[row,col] && !t.Fields.terrain_known[row,col]);
        Check(e.UnknownCells.Single().Contains("tile=(51,52)"));
    }
});
foreach(string side in new[]{"left","right","top","bottom"}) Test("boundary masks without invalidating group "+side, () => {
    P().Center=side switch{"left"=>new(1,808),"right"=>new(1598,808),"top"=>new(808,1),_=>new(808,1598)};
    var r=source.Capture(); Check(r.Valid && r.Fields.environment_hazard_known[6,8] && r.Fields.environment_hazard_known.Cast<bool>().Any(v=>!v));
    Check(r.Fields.environment_hazard_known.Cast<bool>().SequenceEqual(new TerrainObservationSource().Capture().Fields.terrain_known.Cast<bool>()));
});
Test("terrain valid environment unknown and converse liquid failure", () => {
    Put(6,8,Brick(37)); Check(new TerrainObservationSource().Capture().Valid && !source.Capture().Valid);
    Put(6,8,new Tile { LiquidAmount=255,LiquidType=4 }); Check(!new TerrainObservationSource().Capture().Valid && source.Capture().Valid);
    for(int k=0;k<4;k++) {
        Put(6,8,new Tile{LiquidAmount=128,LiquidType=k});
        Check(source.Capture().Valid && new TerrainObservationSource().Capture().Fields.terrain_liquid[k,6,8]==128/255f);
    }
});
Test("read fault isolated and fresh snapshot after recovery", () => {
    Main.tile.ThrowAt=(50,50); var a=source.Capture();
    Check(!a.Valid && !a.Fields.environment_hazard_known[6,8] && a.Fields.environment_hazard_known[6,7]);
    Main.tile.ThrowAt=null; var b=source.Capture(); Check(b.Valid && !a.Fields.environment_hazard_known[6,8]);
    b.Fields.environment_hazard_known[6,8]=false; Check(source.Capture().Fields.environment_hazard_known[6,8]);
});
Test("missing player unloaded world and illegal coordinates", () => {
    P().active=false; Check(!source.Capture().Valid); P().active=true;
    foreach(float x in new[]{-1,float.NaN,float.PositiveInfinity,1600}) { P().Center=new(x,808); Check(!source.Capture().Valid); }
    P().Center=new(808,808); Main.gameMenu=true; Check(!source.Capture().Valid); Main.gameMenu=false;
    Main.maxTilesX=101; Check(!source.Capture().Valid); Main.maxTilesX=0; Check(!source.Capture().Valid);
});
Test("capture and diagnostics do not write world player or inputs", () => {
    Put(6,8,Brick(1)); P().controlLeft=true; P().controlRight=false; P().velocity=new(2,3); P().breath=100;
    var before=(Tile[,])Main.tile.Cells.Clone();
    var r=source.Capture(); r.Summary(); r.DescribeCell(6,8);
    Check(before.Cast<Tile>().SequenceEqual(Main.tile.Cells.Cast<Tile>()));
    Check(P().controlLeft && !P().controlRight && P().velocity==new Vector(2,3) && P().Center==new Vector(808,808) && P().breath==100 && P().breathMax==200);
});
Test("system sampling logging pause and world lifecycle", () => {
    var system=new PlayerObservationSystem(); system.OnWorldLoad();
    for(int i=1;i<=120;i++) { Main.GameUpdateCount=(uint)i; system.PostUpdateEverything(); }
    Check(system.Latest.Value.Environment.Valid && system.Latest.Value.SampleSequence==120);
    var logs=system.Mod.Logger.Lines.Where(s=>s.Contains("[P02-T07-ENVIRONMENT]")).ToArray();
    Check(logs.Length==3 && logs[0].Contains("seq=1 ") && logs[1].Contains("seq=60 ") && logs[2].Contains("seq=120 "));
    Put(6,8,Brick(37)); system.PostUpdateEverything(); Check(!system.Latest.Value.Environment.Valid && system.Latest.Value.Terrain.Valid);
    Check(system.Mod.Logger.Lines.Count(s=>s.Contains("[P02-T07-ENVIRONMENT]"))==4);
    Main.gamePaused=true; Check(system.Latest==null); system.PostUpdateEverything(); Main.gamePaused=false;
    system.OnWorldUnload(); Check(system.Latest==null); system.OnWorldLoad(); Put(6,8,default); system.PostUpdateEverything();
    Check(system.Latest.Value.WorldSessionId==2 && system.Latest.Value.SampleSequence==1 && system.Latest.Value.Environment.Valid);
    Main.netMode=1; system.PostUpdateEverything(); Check(system.Latest==null);
});
Test("cell status separates known unknown and error", () => {
    var r=source.Capture(); var s=r.CellStatus;
    Check(r.Valid && s!=null && s.GetLength(0)==17 && s.GetLength(1)==17);
    for(int row=0;row<17;row++) for(int col=0;col<17;col++) Check(s[row,col]==EnvironmentCellStatus.Known);
    Put(6,8,Brick(37)); var u=source.Capture();
    Check(!u.Valid && u.CellStatus[6,8]==EnvironmentCellStatus.Unknown && u.CellStatus[6,7]==EnvironmentCellStatus.Known);
    Check(!u.Fields.environment_hazard_known[6,8] && u.Fields.environment_hazard_known[6,7]);
    Reset();
    Main.tile.ThrowAt=(50,50); var e=source.Capture();
    Check(!e.Valid && e.CellStatus[6,8]==EnvironmentCellStatus.Error && e.CellStatus[6,7]==EnvironmentCellStatus.Known);
    Check(!e.Fields.environment_hazard_known[6,8] && e.Fields.environment_hazard_known[6,7]);
});
Test("cell status boundary unknown and invalid breath retains grid", () => {
    P().Center=new(1,808);
    var b=source.Capture();
    Check(b.Valid && b.CellStatus[6,7]==EnvironmentCellStatus.Unknown && b.CellStatus[6,8]==EnvironmentCellStatus.Known);
    var bad=EnvironmentObservationMapper.Capture(true,808,808,-1,200,source);
    Check(!bad.Valid && bad.InvalidReason=="environment_breath_invalid");
    Check(bad.CellStatus[6,8]==EnvironmentCellStatus.Known && bad.Fields.environment_hazard_known[6,8] && bad.Fields.environment_breath_ratio==0);
});
Test("invalid environment group keeps all cells unknown and never null", () => {
    Main.player=Array.Empty<Player>();
    var r=source.Capture();
    Check(!r.Valid && r.InvalidReason=="environment_player_missing" && r.CellStatus!=null);
    for(int row=0;row<17;row++) for(int col=0;col<17;col++) Check(r.CellStatus[row,col]==EnvironmentCellStatus.Unknown);
});
Console.WriteLine($"{passed}/{passed} passed");
