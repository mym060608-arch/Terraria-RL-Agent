using Terraria;
using Terraria.ID;
using TerrariaRLBridge.Observation;

int passed = 0;
var source = new TerrainObservationSource();
Player P() => Main.player[0];
void Check(bool condition) { if (!condition) throw new Exception("assertion failed"); }
void Reset()
{
    Main.maxTilesX = Main.maxTilesY = 100; Main.tile = new();
    Main.tileSolid = new bool[1000]; Main.tileSolidTop = new bool[1000]; Main.tileFrameImportant = new bool[1000];
    TileID.Sets.Platforms = new bool[1000];
    Main.tileSolid[0] = Main.tileSolid[1] = Main.tileSolid[10] = Main.tileSolid[19] = true;
    Main.tileSolidTop[19] = TileID.Sets.Platforms[19] = true;
    foreach (int t in new[] {3,4,10,11,19}) Main.tileFrameImportant[t] = true;
    Main.player = new[] { new Player { Center = new(808,808), height = 32 } };
    Main.myPlayer = 0; Main.gameMenu = Main.gamePaused = Main.dedServ = false; Main.netMode = 0;
}
void Test(string name, Action body) { Reset(); body(); Console.WriteLine("PASS " + name); passed++; }
Tile Brick(int type = 0) => new() { HasTile = true, TileType = (ushort)type };
void Put(int row, int col, Tile tile) => Main.tile.Cells[42+col,44+row] = tile;
Test("eight exact fields total 2076 and air sentinel", () => {
    var r=source.Capture(); var f=r.Fields;
    Check(r.Valid && f.terrain_known.Cast<bool>().All(v=>v));
    Check(f.terrain_solid.Length+f.terrain_platform.Length+f.terrain_liquid.Length+f.terrain_known.Length+f.terrain_center_offset.Length+f.terrain_support_drop.Length+f.terrain_support_found.Length+f.terrain_support_known.Length==2076);
    Check(f.terrain_liquid.GetLength(0)==4 && f.terrain_liquid.GetLength(1)==17 && f.terrain_liquid.GetLength(2)==17);
    Check(f.terrain_support_drop.All(v=>v==272) && f.terrain_support_known.All(v=>v) && !f.terrain_support_found.Any(v=>v));
});
Test("flat floor distance and fixed orientation", () => {
    for(int c=0;c<17;c++) Put(9,c,Brick());
    var r=source.Capture(); Check(r.Fields.terrain_support_drop.All(v=>v==24));
    Check(r.Fields.terrain_support_found.All(v=>v));
    P().direction=-1; Check(source.Capture().Fields.terrain_solid.Cast<bool>().SequenceEqual(r.Fields.terrain_solid.Cast<bool>()));
});
Test("background wall and decorations are not solid", () => {
    Put(6,8,new Tile { WallType=1 }); Put(7,8,Brick(3)); Put(8,8,Brick(4));
    var r=source.Capture(); Check(r.Valid && !r.Fields.terrain_solid.Cast<bool>().Any(v=>v));
});
Test("platform priority and step slopes", () => {
    for(int slope=0;slope<=4;slope++) { var t=Brick(19); t.Slope=slope; Put(8,8,t); var r=source.Capture(); Check(r.Valid && r.Fields.terrain_platform[8,8] && !r.Fields.terrain_solid[8,8] && r.Fields.terrain_support_drop[8]==8); }
});
Test("half brick and all four slopes conservative whole cell", () => {
    for(int slope=0;slope<=4;slope++) { var t=Brick(); t.Slope=slope; t.IsHalfBlock=slope==0; Put(7,8,t); var r=source.Capture(); Check(r.Valid && r.Fields.terrain_solid[7,8] && r.Fields.terrain_support_drop[8]==0); }
});
Test("actuation suppresses geometry but retains liquid", () => {
    var t=Brick(); t.IsActuated=true; t.LiquidAmount=255; t.LiquidType=1; Put(7,8,t);
    var r=source.Capture(); Check(r.Valid && !r.Fields.terrain_solid[7,8] && r.Fields.terrain_liquid[1,7,8]==1);
});
Test("closed and open doors resampled without cache", () => {
    Put(7,8,Brick(10)); var a=source.Capture(); Put(7,8,Brick(11)); var b=source.Capture();
    Check(a.Fields.terrain_solid[7,8] && b.Valid && !b.Fields.terrain_solid[7,8] && a.Fields.terrain_solid[7,8]);
});
Test("four liquid channels and partial amount", () => {
    for(int k=0;k<4;k++) Put(6,k,new Tile { LiquidType=k,LiquidAmount=128 });
    var r=source.Capture(); Check(r.Valid);
    for(int k=0;k<4;k++) for(int j=0;j<4;j++) Check(r.Fields.terrain_liquid[j,6,k]==(j==k?128/255f:0));
});
Test("unknown nonzero liquid invalidates cell and group", () => {
    Put(6,8,new Tile { LiquidType=4,LiquidAmount=1 }); var r=source.Capture();
    Check(!r.Valid && !r.Fields.terrain_known[6,8] && r.Fields.terrain_known[6,7]);
    Put(6,8,new Tile { LiquidType=4 }); Check(source.Capture().Valid);
});
Test("anchor floor and continuous offsets across boundary", () => {
    P().Center=new(815.75f,815.75f); var a=source.Capture(); P().Center=new(816.25f,816.25f); var b=source.Capture();
    Check(a.CenterTileX==50 && a.CenterTileY==50 && a.Fields.terrain_center_offset[0]==7.75f);
    Check(b.CenterTileX==51 && b.CenterTileY==51 && b.Fields.terrain_center_offset[0]==-7.75f);
    Check(b.CenterTileX*16+8+b.Fields.terrain_center_offset[0]==816.25f);
});
foreach(var side in new[]{"left","right","top","bottom"}) Test("world boundary "+side, () => {
    P().height=2; P().Center= side switch { "left"=>new(1,808),"right"=>new(1598,808),"top"=>new(808,1),_=>new(808,1598) };
    var r=source.Capture(); Check(r.Valid && r.Fields.terrain_known[6,8] && r.Fields.terrain_known.Cast<bool>().Any(v=>!v));
    if(side=="left") Check(!r.Fields.terrain_known[6,7]);
    if(side=="right") Check(!r.Fields.terrain_known[6,9]);
    if(side=="top") Check(!r.Fields.terrain_known[5,8]);
    if(side=="bottom") Check(!r.Fields.terrain_support_known[8]);
});
Test("unknown before support versus unknown below support", () => {
    Put(8,8,Brick(999)); Put(9,8,Brick()); var a=source.Capture();
    Check(!a.Valid && !a.Fields.terrain_support_known[8] && !a.Fields.terrain_support_found[8] && a.Fields.terrain_support_drop[8]==0);
    Put(7,8,Brick()); var b=source.Capture(); Check(!b.Valid && b.Fields.terrain_support_known[8] && b.Fields.terrain_support_found[8]);
});
Test("unverified furniture and bad slope not safe air", () => {
    Put(6,8,Brick(21)); Check(!source.Capture().Valid);
    var t=Brick(); t.Slope=5; Put(6,8,t); Check(!source.Capture().Valid);
});
Test("missing player and invalid coordinates all zero", () => {
    foreach(float bad in new[]{float.NaN,float.PositiveInfinity,-1,float.MaxValue}) {
        P().Center=new(bad,808); var r=source.Capture(); Check(!r.Valid && !r.Fields.terrain_known.Cast<bool>().Any(v=>v) && r.Fields.terrain_support_drop.All(v=>v==0));
    }
    Main.player=Array.Empty<Player>(); Check(!source.Capture().Valid);
});
Test("unloaded and inconsistent tilemap fail closed", () => {
    Main.gameMenu=true; Check(!source.Capture().Valid); Main.gameMenu=false;
    Main.maxTilesX=101; Check(!source.Capture().Valid); Main.maxTilesX=0; Check(!source.Capture().Valid);
});
Test("cell read exception retains other diagnostics but invalidates group", () => {
    Main.tile.ThrowAt=(50,51); var r=source.Capture(); Check(!r.Valid && r.InvalidReason.Contains("read_failed") && !r.Fields.terrain_known[7,8] && r.Fields.terrain_known[7,7]);
    Check(!r.Fields.terrain_support_known[8]);
});
Test("no world writes and owned snapshot data", () => {
    Put(7,8,Brick()); var before=(Tile[,])Main.tile.Cells.Clone(); var center=P().Center;
    var a=source.Capture(); a.Fields.terrain_solid[7,8]=false; Check(source.Capture().Fields.terrain_solid[7,8]);
    Check(before.Cast<Tile>().SequenceEqual(Main.tile.Cells.Cast<Tile>()) && center==P().Center && !P().controlLeft && !P().controlRight);
});
Test("stream pause leave reentry metadata and terrain reason throttle", () => {
    var s=new PlayerObservationStream(); var a=source.Capture(); s.EnterWorld();
    Check(s.Publish(default,1,true,terrain:a)); Check(s.Latest.Value.Terrain==a);
    Check(!s.Publish(default,2,true,terrain:a));
    Put(6,8,Brick(999)); Check(s.Publish(default,3,true,terrain:source.Capture()));
    s.Publish(default,4,false,terrain:a); Check(s.Latest==null);
    s.LeaveWorld(); s.Publish(default,5,true,terrain:a); Check(s.Latest==null);
    s.EnterWorld(); s.Publish(default,6,true,terrain:source.Capture()); Check(s.Latest.Value.WorldSessionId==2 && s.Latest.Value.SampleSequence==1);
});
Test("actual system masks paused latest and resets world", () => {
    var sys=new PlayerObservationSystem(); sys.OnWorldLoad(); sys.PostUpdateEverything();
    Check(sys.Latest.Value.Terrain.Valid); Main.gamePaused=true; Check(sys.Latest==null);
    sys.PostUpdateEverything(); Main.gamePaused=false; Check(sys.Latest==null);
    sys.OnWorldUnload(); Check(sys.Latest==null); sys.OnWorldLoad(); sys.PostUpdateEverything();
    Check(sys.Latest.Value.WorldSessionId==2 && sys.Latest.Value.SampleSequence==1);
});
Test("diagnostic grid coordinates and throttle at sixty", () => {
    var r=source.Capture(); Check(r.DescribeCell(6,8).Contains("tile=(50,50)")); Check(r.DescribeCell(-1,0)=="outside_window");
    var s=new PlayerObservationStream(); s.EnterWorld();
    for(uint i=1;i<=61;i++) Check(s.Publish(default,i,true,terrain:r)==(i==1||i==60));
});
Test("feet beyond world edge stays locally unknown rather than group failure", () => {
    P().Center=new(808,1598); var r=source.Capture(); Check(r.Valid && !r.Fields.terrain_support_known[8] && r.Fields.terrain_support_drop[8]==0);
});
Test("invalid frames and feet outside window fail closed", () => {
    var t=Brick(19); t.TileFrameX=-1; Put(7,8,t); Check(!source.Capture().Valid);
    P().height=1000; Check(!source.Capture().Valid);
});
Test("unknown diagnostics identify unsupported tile in production log", () => {
    Put(7,8,Brick(21));
    var sys=new PlayerObservationSystem(); sys.OnWorldLoad(); sys.PostUpdateEverything();
    Check(sys.Latest.Value.Terrain.InvalidReason=="terrain_cell_unknown");
    Check(sys.Mod.Logger.Lines.Any(l=>l.Contains("[P02-T07-TERRAIN-UNKNOWN]") && l.Contains("TileType=21") && l.Contains("reason=unsupported_tile") && l.Contains("cell=[7,8]")));
});
Test("unknown diagnostics distinguish raw frames slopes liquids flags and boundaries", () => {
    var frame=Brick(19); frame.TileFrameY=-1; Put(7,1,frame);
    var slope=Brick(); slope.Slope=5; Put(7,2,slope);
    Put(7,3,new Tile { LiquidType=9, LiquidAmount=128 });
    Put(7,4,Brick(999)); Put(7,5,Brick(21));
    Main.tileSolid[11]=true; Put(7,6,Brick(11)); Main.tile.ThrowAt=(50,51);
    var r=source.Capture();
    string[] reasons={"invalid_frame","invalid_slope","invalid_liquid_type","unsupported_tile_type","unsupported_tile","unexpected_collision_flags","read_exception:InvalidOperationException"};
    Check(reasons.All(reason=>r.UnknownCells.Any(c=>c.Reason==reason)));
    var liquid=r.UnknownCells.Single(c=>c.Column==3).Raw.Value;
    Check(liquid.LiquidType==9 && liquid.LiquidAmount==128 && !liquid.HasTile);
    var f=r.UnknownCells.Single(c=>c.Column==1); Check(f.Raw.Value.TileType==19 && f.Raw.Value.TileFrameY==-1 && f.Raw.Value.HasTile && !f.Raw.Value.IsActuated);
    Check(r.UnknownCells.Single(c=>c.Column==8).Raw==null);
    P().Center=new(1,808); r=source.Capture(); Check(r.Valid && r.UnknownCells.All(c=>c.Reason=="out_of_bounds" && c.Raw==null));
});
Test("diagnostics preserve all eight fields and do not reread or write world", () => {
    Put(7,8,Brick(21)); Put(9,7,Brick()); Put(8,9,new Tile { LiquidType=9,LiquidAmount=128 });
    var before=(Tile[,])Main.tile.Cells.Clone(); var r=source.Capture();
    var stripped=TerrainObservationMapper.Capture(true,P().Center.X,P().Center.Y,P().Bottom.Y,new StrippedSource(source));
    Check(r.Valid==stripped.Valid && r.InvalidReason==stripped.InvalidReason);
    foreach(var property in typeof(TerrainObservationFields).GetProperties()) {
        var a=(Array)property.GetValue(r.Fields); var b=(Array)property.GetValue(stripped.Fields);
        Check(a.Cast<object>().SequenceEqual(b.Cast<object>()));
    }
    Main.tile.ThrowAt=(50,51);
    string aText=string.Join("\n",r.DescribeUnknowns(60));
    Check(aText==string.Join("\n",r.DescribeUnknowns(60)) && aText.Contains("TileType=21"));
    Check(before.Cast<Tile>().SequenceEqual(Main.tile.Cells.Cast<Tile>()));
    Check(!P().controlLeft && !P().controlRight && P().Center==new Vector(808,808));
});
Test("dense unknown groups bounded and paginated", () => {
    for(int row=0;row<17;row++) for(int col=0;col<17;col++) Put(row,col,Brick(700+col));
    var r=source.Capture(); Check(r.UnknownCells.Count==289);
    var seen=new HashSet<int>();
    for(ulong seq=0;seq<17*60;seq+=60) {
        var lines=r.DescribeUnknowns(seq).ToArray(); Check(lines.Length==5 && lines[0].Contains("reason_type_groups=17"));
        foreach(string line in lines.Skip(1)) {
            Check(line.Contains("group_count=17"));
            var match=System.Text.RegularExpressions.Regex.Match(line,@"TileType=(\d+)"); seen.Add(int.Parse(match.Groups[1].Value));
        }
    }
    Check(seen.Count==17);
});
Test("production diagnostic cadence ignores changing unknown positions and types", () => {
    var sys=new PlayerObservationSystem(); sys.OnWorldLoad();
    for(int tick=1;tick<=120;tick++) {
        Put(7,8,Brick(700+tick%2)); Main.GameUpdateCount=(uint)tick; sys.PostUpdateEverything();
    }
    var lines=sys.Mod.Logger.Lines.Where(l=>l.Contains("[P02-T07-TERRAIN-UNKNOWN]")).ToArray();
    Check(lines.Length==6); // 三次输出，每次汇总+一类代表格；不以坐标/类型变化触发日志。
    Check(lines.All(l=>l.Contains("seq=1 ")||l.Contains("seq=60 ")||l.Contains("seq=120 ")));
    Put(7,8,new Tile()); sys.PostUpdateEverything(); Put(7,8,Brick(21)); sys.PostUpdateEverything();
    Check(sys.Mod.Logger.Lines.Count(l=>l.Contains("[P02-T07-TERRAIN-UNKNOWN]"))==8);
    Main.gamePaused=true; sys.PostUpdateEverything(); Check(sys.Latest==null);
});
Test("liquid and geometry failures remain independent and zero amount ignored", () => {
    var t=Brick(21); t.LiquidType=9; t.LiquidAmount=1; Put(7,8,t);
    Check(source.Capture().UnknownCells.Single().Reason=="unsupported_tile+invalid_liquid_type");
    t.LiquidAmount=0; Put(7,8,t); Check(source.Capture().UnknownCells.Single().Reason=="unsupported_tile");
    t.IsActuated=true; Put(7,8,t); Check(source.Capture().UnknownCells.Count==0 && source.Capture().Valid);
});
Test("cell status always 17x17 known grid", () => {
    var r=source.Capture(); var s=r.CellStatus;
    Check(r.Valid && s!=null && s.GetLength(0)==17 && s.GetLength(1)==17);
    for(int row=0;row<17;row++) for(int col=0;col<17;col++) Check(s[row,col]==TerrainCellStatus.Known);
    Check(s.Cast<TerrainCellStatus>().Count(v=>v==TerrainCellStatus.Unknown)==0);
});
Test("cell status separates unknown and error and keeps known neighbours", () => {
    Put(7,8,Brick(999));                                 // 几何未核验 -> Unknown
    Put(7,7,new Tile { LiquidType=4, LiquidAmount=9 });  // 几何可信、液体非法 -> Error
    var r=source.Capture();
    Check(!r.Valid && r.InvalidReason=="terrain_cell_unknown");
    Check(r.Fields.terrain_known[7,9] && !r.Fields.terrain_known[7,8] && !r.Fields.terrain_known[7,7]);
    Check(r.CellStatus[7,8]==TerrainCellStatus.Unknown);
    Check(r.CellStatus[7,7]==TerrainCellStatus.Error);
    Check(r.CellStatus[7,9]==TerrainCellStatus.Known);
    Check(r.CellStatus.Cast<TerrainCellStatus>().Count(v=>v==TerrainCellStatus.Unknown)==1);
    Check(r.CellStatus.Cast<TerrainCellStatus>().Count(v=>v==TerrainCellStatus.Error)==1);
    Check(r.UnknownCells.Count==2);
});
Test("cell status out of bounds unknown and read exception error", () => {
    P().Center=new(1,808);
    var b=source.Capture();
    Check(b.Valid && b.CellStatus[6,7]==TerrainCellStatus.Unknown && b.CellStatus[6,8]==TerrainCellStatus.Known);
    Reset();
    Main.tile.ThrowAt=(50,51);
    var r=source.Capture();
    Check(!r.Valid && r.InvalidReason.Contains("read_failed"));
    Check(r.CellStatus[7,8]==TerrainCellStatus.Error && r.CellStatus[7,7]==TerrainCellStatus.Known);
});
Test("invalid terrain group keeps all cells unknown and never null", () => {
    Main.player=Array.Empty<Player>();
    var r=source.Capture();
    Check(!r.Valid && r.InvalidReason=="terrain_player_missing" && r.CellStatus!=null);
    for(int row=0;row<17;row++) for(int col=0;col<17;col++) Check(r.CellStatus[row,col]==TerrainCellStatus.Unknown);
    var m=TerrainObservationMapper.Capture(false,0,0,0,source);
    Check(!m.Valid && m.CellStatus[0,0]==TerrainCellStatus.Unknown);
});
Console.WriteLine($"{passed}/{passed} terrain tests passed");

// 同一已读取分类，剥离纯调试数据；验证八字段不受诊断影响。
sealed class StrippedSource(ITerrainSource source) : ITerrainSource
{
    public int Width=>source.Width;
    public int Height=>source.Height;
    public TerrainCell Read(int x,int y) { var c=source.Read(x,y); return new(c.GeometryKnown,c.Solid,c.Platform,c.LiquidType,c.LiquidAmount); }
}


