using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.UI;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Floating, draggable, resizable, collapsible Dear ImGui Datacenter Management Console shell.
    /// Orchestrates shared console state (<see cref="MsrConsoleContext"/>), pluggable tab modules
    /// (<see cref="IMsrConsoleTab"/>), laptop roaming/PIN auth, and detachable popup windows.
    /// </summary>
    internal sealed class MsrDatacenterConsole : IModal
    {
        private const string InputStateKey = "MsrDatacenterConsole";
        private const float SnapshotRefreshInterval = 0.50f;
        private const float FullscreenPadFrac = 0.06f;

        private static readonly MsrDatacenterConsole Instance = new MsrDatacenterConsole();

        public static bool IsOpen => Instance._isOpen;
        internal static bool IsPerfPopupOpen => Instance._isOpen && Instance._perfPopup.IsOpen;
        public static bool IsCapturingInput => Instance._isOpen && !Instance._isResumed;
        public static bool ShouldBlockGameHotkeys => Instance._isOpen && (!Instance._isResumed || Instance._wantTextInput);
        public static bool ClosedRecently => (MsrUiRuntime.FrameCount - Instance._lastClosedFrame) <= 2;

        internal static MsrConsoleContext PreviewContext => Instance._ctx;

        internal static void ResetPreviewTabs()
        {
            MsrDatacenterConsole inst = Instance;
            inst._isFullscreen = false;
            inst._previewLastFingerprint = 0;
            inst._previewLastSimRev = -1;
            inst._ctx.SelectedHardwareScopeId = 0L;
            inst._ctx.SelectedRackId = 0L;
            inst._ctx.SelectedUnitId = 0L;
            inst._ctx.SelectedContractId = 0;
            inst._ctx.SelectedGroupName = string.Empty;
            inst._ctx.HasExplicitGroupSelection = false;
            inst._ctx.MsrVeSelection = default;
            inst._ctx.HardwareAssignPopup.Close();
            inst._ctx.ClusterCreatePopup.Close();
            inst._ctx.ZpoolCreatePopup.Close();
            inst._ctx.ZpoolTopologyPopup.Close();
            inst._ctx.ZpoolReplicationPopup.Close();
            inst._ctx.GuidePopup.Close();
            inst._ctx.AutoNamePopup.Close();
            for (int i = 0; i < inst._tabs.Length; i++)
                inst._tabs[i].OnComputerChanged(inst._ctx);
        }

        internal static void TogglePreviewPerfPopup() => Instance._perfPopup.Toggle();

        internal static void SetPreviewNodesGroupByRack(bool groupByRack)
        {
            for (int i = 0; i < Instance._tabs.Length; i++)
            {
                if (Instance._tabs[i] is MsrVeTab ve)
                {
                    ve.SetPreviewNodesGroupByRack(groupByRack);
                    break;
                }
            }
        }

        internal static void SetPreviewSelectedStorageServer(long storageRefId, string groupName)
        {
            for (int i = 0; i < Instance._tabs.Length; i++)
            {
                if (Instance._tabs[i] is MsrVeTab ve)
                {
                    ve.SetPreviewSelectedStorageServer(storageRefId, groupName);
                    break;
                }
            }
        }

        internal static void SetPreviewStorageLayout(int groupMode, List<long> checkedRefIds, string openPopup = null)
        {
            for (int i = 0; i < Instance._tabs.Length; i++)
            {
                if (Instance._tabs[i] is MsrVeTab ve)
                {
                    ve.SetPreviewStorageLayout(groupMode, checkedRefIds, openPopup);
                    break;
                }
            }
        }

        internal static void SetPreviewRackOrderMode(bool enabled)
        {
            for (int i = 0; i < Instance._tabs.Length; i++)
            {
                if (Instance._tabs[i] is MsrRacksTab rt)
                {
                    rt.SetPreviewReorderMode(enabled);
                    break;
                }
            }
        }

        internal static void DrawPreviewFrame(
            MsrNetworkSnapshot snap,
            List<MsrLinkedSiteSnapshot> linkedSites,
            float topOffsetPx = 38f,
            float padPx = 8f,
            bool useInGameWindowedRect = false,
            bool simulateLaptop = false,
            bool simulateViewOnly = false)
        {
            if (snap == null) return;
            MsrDatacenterConsole inst = Instance;
            inst._isOpen = true;
            inst._isResumed = false;
            inst._ctx.Motherboard = null;
            inst._ctx.Snapshot = snap;
            inst._ctx.ViewOnly = simulateViewOnly;
            inst._ctx.ViewOnlyReason = simulateViewOnly
                ? "Preview View-Only simulation (read-only terminal / unauthenticated)"
                : string.Empty;
            if (simulateViewOnly)
            {
                for (int i = 0; i < inst._tabs.Length; i++)
                    inst._tabs[i].OnViewOnlyEnforced(inst._ctx);
            }
            inst._ctx.LinkedSites.Clear();
            if (linkedSites != null)
                inst._ctx.LinkedSites.AddRange(linkedSites);

            if (inst._ctx.SelectedHardwareScopeId == 0L)
                inst._ctx.SelectedHardwareScopeId = snap.ScopeId;
            if (inst._ctx.MsrVeSelection.SiteScopeId == 0L)
                inst._ctx.MsrVeSelection.SiteScopeId = snap.ScopeId;
            inst._ctx.EnsureValidSelections();

            int simRev = MsrHypervisorEngine.StateRevision ^ (MsrResearchEngine.ResearchRevision << 16);
            if (inst._previewLastFingerprint != snap.StateFingerprint || inst._previewLastSimRev != simRev)
            {
                inst._previewLastFingerprint = snap.StateFingerprint;
                inst._previewLastSimRev = simRev;
                for (int i = 0; i < inst._tabs.Length; i++)
                    inst._tabs[i].OnSnapshotRefreshed(inst._ctx);
            }

            using (MsrImGuiStyle.PushConsoleStyle())
            {
                float sw = MsrUiRuntime.ScreenWidth;
                float sh = MsrUiRuntime.ScreenHeight;
                float x, y, w, h;
                if (useInGameWindowedRect)
                {
                    float regionH = Mathf.Max(420f, sh - topOffsetPx);
                    float maxW = sw * 0.96f;
                    float maxH = regionH * 0.96f;
                    float minW = Mathf.Min(980f, maxW);
                    float minH = Mathf.Min(600f, maxH);
                    if (inst._isFullscreen)
                    {
                        float fsPadX = Mathf.Round(sw * FullscreenPadFrac);
                        float fsPadY = Mathf.Round(regionH * FullscreenPadFrac);
                        w = Mathf.Max(minW, sw - fsPadX * 2f);
                        h = Mathf.Max(minH, regionH - fsPadY * 2f);
                        x = fsPadX;
                        y = topOffsetPx + fsPadY;
                    }
                    else
                    {
                        w = Mathf.Clamp(sw * 0.88f, Mathf.Min(1380f, maxW), Mathf.Min(1680f, maxW));
                        h = Mathf.Clamp(regionH * 0.86f, Mathf.Min(820f, maxH), Mathf.Min(1040f, maxH));
                        x = Mathf.Round((sw - w) * 0.5f);
                        y = Mathf.Round(topOffsetPx + (regionH - h) * 0.5f);
                    }
                }
                else
                {
                    x = padPx;
                    y = topOffsetPx + padPx;
                    w = Mathf.Max(640f, sw - padPx * 2f);
                    h = Mathf.Max(420f, sh - y - padPx);
                }

                ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Always);
                ImGuiWindowFlags winFlags = ImGuiWindowFlags.NoSavedSettings |
                                            ImGuiWindowFlags.NoMove |
                                            ImGuiWindowFlags.NoResize |
                                            ImGuiWindowFlags.NoCollapse;
                if (inst.HasAnyOpenPopup())
                    winFlags |= ImGuiWindowFlags.NoBringToFrontOnFocus;

                string prefix = simulateLaptop ? "Laptop Datacenter Console" : "Datacenter Console";
                string termSuffix = !simulateLaptop && !string.IsNullOrEmpty(snap.TerminalLabel)
                    ? $"  ·  {snap.TerminalLabel}"
                    : string.Empty;
                string title = $"{prefix}  —  {snap.NetworkName}{termSuffix}###MsrDatacenterConsoleV2";
                bool keepOpen = true;
                bool expanded = ImGui.Begin(title, ref keepOpen, winFlags);
                try
                {
                    if (expanded)
                    {
                        MsrImGuiWidgets.BeginConsoleFrameHints();
                        inst.DrawTopToolbar(isLaptop: simulateLaptop, showTabs: true);

                        if (inst._ctx.ViewOnly)
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"VIEW ONLY  —  {inst._ctx.ViewOnlyReason}");

                        if (simulateLaptop)
                        {
                            ImGui.Separator();
                            MsrImGuiWidgets.Badge("WIRELESS", MsrImGuiStyle.AccentCyan);
                            ImGui.SameLine(0f, 8f);
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.TextPrimary,
                                $"{snap.NetworkName}  ·  Signal 94%  ·  18 m  ·  PIN Authorized (Preview)");
                        }

                        if (inst._ctx.ViewOnly || simulateLaptop)
                            ImGui.Separator();

                        float footerReserve = MsrImGuiWidgets.LineHeight + 20f;
                        float availH = Mathf.Max(160f, ImGui.GetContentRegionAvail().y - footerReserve);
                        try
                        {
                            if (ImGui.BeginChild("##MainBody", new Vector2(0f, availH), false))
                            {
                                try
                                {
                                    inst.GetActiveTab()?.Draw(inst._ctx);
                                }
                                catch (Exception ex)
                                {
                                    MsrUiRuntime.LogException(ex);
                                }
                            }
                        }
                        finally
                        {
                            ImGui.EndChild();
                        }

                        ImGui.Separator();
                        inst.DrawBottomStatusBar(isLaptop: simulateLaptop, locked: false, unlinked: false, outOfRange: false);
                    }
                }
                finally
                {
                    ImGui.End();
                }

                inst.DrawOpenPopups();
            }
        }

        public bool UnlockCursor => _isOpen && !_isResumed;

        private struct PopupFocusState
        {
            public bool WasOpen;
            public int LastFocusVersion;
        }

        private readonly MsrConsoleContext _ctx;
        private readonly IMsrConsoleTab[] _tabs;
        private readonly Dictionary<MsrConsoleTabId, IMsrConsoleTab> _tabById = new Dictionary<MsrConsoleTabId, IMsrConsoleTab>();
        private readonly List<IMsrPopupWindow> _popupWindows = new List<IMsrPopupWindow>();
        private readonly Dictionary<IMsrPopupWindow, PopupFocusState> _popupFocusStates = new Dictionary<IMsrPopupWindow, PopupFocusState>(8);
        private readonly MsrLaptopConnectionView _laptopView = new MsrLaptopConnectionView();
        private readonly MsrPerfPopupWindow _perfPopup = new MsrPerfPopupWindow();

        private bool _isOpen;
        private bool _isResumed;
        private bool _isFullscreen;
        private bool _hasSavedNormalRect;
        private bool _pendingRestoreNormalRect;
        private Vector2 _savedNormalPos;
        private Vector2 _savedNormalSize;
        private bool _wantTextInput;
        private int _lastClosedFrame = -10;
        private int _previewLastFingerprint;
        private int _previewLastSimRev = -1;
        private MsrRackControlMotherboard _activeMotherboard;
        private float _nextSnapshotTime;

        private MsrDatacenterConsole()
        {
            _ctx = new MsrConsoleContext(HandleRefreshRequest);
            _tabs = new IMsrConsoleTab[]
            {
                new MsrOverviewTab(),
                new MsrRacksTab(),
                new MsrVeTab(),
                new MsrMonitoringTab(),
                new MsrContractsTab(),
                new MsrTradingTab(),
                new MsrResearchTab()
            };

            for (int i = 0; i < _tabs.Length; i++)
                _tabById[_tabs[i].Id] = _tabs[i];

            _popupWindows.Add(_perfPopup);
            _popupWindows.Add(_ctx.TelemetryPopup);
            _popupWindows.Add(_ctx.SatelliteRadarPopup);
            _popupWindows.Add(_ctx.HardwareAssignPopup);
            _popupWindows.Add(_ctx.ContractDeployPopup);
            _popupWindows.Add(_ctx.HostMigratePopup);
            _popupWindows.Add(_ctx.NetworkMergePopup);
            _popupWindows.Add(_ctx.FreightOrderPopup);
            _popupWindows.Add(_ctx.ClusterCreatePopup);
            _popupWindows.Add(_ctx.ZpoolCreatePopup);
            _popupWindows.Add(_ctx.ZpoolTopologyPopup);
            _popupWindows.Add(_ctx.ZpoolReplicationPopup);
            _popupWindows.Add(_ctx.GuidePopup);
            _popupWindows.Add(_ctx.AutoNamePopup);
            _popupWindows.Add(_ctx.ComponentGallery);
        }

        public static void Open(
            MsrRackControlMotherboard motherboard,
            MsrConsoleTabId? initialTab = null,
            bool openTelemetryPopup = false)
        {
            if (motherboard == null || motherboard.ParentComputer == null) return;
            Instance.OpenInternal(motherboard, focusRackId: 0L, focusUnitId: 0L, initialTab, openTelemetryPopup);
        }

        public static void OpenFromLaptop(
            MsrRackControlMotherboard motherboard,
            long focusRackId = 0L,
            long focusUnitId = 0L,
            MsrConsoleTabId? initialTab = null,
            bool openTelemetryPopup = false)
        {
            if (motherboard == null || motherboard.ParentComputer == null) return;
            Instance.OpenInternal(motherboard, focusRackId, focusUnitId, initialTab, openTelemetryPopup);
        }

        public static void Close()
        {
            if (!Instance._isOpen) return;
            if (Instance._ctx.GuidePopup.TryHandleEscape())
                return;
            if (Instance._ctx.FreightOrderPopup.TryHandleEscape())
                return;
            if (Instance._ctx.ClusterCreatePopup.TryHandleEscape())
                return;
            if (Instance._ctx.ZpoolCreatePopup.TryHandleEscape())
                return;
            if (Instance._ctx.ZpoolTopologyPopup.TryHandleEscape())
                return;
            if (Instance._ctx.ZpoolReplicationPopup.TryHandleEscape())
                return;
            if (Instance._ctx.AutoNamePopup.TryHandleEscape())
                return;
            if (Instance._ctx.NetworkMergePopup.TryHandleEscape())
                return;
            if (Instance._ctx.HostMigratePopup.TryHandleEscape())
                return;
            if (Instance._ctx.ContractDeployPopup.TryHandleEscape())
                return;
            if (Instance._ctx.HardwareAssignPopup.TryHandleEscape())
                return;
            IMsrConsoleTab activeTab = Instance.GetActiveTab();
            if (activeTab != null && activeTab.TryHandleEscape(Instance._ctx))
                return;
            Instance.CloseInternal();
        }

        public static void CloseIfBoundTo(MsrRackControlMotherboard motherboard)
        {
            if (Instance._isOpen && Instance._activeMotherboard == motherboard)
                Instance.CloseInternal();
        }

        public static void RegisterPopupWindow(IMsrPopupWindow window)
        {
            if (window == null) return;
            if (!Instance._popupWindows.Contains(window))
                Instance._popupWindows.Add(window);
        }

        internal static void DrawIfOpen()
        {
            if (Instance._isOpen)
            {
                long t0 = MsrPerfProfiler.Begin();
                Instance.DrawFrame();
                MsrPerfProfiler.End(MsrPerfSection.ConsoleUi, t0);
            }
        }

        private IMsrConsoleTab GetActiveTab()
        {
            if (_tabById.TryGetValue(_ctx.ActiveTab, out IMsrConsoleTab tab) && tab.IsVisible(_ctx))
                return tab;

            for (int i = 0; i < _tabs.Length; i++)
            {
                if (_tabs[i].IsVisible(_ctx))
                {
                    _ctx.ActiveTab = _tabs[i].Id;
                    return _tabs[i];
                }
            }

            if (_tabs.Length > 0)
            {
                _ctx.ActiveTab = _tabs[0].Id;
                return _tabs[0];
            }
            return null;
        }

        private void HandleRefreshRequest(bool refreshWireless)
        {
            if (refreshWireless)
                _laptopView.RefreshWirelessScan(_ctx, force: true);
            RefreshSnapshot(force: true);
        }

        private void OpenInternal(
            MsrRackControlMotherboard motherboard,
            long focusRackId,
            long focusUnitId,
            MsrConsoleTabId? initialTab = null,
            bool openTelemetryPopup = false)
        {
            bool switchingComputer = _activeMotherboard != motherboard;
            _activeMotherboard = motherboard;
            _ctx.Motherboard = motherboard;
            _isOpen = true;
            _isResumed = false;

            _laptopView.OnOpen(switchingComputer);

            if (switchingComputer)
            {
                _ctx.ResetForNewComputer();
                for (int i = 0; i < _tabs.Length; i++)
                    _tabs[i].OnComputerChanged(_ctx);
            }

            if (focusRackId != 0L)
            {
                _ctx.SelectedRackId = focusRackId;
                _ctx.SelectedUnitId = focusUnitId;
                _ctx.SwitchTab(MsrConsoleTabId.Hardware);
            }
            else if (initialTab.HasValue)
            {
                _ctx.SwitchTab(initialTab.Value);
            }

            ApplyInputCapture(capture: true);
            _laptopView.RefreshWirelessScan(_ctx, force: true);
            RefreshSnapshot(force: true);

            if (openTelemetryPopup && _ctx.TelemetryPopup != null)
                _ctx.TelemetryPopup.Open();
        }

        private void CloseInternal()
        {
            if (MsrUiRuntime.IsPreviewMode) return;
            if (!_isOpen) return;
            _isOpen = false;
            _isResumed = false;
            _wantTextInput = false;
            _lastClosedFrame = MsrUiRuntime.FrameCount;
            _activeMotherboard = null;
            _ctx.Motherboard = null;
            _ctx.TelemetryPopup?.Close();
            _ctx.SatelliteRadarPopup?.Close();
            _ctx.HardwareAssignPopup?.Close();
            _ctx.ContractDeployPopup?.Close();
            _ctx.HostMigratePopup?.Close();
            _ctx.NetworkMergePopup?.Close();
            _ctx.FreightOrderPopup?.Close();
            _ctx.ClusterCreatePopup?.Close();
            _ctx.ZpoolCreatePopup?.Close();
            _ctx.ZpoolTopologyPopup?.Close();
            _ctx.ZpoolReplicationPopup?.Close();
            _ctx.GuidePopup?.Close();
            _ctx.AutoNamePopup?.Close();

            for (int i = 0; i < _tabs.Length; i++)
                _tabs[i].OnClose(_ctx);

            ApplyInputCapture(capture: false);
        }

        private void SetResumedMode(bool resumed)
        {
            _isResumed = resumed;
            ApplyInputCapture(capture: !resumed);
        }

        private void ApplyInputCapture(bool capture)
        {
            if (MsrUiRuntime.IsPreviewMode) return;
            if (capture)
            {
                if (CursorManager.Instance != null)
                    CursorManager.Instance.BlockCursorRaycast = true;
                KeyManager.SetInputState(InputStateKey, KeyInputState.Typing);
                MouseModeController.AddModal(this);
                ImGuiManager.SetBlockUguiClicks(true);
            }
            else
            {
                if (CursorManager.Instance != null)
                    CursorManager.Instance.BlockCursorRaycast = false;
                KeyManager.RemoveInputState(InputStateKey);
                MouseModeController.RemoveModal(this);
                ImGuiManager.SetBlockUguiClicks(false);
            }
        }

        private void RefreshSnapshot(bool force)
        {
            if (_activeMotherboard == null) return;
            if (!force && MsrUiRuntime.UnscaledTime < _nextSnapshotTime) return;
            _nextSnapshotTime = MsrUiRuntime.UnscaledTime + SnapshotRefreshInterval;

            long snapT0 = MsrPerfProfiler.Begin();
            _ctx.Snapshot = _activeMotherboard.CaptureSnapshot();
            Simulation.MsrSiteTunnelService.CaptureLinkedSites(_ctx.Snapshot, _ctx.LinkedSites);
            _activeMotherboard.RefreshMonitorWithSnapshot(_ctx.Snapshot, force: force);
            _ctx.EnsureValidSelections();
            _ctx.Telemetry.RecordSample(_ctx.Snapshot);
            MsrPerfProfiler.End(MsrPerfSection.SnapshotCapture, snapT0);

            for (int i = 0; i < _tabs.Length; i++)
                _tabs[i].OnSnapshotRefreshed(_ctx);
        }

        private void DrawFrame()
        {
            if (GameManager.GameState != GameState.Running ||
                _activeMotherboard == null ||
                _activeMotherboard.IsBeingDestroyed ||
                _activeMotherboard.ParentComputer == null ||
                (!_isResumed && !_activeMotherboard.ParentComputer.ShowComputerScreen))
            {
                CloseInternal();
                return;
            }

            bool isLaptop = _activeMotherboard.IsLaptopHost;
            if (isLaptop)
                _laptopView.RefreshWirelessScan(_ctx, force: false);

            RefreshSnapshot(force: false);
            MsrNetworkSnapshot snap = _ctx.Snapshot;
            if (snap == null) return;

            _wantTextInput = ImGui.GetIO().WantTextInput;
            bool viewOnly = !_activeMotherboard.CanControl(out string viewOnlyReason);
            _ctx.ViewOnly = viewOnly;
            _ctx.ViewOnlyReason = viewOnlyReason ?? string.Empty;
            if (viewOnly)
            {
                for (int i = 0; i < _tabs.Length; i++)
                    _tabs[i].OnViewOnlyEnforced(_ctx);
            }

            bool laptopUnlinked = isLaptop && _activeMotherboard.ActiveLaptopMode == MsrLaptopLinkMode.None;
            bool laptopOutOfRange = isLaptop && _activeMotherboard.IsWirelessOutOfRange;
            IMsrFirewallEndpoint primaryFw = snap.PrimaryFirewallEndpoint ?? snap.PrimaryFirewall;
            bool requiresPinAuth = isLaptop && !laptopUnlinked && !laptopOutOfRange && !_activeMotherboard.IsAuthorizedFor(primaryFw);

            using (MsrImGuiStyle.PushConsoleStyle())
            {
                float maxW = MsrUiRuntime.ScreenWidth * 0.96f;
                float maxH = MsrUiRuntime.ScreenHeight * 0.96f;
                float initW = Mathf.Clamp(MsrUiRuntime.ScreenWidth * 0.88f, Mathf.Min(1380f, maxW), Mathf.Min(1680f, maxW));
                float initH = Mathf.Clamp(MsrUiRuntime.ScreenHeight * 0.86f, Mathf.Min(820f, maxH), Mathf.Min(1040f, maxH));
                float minW = Mathf.Min(980f, maxW);
                float minH = Mathf.Min(600f, maxH);

                ImGuiWindowFlags winFlags = ImGuiWindowFlags.NoSavedSettings;
                if (HasAnyOpenPopup())
                    winFlags |= ImGuiWindowFlags.NoBringToFrontOnFocus;
                if (_isFullscreen)
                {
                    float padX = Mathf.Round(MsrUiRuntime.ScreenWidth * FullscreenPadFrac);
                    float padY = Mathf.Round(MsrUiRuntime.ScreenHeight * FullscreenPadFrac);
                    float fsW = Mathf.Max(minW, MsrUiRuntime.ScreenWidth - padX * 2f);
                    float fsH = Mathf.Max(minH, MsrUiRuntime.ScreenHeight - padY * 2f);
                    ImGui.SetNextWindowPos(new Vector2(padX, padY), ImGuiCond.Always);
                    ImGui.SetNextWindowSize(new Vector2(fsW, fsH), ImGuiCond.Always);
                    winFlags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
                }
                else if (_pendingRestoreNormalRect)
                {
                    _pendingRestoreNormalRect = false;
                    float restoreW = _hasSavedNormalRect ? Mathf.Clamp(_savedNormalSize.x, minW, maxW) : initW;
                    float restoreH = _hasSavedNormalRect ? Mathf.Clamp(_savedNormalSize.y, minH, maxH) : initH;
                    float restoreX = _hasSavedNormalRect
                        ? Mathf.Clamp(_savedNormalPos.x, 0f, Mathf.Max(0f, MsrUiRuntime.ScreenWidth - restoreW))
                        : (MsrUiRuntime.ScreenWidth - restoreW) * 0.5f;
                    float restoreY = _hasSavedNormalRect
                        ? Mathf.Clamp(_savedNormalPos.y, 0f, Mathf.Max(0f, MsrUiRuntime.ScreenHeight - restoreH))
                        : (MsrUiRuntime.ScreenHeight - restoreH) * 0.5f;
                    ImGui.SetNextWindowSize(new Vector2(restoreW, restoreH), ImGuiCond.Always);
                    ImGui.SetNextWindowPos(new Vector2(restoreX, restoreY), ImGuiCond.Always);
                }
                else
                {
                    ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
                    ImGui.SetNextWindowPos(new Vector2((MsrUiRuntime.ScreenWidth - initW) * 0.5f, (MsrUiRuntime.ScreenHeight - initH) * 0.5f), ImGuiCond.FirstUseEver);
                }
                ImGui.SetNextWindowSizeConstraints(new Vector2(minW, minH), new Vector2(maxW, maxH));

                string prefix = isLaptop ? "Laptop Datacenter Console" : "Datacenter Console";
                string termSuffix = !isLaptop && !string.IsNullOrEmpty(snap.TerminalLabel)
                    ? $"  ·  {snap.TerminalLabel}"
                    : string.Empty;
                string title = $"{prefix}  —  {snap.NetworkName}{termSuffix}###MsrDatacenterConsoleV2";
                bool keepOpen = _isOpen;
                bool closeAfterEnd = false;

                bool expanded = ImGui.Begin(title, ref keepOpen, winFlags);
                try
                {
                    if (!keepOpen)
                    {
                        closeAfterEnd = true;
                    }
                    else
                    {
                        if (expanded && !_isFullscreen)
                        {
                            _savedNormalPos = ImGui.GetWindowPos();
                            _savedNormalSize = ImGui.GetWindowSize();
                            _hasSavedNormalRect = true;
                        }

                        if (expanded)
                        {
                            MsrImGuiWidgets.BeginConsoleFrameHints();
                            DrawTopToolbar(isLaptop, showTabs: !laptopUnlinked && !laptopOutOfRange && !requiresPinAuth);

                            if (_isOpen)
                            {
                                if (_ctx.ViewOnly)
                                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"VIEW ONLY  —  {_ctx.ViewOnlyReason}");

                                if (isLaptop)
                                {
                                    ImGui.Separator();
                                    _laptopView.DrawConnectionBar(_ctx);
                                }

                                if (MsrLocateBeacon.IsActive)
                                {
                                    ImGui.Separator();
                                    MsrLocateButton.DrawBanner();
                                }

                                // The tab row already ends in a baseline; only close off extra bars drawn under it.
                                if (_ctx.ViewOnly || isLaptop || MsrLocateBeacon.IsActive)
                                    ImGui.Separator();

                                float footerReserve = MsrImGuiWidgets.LineHeight + 20f;
                                float availH = Mathf.Max(160f, ImGui.GetContentRegionAvail().y - footerReserve);
                                try
                                {
                                    if (ImGui.BeginChild("##MainBody", new Vector2(0f, availH), false))
                                    {
                                        try
                                        {
                                            if (laptopUnlinked)
                                                _laptopView.DrawConnectionHub(_ctx);
                                            else if (laptopOutOfRange)
                                                _laptopView.DrawSignalLostView(_ctx);
                                            else if (requiresPinAuth)
                                                _laptopView.DrawFirewallPinAuthGate(_ctx, primaryFw);
                                            else
                                                GetActiveTab()?.Draw(_ctx);
                                        }
                                        catch (Exception ex)
                                        {
                                            MsrUiRuntime.LogException(ex);
                                        }
                                    }
                                }
                                finally
                                {
                                    ImGui.EndChild();
                                }

                                ImGui.Separator();
                                DrawBottomStatusBar(isLaptop, requiresPinAuth, laptopUnlinked, laptopOutOfRange);
                            }
                        }
                    }
                }
                finally
                {
                    ImGui.End();
                }

                if (closeAfterEnd)
                {
                    CloseInternal();
                    return;
                }
                if (!_isOpen)
                    return;

                DrawOpenPopups();
            }
        }

        private bool HasAnyOpenPopup()
        {
            for (int p = 0; p < _popupWindows.Count; p++)
            {
                if (_popupWindows[p] != null && _popupWindows[p].IsOpen)
                    return true;
            }
            return false;
        }

        private void DrawOpenPopups()
        {
            for (int p = 0; p < _popupWindows.Count; p++)
            {
                IMsrPopupWindow popup = _popupWindows[p];
                if (popup == null) continue;

                bool isOpen = popup.IsOpen;
                int curVer = popup.FocusVersion;
                _popupFocusStates.TryGetValue(popup, out PopupFocusState prev);

                if (!isOpen)
                {
                    if (prev.WasOpen || prev.LastFocusVersion != curVer)
                        _popupFocusStates[popup] = new PopupFocusState { WasOpen = false, LastFocusVersion = curVer };
                    continue;
                }

                bool needsFocus = !prev.WasOpen || prev.LastFocusVersion != curVer;
                _popupFocusStates[popup] = new PopupFocusState { WasOpen = true, LastFocusVersion = curVer };

                if (needsFocus)
                {
                    ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
                    ImGui.SetNextWindowFocus();
                }

                try
                {
                    popup.Draw(_ctx);
                }
                catch (Exception ex)
                {
                    MsrUiRuntime.LogException(ex);
                }
            }
        }

        private void DrawTopToolbar(bool isLaptop, bool showTabs)
        {
            MsrNav.TabRowBegin();
            if (showTabs)
            {
                bool anyShown = false;
                for (int i = 0; i < _tabs.Length; i++)
                {
                    IMsrConsoleTab tab = _tabs[i];
                    if (!tab.IsVisible(_ctx)) continue;
                    if (anyShown) ImGui.SameLine(0f, 3f);
                    anyShown = true;
                    bool active = _ctx.ActiveTab == tab.Id;
                    string label = tab.GetTabLabel(_ctx);
                    if (MsrNav.TabItem($"{label}##tab_{(int)tab.Id}", active))
                        _ctx.SwitchTab(tab.Id);
                }
            }
            else
            {
                MsrImGuiWidgets.Badge(isLaptop ? "MOBILE NOC" : "DATACENTER NOC", MsrImGuiStyle.AccentCyan);
            }

            // Window controls: quiet ghost buttons, so they never compete with the tabs
            bool showPerfBtn = MsrPerfProfiler.Enabled;
            string fsLabel = _isFullscreen ? "Windowed" : "Fullscreen";
            string resumeLabel = _isResumed ? "Interact" : "Resume";
            const float sp = 2f;
            float wPerf = showPerfBtn ? (MsrNav.MeasureGhostButton("Perf") + sp) : 0f;
            float wGuide = MsrNav.MeasureGhostButton("?") + sp;
            float totalRightW = wPerf
                + wGuide
                + MsrNav.MeasureGhostButton("Refresh") + sp
                + MsrNav.MeasureGhostButton(fsLabel) + sp
                + MsrNav.MeasureGhostButton(resumeLabel) + sp
                + MsrNav.MeasureGhostButton("Close") + 4f;

            ImGui.SameLine();
            if (totalRightW > ImGui.GetContentRegionAvail().x)
            {
                // Narrow window: keep the one button that matters now, the rest goes into a menu
                DrawCompactWindowControls(fsLabel, resumeLabel, showPerfBtn, sp);
                MsrNav.TabRowEnd();
                return;
            }
            MsrNav.AlignTabRowButtons(totalRightW);

            if (showPerfBtn)
            {
                if (MsrNav.GhostButton("Perf##ToolbarPerfBtn", _perfPopup.IsOpen))
                    _perfPopup.Toggle();
                MsrNav.SameLineInTabRow(sp);
            }

            if (MsrNav.GhostButton("?##ToolbarGuideBtn", _ctx.GuidePopup.IsOpen, hoverTone: MsrTone.Info))
            {
                MsrGuideTopicId defaultTopic = MsrGuideCatalog.GetDefaultTopicForTab(_ctx.ActiveTab, _ctx.MsrVeSelection.Kind);
                _ctx.GuidePopup.Toggle(defaultTopic);
            }
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Open the Datacenter Handbook & IT Concept Guide (jumps to current tab's topic).", MsrHintTone.Info, "HANDBOOK");
            MsrNav.SameLineInTabRow(sp);

            if (MsrNav.GhostButton("Refresh")) RefreshAll();

            MsrNav.SameLineInTabRow(sp);
            if (MsrNav.GhostButton(fsLabel, _isFullscreen)) ToggleFullscreen();

            MsrNav.SameLineInTabRow(sp);
            if (MsrNav.GhostButton(resumeLabel, _isResumed))
                SetResumedMode(!_isResumed);
            if (ImGui.IsItemHovered()) ResumeHoverHint();

            MsrNav.SameLineInTabRow(sp);
            if (MsrNav.GhostButton("Close", hoverTone: MsrTone.Danger))
                CloseInternal();

            MsrNav.TabRowEnd();
        }

        private void DrawCompactWindowControls(string fsLabel, string resumeLabel, bool showPerfBtn, float sp)
        {
            string keep = _isResumed ? resumeLabel : "Close";
            MsrNav.AlignTabRowButtons(MsrNav.MeasureGhostButton("...") + sp + MsrNav.MeasureGhostButton(keep) + 4f);

            if (MsrNav.GhostButton("...##ToolbarMore")) ImGui.OpenPopup("##ToolbarMoreMenu");
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Refresh, fullscreen and other window controls.", MsrHintTone.Info, "WINDOW");

            MsrNav.SameLineInTabRow(sp);
            if (_isResumed)
            {
                if (MsrNav.GhostButton(resumeLabel, true)) SetResumedMode(false);
                if (ImGui.IsItemHovered()) ResumeHoverHint();
            }
            else if (MsrNav.GhostButton("Close", hoverTone: MsrTone.Danger))
            {
                CloseInternal();
            }

            if (!ImGui.BeginPopup("##ToolbarMoreMenu")) return;
            if (ImGui.Selectable("Handbook / Guide (?)", _ctx.GuidePopup.IsOpen))
                _ctx.GuidePopup.Toggle(MsrGuideCatalog.GetDefaultTopicForTab(_ctx.ActiveTab, _ctx.MsrVeSelection.Kind));
            if (showPerfBtn && ImGui.Selectable("Perf", _perfPopup.IsOpen)) _perfPopup.Toggle();
            if (ImGui.Selectable("Refresh")) RefreshAll();
            if (ImGui.Selectable(fsLabel)) ToggleFullscreen();
            if (_isResumed)
            {
                if (ImGui.Selectable("Close")) CloseInternal();
            }
            else
            {
                if (ImGui.Selectable(resumeLabel)) SetResumedMode(true);
                if (ImGui.IsItemHovered()) ResumeHoverHint();
            }
            ImGui.EndPopup();
        }

        private void RefreshAll()
        {
            _laptopView.RefreshWirelessScan(_ctx, force: true);
            RefreshSnapshot(force: true);
        }

        private void ToggleFullscreen()
        {
            if (_isFullscreen) _pendingRestoreNormalRect = true;
            _isFullscreen = !_isFullscreen;
        }

        private void ResumeHoverHint()
        {
            MsrImGuiWidgets.SetHoverHint(
                _isResumed
                    ? "Return cursor focus to this console for typing & clicking."
                    : "Walk around with this window pinned live — hold ALT anytime to click controls again.",
                MsrHintTone.Info,
                "PIN");
        }

        private void DrawBottomStatusBar(bool isLaptop, bool locked, bool unlinked, bool outOfRange)
        {
            const float resizeGripClearance = 24f;
            float fullAvailW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - resizeGripClearance);
            if (MsrImGuiWidgets.DrawHoverHintLine(fullAvailW))
                return;

            MsrNetworkSnapshot snap = _ctx.Snapshot;
            if (locked)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Firewall Locked: {snap.SecurityNetworkId}   |   Enter PIN to unlock telemetry");
                return;
            }
            if (unlinked)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Laptop Mobile NOC   |   Nearby Wireless: {_laptopView.NearbyWirelessCount}   |   Saved Keys: {_activeMotherboard.SavedCredentialCount}");
                return;
            }
            if (outOfRange)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"Wireless Link Interrupted   |   {_activeMotherboard.LaptopLinkWarning}");
                return;
            }

            const float gap = 12f;
            const string tierCaption = "Parts";
            string[] tierStrs = new string[4];
            float tierTotalW = ImGui.CalcTextSize(tierCaption).x + MsrImGuiStyle.Space2;
            for (int t = 0; t < 4; t++)
            {
                tierStrs[t] = $"T{t + 1} {snap.HardwareByTier[t]}";
                tierTotalW += ImGui.CalcTextSize(tierStrs[t]).x;
                if (t > 0) tierTotalW += gap;
            }
            float diffPillW = MsrImGuiWidgets.MeasureBadgeWidth(MsrDifficultyProfile.ShortTag) + gap;
            float rightBlockW = diffPillW + tierTotalW + resizeGripClearance;

            string secTag;
            if (!snap.HasFirewall)
            {
                secTag = "Air-gapped";
            }
            else if (string.Equals(snap.SecurityNetworkId, snap.NetworkName, StringComparison.OrdinalIgnoreCase))
            {
                secTag = snap.HasPin ? "Firewall · PIN" : "Firewall · open";
            }
            else
            {
                secTag = snap.HasPin ? $"{snap.SecurityNetworkId} · PIN" : snap.SecurityNetworkId;
            }
            // Global status line: label/value pairs, items drop off the end when space runs out.
            // Racks and VMs are left to the Overview / Monitoring KPI rows.
            bool inDebt = MsrHypervisorEngine.AccountCredits < 0L;
            string credits = $"{MsrHypervisorEngine.AccountCredits:N0} Cr";
            string power = MsrHardwareSpecs.FormatPower(snap.TotalWatts);

            float availW = ImGui.GetContentRegionAvail().x;
            float leftEndX = ImGui.GetCursorPosX() + Mathf.Max(140f, availW - rightBlockW - 20f);
            bool first = true;
            if (StatusPair(ref first, leftEndX, isLaptop ? "Laptop" : "Network", snap.NetworkName, MsrImGuiStyle.TextPrimary)
                && ImGui.IsItemHovered() && snap.CableNetworkId > 0L)
            {
                string defCode = snap.SiteNumber > 0 ? $" ({MsrSiteNetworkConfig.FormatDefaultNetworkCode(snap.SiteNumber)})" : string.Empty;
                MsrImGuiWidgets.SetHoverHint(
                    $"Network '{snap.NetworkName}'{defCode} — Stationeers Cable Wire #{snap.CableNetworkId}. Rename anytime in MSR-VE -> Network & SDN.",
                    MsrHintTone.Info,
                    "NET");
            }
            StatusPair(ref first, leftEndX, "Security", secTag, snap.HasFirewall ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.StatusWarn);
            StatusPair(ref first, leftEndX, inDebt ? "SLA debt" : "Credits", credits, inDebt ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.TextPrimary);
            StatusPair(ref first, leftEndX, "Power", power, MsrImGuiStyle.TextPrimary);

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightBlockW, minGap: 12f);
            MsrFactionBadge.DrawDifficultyPill();
            ImGui.SameLine(0f, gap);
            MsrImGuiWidgets.Text(MsrTextRole.Label, tierCaption);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Installed hardware parts on this network by tier (T1 black · T2 gray · T3 bronze · T4 gold).", MsrHintTone.Info, "PARTS");
            for (int t = 0; t < 4; t++)
            {
                ImGui.SameLine(0f, t == 0 ? MsrImGuiStyle.Space2 : gap);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetTierVec(t + 1), tierStrs[t]);
            }
        }

        /// <summary>
        /// Draws one "Label value" pair of the bottom status line if it fits before <paramref name="endX"/>
        /// (window-local). Returns true if drawn; the last drawn item is the value text.
        /// </summary>
        private static bool StatusPair(ref bool first, float endX, string label, string value, Vector4 valueColor)
        {
            float gapBefore = first ? 0f : MsrImGuiStyle.Space5;
            float need = gapBefore + ImGui.CalcTextSize(label).x + MsrImGuiStyle.Space1 + 2f + ImGui.CalcTextSize(value).x;
            float startX = first ? ImGui.GetCursorPosX() : ImGui.GetItemRectMax().x - ImGui.GetWindowPos().x + ImGui.GetScrollX();
            if (startX + need > endX) return false;

            if (!first) ImGui.SameLine(0f, gapBefore);
            first = false;
            MsrImGuiWidgets.Text(MsrTextRole.Label, label);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1 + 2f);
            MsrImGuiWidgets.TextColored(valueColor, value);
            return true;
        }
    }
}
