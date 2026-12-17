using NavalCombat.Avalonia.Services;
using NavalCombat.Avalonia.ViewModels;
using NavalCombatCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace NavalCombat.Unity
{
public sealed partial class NavalGame
{
    Button fleetDynamic,fleetOob;
    Label battleClock, battleClockTooltip;
    Label mapConditions;
    (VisibilityDescription visibility, int beaufort, string culture) displayedConditions;
    VisualElement previewSquare;
    VisualElement hudRight,hudLog,contactPanel;
    Label contactName,contactType,contactCourse,contactDamage,contactArmament;
    bool IsSelectedContact=>Session?.IsContact(SelectedShip)==true;
    static string ContactTitle()=>Message("Contact","接触艦","接触目标","接觸目標");

    void RefreshContactPresentation()
    {
        bool contact=IsSelectedContact;
        contactPanel.style.display=contact?DisplayStyle.Flex:DisplayStyle.None;
        Q<ScrollView>("inspector").style.display=contact?DisplayStyle.None:DisplayStyle.Flex;
        previewMode.style.display=contact?DisplayStyle.None:DisplayStyle.Flex;
        if(!contact)return;
        var ship=SelectedShip;
        contactName.text=ContactTitle()+" · "+ship.GetMemberName();
        contactType.text=Q<Label>("shipStats").text;
        contactCourse.text=L("CurrentCourseValue",ship.headingDeg)+" · "+Message("Speed","速力","航速","航速")+$" {ship.speedKnots:0.0} kn";
        var severity=ShipTypeLossItem.ClassifyDamage(ship) switch
        {
            ObservedDamage.Light=>Message("Light","小破","轻伤","輕傷"),
            ObservedDamage.Medium=>Message("Medium","中破","中伤","中傷"),
            ObservedDamage.Heavy=>Message("Heavy","大破","重伤","重傷"),
            ObservedDamage.Sunk=>U("Ui.Sunk"),
            _=>Message("Undamaged","無傷","完好","完好")
        };
        contactDamage.text=L("DamageCondition")+" · "+severity;
        contactArmament.text=L("Armament")+" · "+DesignGuns(ship);
    }

    static string DesignGuns(ShipLog ship)
    {
        var guns=ship.shipClass.batteryRecords.Select(b=>(Caliber:b.shellSizeInch,Count:b.mountLocationRecords.Sum(m=>m.barrels)))
            .Concat(ship.shipClass.rapidFireBatteryRecords.Select(b=>(Caliber:b.GetShellSizeInch(),Count:b.barrelsLevelPort.FirstOrDefault()+b.barrelsLevelStarboard.FirstOrDefault())));
        return string.Join(" · ",guns.GroupBy(b=>b.Caliber).Select(g=>$"{g.Key:0.##}″ ×{g.Sum(b=>b.Count)}"));
    }

    Foldout shipSection,damageSection,armamentSection;
    Label armamentCompact;
    DropdownField previewMode;
    string previewShip;
    float nextPlanUpdate;
    static bool IsHudTarget(VisualElement target)=>HasHudParent(target);
    static bool HasHudParent(VisualElement target){for(var p=target;p!=null;p=p.parent)if(p.ClassListContains("hud-overlay"))return true;return false;}
    void SetupBattleHud()
    {
        var parked=new VisualElement{name="hudLegacyControls"};parked.style.display=DisplayStyle.None;root.Add(parked);
        parked.Add(Q<DropdownField>("language"));
        var mast=root.Q<VisualElement>(className:"masthead");
        var leftToolbar=new VisualElement{name="hudLeftToolbar"};mast.Insert(0,leftToolbar);
        var toolbarSurface=new VisualElement{name="hudToolbarSurface"};leftToolbar.Add(toolbarSurface);
        var actions=new VisualElement{name="hudActions"};actions.AddToClassList("hud-actions");toolbarSurface.Add(actions);
        leftToolbar.Add(Q<Label>("viewHint"));
        actions.Add(new Button(OpenSettingsDialog){name="settingsButton",text=L("Settings")});
        var timePanel=new VisualElement{name="hudTimePanel"};mast.Add(timePanel);
        var timeControls=new VisualElement{name="hudTimeControls"};timePanel.Add(timeControls);
        battleClock=Q<Label>("clock");
        timeControls.Add(battleClock);
        battleClockTooltip=new Label{name="battleClockTooltip",pickingMode=PickingMode.Ignore};
        battleClockTooltip.AddToClassList("hidden");
        Q<VisualElement>("root").Add(battleClockTooltip);
        battleClock.RegisterCallback<PointerEnterEvent>(evt=>{
            if(evt.pointerType!=UnityEngine.UIElements.PointerType.mouse || !HasBattleTimeRange())return;
            var state=Session.GameState.scenarioState;
            battleClockTooltip.text=L("BattleTimeRange",
                Session.ToScenarioTime(state.beginDateTime),Session.ToScenarioTime(state.endDateTime));
            battleClockTooltip.style.top=battleClockTooltip.parent.WorldToLocal(battleClock.worldBound.max).y;
            battleClockTooltip.BringToFront();
            battleClockTooltip.RemoveFromClassList("hidden");
        });
        battleClock.RegisterCallback<PointerLeaveEvent>(_=>battleClockTooltip.AddToClassList("hidden"));
        var speedControls=new VisualElement{name="hudSpeedControls"};timeControls.Add(speedControls);
        foreach(var n in new[]{"pause","speed1","speed5","speed20","speed60","speed120"})speedControls.Add(Q<Button>(n));
        timePanel.Add(Q<Button>("menu"));
        fleetDynamic=new Button(()=>OpenFleetDialog(true)){name="fleetDynamic"};
        fleetOob=new Button(()=>OpenFleetDialog(false)){name="fleetOob"};
        actions.Add(fleetDynamic);actions.Add(fleetOob);
        actions.Add(new Button(OpenRangeDialog){name="rangesButton",text=RangeTitle()});
        var bridgeTools=Q<VisualElement>("bridgeControls");
        toolbarSurface.Add(bridgeTools);
        foreach(var name in new[]{"bridgeLock","bridgeLabels"})
        {
            var toggle=Q<Toggle>(name);var group=new VisualElement();group.AddToClassList("fleet-switch");
            var label=new Label{name=name+"Label",tooltip=toggle.tooltip};
            int index=bridgeTools.IndexOf(toggle);bridgeTools.Insert(index,group);group.Add(label);group.Add(toggle);
            toggle.label=null;toggle.text="";toggle.tooltip=null;
            label.RegisterCallback<ClickEvent>(_=>toggle.value=!toggle.value);
        }
        var height=Q<FloatField>("bridgeHeight");height.label=null;
        var heightGroup=new VisualElement();heightGroup.AddToClassList("bridge-height");bridgeTools.Add(heightGroup);
        heightGroup.Add(new Label{name="bridgeHeightLabel"});heightGroup.Add(height);
        foreach(var n in new[]{"chart","threeD","bridge","report","viewTop","zoomIn","zoomOut","fit","resetView"})actions.Add(Q<Button>(n));
        var viewport=Q<VisualElement>("viewport");
        SetupTouchControls();
        actions.Add(new Button(OpenTracks){name="tracksButton",text=TracksTitle()});
        var log=hudLog=root.Q<VisualElement>(className:"combat-log");Q<VisualElement>("battle").Add(log);log.AddToClassList("hud-overlay");
        log.Query<Label>(className:"section-title").ForEach(l=>l.style.display=DisplayStyle.None);
        log.Add(new Button(OpenLogDetails){name="logDetails",text=Message("Details","詳細","显示详情","顯示詳情")});
        var right=hudRight=root.Q<VisualElement>(className:"inspector-column");viewport.Add(right);right.AddToClassList("hud-overlay");
        contactPanel=new VisualElement{name="contactPanel"};contactPanel.AddToClassList("hud-section");
        right.Insert(0,contactPanel);contactPanel.style.display=DisplayStyle.None;
        contactPanel.Add(contactName=Text("","section-title"));contactPanel.Add(contactType=Text(""));
        contactPanel.Add(contactCourse=Text(""));contactPanel.Add(contactDamage=Text(""));contactPanel.Add(contactArmament=Text(""));
        var inspector=Q<ScrollView>("inspector");
        inspector.horizontalScrollerVisibility=ScrollerVisibility.Hidden;
        inspector.contentContainer.style.width=Length.Percent(100);
        shipSection=new Foldout{name="shipSection",value=true};damageSection=new Foldout{name="damageSection",value=true};armamentSection=new Foldout{name="armamentSection",value=true};
        foreach(var section in new[]{shipSection,damageSection,armamentSection})section.AddToClassList("hud-section");
        var stats=Q<Label>("shipStats");var maneuver=Q<VisualElement>("maneuverOrders");
        var damage=Q<ProgressBar>("damageBar");var table=Q<VisualElement>("damageTable");var alerts=Q<Label>("damageAlerts");var weapons=Q<VisualElement>("weaponReadout");
        foreach(var child in inspector.contentContainer.Children().ToList())parked.Add(child);
        shipSection.contentContainer.Add(stats);shipSection.Add(maneuver);inspector.Add(shipSection);
        inspector.Add(damageSection);damageSection.Add(table);damageSection.Add(alerts);
        var damageHeader=new VisualElement{name="damageHeader"};
        damageSection.hierarchy.Insert(1,damageHeader);damageHeader.Add(damage);
        inspector.Add(armamentSection);armamentCompact=new Label{name="armamentCompact"};armamentCompact.AddToClassList("armament-compact");armamentSection.hierarchy.Insert(1,armamentCompact);armamentSection.Add(weapons);
        armamentCompact.style.display=DisplayStyle.None;
        armamentSection.RegisterValueChangedCallback(e=>armamentCompact.style.display=e.newValue?DisplayStyle.None:DisplayStyle.Flex);
        previewMode=new DropdownField(new List<string>{"2D","3D",Message("Hidden","非表示","隐藏","隱藏")},1){name="previewMode"};
        var preview=Q<Image>("vesselPlan");previewSquare=new VisualElement{name="previewSquare"};previewSquare.AddToClassList("preview-square");
        right.Add(previewSquare);previewSquare.Add(preview);right.Add(previewMode);
        previewMode.RegisterValueChangedCallback(_=>{previewShip=null;UpdateHudPreview();});
        previewSquare.RegisterCallback<GeometryChangedEvent>(_=>UpdateHudPreview());
        SetupLeaderPreview();
        LocalizeHud();
        var compassSpace=new VisualElement{name="mapCompass",pickingMode=PickingMode.Ignore};viewport.Add(compassSpace);
        var compass=new Label("N ↑"){name="mapNorth",pickingMode=PickingMode.Ignore};compassSpace.Add(compass);
        var scaleBar=new VisualElement{name="mapScale",pickingMode=PickingMode.Ignore};
        scaleBar.Add(new Label{name="mapScaleText",pickingMode=PickingMode.Ignore});viewport.Add(scaleBar);
        viewport.Add(new Label{name="cursorRange",pickingMode=PickingMode.Ignore});
        mapConditions=new Label{name="mapConditions",pickingMode=PickingMode.Ignore};
        viewport.Add(mapConditions);
    }
    bool HasBattleTimeRange()
    {
        var state=Session?.GameState?.scenarioState;
        return state!=null && state.hasEndDateTime && state.beginDateTime!=default && state.endDateTime>state.beginDateTime;
    }
    void RefreshBattleClock()
    {
        var state=Session.GameState.scenarioState;
        var text=$"{Session.ToScenarioTime(state.dateTime):yyyy-MM-dd HH:mm:ss} ({Session.TimeZoneOffset.TotalHours:+0.##;-0.##;0})";
        if(HasBattleTimeRange())
        {
            var elapsed=(state.dateTime-state.beginDateTime).TotalSeconds;
            var duration=(state.endDateTime-state.beginDateTime).TotalSeconds;
            text+=$"  {elapsed/duration:0.#%}";
        }
        else battleClockTooltip.AddToClassList("hidden");
        battleClock.text=text;
    }
    void LocalizeHud()
    {
        if(fleetDynamic==null)return;
        LocalizeLeaderPreview();
        LocalizeTouchControls();
        fleetDynamic.text=L("DynamicControl");fleetOob.text=U("Ui.Order of Battle");
        damageSection.text=L("DamageCondition");armamentSection.text=L("Armament");
        Q<Button>("settingsButton").text=L("Settings");
        Q<Button>("tracksButton").text=TracksTitle();
        Q<Button>("rangesButton").text=RangeTitle();
        Q<Button>("logDetails").text=Message("Details","詳細","显示详情","顯示詳情");
        Q<Label>("bridgeHeightLabel").text=Message("Height (m)","高さ (m)","观察高度（米）","觀察高度（米）");
        if(previewMode!=null){int mode=previewMode.index;previewMode.choices=new(){"2D","3D",Message("Hidden","非表示","隐藏","隱藏")};previewMode.SetValueWithoutNotify(previewMode.choices[Mathf.Clamp(mode,0,2)]);}
    }
    void RefreshHudLog()
    {
        var scroll=Q<ScrollView>("battleLog");scroll.Clear();
        foreach(var row in battleTableRows.Take(6))scroll.Add(Text($"{row[0]}  {row[1]}  {row[2]}","hud-log-line"));
        if(battleTableRows.Count==0)scroll.Add(Text(Message("No combat events","戦闘記録なし","暂无战斗记录","暫無戰鬥記錄"),"hud-log-line"));
        if(selection!=null)shipSection.text=selection.GetMemberName();
        if(SelectedShip!=null && !IsSelectedContact)
        {
            Q<ProgressBar>("damageBar").title=$"{DamagePercent:0.0}%";
            armamentCompact.text=DesignGuns(SelectedShip);
            var tubes=SelectedShip.shipClass.torpedoSector.mountLocationRecords.Sum(m=>m.barrels);
            armamentCompact.text+=$" · {Message("Tubes","発射管","鱼雷管","魚雷管")} ×{tubes}";
        }
        else armamentCompact.text="";
    }
    void OpenLogDetails()
    {
        if(Session==null)return;
        var rows=Session.GetBattleLogs(int.MaxValue)
            .Select(x=>$"{Session.ToScenarioTime(x.log.time):HH:mm:ss}  {x.ship.GetMemberName()}\n{ShipHistoryBuilder.LogSummary(Session,x.log)}").ToList();
        var list=new ListView{name="logDetailList",itemsSource=rows,virtualizationMethod=CollectionVirtualizationMethod.DynamicHeight,selectionType=SelectionType.None};
        list.makeItem=()=>Text("","log-detail-line");list.bindItem=(e,i)=>((Label)e).text=rows[i];list.AddToClassList("grow");
        PushDialog(L("CombatLog"),list,size:"large");
    }
    void UpdateHudPreview()
    {
        if(previewMode==null)return;
        RefreshTouchControls();
        UpdateMapReference();
        if(World.ViewMode=="Bridge")Q<Label>("viewHint").text=Message("Drag: look around · Wheel: zoom · Right click: ship menu · Space: pause","ドラッグ：見回す · ホイール：ズーム · 右クリック：艦メニュー · Space：一時停止","拖动：转动视角 · 滚轮：缩放 · 右键：舰只菜单 · 空格：暂停","拖動：轉動視角 · 滾輪：縮放 · 右鍵：艦隻選單 · 空格：暫停");
        else Q<Label>("viewHint").text=Message("Select: left click · Right click: ship menu / sea course · Pan: middle drag · Orbit: Shift+middle drag · Zoom: wheel · Pause: Space","左クリック：選択 · 右クリック：命令 · 中ドラッグ：移動 · Shift＋中ドラッグ：回転 · ホイール：ズーム · Space：一時停止","左键选择 · 右键舰只菜单／空海面下达航向 · 中键拖动 · Shift+中键旋转 · 滚轮缩放 · 空格暂停","左鍵選擇 · 右鍵艦隻選單／空海面下達航向 · 中鍵拖動 · Shift+中鍵旋轉 · 滾輪縮放 · 空格暫停");
        if(root.ClassListContains("touch-input"))Q<Label>("viewHint").text=World.ViewMode=="Bridge"
            ?Message("Drag: look around · Pinch: zoom · Hold: ship menu / sea course","ドラッグ：見回す · ピンチ：ズーム · 長押し：艦メニュー／針路","单指拖动环顾 · 双指捏合缩放 · 长按舰船菜单／海面设置航向","單指拖動環顧 · 雙指捏合縮放 · 長按艦船選單／海面設定航向")
            :Message("Tap: select · Drag: pan · Pinch: zoom · Two-finger drag: 3D orbit · Hold: ship menu / sea course","タップ：選択 · ドラッグ：移動 · ピンチ：ズーム · 2本指：3D回転 · 長押し：命令","轻点选择 · 单指拖动平移 · 双指捏合缩放／拖动环绕3D · 长按舰船菜单／海面设置航向","輕點選擇 · 單指拖動平移 · 雙指捏合縮放／拖動環繞3D · 長按艦船選單／海面設定航向");
        hudLog.BringToFront();hudRight.BringToFront();
        touchActions.BringToFront();touchToggle.BringToFront();
        if(selection!=null)shipSection.text=selection.GetMemberName();
        bool show=SelectedShip!=null&&!IsSelectedContact&&previewMode.index!=2;previewSquare.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
        UpdateLeaderPreview(show);
        previewMode.style.bottom=show?Mathf.Min(280,Mathf.Max(120,root.layout.height*.32f))-24:0;
        if(!show){World.HideShipPreview();return;}
        float size=Mathf.Min(280,Mathf.Max(120,root.layout.height*.32f));previewSquare.style.width=size;previewSquare.style.height=size;
        var image=Q<Image>("vesselPlan");
        if(previewMode.index==1)
        {
            image.style.rotate=new Rotate(0);image.style.width=Length.Percent(100);image.style.height=Length.Percent(100);image.style.left=0;image.style.top=0;
            image.image=World.UpdateShipPreview(SelectedShip);return;
        }
        World.HideShipPreview();
        if(previewShip!=SelectedShip.objectId||Time.unscaledTime>=nextPlanUpdate)
        {
            var key=SelectedShip.objectId+"|"+ShipDetailRenderer.BuildDirectionSignature(SelectedShip)+"|"+SelectedShip.mapState;
            if(planSignature!=key||vesselPlan==null){planSignature=key;if(vesselPlan!=null)Destroy(vesselPlan);vesselPlan=ShipDetailRenderer.RenderBitmap(SelectedShip);}
            previewShip=SelectedShip.objectId;nextPlanUpdate=Time.unscaledTime+.5f;
        }
        image.image=vesselPlan;if(vesselPlan==null)return;
        float scale=(size-24)/Mathf.Sqrt(vesselPlan.width*vesselPlan.width+vesselPlan.height*vesselPlan.height);
        float width=vesselPlan.width*scale,height=vesselPlan.height*scale;
        image.style.width=width;image.style.height=height;image.style.left=(size-width)/2;image.style.top=(size-height)/2;
        image.style.rotate=new Rotate((float)SelectedShip.headingDeg-90);
    }

    void UpdateMapReference()
    {
        var state=Session?.GameState?.scenarioState;
        var strings=NavalText.Instance;
        if(state!=null && displayedConditions!=(state.visibility,state.seaStateBeaufort,strings.Culture))
        {
            var visibility=strings.GetEnum(state.visibility);
            // The scenario descriptions append a code and percentage after the name.
            int details=visibility.IndexOf(" (Code",StringComparison.Ordinal);
            if(details>=0)visibility=visibility.Substring(0,details);
            mapConditions.text=strings.Get("Visibility: {0}",visibility)+"\n"+
                strings.Get("Sea State (Beaufort): {0}",state.seaStateBeaufort);
            displayedConditions=(state.visibility,state.seaStateBeaufort,strings.Culture);
        }
        var range=Q<Label>("cursorRange");range.text="";
        if(mapHover.HasValue && !modal && SelectedShip!=null && World.SeaPoint(PanelToScreen(mapHover.Value),out var point))
        {
            var origin=World.Unproject(World.DisplayPosition(SelectedShip));
            GeographicLib.Geodesic.WGS84.Inverse(origin.LatDeg,origin.LonDeg,point.LatDeg,point.LonDeg,out var metersToCursor,out _,out _);
            double yards=metersToCursor/.9144;
            range.text=yards<=35000?$"↔ {yards:N0} yd":$"↔ {metersToCursor/1852:0.0} nmi";
        }
        var north=Q<Label>("mapNorth");var scale=Q<VisualElement>("mapScale");
        var camera=World.ViewCamera;
        north.style.rotate=new Rotate(-camera.transform.eulerAngles.y);
        var center=new Vector2(Screen.width*.5f,Screen.height*.5f);
        bool visible=World.ViewMode!="Bridge" && World.SeaPoint(center,out var a) && World.SeaPoint(center+Vector2.right*100,out var b);
        scale.style.display=visible?DisplayStyle.Flex:DisplayStyle.None;
        if(!visible)return;
        World.SeaPoint(center,out a);World.SeaPoint(center+Vector2.right*100,out b);
        float meters=Vector3.Distance(World.Project(a.LatDeg,a.LonDeg),World.Project(b.LatDeg,b.LonDeg));
        if(meters<=0)return;
        bool nautical=meters>=1852;
        float metersPerUnit=nautical?1852:.9144f;
        float units=meters/metersPerUnit;
        float unit=Mathf.Pow(10,Mathf.Floor(Mathf.Log10(units))),n=units/unit;
        float value=(n>=5?5:n>=2?2:1)*unit;
        float panelRatio=RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(100,0)).x-RuntimePanelUtils.ScreenToPanel(root.panel,Vector2.zero).x;
        scale.style.width=panelRatio*value*metersPerUnit/meters;
        Q<Label>("mapScaleText").text=nautical?$"{value:0.#} nmi":$"{value:0.#} yd";
    }
}
}
