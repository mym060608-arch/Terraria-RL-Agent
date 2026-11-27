using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.UI;

namespace TerrariaRLBridge.Training;

public sealed partial class TrainingPanelSystem
{
    private UIElement analyticsTab;
    private UIList analyticsList, liveList;
    private UIScrollbar analyticsScroll, liveScroll;
    private UIText analyticsSummary, liveSummary;
    private StatsChart historyChart, liveChart;
    private ResultBar resultBar;
    private TrainingButton analyticsOpen, evaluateOpen, evaluationWeapon;
    private readonly List<TrainingButton> analyticsButtons = new();
    private bool evaluationDeterministic = true, evaluationMode;
    private string evaluationLoadout = "musket", chartMetric = "reward", evaluationId;
    private int chartWindow = 10;
    private JsonElement analyticsData;
    private void BuildAnalytics() {
        analyticsTab = new UIElement();
        analyticsOpen = Button(detailTab,"统计 / 图表 / 导出", () => { evaluationId=null; FetchAnalytics(); ShowTab(analyticsTab); },BusyReason);
        evaluateOpen = Button(detailTab,"评估模型", () => OpenNameDialog("evaluate"), () => BusyReason() ?? SelectedReason());
        evaluationWeapon = new TrainingButton("", () => evaluationLoadout = evaluationLoadout == "musket" ? "undertaker" : "musket", Notice);
        evaluationWeapon.Height.Set(30,0);
        analyticsButtons.Add(Button(analyticsTab,"返回详情",()=>ShowTab(detailTab)));
        foreach(var pair in new[]{("奖励","reward"),("胜率","win"),("伤害","damage"),("耗时","time")}) {
            var value=pair.Item2; analyticsButtons.Add(Button(analyticsTab,pair.Item1,()=>{chartMetric=value;FetchAnalytics();}));
        }
        foreach(int size in new[]{1,10,100}) {
            int value=size;analyticsButtons.Add(Button(analyticsTab,size==1?"原始":"近"+size,()=>{chartWindow=value;FetchAnalytics();}));
        }
        analyticsButtons.Add(Button(analyticsTab,"训练 / 评估",CycleEvaluation));
        analyticsButtons.Add(Button(analyticsTab,"导出 PNG",()=>FetchAnalytics("png")));
        analyticsButtons.Add(Button(analyticsTab,"导出 CSV",()=>FetchAnalytics("csv")));
        analyticsList=new UIList{ListPadding=10}; analyticsTab.Append(analyticsList);
        analyticsScroll=new UIScrollbar();analyticsTab.Append(analyticsScroll);analyticsList.SetScrollbar(analyticsScroll);
        analyticsSummary=new UIText("加载统计…",.72f);analyticsSummary.Width.Set(0,1);analyticsSummary.Height.Set(380,0);
        historyChart=new StatsChart();historyChart.Width.Set(0,1);historyChart.Height.Set(250,0);
        resultBar=new ResultBar();resultBar.Width.Set(0,1);resultBar.Height.Set(24,0);
        analyticsList.Add(historyChart);analyticsList.Add(resultBar);analyticsList.Add(analyticsSummary);
        liveList=new UIList{ListPadding=6};statusTab.Append(liveList);
        liveScroll=new UIScrollbar();statusTab.Append(liveScroll);liveList.SetScrollbar(liveScroll);
        liveSummary=new UIText("--",.72f);liveSummary.Width.Set(0,1);liveSummary.Height.Set(150,0);
        liveChart=new StatsChart();liveChart.Width.Set(0,1);liveChart.Height.Set(210,0);
        statusText.Remove();statusText.Width.Set(0,1);liveList.Add(statusText);
        liveList.Add(liveSummary);liveList.Add(liveChart);
    }
    private void LayoutAnalytics() {
        analyticsTab.Width.Set(contentW,0);analyticsTab.Height.Set(contentH,0);
        analyticsOpen.Top.Set(24,0);analyticsOpen.Width.Set(200,0);
        evaluateOpen.Top.Set(24,0);evaluateOpen.Left.Set(206,0);evaluateOpen.Width.Set(120,0);
        float y=Flow(0,0,contentW,30,analyticsButtons.Select(b=>((UIElement)b,110f)).ToList());
        analyticsList.Top.Set(y+8,0);analyticsList.Width.Set(-24,1);analyticsList.Height.Set(Math.Max(60,contentH-y-8),0);
        analyticsScroll.Left.Set(-20,1);analyticsScroll.Top.Set(y+8,0);analyticsScroll.Height.Set(Math.Max(60,contentH-y-8),0);
        liveList.Top.Set(0,0);liveList.Width.Set(-24,1);liveList.Height.Set(Math.Max(50,contentH-82),0);
        liveScroll.Left.Set(-20,1);liveScroll.Top.Set(0,0);liveScroll.Height.Set(Math.Max(50,contentH-82),0);
        foreach(var pair in wrappedText.ToArray()) SetWrapped(pair.Key,pair.Value.Text,pair.Value.Scale);
        analyticsTab.Recalculate();
    }
    private void FetchAnalytics(string format=null) {
        if(pending!=null || owned || TrainingPanelLogic.Busy(status)) { Notice("请等待当前请求完成或先停止训练");return; }
        pendingCommand=format==null?"statistics":"export";
        pending=TrainingServiceClient.Request(new{command=pendingCommand,archive_id=selectedId,evaluation_id=evaluationId,metric=chartMetric,window=chartWindow,format});
    }
    private void CycleEvaluation() {
        var records=TrainingPanelLogic.Child(analyticsData,"evaluations");
        if(records.ValueKind!=JsonValueKind.Array || records.GetArrayLength()==0) { Notice("尚无独立评估记录");return; }
        var ids=records.EnumerateArray().Select(r=>TrainingPanelLogic.Text(r,"id")).ToList();
        int index=ids.IndexOf(evaluationId);evaluationId=index+1<ids.Count?ids[index+1]:null;FetchAnalytics();
    }
    private readonly Dictionary<UIText,(string Text,float Scale)> wrappedText = new();
    private void SetWrapped(UIText target,string text,float scale=.72f) {
        wrappedText[target]=(text,scale);
        var lines=new List<string>();
        foreach(var paragraph in text.Split('\n')) {
            string line="";
            foreach(char c in paragraph) {
                if(line.Length>0 && Measure(line+c)*scale>Math.Max(100,contentW-36)) {lines.Add(line);line="";}
                line+=c;
            }
            lines.Add(line);
        }
        string wrapped=string.Join("\n",lines);
        target.TextOriginX=target.TextOriginY=0;
        target.SetText(wrapped);
        float height=FontAssets.MouseText.Value.MeasureString(wrapped).Y*scale+16;
        target.Height.Set(height,0);target.MinHeight.Set(height,0);
        liveList?.Recalculate();
    }
    private static string Count(JsonElement data,string key) => TrainingPanelLogic.Number(data,key) is {} n ? n.ToString("F0") : "--";
    private static string Value(JsonElement data,string key,bool percent=false) => TrainingPanelLogic.Number(data,key) is {} n ? n.ToString(percent?"P1":"F2") : "--";
    private static string Average(JsonElement data,string key,bool percent=false) {
        var v=TrainingPanelLogic.Child(data,key);return Value(v,"value",percent)+" (n="+TrainingPanelLogic.Text(v,"n")+")";
    }
    private static string Summary(JsonElement s) {
        var r10=TrainingPanelLogic.Child(s,"recent_10");var r100=TrainingPanelLogic.Child(s,"recent_100");
        var lines=new List<string>{
            $"战斗回合 {Count(s,"episodes")} · 击败 {Count(s,"wins")} · 胜率 {Value(s,"win_rate",true)}",
            $"最近完整奖励 {Value(s,"last_reward")} · 最高奖励 {Value(s,"best_reward")}",
            $"平均奖励 {Average(s,"reward")} · 近10 {Average(r10,"reward")}",
            $"近100奖励 {Average(r100,"reward")} · 胜率 {Average(r100,"win",true)}",
            $"Boss伤害 {Average(s,"boss_ratio",true)} · 近100 {Average(r100,"boss_ratio",true)}",
            $"玩家损血 {Average(s,"player_ratio",true)}",
            $"存活秒 {Average(s,"survival_seconds")} · 击杀秒 {Average(s,"kill_seconds")}"};
        return string.Join("\n",lines);
    }
    private readonly LiveRewardTrend liveRewardTrend = new();
    private void ReceiveAnalytics(JsonElement data) {
        if(data.TryGetProperty("mode",out var mode)) evaluationMode=mode.GetString()=="evaluation";
        if(data.TryGetProperty("statistics",out var live)) SetWrapped(liveSummary,Summary(live));
        if(liveRewardTrend.Apply(data)) liveChart.Set(liveRewardTrend.Points,new[]{"reward","average"},liveRewardTrend.Label);
        if(data.TryGetProperty("export_path",out var path)) Notice("已保存："+path.GetString());
        if(!data.TryGetProperty("analytics",out var a)) return;
        analyticsData=a.Clone();
        var graph=TrainingPanelLogic.Child(a,"chart");
        historyChart.Set(TrainingPanelLogic.Child(graph,"points"),TrainingPanelLogic.Child(graph,"keys").EnumerateArray().Select(k=>k.GetString()).ToArray(),
            $"{(evaluationId == null ? "累计训练步数" : "评估回合序号")} · 窗口 {chartWindow} · 缺步数 {TrainingPanelLogic.Text(graph,"missing_steps")}",chartWindow);
        var s=TrainingPanelLogic.Child(a,"summary");
        string text=(evaluationId==null?"训练统计":"独立评估 "+evaluationId)+"\n"+Summary(s);
        var cfg=TrainingPanelLogic.Child(detailArchive,"config");
        if(evaluationId!=null) {
            foreach(var record in TrainingPanelLogic.Child(a,"evaluations").EnumerateArray()) if(TrainingPanelLogic.Text(record,"id")==evaluationId) {
                cfg=TrainingPanelLogic.Child(record,"config");
                text+="\n检查点 "+TrainingPanelLogic.Text(record,"checkpoint")+" · 确定性 "+TrainingPanelLogic.Text(record,"deterministic")+" · "+TrainingPanelLogic.Text(record,"state");
            }
        }
        text+=$"\nBoss {TrainingPanelLogic.Text(cfg,"boss_id")} · {TrainingPanelLogic.Text(cfg,"loadout_id")} · {TrainingPanelLogic.Text(cfg,"reward_version")}\n初始HP {TrainingPanelLogic.Text(cfg,"boss_initial_hp_percent")}% · {TrainingPanelLogic.Text(cfg,"time_of_day")} / {TrainingPanelLogic.Text(cfg,"weather")} · 时限 {TrainingPanelLogic.Text(cfg,"seconds")} 秒\n累计步数 {TrainingPanelLogic.Text(detailArchive,"model_steps")} · 本档案新增 {TrainingPanelLogic.Text(detailArchive,"added_steps")}";
        var distribution=TrainingPanelLogic.Child(s,"distribution");
        foreach(var pair in new[]{("成功击败","victory"),("玩家死亡","death"),("回合超时","timeout"),("Boss消失","despawn")}) {
            var d=TrainingPanelLogic.Child(distribution,pair.Item2);text+=$"\n{pair.Item1}: {TrainingPanelLogic.Text(d,"count")} · {Value(d,"ratio",true)}";
        }
        foreach(var pair in new[]{("Boss伤害奖励","boss_damage_reward"),("玩家受伤惩罚","player_hurt_penalty"),("终局奖励","terminal_reward"),("步数惩罚","step_penalty")}) text+="\n"+pair.Item1+" "+Average(s,pair.Item2);
        text+="\n旧记录缺失字段显示 --；不同奖励版本 / HP 的训练指标不可直接排名。";
        resultBar.Data=distribution;SetWrapped(analyticsSummary,text);analyticsList.Recalculate();
    }
}

public sealed class StatsChart : UIElement
{
    private JsonElement[] points=Array.Empty<JsonElement>();
    private string[] keys=Array.Empty<string>();
    private string title="奖励 · 累计训练步数";
    private int window=10;
    // MagicPixel 并非 1×1。指定单像素源区域，使 scale 的单位恰好为 UI 像素。
    private static readonly Rectangle PixelSource=new(0,0,1,1);
    public void Set(JsonElement data,string[] fields,string label,int smoothing=10) {
        points=TrainingPanelLogic.ChartPoints(data);keys=fields;title=label;window=smoothing;
    }
    private string Legend(string key) => key switch {
        "raw_reward" => "单回合奖励", "reward" => keys.Contains("average") || window==1 ? "单回合奖励" : $"近{window}回合平均奖励",
        "average" => "近10回合平均奖励", "win" => "胜率（%）", "boss_ratio" => "Boss伤害比例",
        "player_ratio" => "玩家损血比例", "survival_seconds" => "存活时间（秒）", "kill_seconds" => "击杀耗时（秒）", _ => "指标"
    };
    protected override void DrawSelf(SpriteBatch batch) {
        var d=GetDimensions();var pixel=TextureAssets.MagicPixel.Value;
        void Fill(Rectangle r,Color c)=>batch.Draw(pixel,r,PixelSource,c);
        void Text(string text,float x,float y,float width,Color color)=>Utils.DrawBorderString(batch,
            TrainingPanelLogic.Fit(text,Math.Max(1,width),.62f,t=>FontAssets.MouseText.Value.MeasureString(t).X),new Vector2(x,y),color,.62f);
        void Line(Vector2 a,Vector2 b,Color color,float thickness=1) {
            var delta=b-a;if(delta.LengthSquared()<.001f)return;
            batch.Draw(pixel,a,PixelSource,color,MathF.Atan2(delta.Y,delta.X),new Vector2(0,.5f),new Vector2(delta.Length(),thickness),SpriteEffects.None,0);
        }
        Fill(new Rectangle((int)d.X,(int)d.Y,(int)d.Width,(int)d.Height),new Color(22,29,46));
        Text(title,d.X+8,d.Y+4,d.Width-16,Color.White);
        var values=points.SelectMany(p=>keys.Select(k=>TrainingPanelLogic.Number(p,k))).Where(v=>v.HasValue).Select(v=>v.Value).ToArray();
        if(values.Length==0) {Text("-- 无可绘制记录",d.X+20,d.Y+65,d.Width-40,Color.Gray);return;}
        string unit=keys.Any(k=>k is "win" or "boss_ratio" or "player_ratio")?"percent":keys.Any(k=>k is "survival_seconds" or "kill_seconds")?"seconds":"";
        double MeasureLabel(string text)=>FontAssets.MouseText.Value.MeasureString(text).X*.62;
        float top=d.Y+67,h=Math.Max(10,d.Height-106);
        var yAxis=ChartAxis.Create(values,h,unit:unit);
        float gutter=(float)Math.Max(64,yAxis.Labels.Max(MeasureLabel)+14);
        float left=d.X+gutter,w=Math.Max(10,d.Width-gutter-23);
        var xAxis=ChartAxis.Create(points.Select(p=>TrainingPanelLogic.Number(p,"steps").Value),w,integer:true,measure:MeasureLabel);
        // 刻度和曲线使用同一映射；先选真实刻度值，再生成标签，不舍入浮点分段。
        for(int i=0;i<yAxis.Ticks.Length;i++) {
            float y=top+h-(float)yAxis.Position(yAxis.Ticks[i])*h;
            Line(new Vector2(left,y),new Vector2(left+w,y),new Color(57,65,85));
            Text(yAxis.Labels[i],left-10-(float)MeasureLabel(yAxis.Labels[i]),y-7,gutter-12,Color.LightGray);
        }
        for(int i=0;i<xAxis.Ticks.Length;i++) {
            float x=left+(float)xAxis.Position(xAxis.Ticks[i])*w;
            Line(new Vector2(x,top),new Vector2(x,top+h),new Color(42,50,68));
            float labelWidth=(float)MeasureLabel(xAxis.Labels[i])+2;
            float labelX=Math.Clamp(x-labelWidth/2,d.X+2,Math.Max(d.X+2,d.X+d.Width-labelWidth-2));
            Text(xAxis.Labels[i],labelX,top+h+6,labelWidth,Color.LightGray);
        }
        if(yAxis.Lower<=0 && yAxis.Upper>=0) {
            float zero=top+h-(float)yAxis.Position(0)*h;
            Line(new Vector2(left,zero),new Vector2(left+w,zero),Color.SlateGray);
        }
        Line(new Vector2(left,top),new Vector2(left,top+h),Color.LightGray);
        Line(new Vector2(left,top+h),new Vector2(left+w,top+h),Color.LightGray);
        bool markers=ChartAxis.Markers(points.Length,w);
        var annotations=new List<(string Text,Rectangle Box,Color Color)>();
        void Annotate(double value,Vector2 point,Color color,int series) {
            string text=ChartAxis.Label(value,Math.Min(.01,yAxis.Step/10),unit);
            int tw=(int)Math.Ceiling(MeasureLabel(text))+6,th=20;
            int x=(int)Math.Clamp(point.X-tw/2,left,Math.Max(left,left+w-tw));
            foreach(int offset in series==0?new[]{-25,8,-47,30}:new[]{8,-25,30,-47}) {
                var box=new Rectangle(x,(int)Math.Clamp(point.Y+offset,top,Math.Max(top,top+h-th)),tw,th);
                if(box.Intersects(new Rectangle((int)point.X-4,(int)point.Y-4,9,9)) || annotations.Any(a=>a.Box.Intersects(box)))continue;
                annotations.Add((text,box,color));break;
            }
        }
        for(int k=0;k<keys.Length;k++) {
            Color color=k==0?Color.CornflowerBlue:Color.Orange;Vector2? previous=null,lastMarker=null;
            float legendX=d.X+8+k*(d.Width-16)/2;
            Line(new Vector2(legendX,d.Y+36),new Vector2(legendX+28,d.Y+36),color,2);
            Fill(new Rectangle((int)legendX+12,(int)d.Y+34,5,5),color);
            Text(Legend(keys[k]),legendX+36,d.Y+28,(d.Width-16)/2-42,color);
            foreach(var point in points) {
                var value=TrainingPanelLogic.Number(point,keys[k]);if(!value.HasValue){previous=null;continue;}
                var xy=new Vector2(left+(float)Math.Clamp(xAxis.Position(TrainingPanelLogic.Number(point,"steps").Value),0,1)*w,
                    top+(1-(float)Math.Clamp(yAxis.Position(value.Value),0,1))*h);
                if(previous is {} old) Line(old,xy,color,2);
                if(markers && (lastMarker==null || Vector2.Distance(lastMarker.Value,xy)>=8)) {
                    Fill(new Rectangle((int)xy.X-2,(int)xy.Y-2,5,5),color);lastMarker=xy;
                }
                if(points.Length<=10 || (IsMouseHovering && Vector2.Distance(Main.MouseScreen,xy)<10))
                    Annotate(value.Value,xy,color,k);
                previous=xy;
            }
        }
        foreach(var a in annotations) {
            Fill(a.Box,new Color(22,29,46)*.9f);
            Text(a.Text,a.Box.X+3,a.Box.Y+1,a.Box.Width-6,a.Color);
        }
    }
}

public sealed class ResultBar : UIElement
{
    public JsonElement Data;
    protected override void DrawSelf(SpriteBatch batch) {
        var d=GetDimensions();float x=d.X;
        var colors=new[]{Color.SeaGreen,Color.IndianRed,Color.Goldenrod,Color.SlateGray};
        var names=new[]{"victory","death","timeout","despawn"};
        batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle((int)d.X,(int)d.Y,(int)d.Width,18),new Color(30,35,50));
        for(int i=0;i<4;i++) {
            float width=(float)(TrainingPanelLogic.Number(TrainingPanelLogic.Child(Data,names[i]),"ratio")??0)*d.Width;
            batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle((int)x,(int)d.Y,(int)width,18),colors[i]);x+=width;
        }
    }
}
