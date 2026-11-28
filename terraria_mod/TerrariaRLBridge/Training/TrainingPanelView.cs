using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.ID;
using Terraria.UI;
namespace TerrariaRLBridge.Training;

public readonly record struct TrainingColumn(string Key, float X, float Width, string Header);

public sealed partial class TrainingPanelSystem
{
    private UIPanel panel;
    private UIText title, newTitle, pageText, filterText, detailTitle, bossLabel, statusHint, newHint;
    private TrainingTextInput renameInput, stepInput, branchSteps;
    private UIElement branchOptions;
    private TrainingTextInput secondsInput, branchSecondsInput;
    private UIText secondsLabel, branchSecondsLabel;
    private TrainingButton checkpointButton;
    private TrainingButton branchRewardButton, timeButton, weatherButton, branchTimeButton, branchWeatherButton;
    private string SettingsReason() => BusyReason() ?? (intents.Pending != null ? "请求已排队" : null);
    private string branchReward = "boss-v1", newReward = "boss-v3";
    private TrainingTextInput hpInput, branchHpInput;
    private UIText hpLabel, branchHpLabel;
    private TrainingButton rewardButton, hpPresetButton, branchHpPresetButton;
    private static string NextReward(string value) => value == "boss-v1" ? "boss-v2" : value == "boss-v2" ? "boss-v3" : "boss-v1";
    private static void NextHp(TrainingTextInput input) => input.SetValue(input.Value == "30" ? "60" : input.Value == "60" ? "100" : "30");
    private UIText branchBudget, dialogTitle;
    private JsonElement[] checkpoints = Array.Empty<JsonElement>();
    private int checkpointIndex;
    private TrainingButton closeButton, navNew, navArchive, navStatus;
    private TrainingButton weaponButton, addThousand, addTenThousand, addFiftyThousand, roundButton, createButton;
    private TrainingButton refreshButton, favoriteButton, sortButton, orderButton, stateButton, clearButton;
    private TrainingButton prevButton, nextButton, resumeButton, branchButton, renameButton, detailButton;
    private TrainingButton statusActionButton;
    private TrainingButton detailPrev, detailNext, detailBack, confirmNameButton, cancelNameButton;
    private UIList archiveList;
    private UIScrollbar archiveScroll;
    private ArchiveHeader archiveHeader;
    private UIElement detailTab, renameTab;
    private string renameId, dialogCommand = "rename";
    private bool listDirty = true, favoritesOnly, descending = true;
    private string lastSearch = "", bossFilter = "", weaponFilter = "", stateFilter = "", sortKey = "recent";
    private int listPage, detailPage;
    private const int PageSize = 30;
    private List<JsonElement> filtered = new();
    private JsonElement detailArchive;
    private readonly Dictionary<string, bool> favoriteOverrides = new();
    private readonly Dictionary<string, ArchiveRow> visibleRows = new();
    private string lastFavoriteId;
    private readonly List<TrainingColumn> columns = new();
    private float layoutW = -1, layoutH = -1, layoutScale = -1;
    private float contentW, contentH, listWidth, listTop, listHeight, layoutInnerW;
    private string BusyReason() => TrainingPanelLogic.Busy(status) || owned ? "训练/保存期间不能修改档案" :
        pending != null && pendingCommand is not ("status" or "archives") ? "请求处理中" :
        status is "offline" or "unknown" ? "服务尚未连接" : null;
    private string SelectedReason() => selectedId == null ? "请先选择列表中的档案" : null;
    private static float Measure(string text) => FontAssets.MouseText.Value.MeasureString(text ?? "").X;
    private static string Fit(string text, float width, float scale) => TrainingPanelLogic.Fit(text, width, scale, Measure);
    private TrainingButton Button(UIElement parent, string title, Action action, Func<string> disabled = null) {
        var button = new TrainingButton(title, action, Notice) { DisabledReason = disabled };
        button.Height.Set(30, 0);
        parent.Append(button);
        return button;
    }
    private static UIText Label(UIElement parent, UIText text) { parent.Append(text); return text; }
    private TrainingTextInput Input(UIElement parent, string hint) {
        var input = new TrainingTextInput { CanFocus = () => !TrainingPanelLogic.Busy(status) && !owned, Feedback = Notice, Hint = hint };
        input.Height.Set(32, 0);
        parent.Append(input);
        return input;
    }
    private void BuildPanel() {
        ui = new UserInterface(); state = new UIState();
        panel = new UIPanel(); state.Append(panel);
        title = Label(panel, new UIText("Terraria RL · 训练实验管理", .9f));
        closeButton = Button(panel, "关闭", () => { TrainingTextInput.Active?.Blur(); visible = false; });
        navNew = Button(panel, "新建训练", () => ShowTab(newTab));
        navArchive = Button(panel, "训练档案", () => { refreshArchives = true; ShowTab(archiveTab); });
        navStatus = Button(panel, "训练状态", () => ShowTab(statusTab));
        content = new UIElement(); panel.Append(content);
        newTab = new UIElement(); archiveTab = new UIElement(); statusTab = new UIElement();
        detailTab = new UIElement(); renameTab = new UIElement();
        foreach (var tab in new[] { newTab, archiveTab, statusTab, detailTab, renameTab }) {
            tab.Width.Set(0, 1); tab.Height.Set(0, 1);
        }
        // 新建页：输入框最后创建，保证绘制在说明文字之上。
        newTitle = Label(newTab, new UIText("新建训练 · 名称", .85f));
        bossLabel = Label(newTab, new UIText("Boss：史莱姆王   |   克苏鲁之眼 / 世界吞噬者：未适配", .8f));
        weaponButton = Button(newTab, "切换装备：火枪 / 夺命枪", () => { loadoutId = loadoutId == "musket" ? "undertaker" : "musket"; Notice("已选择" + Weapon(loadoutId)); });
        settingsText = Label(newTab, new UIText("", .82f));
        stepInput = Input(newTab, "新增步数");
        stepInput.SetValue("10000");
        addThousand = Button(newTab, "+1000", () => AddSteps(1000));
        addTenThousand = Button(newTab, "+10000", () => AddSteps(10000));
        addFiftyThousand = Button(newTab, "+50000", () => AddSteps(50000));
        secondsLabel = Label(newTab,new UIText("回合时限（秒，10–600）",.75f));
        secondsInput = Input(newTab,"10–600 整数秒"); secondsInput.SetValue("30");
        roundButton = Button(newTab, "快捷 10/20/30/60", () => secondsInput.SetValue(secondsInput.Value switch { "10"=>"20", "20"=>"30", "30"=>"60", _=>"10" }));
        timeButton = Button(newTab, "", () => timeOfDay = timeOfDay == "day" ? "night" : "day", SettingsReason);
        hpLabel = Label(newTab, new UIText("Boss 初始血量（%）", .75f));
        hpInput = Input(newTab, "1–100"); hpInput.SetValue("100");
        hpPresetButton = Button(newTab, "快捷 30 / 60 / 100%", () => NextHp(hpInput), SettingsReason);
        rewardButton = Button(newTab, "", () => newReward = NextReward(newReward), SettingsReason);
        weatherButton = Button(newTab, "", () => weather = weather == "clear" ? "rain" : "clear", SettingsReason);
        weaponButton.DisabledReason = roundButton.DisabledReason = SettingsReason;
        createButton = Button(newTab, "创建并开始", () => QueueStart("new"), () => StartReason("new", null));
        newHint = Label(newTab, new UIText("仅专用训练世界 / RLTraining 软核角色；开始会替换装备与属性", .75f));
        nameInput = Input(newTab, "输入训练名称，Enter 确认 / Esc 取消");
        nameInput.Confirmed = () => Notice("名称已确认");
        nameInput.Cancelled = () => Notice("名称编辑已取消");
        // 档案页。
        filterInput = Input(archiveTab, "搜索档案名称");
        refreshButton = Button(archiveTab, "刷新", () => { refreshArchives = true; Notice("等待刷新档案"); }, () => BusyReason());
        favoriteButton = Button(archiveTab, "全部 / 仅收藏", () => { favoritesOnly = !favoritesOnly; ChangedFilter(); });
        sortButton = Button(archiveTab, "排序字段", () => { string[] keys = { "recent", "created", "steps", "win_rate", "reward" }; sortKey = keys[(Array.IndexOf(keys, sortKey) + 1) % keys.Length]; ChangedFilter(); });
        orderButton = Button(archiveTab, "升序 / 降序", () => { descending = !descending; ChangedFilter(); });
        stateButton = Button(archiveTab, "状态筛选", () => CycleFilter("state"));
        clearButton = Button(archiveTab, "清空筛选", () => { bossFilter = weaponFilter = stateFilter = ""; favoritesOnly = false; filterInput.SetValue(""); sortKey = "recent"; descending = true; ChangedFilter(); });
        filterText = Label(archiveTab, new UIText("", .68f));
        archiveHeader = new ArchiveHeader { Columns = columns };
        archiveTab.Append(archiveHeader);
        archiveList = new UIList { ListPadding = 2 };
        archiveTab.Append(archiveList);
        archiveScroll = new UIScrollbar();
        archiveTab.Append(archiveScroll);
        archiveList.SetScrollbar(archiveScroll);
        pageText = Label(archiveTab, new UIText("", .7f));
        prevButton = Button(archiveTab, "上一页", () => { listPage--; listDirty = true; }, () => listPage <= 0 ? "已经是第一页" : null);
        nextButton = Button(archiveTab, "下一页", () => { listPage++; listDirty = true; }, () => (listPage + 1) * PageSize >= filtered.Count ? "已经是最后一页" : null);
        resumeButton = Button(archiveTab, "继续训练", () => QueueStart("resume", selectedId), () => StartReason("resume", selectedId));
        branchButton = Button(archiveTab, "创建分支", () => OpenNameDialog("branch"), () => StartReason("branch", selectedId));
        renameButton = Button(archiveTab, "重命名", () => OpenNameDialog("rename"), () => BusyReason() ?? SelectedReason());
        detailButton = Button(archiveTab, "查看详情", OpenDetails, SelectedReason);
        // 状态页：顶部标签是唯一导航入口，底部不再放返回按钮。
        statusText = Label(statusTab, new UIText("服务连接中", .85f));
        // 训练中只有一个动作：保存并结束；保存完成后同一按钮变为继续训练。
        statusActionButton = Button(statusTab, "保存并结束训练", StatusAction, StatusActionReason);
        statusHint = Label(statusTab, new UIText("训练中可保存并结束；保存完成后可继续。NumPad3 急停。", .78f));
        // 详情页。
        detailTitle = Label(detailTab, new UIText("", .88f));
        archiveText = Label(detailTab, new UIText("", .7f));
        detailPrev = Button(detailTab, "上一页详情", () => { detailPage = Math.Max(0, detailPage - 1); RenderDetails(); });
        detailNext = Button(detailTab, "下一页详情", () => { detailPage++; RenderDetails(); });
        detailBack = Button(detailTab, "返回档案列表", () => ShowTab(archiveTab));
        // 名称编辑页。
        dialogTitle = Label(renameTab, new UIText("编辑档案名称 · Enter 确认 / Esc 取消", .88f));
        renameInput = Input(renameTab, "输入名称");
        renameInput.Confirmed = ConfirmName;
        renameInput.Cancelled = CancelName;
        branchOptions = new UIElement(); branchOptions.Width.Set(0,1); branchOptions.Height.Set(181,0); branchOptions.Top.Set(80,0);
        checkpointButton = Button(branchOptions, "选择检查点", () => checkpointIndex = (checkpointIndex + 1) % checkpoints.Length);
        checkpointButton.Width.Set(0,1);
        branchSteps = Input(branchOptions,"分支新增步数"); branchSteps.Top.Set(36,0); branchSteps.Width.Set(190,0);
        branchRewardButton = Button(branchOptions, "", () => { if(dialogCommand == "evaluate") evaluationDeterministic = !evaluationDeterministic; else branchReward = NextReward(branchReward); });
        branchRewardButton.Top.Set(36,0); branchRewardButton.Left.Set(200,0); branchRewardButton.Width.Set(-200,1);
        branchHpLabel = Label(branchOptions, new UIText("Boss 初始血量（%）", .75f));
        branchHpInput = Input(branchOptions, "1–100");
        branchHpPresetButton = Button(branchOptions, "快捷 30 / 60 / 100%", () => NextHp(branchHpInput), SettingsReason);
        branchSecondsLabel = Label(branchOptions,new UIText("回合时限（秒，10–600）",.75f));
        branchSecondsInput = Input(branchOptions,"10–600 整数秒");
        branchBudget = Label(branchOptions,new UIText("",.75f)); branchBudget.Top.Set(74,0);
        branchTimeButton = Button(branchOptions, "", () => branchTime = branchTime == "day" ? "night" : "day", SettingsReason);
        branchWeatherButton = Button(branchOptions, "", () => branchWeather = branchWeather == "clear" ? "rain" : "clear", SettingsReason);
        checkpointButton.DisabledReason = branchRewardButton.DisabledReason = SettingsReason;
        confirmNameButton = Button(renameTab, "确认", ConfirmName, () => BusyReason() ?? (intents.Pending != null ? "请求已排队" : null));
        cancelNameButton = Button(renameTab, "取消并返回", CancelName, () => pending != null && pendingCommand is "rename" or "branch" ? "请求已发送，请等待结果" : null);
        messageText = Label(panel, new UIText("", .72f));
        BuildAnalytics();
        state.Activate(); ui.SetState(state);
        ApplyLayout();
        ShowTab(newTab);
    }
    private void EnsureLayout() {
        if (ui == null || panel == null) return;
        float sw = Main.screenWidth, sh = Main.screenHeight;
        if (Math.Abs(sw - layoutW) > .5f || Math.Abs(sh - layoutH) > .5f || Math.Abs(Main.UIScale - layoutScale) > .001f || contentW <= 0)
            ApplyLayout();
    }
    private void ApplyLayout() {
        if (panel == null) return;
        float sw = Main.screenWidth, sh = Main.screenHeight;
        if (sw <= 0 || sh <= 0) return;
        layoutW = sw; layoutH = sh; layoutScale = Main.UIScale;
        float w = sw - 16f, h = sh - 16f;
        if (sw < 480) w = Math.Max(160, sw - 8);
        if (sh < 400) h = Math.Max(140, sh - 8);
        w = Math.Min(w, 1120); h = Math.Min(h, 760);
        w = Math.Min(w, Math.Max(160, sw - 4)); h = Math.Min(h, Math.Max(140, sh - 4));
        panel.Left.Set((sw - w) / 2, 0); panel.Top.Set((sh - h) / 2, 0);
        panel.Width.Set(w, 0); panel.Height.Set(h, 0);
        panel.Recalculate();
        // UIPanel 内边距为 12；直接按面板外框计算，避免首帧 Recalculate 前拿到 0。
        float innerW = Math.Max(240, w - 24), innerH = Math.Max(200, h - 24);
        layoutInnerW = innerW;
        title.Left.Set(0, 0); title.Top.Set(0, 0);
        closeButton.Left.Set(innerW - 92, 0); closeButton.Top.Set(0, 0); closeButton.Width.Set(92, 0);
        float navY = 30, gap = 6, navW = Math.Max(80, (innerW - 2 * gap) / 3);
        navNew.Left.Set(0, 0); navNew.Top.Set(navY, 0); navNew.Width.Set(navW, 0);
        navArchive.Left.Set(navW + gap, 0); navArchive.Top.Set(navY, 0); navArchive.Width.Set(navW, 0);
        navStatus.Left.Set((navW + gap) * 2, 0); navStatus.Top.Set(navY, 0); navStatus.Width.Set(navW, 0);
        content.Left.Set(0, 0); content.Top.Set(navY + 34, 0); content.Width.Set(0, 1);
        contentH = Math.Max(160, innerH - (navY + 34) - 26);
        content.Height.Set(contentH, 0);
        contentW = innerW;
        messageText.Left.Set(0, 0); messageText.Top.Set(innerH - 20, 0);
        foreach (var tab in new[] { newTab, archiveTab, statusTab, detailTab, renameTab }) {
            tab.Left.Set(0, 0); tab.Top.Set(0, 0); tab.Width.Set(contentW, 0); tab.Height.Set(contentH, 0);
        }
        LayoutNew(); LayoutArchive(); LayoutStatus(); LayoutDetail(); LayoutRename(); LayoutAnalytics();
        listDirty = true;
    }
    private void LayoutNew() {
        // 小窗口时整体压缩纵向间距和按钮高度，但不缩小字体。
        float k = contentH >= 412 ? 1f : Math.Max(.55f, contentH / 412f);
        float Y(float value) => value * k;
        float buttonH = Math.Max(22, 30 * k);
        newTitle.Left.Set(0, 0); newTitle.Top.Set(0, 0);
        nameInput.Left.Set(0, 0); nameInput.Top.Set(Y(24), 0); nameInput.Height.Set(Math.Max(24, 32 * k), 0);
        nameInput.Width.Set(Math.Clamp(contentW * .72f, 180, 620), 0);
        bossLabel.Left.Set(0, 0); bossLabel.Top.Set(Y(60), 0);
        weaponButton.Left.Set(0, 0); weaponButton.Top.Set(Y(90), 0); weaponButton.Width.Set(Math.Min(320, contentW), 0); weaponButton.Height.Set(buttonH, 0);
        settingsText.Left.Set(0, 0); settingsText.Top.Set(Y(132), 0);
        float buttonW = (contentW - 18) / 4;
        int column = 0;
        foreach (var control in new UIElement[] {stepInput,addThousand,addTenThousand,addFiftyThousand}) {
            control.Left.Set(column++ * (buttonW + 6),0); control.Top.Set(Y(164),0);
            control.Width.Set(buttonW,0); control.Height.Set(buttonH,0);
        }
        float durationEnd=LayoutDuration(secondsLabel,secondsInput,Y(202),buttonH);
        roundButton.Left.Set(durationEnd+6,0); roundButton.Top.Set(Y(202),0); roundButton.Width.Set(Math.Min(220,contentW-durationEnd-6),0); roundButton.Height.Set(buttonH,0);
        timeButton.Left.Set(0,0); timeButton.Top.Set(Y(240),0); timeButton.Width.Set((contentW-6)/2,0); timeButton.Height.Set(buttonH,0);
        weatherButton.Left.Set((contentW+6)/2,0); weatherButton.Top.Set(Y(240),0); weatherButton.Width.Set((contentW-6)/2,0); weatherButton.Height.Set(buttonH,0);
        LayoutHealthRow(hpLabel, hpInput, hpPresetButton, Y(276), buttonH);
        rewardButton.Top.Set(Y(314),0); rewardButton.Width.Set(Math.Min(320,contentW),0); rewardButton.Height.Set(buttonH,0);
        createButton.Left.Set(0, 0); createButton.Top.Set(Y(352), 0); createButton.Width.Set(Math.Min(240, contentW), 0); createButton.Height.Set(buttonH, 0);
        newHint.Left.Set(0, 0); newHint.Top.Set(Math.Min(Y(390), Math.Max(Y(352) + buttonH + 4, contentH - 20)), 0);
    }
    private void LayoutArchive() {
        float inputW = Math.Clamp(contentW * .30f, 150, 280);
        filterInput.Width.Set(inputW, 0); filterInput.Height.Set(30, 0);
        var flow = new List<(UIElement Element, float Width)> {
            (filterInput, inputW), (refreshButton, 66), (favoriteButton, 96),
            (sortButton, 82), (orderButton, 78), (stateButton, 78), (clearButton, 78)
        };
        float y = Flow(0, 0, contentW, 30, flow);
        filterText.Left.Set(0, 0); filterText.Top.Set(y + 2, 0);
        float headerTop = y + 22;
        listWidth = Math.Max(120, contentW - 26);
        archiveHeader.Left.Set(0, 0); archiveHeader.Top.Set(headerTop, 0);
        archiveHeader.Width.Set(listWidth, 0); archiveHeader.Height.Set(18, 0);
        listTop = headerTop + 20;
        float pageY = Math.Max(listTop + 60, contentH - 64);
        float actionY = contentH - 32;
        listHeight = Math.Max(40, pageY - 8 - listTop);
        archiveList.Left.Set(0, 0); archiveList.Top.Set(listTop, 0);
        archiveList.Width.Set(listWidth, 0); archiveList.Height.Set(listHeight, 0);
        archiveScroll.Left.Set(listWidth + 2, 0); archiveScroll.Top.Set(listTop, 0);
        archiveScroll.Width.Set(18, 0); archiveScroll.Height.Set(listHeight, 0);
        pageText.Left.Set(196, 0); pageText.Top.Set(pageY + 4, 0);
        prevButton.Left.Set(0, 0); prevButton.Top.Set(pageY, 0); prevButton.Width.Set(90, 0);
        nextButton.Left.Set(96, 0); nextButton.Top.Set(pageY, 0); nextButton.Width.Set(90, 0);
        float actionW = Math.Max(40, (contentW - 18) / 4);
        resumeButton.Left.Set(0, 0); resumeButton.Top.Set(actionY, 0); resumeButton.Width.Set(actionW, 0);
        branchButton.Left.Set(actionW + 6, 0); branchButton.Top.Set(actionY, 0); branchButton.Width.Set(actionW, 0);
        renameButton.Left.Set((actionW + 6) * 2, 0); renameButton.Top.Set(actionY, 0); renameButton.Width.Set(actionW, 0);
        detailButton.Left.Set((actionW + 6) * 3, 0); detailButton.Top.Set(actionY, 0); detailButton.Width.Set(actionW, 0);
        BuildColumns(listWidth);
        archiveHeader.Columns = columns;
    }
    private float Flow(float x0, float y0, float maxWidth, float rowHeight, List<(UIElement Element, float Width)> items) {
        float x = x0, y = y0;
        foreach (var item in items) {
            if (x > x0 && x + item.Width > x0 + maxWidth) { x = x0; y += rowHeight + 4; }
            item.Element.Left.Set(x, 0); item.Element.Top.Set(y, 0); item.Element.Width.Set(item.Width, 0);
            x += item.Width + 6;
        }
        return y + rowHeight;
    }
    private void BuildColumns(float width) {
        columns.Clear();
        float star = 30, state = 84, last = 108, win = 64, steps = 76, weapon = 70, boss = 70;
        bool showLast = width >= 720, showWin = width >= 600, showSteps = width >= 520, showWeapon = width >= 460, showBoss = width >= 430;
        bool[] flags = { showLast, showWin, showSteps, showWeapon, showBoss };
        float[] sizes = { last, win, steps, weapon, boss };
        float fixedW = star + state + Enumerable.Range(0, flags.Length).Where(i => flags[i]).Sum(i => sizes[i]);
        float nameW = width - fixedW;
        for (int i = 0; i < flags.Length && nameW < 120; i++) {
            if (!flags[i]) continue;
            flags[i] = false; nameW += sizes[i];
        }
        nameW = Math.Max(70, nameW);
        float x = star;
        columns.Add(new TrainingColumn("name", x, nameW, "档案名称")); x += nameW;
        if (flags[4]) { columns.Add(new TrainingColumn("boss", x, boss, "Boss")); x += boss; }
        if (flags[3]) { columns.Add(new TrainingColumn("weapon", x, weapon, "装备")); x += weapon; }
        if (flags[2]) { columns.Add(new TrainingColumn("steps", x, steps, "累计步数")); x += steps; }
        if (flags[1]) { columns.Add(new TrainingColumn("win", x, win, "胜利率")); x += win; }
        if (flags[0]) { columns.Add(new TrainingColumn("last", x, last, "最后训练")); x += last; }
        float stateX = Math.Min(x, Math.Max(0, width - state));
        columns.Add(new TrainingColumn("state", stateX, Math.Max(60, width - stateX), "状态"));
    }
    private void LayoutStatus() {
        statusText.Left.Set(0, 0); statusText.Top.Set(0, 0);
        float y = contentH - 70;
        float w = Math.Min(320, Math.Max(120, contentW));
        statusActionButton.Left.Set(Math.Max(0, (contentW - w) / 2), 0);
        statusActionButton.Top.Set(y, 0);
        statusActionButton.Width.Set(w, 0);
        statusHint.Left.Set(0, 0); statusHint.Top.Set(Math.Min(y + 40, contentH - 20), 0);
    }
    private void LayoutDetail() {
        detailTitle.Left.Set(0, 0); detailTitle.Top.Set(0, 0);
        archiveText.Left.Set(0, 0); archiveText.Top.Set(58, 0);
        archiveText.Width.Set(contentW, 0); archiveText.Height.Set(Math.Max(60, contentH - 74), 0);
        float y = contentH - 32;
        detailPrev.Left.Set(0, 0); detailPrev.Top.Set(y, 0); detailPrev.Width.Set(120, 0);
        detailNext.Left.Set(126, 0); detailNext.Top.Set(y, 0); detailNext.Width.Set(120, 0);
        detailBack.Left.Set(Math.Max(0, contentW - 130), 0); detailBack.Top.Set(y, 0); detailBack.Width.Set(126, 0);
    }
    private void LayoutRename() {
        // 所有子控件必须在父容器命中区域内；不能在逐帧更新里只改样式不重算布局。
        branchOptions.Height.Set(dialogCommand == "evaluate" ? 252 : 216,0);
        if(evaluationWeapon != null) {
            evaluationWeapon.Top.Set(214,0); evaluationWeapon.Width.Set(Math.Min(300,contentW),0);
            evaluationWeapon.DisabledReason=SettingsReason;
            if(dialogCommand == "evaluate") { if(evaluationWeapon.Parent == null) branchOptions.Append(evaluationWeapon); }
            else evaluationWeapon.Remove();
        }
        LayoutDuration(branchSecondsLabel,branchSecondsInput,178,30);
        branchTimeButton.Top.Set(104,0); branchTimeButton.Width.Set((contentW-6)/2,0);
        branchWeatherButton.Top.Set(104,0); branchWeatherButton.Left.Set((contentW+6)/2,0); branchWeatherButton.Width.Set((contentW-6)/2,0);
        LayoutHealthRow(branchHpLabel, branchHpInput, branchHpPresetButton, 142, 30);
        float stepsWidth = Math.Min(190, contentW * .4f);
        branchSteps.Width.Set(stepsWidth, 0);
        branchRewardButton.Left.Set(stepsWidth + 6, 0);
        branchRewardButton.Width.Set(contentW - stepsWidth - 6, 0);
        renameInput.Left.Set(0, 0); renameInput.Top.Set(40, 0);
        renameInput.Width.Set(Math.Clamp(contentW * .8f, 200, 760), 0);
        float nameButtonW = Math.Min(200, Math.Max(70, (contentW - 6) / 2));
        confirmNameButton.Left.Set(0, 0); confirmNameButton.Top.Set(dialogCommand == "evaluate" ? 346 : dialogCommand == "branch" ? 310 : 86, 0); confirmNameButton.Width.Set(nameButtonW, 0);
        cancelNameButton.Left.Set(nameButtonW + 6, 0); cancelNameButton.Top.Set(dialogCommand == "evaluate" ? 346 : dialogCommand == "branch" ? 310 : 86, 0); cancelNameButton.Width.Set(nameButtonW, 0);
    }
    private float LayoutDuration(UIText label, TrainingTextInput input, float y,float height) {
        float labelWidth=Measure("回合时限（秒，10–600）")*.75f;
        label.Top.Set(y+4,0); input.Top.Set(y,0);input.Left.Set(labelWidth+8,0);
        input.Width.Set(80,0);input.Height.Set(height,0);
        return labelWidth+88;
    }
    private void LayoutHealthRow(UIText label, TrainingTextInput input, TrainingButton presets, float y, float height) {
        // 常驻标签独立于占位文字，输入数值后仍能看见字段含义与单位。
        float labelWidth = FontAssets.MouseText.Value.MeasureString("Boss 初始血量（%）").X * .75f;
        float inputLeft = labelWidth + 8;
        float groupWidth = Math.Max((contentW - 6) / 2, inputLeft + 64);
        label.Left.Set(0, 0); label.Top.Set(y + Math.Max(0, (height - 18) / 2), 0);
        input.Left.Set(inputLeft, 0); input.Top.Set(y, 0);
        input.Width.Set(groupWidth - inputLeft, 0); input.Height.Set(height, 0);
        presets.Left.Set(groupWidth + 6, 0); presets.Top.Set(y, 0);
        presets.Width.Set(contentW - groupWidth - 6, 0); presets.Height.Set(height, 0);
    }
    private void UpdateChrome() {
        rewardButton.SetText("奖励 " + newReward.Replace("boss-", "").ToUpperInvariant() + "（切换）");
        timeButton.SetText(timeOfDay == "day" ? "时间：白天（正午）" : "时间：夜晚（午夜）");
        weatherButton.SetText(weather == "clear" ? "天气：晴天" : "天气：雨天");
        branchTimeButton.SetText(branchTime == "day" ? "时间：白天（正午）" : "时间：夜晚（午夜）");
        branchWeatherButton.SetText(branchWeather == "clear" ? "天气：晴天" : "天气：雨天");
        title.SetText(Fit("Terraria RL · 训练实验管理", Math.Max(120, layoutInnerW - 104), .9f));
        newTitle.SetText(Fit("新建训练 · 名称", contentW, .85f));
        bossLabel.SetText(Fit("Boss：史莱姆王   |   克苏鲁之眼 / 世界吞噬者：未适配", contentW, .8f));
        settingsText.SetText(Fit($"装备：{Weapon(loadoutId)}   本次新增步数（1–10000000）   回合时间：{secondsInput.Value} 秒（游戏时间）", contentW, .82f));
        newHint.SetText(Fit("史莱姆王血量越低，体型越小、移动越快；开始训练会替换装备", contentW, .75f));
        if (branchOptions.Parent != null && checkpoints.Length > 0) {
            branchRewardButton.SetText(Fit("奖励 " + branchReward.Replace("boss-", "").ToUpperInvariant() + "（切换）",
                contentW - Math.Min(190, contentW * .4f) - 18, .8f));
            var choice = checkpoints[checkpointIndex];
            checkpointButton.SetText(Fit($"切换检查点 {checkpointIndex+1}/{checkpoints.Length} · {TrainingPanelLogic.Text(choice,"key")}",contentW,.75f));
            long inherited = choice.GetProperty("steps").GetInt64();
            branchBudget.SetText(TrainingPanelLogic.TrySteps(branchSteps.Value,out int extra)
                ? $"继承 {inherited} 步 + 新增 {extra} 步 = 累计目标 {inherited + extra} 步" : "新增步数须为 1 至 10000000 的整数");
        }
        if(dialogCommand == "evaluate" && branchOptions.Parent != null) {
            branchRewardButton.SetText("确定性推理：" + (evaluationDeterministic ? "开" : "关"));
            branchBudget.SetText("评估回合数（上方输入，默认20）；不增加训练步数");
        }
        evaluationWeapon.SetText("评估装备：" + Weapon(evaluationLoadout));

        statusActionButton.SetText(StatusActionTitle());
        statusHint.SetText(Fit(evaluationMode ? "独立评估仅推理，不增加训练步数。NumPad3 急停。" : "训练中可保存并结束；保存完成后可继续。NumPad3 急停。", contentW, .78f));
        messageText.SetText(Fit(message ?? "", contentW, .72f));
    }
    private bool LiveTraining => status is "connecting" or "awaiting_authorization" or "running" or "waiting_game";
    private bool LiveSaving => status == "saving" || queuedStop != null ||
        ((pendingCommand is "stop" or "pause") && LiveTraining);
    private string StatusActionKind() => TrainingPanelLogic.StatusActionKind(evaluationMode,status,LiveSaving);
    private string StatusActionTitle() => StatusActionKind() switch { "wait" => evaluationMode ? "正在结束评估…" : "正在保存…", "stop" => evaluationMode ? "停止评估" : "保存并结束训练", "evaluation_config" => "重新评估（返回配置）", _ => "继续训练" };
    private string StatusActionReason() {
        if (LiveSaving) return "正在保存，请等待";
        if (status is "offline" or "unknown") return "训练服务尚未连接";
        if (LiveTraining) return null;
        if(evaluationMode) return string.IsNullOrEmpty(activeId) || !archives.Any(a => TrainingPanelLogic.Text(a,"id")==activeId) ? "请刷新档案列表" : BusyReason();
        return ResumeCurrentReason();
    }
    // 继续操作必须依赖当前活动档案的有效模型；列表未加载或不可兼容时明确禁用。
    private string ResumeCurrentReason() {
        if (string.IsNullOrEmpty(activeId)) return "当前没有可继续的档案";
        var row = archives.FirstOrDefault(a => TrainingPanelLogic.Text(a, "id") == activeId);
        if (row.ValueKind == JsonValueKind.Undefined) return "当前档案列表尚未加载，请打开训练档案页刷新";
        if (!TrainingPanelLogic.Flag(row, "compatible")) {
            string why = TrainingPanelLogic.Text(row, "incompatibility");
            return "不可加载：" + (string.IsNullOrEmpty(why) ? "档案不兼容" : why);
        }
        if (TrainingPanelLogic.Number(row, "model_steps") == null) return "当前档案没有可恢复的模型";
        return null;
    }
    private void StatusAction() {
        if (LiveSaving) { Notice("正在保存，请等待"); return; }
        if (LiveTraining) { Halt("stop"); return; }
        string reason = StatusActionReason();
        if (reason != null) { Notice(reason); return; }
        if(StatusActionKind() == "evaluation_config") { selectedId=activeId; OpenNameDialog("evaluate"); return; }
        QueueStart("resume", activeId, true);
    }
    private void ChangedFilter() { listPage = 0; listDirty = true; }
    private static string Boss(string id) => id == "king_slime" ? "史莱姆王" : id == "" ? "全部" : id;
    private static string Weapon(string id) => id == "musket" ? "火枪" : id == "undertaker" ? "夺命枪" : id == "" ? "全部" : id;
    private void CycleFilter(string field) {
        string Read(JsonElement a) => field == "state" ? TrainingPanelLogic.Text(a, "state") : TrainingPanelLogic.Text(TrainingPanelLogic.Child(a, "config"), field == "boss" ? "boss_id" : "loadout_id");
        var values = new[] { "" }.Concat(archives.Select(Read).Where(v => v != "").Distinct().OrderBy(v => v)).ToList();
        string old = field == "state" ? stateFilter : field == "boss" ? bossFilter : weaponFilter;
        string next = values[(Math.Max(0, values.IndexOf(old)) + 1) % values.Count];
        if (field == "state") stateFilter = next; else if (field == "boss") bossFilter = next; else weaponFilter = next;
        ChangedFilter();
    }
    private string LiveState(string id) => id == activeId && TrainingPanelLogic.Busy(status) ? status : null;
    private bool FavoriteOf(JsonElement row) {
        string id = TrainingPanelLogic.Text(row, "id");
        return favoriteOverrides.TryGetValue(id, out bool value) ? value : TrainingPanelLogic.Flag(row, "favorite");
    }
    // 点击星标立即更新行显示，再排队请求；服务失败时由 RevertFavorite 回滚。
    private void ToggleFavorite(string id, bool current) {
        if (string.IsNullOrEmpty(id)) return;
        favoriteOverrides[id] = !current;
        lastFavoriteId = id;
        if (visibleRows.TryGetValue(id, out var row)) row.Favorite = !current;
        if (favoritesOnly) listDirty = true;
        if (!QueueEdit("favorite", id)) RevertFavorite(id);
    }
    private void RevertFavorite(string id) {
        if (string.IsNullOrEmpty(id)) return;
        favoriteOverrides.Remove(id);
        var data = archives.FirstOrDefault(a => TrainingPanelLogic.Text(a, "id") == id);
        if (data.ValueKind != JsonValueKind.Undefined && visibleRows.TryGetValue(id, out var row))
            row.Favorite = TrainingPanelLogic.Flag(data, "favorite");
        if (favoritesOnly) listDirty = true;
    }
    private void PruneFavoriteOverrides() {
        foreach (string id in favoriteOverrides.Keys.ToList()) {
            var row = archives.FirstOrDefault(a => TrainingPanelLogic.Text(a, "id") == id);
            if (row.ValueKind == JsonValueKind.Undefined || TrainingPanelLogic.Flag(row, "favorite") == favoriteOverrides[id])
                favoriteOverrides.Remove(id);
        }
    }
    private string Cell(JsonElement row, string key, string live) => key switch {
        "name" => TrainingPanelLogic.Text(row, "name"),
        "boss" => Boss(TrainingPanelLogic.Text(TrainingPanelLogic.Child(row, "config"), "boss_id")),
        "weapon" => Weapon(TrainingPanelLogic.Text(TrainingPanelLogic.Child(row, "config"), "loadout_id")),
        "steps" => TrainingPanelLogic.Text(row, "model_steps") == "" ? "—" : TrainingPanelLogic.Text(row, "model_steps"),
        "win" => TrainingPanelLogic.Number(TrainingPanelLogic.Child(row, "stats"), "win_rate") is { } rate ? rate.ToString("P1") : "—",
        "last" => DateTimeOffset.TryParse(TrainingPanelLogic.Text(row, "last_trained"), out var date) ? date.ToLocalTime().ToString("MM-dd HH:mm") : "—",
        "state" => TrainingPanelLogic.ListState(row, live),
        _ => ""
    };
    private void UpdateArchiveView() {
        if (filterInput == null) return;
        if (lastSearch != filterInput.Value) { lastSearch = filterInput.Value; ChangedFilter(); }
        if (!listDirty) return;
        listDirty = false;
        PruneFavoriteOverrides();
        // 先按服务端条件查询，再应用本地乐观收藏，保证筛选“仅收藏”时点击立即生效。
        filtered = TrainingPanelLogic.Query(archives, filterInput.Value, bossFilter, weaponFilter, false, stateFilter, sortKey, descending);
        if (favoritesOnly) filtered = filtered.Where(FavoriteOf).ToList();
        listPage = Math.Clamp(listPage, 0, Math.Max(0, (filtered.Count - 1) / PageSize));
        if (selectedId != null && !filtered.Any(a => TrainingPanelLogic.Text(a, "id") == selectedId)) selectedId = null;
        string sortName = sortKey switch { "steps" => "累计步数", "created" => "创建时间", "win_rate" => "胜利率", "reward" => "近100平均奖励", _ => "最近训练时间" };
        filterText.SetText(Fit($"Boss:{Boss(bossFilter)}  装备:{Weapon(weaponFilter)}  收藏:{(favoritesOnly ? "仅收藏" : "全部")}  状态:{(stateFilter == "" ? "全部" : TrainingPanelLogic.StateName(stateFilter))}  排序:{sortName}{(descending ? "↓" : "↑")}", contentW, .68f));
        archiveList.Clear();
        visibleRows.Clear();
        foreach (var row in filtered.Skip(listPage * PageSize).Take(PageSize)) {
            string id = TrainingPanelLogic.Text(row, "id");
            bool favorite = FavoriteOf(row);
            var item = new ArchiveRow {
                Row = row, Columns = columns,
                Favorite = favorite,
                Selected = () => selectedId == id,
                Select = () => { selectedId = id; Notice("已选择：" + TrainingPanelLogic.Text(row, "name")); },
                ToggleFavorite = () => ToggleFavorite(id, FavoriteOf(row)),
                // 每次绘制都读取当前服务状态与 activeId，状态变化无需重建列表。
                Cell = key => Cell(row, key, LiveState(id))
            };
            item.Width.Set(listWidth, 0); item.Height.Set(28, 0);
            archiveList.Add(item);
            visibleRows[id] = item;
        }
        pageText.SetText(Fit($"{filtered.Count} 个档案 · 第 {listPage + 1}/{Math.Max(1, (filtered.Count + PageSize - 1) / PageSize)} 页", Math.Max(80, contentW - 200), .7f));
    }
    private JsonElement SelectedArchive() => archives.FirstOrDefault(a => TrainingPanelLogic.Text(a, "id") == selectedId);
    private void AddSteps(int increment) {
        if (!TrainingPanelLogic.TrySteps(stepInput.Value,out int value) || value > TrainingPanelLogic.MaxAdditionalSteps - increment) {
            Notice("超出范围，请直接输入 1 至 10000000 的整数"); return;
        }
        stepInput.SetValue((value + increment).ToString(CultureInfo.InvariantCulture));
    }
    private void OpenNameDialog(string command) {
        var row = SelectedArchive(); if (row.ValueKind == JsonValueKind.Undefined) { Notice("请选择档案"); return; }
        renameId = selectedId; dialogCommand = command;
        dialogTitle.SetText(command == "evaluate" ? "评估模型 · 检查点与评估条件" : "编辑档案名称 · Enter 确认 / Esc 取消");
        branchOptions.Remove();
        if(command is "branch" or "evaluate") {
            var choices=TrainingPanelLogic.Child(row,"checkpoints");
            if(choices.ValueKind!=JsonValueKind.Array) { Notice("请重启新版训练服务并刷新档案");return; }
            checkpoints=choices.EnumerateArray().Where(c=>TrainingPanelLogic.Text(c,"error")=="" && TrainingPanelLogic.Number(c,"steps").HasValue).ToArray();
            if(checkpoints.Length==0) { Notice("没有可用的检查点");return; }
            checkpointIndex=0;branchSteps.SetValue(stepInput.Value);renameTab.Append(branchOptions);
            var sourceConfig = TrainingPanelLogic.Child(row,"config");
            branchSecondsInput.SetValue(TrainingPanelLogic.Text(sourceConfig,"seconds"));
            branchTime = TrainingPanelLogic.Text(sourceConfig,"time_of_day") == "night" ? "night" : "day";
            branchHpInput.SetValue(sourceConfig.TryGetProperty("boss_initial_hp_percent", out var hp) ? hp.GetInt32().ToString() : "100");
            branchWeather = TrainingPanelLogic.Text(sourceConfig,"weather") == "rain" ? "rain" : "clear";
            branchReward = TrainingPanelLogic.Text(TrainingPanelLogic.Child(row,"config"),"reward_version");
        }
        if (command == "evaluate") { branchSteps.SetValue("20"); evaluationDeterministic = true; evaluationLoadout = TrainingPanelLogic.Text(TrainingPanelLogic.Child(row,"config"),"loadout_id"); }
        LayoutRename();renameTab.Recalculate();
        renameInput.SetValue(TrainingPanelLogic.Text(row, "name") + (command == "branch" ? " 分支" : ""));
        ShowTab(renameTab); renameInput.Focus(); Notice(command == "evaluate" ? "选择检查点，填写评估回合数；默认沿用来源配置" : command == "rename" ? "请输入新名称；目录和 ID 保持不变" : "请输入分支名称；来源档案保持不变");
    }
    private void ConfirmName() {
        if (renameInput.IsComposing) { Notice("请先完成输入法选字"); return; }
        string name = renameInput.Value.Trim();
        if (name.Length == 0) { Notice("名称不能为空"); return; }
        renameInput.Blur();
        if (dialogCommand is "branch" or "evaluate") QueueStart(dialogCommand, renameId, false, name); else QueueEdit("rename", renameId, name);
    }
    private void CancelName() { if (pending != null && pendingCommand is "rename" or "branch") { Notice("请求已发送，不能取消"); return; } intents.Clear(); renameInput.Blur(); ShowTab(archiveTab); Notice("名称编辑已取消，档案未修改"); }
    private void OpenDetails() { detailArchive = SelectedArchive(); if (detailArchive.ValueKind == JsonValueKind.Undefined) { Notice("请选择档案"); return; } detailPage = 0; RenderDetails(); ShowTab(detailTab); }
    private void RenderDetails() {
        var lines = new List<string> {
            "名称：" + TrainingPanelLogic.Text(detailArchive, "name"),
            "ID：" + TrainingPanelLogic.Text(detailArchive, "id"),
            "来源：" + TrainingPanelLogic.SourceLabel(detailArchive),
            "上次结束：" + TrainingPanelLogic.EndReason(detailArchive),
            "原始状态：" + TrainingPanelLogic.Text(detailArchive, "state"),
            "可续训：" + TrainingPanelLogic.ListState(detailArchive) +
                (TrainingPanelLogic.ListStateReason(detailArchive) is { Length: > 0 } why ? "（" + why + "）" : ""),
            ""
        };
        void Flatten(JsonElement e, string prefix) {
            if (e.ValueKind == JsonValueKind.Object) foreach (var property in e.EnumerateObject()) Flatten(property.Value, prefix + property.Name + ".");
            else lines.Add(prefix.TrimEnd('.') + ": " + (e.ValueKind == JsonValueKind.Null ? "暂无数据" : e.ToString()));
        }
        Flatten(detailArchive, "");
        int width = Math.Max(40, (int)(contentW / 6.2f));
        lines = lines.SelectMany(line => Enumerable.Range(0, Math.Max(1, (line.Length + width - 1) / width))
            .Select(i => line.Substring(i * width, Math.Min(width, line.Length - i * width)))).ToList();
        int perPage = Math.Max(6, (int)((contentH - 116) / 15f));
        int pages = Math.Max(1, (lines.Count + perPage - 1) / perPage);
        detailPage = ((detailPage % pages) + pages) % pages;
        detailTitle.SetText(Fit($"档案详情 · {TrainingPanelLogic.Text(detailArchive, "name")} · {detailPage + 1}/{pages}", contentW, .88f));
        archiveText.SetText(string.Join("\n", lines.Skip(detailPage * perPage).Take(perPage)));
    }
}

// 列表行自行绘制，列宽由布局计算，避免 UIText 子控件重叠与越界。
public sealed class ArchiveRow : UIElement
{
    public JsonElement Row;
    public IReadOnlyList<TrainingColumn> Columns = Array.Empty<TrainingColumn>();
    public Func<bool> Selected;
    public bool Favorite;
    public Action Select, ToggleFavorite;
    public Func<string, string> Cell = _ => "";
    public ArchiveRow() {
        OnLeftClick += (_, _) => {
            float mouseX = Main.MouseScreen.X;
            if (mouseX < GetDimensions().X + 30) ToggleFavorite?.Invoke(); else Select?.Invoke();
        };
    }
    protected override void DrawSelf(SpriteBatch batch) {
        var d = GetDimensions();
        bool starHover = IsMouseHovering && Main.MouseScreen.X < d.X + 30;
        var rect = new Rectangle((int)d.X, (int)d.Y, (int)d.Width, (int)d.Height);
        batch.Draw(TextureAssets.MagicPixel.Value, rect, Selected?.Invoke() == true ? new Color(45, 85, 145) : IsMouseHovering ? new Color(42, 52, 78) : new Color(26, 32, 48));
        DrawStar(batch, d, starHover);
        foreach (var column in Columns) {
            string text = Cell(column.Key) ?? "";
            float inset = column.Key == "name" ? 28 : 0;
            if (column.Key == "name") BossArchiveIcon.Draw(batch, Row, new Vector2(d.X + column.X, d.Y + 2));
            string fitted = TrainingPanelLogic.Fit(text, column.Width - 4 - inset, .68f, s => FontAssets.MouseText.Value.MeasureString(s).X);
            Utils.DrawBorderString(batch, fitted, new Vector2(d.X + column.X + inset, d.Y + 4), ColumnColor(column.Key, text), .68f);
        }
        if (IsMouseHovering) {
            tooltipRow = this;
            if (starHover) tooltipText = Favorite ? "取消收藏" : "收藏";
            else {
                string name = Cell("name") ?? "";
                string reason = TrainingPanelLogic.ListStateReason(Row);
                tooltipText = string.IsNullOrEmpty(reason) ? name : name + "\n" + reason;
            }
        }
    }
    private static ArchiveRow tooltipRow;
    private static string tooltipText;
    public static void BeginTooltipFrame() { tooltipRow = null; tooltipText = ""; }
    // 自绘带背景的提示框；优先放在悬停行下方，空间不足放到上方，并限制在窗口内。
    public static void DrawTooltip() {
        if (tooltipRow == null || string.IsNullOrEmpty(tooltipText) || Main.gameMenu) return;
        float screenW = Main.screenWidth, screenH = Main.screenHeight;
        float maxWidth = Math.Min(420f, Math.Max(160f, screenW - 16f));
        var lines = Wrap(tooltipText, maxWidth - 16f);
        var d = tooltipRow.GetDimensions();
        float belowSpace = screenH - (d.Y + d.Height + 4f) - 4f;
        float aboveSpace = d.Y - 8f;
        bool useBelow = belowSpace >= 24f && belowSpace >= aboveSpace;
        int maxLines = Math.Max(1, (int)((Math.Max(24f, useBelow ? belowSpace : aboveSpace) - 12f) / 18f));
        if (lines.Count > maxLines) lines = lines.Take(maxLines).ToList();
        var font = FontAssets.MouseText.Value;
        float maxLine = lines.Count == 0 ? 0f : lines.Max(line => font.MeasureString(line).X * .8f);
        float w = Math.Min(maxWidth, Math.Max(120f, maxLine + 16f));
        float h = Math.Max(24f, lines.Count * 18f + 12f);
        float x = Math.Clamp(Main.MouseScreen.X + 14f, 4f, Math.Max(4f, screenW - w - 4f));
        float y = useBelow ? d.Y + d.Height + 4f : d.Y - h - 4f;
        y = Math.Clamp(y, 4f, Math.Max(4f, screenH - h - 4f));
        var rect = new Rectangle((int)x, (int)y, (int)w, (int)h);
        var batch = Main.spriteBatch;
        batch.Draw(TextureAssets.MagicPixel.Value, rect, new Color(38, 45, 70) * .97f);
        batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(rect.X, rect.Y, rect.Width, 1), new Color(120, 140, 200));
        batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(rect.X, rect.Bottom - 1, rect.Width, 1), new Color(50, 60, 100));
        batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(rect.X, rect.Y, 1, rect.Height), new Color(120, 140, 200));
        batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(rect.Right - 1, rect.Y, 1, rect.Height), new Color(50, 60, 100));
        for (int i = 0; i < lines.Count; i++)
            Utils.DrawBorderString(batch, lines[i], new Vector2(rect.X + 8, rect.Y + 6 + i * 18), Color.White, .8f);
    }
    private static List<string> Wrap(string text, float maxWidth) {
        var font = FontAssets.MouseText.Value;
        var lines = new List<string>();
        foreach (string paragraph in (text ?? "").Split('\n')) {
            string current = "";
            for (int i = 0; i < paragraph.Length;) {
                int length = char.IsHighSurrogate(paragraph[i]) && i + 1 < paragraph.Length ? 2 : 1;
                string next = current + paragraph.Substring(i, length);
                if (current.Length > 0 && font.MeasureString(next).X * .8f > maxWidth) {
                    lines.Add(current);
                    current = paragraph.Substring(i, length);
                } else current = next;
                i += length;
            }
            lines.Add(current);
        }
        if (lines.Count == 0) lines.Add("");
        return lines;
    }
    // 原版坠落之星贴图：等比缩放到约 20×20 UI 像素（UI 矩阵负责按 UI Scale 放大），
    // 并限制在 30 像素宽的星标格内，避免拉伸、灰白三角或铺满列表。
    private void DrawStar(SpriteBatch batch, CalculatedStyle d, bool starHover) {
        var asset = TextureAssets.Item[ItemID.FallenStar];
        if (asset == null || !asset.IsLoaded) return;
        Texture2D star;
        try { star = asset.Value; } catch { return; }
        if (star == null || star.Width <= 0 || star.Height <= 0) return;
        // 坠落之星是动画精灵表；只取当前帧，不能把整张表压进 20×20。
        Rectangle source;
        try {
            DrawAnimation animation = Main.itemAnimations != null && ItemID.FallenStar < Main.itemAnimations.Length
                ? Main.itemAnimations[ItemID.FallenStar] : null;
            source = animation != null ? animation.GetFrame(star, -1) : new Rectangle(0, 0, star.Width, star.Height);
        } catch { source = new Rectangle(0, 0, star.Width, star.Height); }
        if (source.Width <= 0 || source.Height <= 0) source = new Rectangle(0, 0, star.Width, star.Height);
        source = Rectangle.Intersect(source, new Rectangle(0, 0, star.Width, star.Height));
        if (source.Width <= 0 || source.Height <= 0) source = new Rectangle(0, 0, star.Width, star.Height);
        const float Box = 20f;
        float ratio = Math.Min(Box / source.Width, Box / source.Height);
        int drawW = Math.Max(1, (int)MathF.Round(source.Width * ratio));
        int drawH = Math.Max(1, (int)MathF.Round(source.Height * ratio));
        int left = (int)d.X, top = (int)d.Y, height = (int)d.Height;
        int x = left + (30 - drawW) / 2;
        int y = top + (height - drawH) / 2;
        x = Math.Clamp(x, left + 1, Math.Max(left + 1, left + 29 - drawW));
        y = Math.Clamp(y, top + 1, Math.Max(top + 1, top + height - 1 - drawH));
        Color tint = Favorite
            ? (starHover ? Color.White : new Color(255, 255, 255, 235))
            : (starHover ? new Color(205, 208, 218, 232) : new Color(125, 128, 138, 115));
        batch.Draw(star, new Rectangle(x, y, drawW, drawH), source, tint);
    }
    private Color ColumnColor(string key, string text) => key switch {
        "state" => text switch {
            "训练中" => new Color(255, 190, 90),
            "保存中" => new Color(120, 200, 255),
            "可续训" => new Color(150, 230, 150),
            _ => new Color(150, 150, 155)
        },
        "steps" or "win" or "last" => new Color(190, 198, 210),
        _ => new Color(225, 230, 240)
    };
}

public sealed class ArchiveHeader : UIElement
{
    public IReadOnlyList<TrainingColumn> Columns = Array.Empty<TrainingColumn>();
    protected override void DrawSelf(SpriteBatch batch) {
        var d = GetDimensions();
        Utils.DrawBorderString(batch, "收藏", new Vector2(d.X, d.Y), new Color(170, 178, 195), .62f);
        foreach (var column in Columns) {
            string fitted = TrainingPanelLogic.Fit(column.Header, column.Width - 4, .62f, s => FontAssets.MouseText.Value.MeasureString(s).X);
            Utils.DrawBorderString(batch, fitted, new Vector2(d.X + column.X, d.Y), new Color(170, 178, 195), .62f);
        }
    }
}
