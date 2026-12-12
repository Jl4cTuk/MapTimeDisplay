using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Monocle;
using MonoMod.Cil;
using MonoMod.ModInterop;
using MonoMod.RuntimeDetour;
using MonoMod.Utils;

namespace Celeste.Mod.MapTimeDisplay;

public class MapTimeDisplayModule : EverestModule {
    public static MapTimeDisplayModule Instance { get; private set; } = null!;
    public override Type SettingsType => typeof(MapTimeDisplaySettings);

    public static MapTimeDisplaySettings Settings => (MapTimeDisplaySettings) Instance._Settings;
    private const int TimeCounterHeightBonus = 80;
    private const int StatRowSpacing = 80;

    private FieldInfo? speedBerryPBInChapterPanel;
    private PropertyInfo? collabUtilsInGameOverworldIsOpenProperty;
    private Hook? collabUtilsHook;
    private Hook? collabUtilsChapterPanelHeightHook;
    private ILHook? swapRoutineHook;
    // Weak keys: CollabUtils2 builds a new overworld (and chapter panel) every time a lobby map is opened.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<OuiChapterPanel, ChapterPanelState> panelStates = new();
    private bool hasDashCountModCompatibility;
    private Type? dashCounterType;
    private Type? jumpCounterType;

    public MapTimeDisplayModule() {
        Instance = this;
    }

    public override void Load() {
        DetectCompatibleMods();
        On.Celeste.OuiChapterPanel.ctor += OnOuiChapterPanelConstructor;
        IL.Celeste.OuiChapterPanel.Render += ILOuiChapterPanelRender;
        On.Celeste.OuiChapterPanel.UpdateStats += OnOuiChapterPanelUpdateStats;
        IL.Celeste.OuiChapterPanel.SetStatsPosition += ILOuiChapterPanelSetStatsPosition;
        On.Celeste.OuiChapterPanel.IncrementStatsDisplay += OnOuiChapterPanelIncrementStatsDisplay;
        On.Celeste.OuiChapterPanel.GetModeHeight += OnOuiChapterPanelGetModeHeight;
        HookSwapRoutine();

        HookCollabUtils();
    }

    public override void Initialize() {
        base.Initialize();
        typeof(CollabUtilsLobbyHelper).ModInterop();
    }

    public override void Unload() {
        On.Celeste.OuiChapterPanel.ctor -= OnOuiChapterPanelConstructor;
        IL.Celeste.OuiChapterPanel.Render -= ILOuiChapterPanelRender;
        On.Celeste.OuiChapterPanel.UpdateStats -= OnOuiChapterPanelUpdateStats;
        IL.Celeste.OuiChapterPanel.SetStatsPosition -= ILOuiChapterPanelSetStatsPosition;
        On.Celeste.OuiChapterPanel.IncrementStatsDisplay -= OnOuiChapterPanelIncrementStatsDisplay;
        On.Celeste.OuiChapterPanel.GetModeHeight -= OnOuiChapterPanelGetModeHeight;

        collabUtilsHook?.Dispose();
        collabUtilsHook = null;
        collabUtilsChapterPanelHeightHook?.Dispose();
        collabUtilsChapterPanelHeightHook = null;
        collabUtilsInGameOverworldIsOpenProperty = null;
        swapRoutineHook?.Dispose();
        swapRoutineHook = null;
        panelStates.Clear();
        hasDashCountModCompatibility = false;
        dashCounterType = null;
        jumpCounterType = null;
    }

    private void DetectCompatibleMods() {
        EverestModule? dashCountMod = Everest.Modules.FirstOrDefault(module => module.Metadata.Name == "DashCountMod");
        if (dashCountMod == null) {
            hasDashCountModCompatibility = false;
            dashCounterType = null;
            jumpCounterType = null;
            return;
        }

        hasDashCountModCompatibility = true;
        Assembly dashCountAssembly = dashCountMod.GetType().Assembly;
        dashCounterType = dashCountAssembly.GetType("Celeste.Mod.DashCountMod.UI.DashesCounterInChapterPanel");
        jumpCounterType = dashCountAssembly.GetType("Celeste.Mod.DashCountMod.UI.JumpsCounterInChapterPanel");
    }

    private void HookCollabUtils() {
        EverestModule? collabUtils = Everest.Modules.FirstOrDefault(module => module.Metadata.Name == "CollabUtils2");
        if (collabUtils == null) {
            return;
        }

        Type? speedBerryType = collabUtils.GetType().Assembly.GetType("Celeste.Mod.CollabUtils2.UI.SpeedBerryPBInChapterPanel");
        Type? inGameOverworldHelperType = collabUtils.GetType().Assembly.GetType("Celeste.Mod.CollabUtils2.UI.InGameOverworldHelper");
        collabUtilsInGameOverworldIsOpenProperty = inGameOverworldHelperType?.GetProperty("IsOpen", BindingFlags.Public | BindingFlags.Static);
        if (speedBerryType == null) {
            return;
        }

        speedBerryPBInChapterPanel = speedBerryType.GetField("speedBerryPBDisplay", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo? approach = speedBerryType.GetMethod("approach", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo hookTarget = typeof(MapTimeDisplayModule).GetMethod(nameof(ModSpeedBerryPBApproach), BindingFlags.NonPublic | BindingFlags.Instance)!;

        if (approach != null) {
            collabUtilsHook = new Hook(approach, hookTarget, this);
        }

        MethodInfo? chapterPanelHeightMethod = inGameOverworldHelperType?.GetMethod("OnChapterPanelGetModeHeight", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo collabHeightHookTarget = typeof(MapTimeDisplayModule).GetMethod(nameof(ModCollabUtilsChapterPanelGetModeHeight), BindingFlags.NonPublic | BindingFlags.Instance)!;

        if (chapterPanelHeightMethod != null) {
            collabUtilsChapterPanelHeightHook = new Hook(chapterPanelHeightMethod, collabHeightHookTarget, this);
        }
    }

    private void HookSwapRoutine() {
        MethodInfo? swapRoutine = typeof(OuiChapterPanel).GetMethod("SwapRoutine", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo? target = swapRoutine?.GetStateMachineTarget();
        if (target == null) {
            Logger.Log(LogLevel.Error, nameof(MapTimeDisplay), "Failed to find OuiChapterPanel.SwapRoutine state machine target");
            return;
        }

        swapRoutineHook = new ILHook(target, ILOuiChapterPanelSwapRoutine);
    }

    private Vector2 ModSpeedBerryPBApproach(Func<Vector2, Vector2, bool, Vector2> orig, Vector2 from, Vector2 to, bool snap) {
        return orig(from, to, snap);
    }

    private int ModCollabUtilsChapterPanelGetModeHeight(
        Func<On.Celeste.OuiChapterPanel.orig_GetModeHeight, OuiChapterPanel, int> orig,
        On.Celeste.OuiChapterPanel.orig_GetModeHeight innerOrig,
        OuiChapterPanel self) {

        int collabResult = orig(innerOrig, self);
        int chainedResult = innerOrig(self);
        return Math.Max(collabResult, chainedResult);
    }

    private void OnOuiChapterPanelConstructor(On.Celeste.OuiChapterPanel.orig_ctor orig, OuiChapterPanel self) {
        orig(self);

        TimePlayedCounter counter = GetOrCreateManagedCounter(self);
        counter.CanWiggle = false;
        counter.Visible = false;
        ChapterPanelState state = new(self, counter);
        panelStates.AddOrUpdate(self, state);
        RegisterVanillaAndTimeRows(self, state);
    }

    private void ILOuiChapterPanelRender(ILContext il) {
        ILCursor cursor = new(il);

        MethodInfo getSubtextureMethod = typeof(MTexture).GetMethod("GetSubtexture", new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(MTexture) })!;
        if (cursor.TryGotoNext(MoveType.Before, instr => instr.MatchCallvirt(getSubtextureMethod))) {
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<OuiChapterPanel>>(AdjustLobbyCardHeightBeforeRender);
        } else {
            Logger.Log(LogLevel.Error, nameof(MapTimeDisplay), "Failed to patch OuiChapterPanel.Render card height");
        }

        cursor.Index = 0;

        if (cursor.TryGotoNext(MoveType.After, instr => instr.MatchStfld(typeof(HeartGemDisplay), "Position"))) {
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Dup);
            cursor.Emit(OpCodes.Ldfld, typeof(OuiChapterPanel).GetField("contentOffset", BindingFlags.NonPublic | BindingFlags.Instance)!);
            cursor.EmitDelegate<Action<OuiChapterPanel, Vector2>>(UpdateCounterRenderedPosition);
        } else {
            Logger.Log(LogLevel.Error, nameof(MapTimeDisplay), "Failed to patch OuiChapterPanel.Render");
        }
    }

    private void AdjustLobbyCardHeightBeforeRender(OuiChapterPanel panel) {
        ChapterPanelState state = GetState(panel);
        FieldInfo heightField = typeof(OuiChapterPanel).GetField("height", BindingFlags.NonPublic | BindingFlags.Instance)!;
        float currentHeight = (float) heightField.GetValue(panel)!;
        bool wantsBonus = IsCollabUtilsInGameOverworldOpen() && panel.selectingMode && Settings.Enabled;

        // SwapRoutine writes height itself on every frame of the transition (lerp towards a toHeight that already
        // includes our bonus), and flips selectingMode halfway. Adding or removing the bonus here on that frame made
        // the card jump by the bonus for exactly one frame. While it resizes, the coroutine owns height: only keep
        // the bookkeeping in step, so the frame after the transition sees a consistent value.
        if (panel.resizing) {
            state.AppliedLobbyHeightBonus = wantsBonus ? GetRequiredHeightBonus(panel) : 0f;
            return;
        }

        if (!wantsBonus) {
            if (state.AppliedLobbyHeightBonus != 0f) {
                heightField.SetValue(panel, currentHeight - state.AppliedLobbyHeightBonus);
                state.AppliedLobbyHeightBonus = 0f;
            }
            return;
        }

        float rawHeight = currentHeight - state.AppliedLobbyHeightBonus;
        float desiredBonus = GetRequiredHeightBonus(panel);
        float desiredHeight = rawHeight + desiredBonus;

        state.AppliedLobbyHeightBonus = desiredBonus;
        if (Math.Abs(currentHeight - desiredHeight) > 0.1f) {
            heightField.SetValue(panel, desiredHeight);
        }
    }

    private void UpdateCounterRenderedPosition(OuiChapterPanel panel, Vector2 contentOffset) {
        ChapterPanelState state = GetState(panel);
        ApplyUnifiedLayout(panel, state, contentOffset + new Vector2(0f, 170f));
    }

    private void OnOuiChapterPanelUpdateStats(On.Celeste.OuiChapterPanel.orig_UpdateStats orig, OuiChapterPanel self,
        bool wiggle, bool? overrideStrawberryWiggle, bool? overrideDeathWiggle, bool? overrideHeartWiggle) {
        ChapterPanelState state = GetState(self);

        orig(self, wiggle, overrideStrawberryWiggle, overrideDeathWiggle, overrideHeartWiggle);

        if (!Settings.Enabled) {
            state.Counter.Visible = false;
            return;
        }

        AreaModeStats displayedMode = self.DisplayedStats.Modes[(int) self.Area.Mode];

        state.Counter.Visible = ShouldShowTime(self, displayedMode.TimePlayed);
        state.Counter.TimePlayed = displayedMode.TimePlayed;

        RefreshTrackedExternalRows(self, state);

        if (wiggle && state.Counter.Visible && (overrideDeathWiggle ?? true)) {
            state.Counter.Wiggle();
        }
    }

    private IEnumerator OnOuiChapterPanelIncrementStatsDisplay(On.Celeste.OuiChapterPanel.orig_IncrementStatsDisplay orig, OuiChapterPanel self,
        AreaModeStats modeStats, AreaModeStats newModeStats, bool doHeartGem, bool doStrawberries, bool doDeaths, bool doRemixUnlock) {
        ChapterPanelState state = GetState(self);

        IEnumerator origEnumerator = orig(self, modeStats, newModeStats, doHeartGem, doStrawberries, doDeaths, doRemixUnlock);
        while (origEnumerator.MoveNext()) {
            yield return origEnumerator.Current;
        }

        if (!Settings.Enabled) {
            yield break;
        }

        state.Counter.Visible = ShouldShowTime(self, newModeStats.TimePlayed);
        state.Counter.TimePlayed = newModeStats.TimePlayed;
        RefreshTrackedExternalRows(self, state);
        if (state.Counter.Visible) {
            state.Counter.Wiggle();
        }
    }

    private static bool ShouldShowTime(OuiChapterPanel panel, long timePlayed) {
        if (timePlayed <= 0 || AreaData.Get(panel.Area).Interlude_Safe) {
            return false;
        }

        // Collab lobby maps (e.g. "Expert Lobby" picked from the collab's chapter select) only
        // accumulate time spent walking around the hub, so it is noise next to real maps.
        return !(CollabUtilsLobbyHelper.IsCollabLobby?.Invoke(panel.Area.SID) ?? false);
    }

    private void ILOuiChapterPanelSetStatsPosition(ILContext il) {
        ILCursor cursor = new(il);

        while (cursor.TryGotoNext(MoveType.After, instr => instr.MatchConvR4())) {
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<float, OuiChapterPanel, float>>(ShiftCountersPosition);
        }

        cursor.Index = 0;

        bool hasHeart = true;
        while (cursor.TryGotoNext(MoveType.After, instr => instr.MatchStfld(typeof(OuiChapterPanel), "deathsOffset"))) {
            cursor.Emit(OpCodes.Ldarg_1);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(OuiChapterPanel).GetField("strawberries", BindingFlags.NonPublic | BindingFlags.Instance)!);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, typeof(OuiChapterPanel).GetField("deaths", BindingFlags.NonPublic | BindingFlags.Instance)!);
            cursor.Emit(hasHeart ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Action<bool, StrawberriesCounter, DeathsCounter, bool, OuiChapterPanel>>(UpdateCounterOffset);

            hasHeart = false;
        }

        cursor.Index = 0;

        if (cursor.TryGotoNext(MoveType.After,
                instr => instr.MatchLdfld<OuiChapterPanel>("deaths"),
                instr => instr.MatchLdfld<Component>("Visible"))) {
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.EmitDelegate<Func<bool, OuiChapterPanel, bool>>(ExtendVisibleStatsColumnCount);
        } else {
            Logger.Log(LogLevel.Error, nameof(MapTimeDisplay), "Failed to patch OuiChapterPanel.SetStatsPosition");
        }
    }

    private bool ExtendVisibleStatsColumnCount(bool original, OuiChapterPanel panel) {
        return original || GetState(panel).Counter.Visible;
    }

    private float ShiftCountersPosition(float position, OuiChapterPanel panel) {
        return position;
    }

    private void UpdateCounterOffset(bool doApproach, StrawberriesCounter strawberries, DeathsCounter deaths, bool hasHeart, OuiChapterPanel panel) {
        GetState(panel).CounterOffset = Vector2.Zero;
    }

    private static Vector2 Approach(Vector2 from, Vector2 to, bool snap) {
        if (snap) {
            return to;
        }

        return from + (to - from) * (1f - (float) Math.Pow(0.0010000000474974513, Engine.DeltaTime));
    }

    private int GetExtraOffset(OuiChapterPanel panel) {
        int visibleExtraRows = GetVisibleExtraStatRows(panel);
        if (visibleExtraRows <= 0) {
            return 0;
        }

        return visibleExtraRows * StatRowSpacing;
    }

    private int GetVisibleExtraStatRows(OuiChapterPanel panel) {
        ChapterPanelState state = GetState(panel);
        RefreshTrackedExternalRows(panel, state);
        return state.GetVisibleTrackedExternalRowCount();
    }

    private void RegisterVanillaAndTimeRows(OuiChapterPanel panel, ChapterPanelState state) {
        StrawberriesCounter strawberries = (StrawberriesCounter) typeof(OuiChapterPanel)
            .GetField("strawberries", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(panel)!;
        DeathsCounter deaths = (DeathsCounter) typeof(OuiChapterPanel)
            .GetField("deaths", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(panel)!;
        HeartGemDisplay heart = (HeartGemDisplay) typeof(OuiChapterPanel)
            .GetField("heart", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(panel)!;

        state.RegisterOrReplace(new TrackedStatRow("vanilla:strawberries", StatRowKind.Strawberries, strawberries, isVanilla: true, isExternal: false));
        state.RegisterOrReplace(new TrackedStatRow("vanilla:deaths", StatRowKind.Deaths, deaths, isVanilla: true, isExternal: false));
        state.RegisterOrReplace(new TrackedStatRow("vanilla:heart", StatRowKind.Heart, heart, isVanilla: true, isExternal: false));
        state.RegisterOrReplace(new TrackedStatRow("mod:time", StatRowKind.TimePlayed, state.Counter, isVanilla: false, isExternal: false));
    }

    private void RefreshTrackedExternalRows(OuiChapterPanel panel, ChapterPanelState state) {
        if (!hasDashCountModCompatibility) {
            state.ReplaceExternalRows(Array.Empty<Component>());
            return;
        }

        DeathsCounter vanillaDeaths = (DeathsCounter) typeof(OuiChapterPanel)
            .GetField("deaths", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(panel)!;

        System.Collections.Generic.List<Component> rows = new();
        foreach (Component component in panel) {
            if (ReferenceEquals(component, state.Counter) || ReferenceEquals(component, vanillaDeaths)) {
                continue;
            }

            if (IsCompatibleExternalStatRow(component)) {
                rows.Add(component);
            }
        }
        state.ReplaceExternalRows(rows);
    }

    private bool IsCompatibleExternalStatRow(Component component) {
        if (dashCounterType != null && dashCounterType.IsInstanceOfType(component)) {
            return true;
        }

        if (jumpCounterType != null && jumpCounterType.IsInstanceOfType(component)) {
            return true;
        }

        return hasDashCountModCompatibility && component is DeathsCounter;
    }

    private int OnOuiChapterPanelGetModeHeight(On.Celeste.OuiChapterPanel.orig_GetModeHeight orig, OuiChapterPanel self) {
        return orig(self) + GetRequiredHeightBonus(self);
    }

    private void ILOuiChapterPanelSwapRoutine(ILContext il) {
        ILCursor cursor = new(il);

        if (cursor.TryGotoNext(MoveType.AfterLabel,
                instr => instr.MatchStfld(out FieldReference field)
                    && field.DeclaringType.Name.Contains("SwapRoutine")
                    && field.Name.Contains("toHeight"))) {
            cursor.EmitLdloc1();
            cursor.EmitDelegate<Func<int, OuiChapterPanel, int>>(AdjustSwapRoutineToHeight);
        } else {
            Logger.Log(LogLevel.Error, nameof(MapTimeDisplay), "Failed to patch OuiChapterPanel.SwapRoutine");
        }
    }

    private int AdjustSwapRoutineToHeight(int originalToHeight, OuiChapterPanel panel) {
        UpdateStatsMethod.Invoke(panel, new object?[] { false, null, null, null });
        return Math.Max(originalToHeight, GetCurrentModeHeight(panel));
    }

    private int GetRequiredHeightBonus(OuiChapterPanel panel) {
        ChapterPanelState state = GetState(panel);
        if (!Settings.Enabled || !state.Counter.Visible) {
            return 0;
        }

        int additionalRowCount = GetVisibleAdditionalRowCount(panel);
        int totalRightColumnCount = GetVisibleRightColumnCount(panel);
        int layoutLift = GetLayoutLift(totalRightColumnCount);
        return additionalRowCount > 0 ? 40 + additionalRowCount * 40 - layoutLift * 2 : 0;
    }

    private static readonly MethodInfo GetModeHeightMethod =
        typeof(OuiChapterPanel).GetMethod("GetModeHeight", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo UpdateStatsMethod =
        typeof(OuiChapterPanel).GetMethod("UpdateStats", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private int GetCurrentModeHeight(OuiChapterPanel panel) {
        return (int) GetModeHeightMethod.Invoke(panel, Array.Empty<object>())!;
    }

    private bool IsCollabUtilsInGameOverworldOpen() {
        return collabUtilsInGameOverworldIsOpenProperty?.GetValue(null) as bool? ?? false;
    }

    private int GetVisibleAdditionalRowCount(OuiChapterPanel panel) {
        ChapterPanelState state = GetState(panel);
        RefreshTrackedExternalRows(panel, state);
        int count = state.GetVisibleTrackedExternalRowCount();
        if (state.Counter.Visible) {
            count++;
        }

        return count;
    }

    private int GetVisibleRightColumnCount(OuiChapterPanel panel) {
        ChapterPanelState state = GetState(panel);
        RefreshTrackedExternalRows(panel, state);

        int count = 0;
        TrackedStatRow? strawberries = GetTrackedRow(state, StatRowKind.Strawberries);
        TrackedStatRow? deaths = GetTrackedRow(state, StatRowKind.Deaths);
        if (strawberries?.Visible ?? false) {
            count++;
        }
        if (deaths?.Visible ?? false) {
            count++;
        }

        count += state.GetVisibleTrackedExternalRowCount();
        if (state.Counter.Visible) {
            count++;
        }

        return count;
    }

    private static int GetLayoutLift(int totalRightColumnCount) {
        if (totalRightColumnCount <= 2) {
            return 0;
        }

        return Math.Min((totalRightColumnCount - 2) * 20, 40);
    }

    private void ApplyUnifiedLayout(OuiChapterPanel panel, ChapterPanelState state, Vector2 basePosition) {
        if (!Settings.Enabled) {
            return;
        }

        RefreshTrackedExternalRows(panel, state);

        TrackedStatRow? heartRow = GetTrackedRow(state, StatRowKind.Heart);
        TrackedStatRow? strawberriesRow = GetTrackedRow(state, StatRowKind.Strawberries);
        TrackedStatRow? deathsRow = GetTrackedRow(state, StatRowKind.Deaths);
        var externalRows = state.GetVisibleRows().Where(row => row.Kind == StatRowKind.External).ToArray();

        bool heartVisible = heartRow?.Visible ?? false;
        bool strawberriesVisible = strawberriesRow?.Visible ?? false;
        bool deathsVisible = deathsRow?.Visible ?? false;
        int vanillaRightRowCount = (strawberriesVisible ? 1 : 0) + (deathsVisible ? 1 : 0);
        bool hasRightColumn = vanillaRightRowCount > 0 || externalRows.Length > 0 || state.Counter.Visible;
        int totalRightColumnCount = vanillaRightRowCount + externalRows.Length + (state.Counter.Visible ? 1 : 0);
        int layoutLift = GetLayoutLift(totalRightColumnCount);
        bool shiftHeartToLeft = heartVisible && hasRightColumn;

        float rightColumnX = shiftHeartToLeft ? 120f : 0f;
        float heartX = shiftHeartToLeft ? -120f : 0f;
        float strawberryY = vanillaRightRowCount == 2 ? -40f : 0f;
        float deathsY = vanillaRightRowCount == 2 ? 40f : 0f;

        if (strawberriesRow != null && strawberriesVisible) {
            SetTrackedRowPosition(strawberriesRow, basePosition + new Vector2(rightColumnX, strawberryY - layoutLift));
        }

        if (deathsRow != null && deathsVisible) {
            SetTrackedRowPosition(deathsRow, basePosition + new Vector2(rightColumnX, deathsY - layoutLift));
        }

        float firstExtraY = vanillaRightRowCount switch {
            0 => 0f,
            1 => 80f,
            _ => 120f
        };
        if (speedBerryPBInChapterPanel?.GetValue(null) is Component component && component.Visible) {
            firstExtraY += StatRowSpacing;
        }
        firstExtraY -= layoutLift;

        int extraIndex = 0;
        foreach (TrackedStatRow row in externalRows) {
            SetTrackedRowPosition(row, basePosition + new Vector2(rightColumnX, firstExtraY + StatRowSpacing * extraIndex));
            extraIndex++;
        }

        if (state.Counter.Visible) {
            SetTrackedRowPosition(GetTrackedRow(state, StatRowKind.TimePlayed)!, basePosition + new Vector2(rightColumnX, firstExtraY + StatRowSpacing * extraIndex));
        }

        if (heartRow != null && heartVisible) {
            float topY;
            float bottomY;

            if (totalRightColumnCount <= 0) {
                topY = 0f;
                bottomY = 0f;
            } else {
                topY = vanillaRightRowCount switch {
                    0 => firstExtraY,
                    1 => 0f - layoutLift,
                    _ => strawberryY - layoutLift
                };

                if (state.Counter.Visible) {
                    bottomY = firstExtraY + StatRowSpacing * extraIndex;
                } else if (externalRows.Length > 0) {
                    bottomY = firstExtraY + StatRowSpacing * (externalRows.Length - 1);
                } else {
                    bottomY = vanillaRightRowCount switch {
                        0 => 0f,
                        1 => 0f - layoutLift,
                        _ => deathsY - layoutLift
                    };
                }
            }

            float heartY = (topY + bottomY) / 2f;
            SetTrackedRowPosition(heartRow, basePosition + new Vector2(heartX, heartY));
        }
    }

    private static TrackedStatRow? GetTrackedRow(ChapterPanelState state, StatRowKind kind) {
        return state.GetVisibleRows().FirstOrDefault(row => row.Kind == kind)
            ?? state.GetAllRows().FirstOrDefault(row => row.Kind == kind);
    }

    private static void SetTrackedRowPosition(TrackedStatRow row, Vector2 position) {
        switch (row.Component) {
            case StrawberriesCounter strawberries:
                strawberries.Position = position;
                break;
            case DeathsCounter deaths:
                deaths.Position = position;
                break;
            case HeartGemDisplay heart:
                heart.TargetPosition = position;
                heart.Position = position;
                break;
            case TimePlayedCounter time:
                time.Position = position;
                break;
        }
    }

    private ChapterPanelState GetState(OuiChapterPanel panel) {
        if (panelStates.TryGetValue(panel, out ChapterPanelState? state)) {
            EnsureSingleManagedCounter(panel, state.Counter);
            return state;
        }

        TimePlayedCounter counter = GetOrCreateManagedCounter(panel);
        counter.CanWiggle = false;
        counter.Visible = false;
        state = new ChapterPanelState(panel, counter);
        panelStates.AddOrUpdate(panel, state);
        RegisterVanillaAndTimeRows(panel, state);
        return state;
    }

    private TimePlayedCounter GetOrCreateManagedCounter(OuiChapterPanel panel) {
        TimePlayedCounter? managedCounter = null;

        foreach (Component component in panel) {
            if (component is not TimePlayedCounter counter) {
                continue;
            }

            if (managedCounter == null) {
                managedCounter = counter;
                continue;
            }

            counter.Visible = false;
            counter.Active = false;
        }

        if (managedCounter != null) {
            managedCounter.Active = true;
            return managedCounter;
        }

        managedCounter = new TimePlayedCounter();
        panel.Add(managedCounter);
        return managedCounter;
    }

    private void EnsureSingleManagedCounter(OuiChapterPanel panel, TimePlayedCounter managedCounter) {
        foreach (Component component in panel) {
            if (component is TimePlayedCounter counter && !ReferenceEquals(counter, managedCounter)) {
                counter.Visible = false;
                counter.Active = false;
            }
        }
    }
}
