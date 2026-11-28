using System.Text.Json;
using TerrariaRLBridge.Training;

int failures = 0, passed = 0;
void Check(bool condition, string name)
{
    if (condition) passed++; else failures++;
    Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
}
static JsonElement Row(string json) => JsonDocument.Parse(json).RootElement.Clone();

var compatible = new[] { Row("""{"id":"boss-a","name":"史莱姆王 A","compatible":true,"state":"paused","model_steps":256,"created_at":"2026-11-17T10:00:00+00:00","last_trained":"2026-11-17T12:00:00+00:00","config":{"boss_id":"king_slime","loadout_id":"musket"},"stats":{"win_rate":0.5,"recent_reward":-1.5}}"""),
                        Row("""{"id":"boss-b","name":"史莱姆王 Beta","compatible":true,"state":"completed","model_steps":1024,"created_at":"2026-11-16T10:00:00+00:00","last_trained":"2026-11-18T09:00:00+00:00","config":{"boss_id":"king_slime","loadout_id":"undertaker"},"stats":{"win_rate":null,"recent_reward":null}}"""),
                        Row("""{"id":"boss-c","name":"旧档案 gamma","compatible":true,"state":"legacy","created_at":"2026-11-15T10:00:00+00:00","last_trained":null,"config":{"boss_id":"king_slime","loadout_id":"musket"},"stats":{"win_rate":0.25}}""") };

// ---- StartReason: gating before a request is queued ----
Check(TrainingPanelLogic.StartReason("offline", false, null, "new", null, Array.Empty<JsonElement>(), false) == "训练服务尚未连接",
    "offline service blocks every start");
Check(TrainingPanelLogic.StartReason("running", false, null, "new", null, compatible, false) != null,
    "running service blocks a new training");
Check(TrainingPanelLogic.StartReason("idle", true, null, "new", null, compatible, false) != null,
    "local ownership blocks a second start even when the service is idle");
Check(TrainingPanelLogic.StartReason("saving", false, null, "new", null, compatible, false) != null,
    "saving state blocks a start");
Check(TrainingPanelLogic.StartReason("idle", false, "new", "new", null, compatible, false) == "操作请求处理中",
    "a non-polling request in flight blocks a start");
Check(TrainingPanelLogic.StartReason("idle", false, "status", "new", null, compatible, false) == null,
    "status polling does not swallow a start request");
Check(TrainingPanelLogic.StartReason("idle", false, "status", "resume", "active-id", Array.Empty<JsonElement>(), true) == null,
    "status polling does not swallow resume of the current archive");
Check(TrainingPanelLogic.StartReason("paused", false, null, "resume", null, compatible, false) == "请先选择档案",
    "resume without a selection is rejected");
Check(TrainingPanelLogic.StartReason("paused", false, null, "resume", "boss-missing", compatible, false) == "所选档案不在列表，请刷新",
    "resume of an unknown archive is rejected");
var incompatible = new[] { Row("""{"id":"boss-x","name":"坏档案","compatible":false,"incompatibility":"incompatible_observation_version"}""") };
Check(TrainingPanelLogic.StartReason("paused", false, null, "resume", "boss-x", incompatible, false) == "不可加载：incompatible_observation_version",
    "incompatible archive reports the recorded reason");
Check(TrainingPanelLogic.StartReason("paused", false, null, "resume", "boss-a", compatible, false) == null,
    "compatible archive can be resumed");
Check(TrainingPanelLogic.StartReason("idle", false, null, "new", null, compatible, false) == null,
    "new training needs no archive");
Check(TrainingPanelLogic.StartReason("completed", false, null, "branch", "boss-b", compatible, false) == null,
    "finished archive can be branched");

// ---- readers: null/missing/typed JSON values must never throw ----
var mixed = Row("""{"number":2.5,"null_value":null,"text_value":"x","flag":true}""");
Check(TrainingPanelLogic.Number(mixed, "number") == 2.5, "number reader reads a numeric field");
Check(TrainingPanelLogic.Number(mixed, "null_value") == null, "number reader tolerates an explicit null");
Check(TrainingPanelLogic.Number(mixed, "text_value") == null, "number reader tolerates a string");
Check(TrainingPanelLogic.Number(mixed, "missing") == null, "number reader tolerates a missing field");
Check(TrainingPanelLogic.Text(mixed, "null_value") == "" && TrainingPanelLogic.Text(mixed, "number") == "2.5", "text reader renders values and blanks nulls");
Check(TrainingPanelLogic.Flag(mixed, "flag") && !TrainingPanelLogic.Flag(mixed, "text_value"), "flag reader only accepts true");

// ---- Query: search, filters, sorting, missing values ----
var search = TrainingPanelLogic.Query(compatible, "beta", "", "", false, "", "recent", true);
Check(search.Count == 1 && TrainingPanelLogic.Text(search[0], "id") == "boss-b", "name search is case-insensitive");
Check(TrainingPanelLogic.Query(compatible, "旧档案", "", "", false, "", "recent", true).Count == 1, "name search matches Chinese substrings");
Check(TrainingPanelLogic.Query(compatible, "", "king_slime", "", false, "", "recent", true).Count == 3, "boss filter keeps matching archives");
Check(TrainingPanelLogic.Query(compatible, "", "", "undertaker", false, "", "recent", true).Single().GetProperty("id").GetString() == "boss-b",
    "weapon filter selects the undertaker archive");
Check(TrainingPanelLogic.Query(compatible, "", "", "", false, "legacy", "recent", true).Single().GetProperty("id").GetString() == "boss-c",
    "state filter selects legacy archives");
Check(TrainingPanelLogic.Query(compatible, "", "", "", true, "", "recent", true).Count == 0, "favorites filter excludes non-favorites");

var byRecent = TrainingPanelLogic.Query(compatible, "", "", "", false, "", "recent", true);
Check(string.Join(",", byRecent.Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-b,boss-a,boss-c",
    "recent sort is descending and puts unknown times last");
Check(string.Join(",", TrainingPanelLogic.Query(compatible, "", "", "", false, "", "created", true).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-a,boss-b,boss-c",
    "created sort reads created_at");
Check(string.Join(",", TrainingPanelLogic.Query(compatible, "", "", "", false, "", "steps", true).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-b,boss-a,boss-c",
    "steps sort is descending and puts missing values last");
Check(string.Join(",", TrainingPanelLogic.Query(compatible, "", "", "", false, "", "steps", false).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-a,boss-b,boss-c",
    "ascending steps sort still puts missing values last");
Check(string.Join(",", TrainingPanelLogic.Query(compatible, "", "", "", false, "", "win_rate", false).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-c,boss-a,boss-b",
    "unknown win rate is never treated as zero");
Check(string.Join(",", TrainingPanelLogic.Query(compatible, "", "", "", false, "", "reward", true).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-a,boss-b,boss-c",
    "reward sort keeps ties ordered by stable id");
var ties = new[] { Row("""{"id":"boss-b2","name":"同分","model_steps":500}"""), Row("""{"id":"boss-a2","name":"同分","model_steps":500}""") };
Check(string.Join(",", TrainingPanelLogic.Query(ties, "", "", "", false, "", "steps", true).Select(a => TrainingPanelLogic.Text(a, "id"))) == "boss-a2,boss-b2",
    "equal scores fall back to ordinal id order");

// ---- TrainingTextBuffer: cursor, delete, unicode limits ----
var buffer = new TrainingTextBuffer();
buffer.Set("史莱姆王");
buffer.End();
buffer.Move(-1);
Check(buffer.Cursor == 3, "cursor moves one CJK character left");
buffer.Delete();
Check(buffer.Text == "史莱姆" && buffer.Cursor == 3, "delete removes the character after the cursor");
buffer.Delete();
Check(buffer.Text == "史莱姆", "delete at end of text is a no-op");
buffer.Home();
buffer.ReplacePrefix("A");
Check(buffer.Text == "A史莱姆" && buffer.Cursor == 1, "typed text replaces only the prefix");
buffer.ReplacePrefix("x\u0001y\u007f");
Check(buffer.Text == "xy史莱姆", "control characters never enter a name");
buffer.Set("");
buffer.ReplacePrefix(new string('x', 100));
Check(buffer.Text.Length == 80, "typed text is capped at the service name limit");
buffer.Set("");
buffer.ReplacePrefix(new string('a', 79) + "\U0001F600");
Check(buffer.Text.Length == 79 && !char.IsHighSurrogate(buffer.Text[^1]), "cap never leaves a dangling surrogate");
buffer.Set(new string('y', 120));
Check(buffer.Text.Length == 80, "preset values are clamped to the same limit");
buffer.Set(new string('a', 79) + "\uD83D");
Check(buffer.Text.Length == 79, "preset values never keep a lone surrogate");
buffer.Set("原值");
buffer.Begin();
buffer.ReplacePrefix("改");
buffer.Cancel();
Check(buffer.Text == "原值", "cancel restores the value that was focused");

// ---- PanelIntentQueue: exactly one request in flight ----
var queue = new PanelIntentQueue();
Check(queue.Enqueue(new PanelIntent("new", null)) && queue.Pending != null, "first intent is accepted");
Check(!queue.Enqueue(new PanelIntent("status", null)), "second intent is rejected while one is pending");
var taken = queue.Take();
Check(taken != null && taken.Command == "new" && queue.Pending == null, "taking an intent clears the slot");

// ---- StateName: every service state has a Chinese label ----
var names = new[] { "idle", "connecting", "awaiting_authorization", "running", "waiting_game", "saving", "paused", "stopped",
                    "completed", "error", "offline", "legacy", "interrupted_or_active", "created", "invalid", "rejected" };
Check(names.All(state => TrainingPanelLogic.StateName(state) != state), "no known state leaks the raw English value");
Check(TrainingPanelLogic.StateName("idle") == "待命" && TrainingPanelLogic.StateName("rejected") == "请求被拒绝",
    "representative states keep their fixed labels");
Check(TrainingPanelLogic.StateName("weird") == "weird", "unknown states pass through unchanged");
Check(TrainingPanelLogic.Busy("running") && TrainingPanelLogic.Busy("saving") && !TrainingPanelLogic.Busy("paused"),
    "busy states cover running and saving but not paused");

// ---- 列表状态：训练中 / 保存中 / 可续训 / 不可续训 ----
var resumable = Row("""{"id":"r","name":"可续","compatible":true,"state":"paused","model_steps":256}""");
var legacyResumable = Row("""{"id":"l","name":"旧","compatible":true,"state":"legacy","legacy":true,"model_steps":128}""");
var noModel = Row("""{"id":"n","name":"无模型","compatible":true,"state":"stopped"}""");
var broken = Row("""{"id":"b","name":"坏","compatible":false,"state":"stopped","incompatibility":"incompatible_action_version"}""");
var staleRunning = Row("""{"id":"sr","name":"残留运行","compatible":true,"state":"running","model_steps":128}""");
var crashed = Row("""{"id":"e","name":"异常","compatible":true,"state":"error","model_steps":64,"error":"RuntimeError: boom"}""");
Check(TrainingPanelLogic.ListState(resumable) == "可续训", "paused archive with a model is resumable");
Check(TrainingPanelLogic.ListState(legacyResumable) == "可续训", "legacy archive with a model is resumable instead of 历史档案");
Check(TrainingPanelLogic.ListState(resumable, "running") == "训练中", "live running state overrides resumable");
Check(TrainingPanelLogic.ListState(resumable, "saving") == "保存中", "live saving state overrides resumable");
Check(TrainingPanelLogic.ListState(staleRunning) == "可续训", "stale stored running state is not treated as live training");
Check(TrainingPanelLogic.ListState(noModel) == "不可续训", "archive without a checkpoint is not resumable");
Check(TrainingPanelLogic.ListState(broken) == "不可续训", "incompatible archive is not resumable");
Check(TrainingPanelLogic.ListStateReason(broken).Contains("incompatible_action_version"), "incompatible archive shows the concrete reason");
Check(TrainingPanelLogic.ListStateReason(noModel).Contains("last.zip"), "missing checkpoint shows a concrete reason");
Check(TrainingPanelLogic.ListStateReason(resumable) == "", "resumable archive needs no reason");
Check(TrainingPanelLogic.EndReason(resumable) == "用户暂停，检查点已保存", "paused end reason is explicit");
Check(TrainingPanelLogic.EndReason(Row("""{"id":"s","state":"stopped"}""")) == "用户停止，检查点已保存", "stopped end reason is explicit");
Check(TrainingPanelLogic.EndReason(crashed).Contains("RuntimeError: boom"), "error end reason keeps the service error");
Check(TrainingPanelLogic.EndReason(legacyResumable).Contains("旧版档案"), "legacy end reason mentions the old contract");
Check(TrainingPanelLogic.EndReason(Row("""{"id":"i","state":"interrupted_or_active"}""")).Contains("未正常结束"), "interrupted end reason is explicit");
Check(TrainingPanelLogic.SourceLabel(Row("""{"id":"b2","legacy":false,"source":{"id":"boss-a","model_steps":256}}""")).Contains("boss-a"), "branch source is rendered");
Check(TrainingPanelLogic.SourceLabel(legacyResumable).Contains("旧版目录"), "legacy source is rendered");

// ---- Fit: 按像素截断且不切开代理对 ----
float MeasureTest(string value) => value.Length * 10f;
Check(TrainingPanelLogic.Fit("短", 100, 1, MeasureTest) == "短", "fits text is returned unchanged");
var cut = TrainingPanelLogic.Fit(new string('字', 20), 100, 1, MeasureTest);
Check(cut.Length <= 10 && cut.EndsWith("…"), "long text is truncated with an ellipsis");
Check(TrainingPanelLogic.Fit("a\U0001F600", 25, 1, MeasureTest) == "a…", "truncation never leaves a lone surrogate");
Check(TrainingPanelLogic.Fit("😀😀", 10, 1, MeasureTest) == "…", "a single wide element still yields a usable label");

foreach (var invalid in new[]{"", "0", "-1", "1.2", "1e3", "10000001", "999999999999"})
    Check(!TrainingPanelLogic.TrySteps(invalid,out _), "reject invalid additional budget " + invalid);
foreach (int n in new[]{1, 131, 90000, 10000000})
    Check(TrainingPanelLogic.TrySteps(n.ToString(),out var parsed) && parsed==n, "additional budget passes unchanged " + n);
var rewardQueue = new PanelIntentQueue();
rewardQueue.Enqueue(new PanelIntent("branch", "source", Steps: 90000, Checkpoint: "checkpoints/ppo_10000_steps.zip", RewardVersion: "boss-v2"));
var rewardIntent = rewardQueue.Take();
Check(rewardIntent.RewardVersion == "boss-v2" && rewardIntent.Steps == 90000 && rewardIntent.Checkpoint.Contains("10000"), "branch queue keeps explicit reward version and checkpoint budget");
Check(new PanelIntent("resume", "old").RewardVersion == null, "resume does not override archived reward version");
var environmentQueue = new PanelIntentQueue();
environmentQueue.Enqueue(new PanelIntent("branch", "source", TimeOfDay: "night", Weather: "rain"));
var environmentIntent = environmentQueue.Take();
Check(environmentIntent.TimeOfDay == "night" && environmentIntent.Weather == "rain", "queued branch captures independent environment choices");
Check(new PanelIntent("resume", "old").TimeOfDay == null && new PanelIntent("resume", "old").Weather == null, "resume leaves environment to archive");
Check(TrainingPanelLogic.ServiceBlock(4,"current").Contains("仓库"), "old service explains repository upgrade");
Check(TrainingPanelLogic.ServiceBlock(TrainingPanelLogic.ServiceVersion+1,"current").Contains("Mod"), "new service explains mod upgrade");
Check(TrainingPanelLogic.ServiceBlock(TrainingPanelLogic.ServiceVersion,"current") == null, "matching service allows training");
Check(TrainingPanelLogic.ServiceBlock(5,"save_failed") != null, "update failure blocks new training");
var gate = new ServiceRecoveryGate(); var now = DateTime.UtcNow;
Check(!gate.TryBegin(now,false,true,false), "hidden panel does not recover service");
Check(gate.TryBegin(now,true,true,false), "visible offline panel recovers once");
Check(!gate.TryBegin(now.AddSeconds(59),true,true,false), "recovery throttled for sixty seconds");
Check(!gate.TryBegin(now.AddMinutes(1),true,true,true), "no concurrent recovery helper");
Check(gate.TryBegin(now.AddMinutes(1),true,true,false) && gate.TryBegin(now.AddMinutes(2),true,true,false), "bounded retries allowed");
Check(!gate.TryBegin(now.AddMinutes(3),true,true,false), "three failures stop automatic attempts");
gate.TryBegin(now.AddMinutes(4),true,false,false); gate.TryBegin(now.AddMinutes(5),true,false,false);
Check(gate.TryBegin(now.AddMinutes(6),true,true,false), "stable service restores recovery budget");
foreach (var end in new[] {"stopped","paused","completed","error"})
    Check(TrainingPanelLogic.StatusActionKind(true,end,false)=="evaluation_config", "evaluation terminal never resumes PPO: " + end);
Check(TrainingPanelLogic.StatusActionKind(false,"stopped",false)=="resume", "training still resumes");
Check(TrainingPanelLogic.StatusActionKind(true,"running",false)=="stop", "evaluation stops");
Check(TrainingPanelLogic.StatusActionKind(true,"saving",true)=="wait", "evaluation waits for cleanup");
// Python 端到端测试传入真实服务 JSON；执行面板实际使用的解析与图表筛选代码。
if (args.Length > 0 && args[0] != "--axis") {
    using var wire = JsonDocument.Parse(System.IO.File.ReadAllText(args[0]));
    var presentation = new LiveRewardTrend();
    foreach (var sample in wire.RootElement.EnumerateArray()) {
        presentation.Apply(sample.GetProperty("response"));
        var points=TrainingPanelLogic.ChartPoints(presentation.Points);
        var expected=sample.GetProperty("expected").EnumerateArray().ToArray();
        Check(points.Length==expected.Length,"wire points reach chart: " + points.Length);
        Check(presentation.Label.Contains("评估回合序号"),"wire axis uses evaluation episodes");
        for(int i=0;i<Math.Min(points.Length,expected.Length);i++)
            foreach(var field in new[]{"steps","reward","average"})
                Check(TrainingPanelLogic.Number(points[i],field)==expected[i].GetProperty(field).GetDouble(),"wire chart " + field + " at " + i);
    }
}
var liveTrend = new LiveRewardTrend();
liveTrend.Apply(Row("""{"mode":"evaluation","trend":[{"steps":1,"reward":-2,"average":-2}]}"""));
Check(TrainingPanelLogic.ChartPoints(liveTrend.Points).Length==1,"first evaluation episode reaches chart");
Check(!liveTrend.Apply(Row("""{"mode":"evaluation","state":"stopped"}""")) && liveTrend.Points.GetArrayLength()==1,"stop without replacement keeps curve");
liveTrend.Apply(Row("""{"mode":"evaluation","trend":[]}"""));
Check(liveTrend.Points.GetArrayLength()==0,"new evaluation explicitly clears prior curve");
liveTrend.Apply(Row("""{"mode":"training","trend":[{"steps":1,"model_steps":1035,"reward":2,"average":2}]}"""));
Check(TrainingPanelLogic.Number(TrainingPanelLogic.ChartPoints(liveTrend.Points)[0],"steps")==1 && liveTrend.Label.Contains("训练回合序号"),"live training trend uses battle ordinal");
if(args.Length>1 && args[0]=="--axis") {
    using var fixtures=JsonDocument.Parse(System.IO.File.ReadAllText(args[1]));
    var results=new List<object>();
    foreach(var item in fixtures.RootElement.EnumerateArray()) {
        var axis=ChartAxis.Create(item.GetProperty("values").EnumerateArray().Select(v=>v.GetDouble()),item.GetProperty("pixels").GetDouble(),item.GetProperty("integer").GetBoolean(),item.GetProperty("unit").GetString());
        results.Add(new{lower=axis.Lower,upper=axis.Upper,step=axis.Step,ticks=axis.Ticks,labels=axis.Labels,positions=axis.Ticks.Select(axis.Position).ToArray()});
    }
    Console.WriteLine("AXIS_JSON:"+JsonSerializer.Serialize(results));
}
var threeRounds=ChartAxis.Create(new[]{1d,2,3},320,integer:true);
Check(threeRounds.Ticks.SequenceEqual(new[]{1d,2,3}) && threeRounds.Labels.SequenceEqual(new[]{"1","2","3"}),"three rounds have unique actual integer ticks");
Check(threeRounds.Position(2)==.5,"middle round label and point share coordinate");
Check(ChartAxis.Create(new[]{1d},320,integer:true).Position(1)==.5,"single point centered without fake fractional labels");
Check(ChartAxis.Create(new[]{.2,.8},180,unit:"percent").Labels.All(s=>s.EndsWith("%")),"percentage axes label scaled units");
Check(ChartAxis.Create(new[]{1d,3},180,unit:"seconds").Labels.All(s=>s.EndsWith(" s")),"duration axes label seconds");
Check(ChartAxis.Markers(3,320) && !ChartAxis.Markers(400,320),"marker density adapts to plot width");
var tightRewards=ChartAxis.Create(new[]{-.3,0,-3.6,9.96},104);
Check(tightRewards.Lower<=-3.6 && tightRewards.Upper>=9.96 && tightRewards.Upper-tightRewards.Lower<20,"short reward plot avoids inflated -20..20 bounds");
foreach(var duration in new[]{10,20,45,75,600})
    Check(TrainingPanelLogic.TrySeconds(duration.ToString(),out var actual) && actual==duration,"duration accepts integer seconds: "+duration);
foreach(var duration in new[]{"9","601","45.5","","-10","true"})
    Check(!TrainingPanelLogic.TrySeconds(duration,out _),"duration rejects invalid input: "+duration);
var durationQueue=new PanelIntentQueue();durationQueue.Enqueue(new PanelIntent("branch","source",Seconds:45));
Check(durationQueue.Take().Seconds==45,"queued branch preserves requested duration");
Check(new PanelIntent("resume","source").Seconds==null,"resume sends no duration override");
Console.WriteLine($"TOTAL {passed} passed, {failures} failed");
return failures == 0 ? 0 : 1;
