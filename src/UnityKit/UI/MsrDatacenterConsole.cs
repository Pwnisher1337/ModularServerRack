using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.UI;
using HarmonyLib;
using ImGuiNET;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using UI.ImGuiUi.ImGuiWindows;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Floating, draggable, resizable, collapsible Dear ImGui Datacenter Management Console.
    /// Built on top of MsrImGuiStyle + MsrImGuiWidgets (font-metric-driven reusable components)
    /// so every table, list card, info callout, button, and rack elevation diagram stays crisp
    /// and legible at any resolution or font scale.
    /// </summary>
    internal sealed class MsrDatacenterConsole : IModal
    {
        private const string InputStateKey = "MsrDatacenterConsole";
        private const float SnapshotRefreshInterval = 0.50f;
        private const float WirelessScanInterval = 1.50f;

        private enum ConsoleTab
        {
            Overview = 0,
            RacksAndServers = 1,
            Groups = 2,
            Security = 3,
            Workloads = 4,
            Contracts = 5,
            Research = 6
        }

        private enum ContractsSubTab
        {
            Active = 0,
            Offers = 1,
            Reputation = 2
        }

        private static readonly MsrDatacenterConsole Instance = new MsrDatacenterConsole();

        public static bool IsOpen => Instance._isOpen;
        public static bool IsCapturingInput => Instance._isOpen && !Instance._isResumed;
        public static bool ShouldBlockGameHotkeys => Instance._isOpen && (!Instance._isResumed || Instance._wantTextInput);
        public static bool ClosedRecently => (Time.frameCount - Instance._lastClosedFrame) <= 2;

        public bool UnlockCursor => _isOpen && !_isResumed;

        private bool _isOpen;
        private bool _isResumed;
        private bool _wantTextInput;
        private bool _viewOnly;
        private string _viewOnlyReason = string.Empty;
        private int _lastClosedFrame = -10;
        private MsrRackControlMotherboard _activeMotherboard;
        private MsrNetworkSnapshot _snapshot;
        private float _nextSnapshotTime;

        private ConsoleTab _activeTab = ConsoleTab.Overview;
        private long _selectedRackId;
        private long _selectedUnitId;
        private string _rackFilter = string.Empty;
        private bool _racksListGrouped;
        private readonly HashSet<string> _collapsedRackGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Inline Rack / Server Rename state
        private long _renamingTargetId;
        private string _renameBuffer = string.Empty;
        private bool _renameFocusPending;

        // Server Groups (Clusters) tab state
        private string _selectedGroupName = string.Empty; // "" = Unassigned Pool
        private bool _hasExplicitGroupSelection;
        private string _newGroupNameInput = string.Empty;
        private bool _isRenamingGroup;
        private string _renameGroupBuffer = string.Empty;
        private bool _renameGroupFocusPending;
        private string _groupFeedbackText = string.Empty;
        private float _groupFeedbackExpireTime;

        // Contracts, VMs & Scaling UI state
        private ContractsSubTab _contractsSubTab = ContractsSubTab.Active;
        private int _offerPathFilter = -1; // -1 = All Paths, 0..7 = specific path
        private int _offerTierFilter = 0;  // 0 = All Tiers, 1..4 = specific tier
        private readonly Dictionary<int, string> _offerTargetGroupChoice = new Dictionary<int, string>();
        private readonly HashSet<int> _expandedContractIds = new HashSet<int>();
        private string _workloadsGroupFilter = string.Empty;
        private long _selectedCreditCardId;
        private string _contractFeedbackText = string.Empty;
        private float _contractFeedbackExpireTime;

        // Research tab inline cancel confirmation & feedback state
        private MsrResearchNodeId _confirmCancelResearchId = MsrResearchNodeId.None;
        private float _confirmCancelResearchExpireTime;
        private string _researchFeedbackText = string.Empty;
        private float _researchFeedbackExpireTime;

        // Laptop wireless discovery & stealth manual connect state
        private List<MsrWirelessEndpoint> _wirelessEndpoints = new List<MsrWirelessEndpoint>();
        private float _nextWirelessScanTime;
        private string _manualNetworkIdInput = string.Empty;
        private string _laptopStatusBanner = string.Empty;
        private float _laptopStatusExpireTime;

        // Laptop Firewall PIN authentication prompt state
        private long _authPromptFirewallId;
        private string _pinEntryInput = string.Empty;
        private bool _showPinEntry;
        private string _pinErrorText = string.Empty;

        // Wired Desktop Firewall Security tab edit buffer
        private long _secEditFirewallId;
        private string _secEditNetworkId = MsrFirewallModuleItem.DefaultNetworkId;
        private string _secEditPin = string.Empty;
        private bool _secEditWireless = true;
        private bool _secEditHideId = false;
        private bool _secShowPin = false;
        private string _secFeedbackText = string.Empty;
        private float _secFeedbackExpireTime;

        public static void Open(MsrRackControlMotherboard motherboard)
        {
            if (motherboard == null || motherboard.ParentComputer == null) return;
            Instance.OpenInternal(motherboard, focusRackId: 0L, focusUnitId: 0L);
        }

        public static void OpenFromLaptop(MsrRackControlMotherboard motherboard, long focusRackId = 0L, long focusUnitId = 0L)
        {
            if (motherboard == null || motherboard.ParentComputer == null) return;
            Instance.OpenInternal(motherboard, focusRackId, focusUnitId);
        }

        public static void Close()
        {
            if (!Instance._isOpen) return;
            // If an inline rename field is active, ESC cancels the rename first before closing the whole console
            if (Instance._renamingTargetId != 0L)
            {
                Instance.CancelRename();
                return;
            }
            if (Instance._isRenamingGroup)
            {
                Instance.CancelGroupRename();
                return;
            }
            Instance.CloseInternal();
        }

        public static void CloseIfBoundTo(MsrRackControlMotherboard motherboard)
        {
            if (Instance._isOpen && Instance._activeMotherboard == motherboard)
                Instance.CloseInternal();
        }

        internal static void DrawIfOpen()
        {
            if (Instance._isOpen)
                Instance.DrawFrame();
        }

        private void OpenInternal(MsrRackControlMotherboard motherboard, long focusRackId, long focusUnitId)
        {
            bool switchingComputer = _activeMotherboard != motherboard;
            _activeMotherboard = motherboard;
            _isOpen = true;
            _isResumed = false;
            _pinErrorText = string.Empty;
            _secFeedbackText = string.Empty;
            _confirmCancelResearchId = MsrResearchNodeId.None;

            if (switchingComputer)
            {
                _selectedRackId = 0;
                _selectedUnitId = 0;
                _rackFilter = string.Empty;
                _selectedGroupName = string.Empty;
                _hasExplicitGroupSelection = false;
                _newGroupNameInput = string.Empty;
                _groupFeedbackText = string.Empty;
                CancelGroupRename();
                _secEditFirewallId = 0;
                _authPromptFirewallId = 0;
                _pinEntryInput = string.Empty;
                _laptopStatusBanner = string.Empty;
            }

            if (focusRackId != 0L)
            {
                _selectedRackId = focusRackId;
                _selectedUnitId = focusUnitId;
                _activeTab = ConsoleTab.RacksAndServers;
            }

            ApplyInputCapture(capture: true);
            RefreshWirelessScan(force: true);
            RefreshSnapshot(force: true);
        }

        private void CloseInternal()
        {
            if (!_isOpen) return;
            _isOpen = false;
            _isResumed = false;
            _wantTextInput = false;
            _lastClosedFrame = Time.frameCount;
            _activeMotherboard = null;
            CancelRename();
            CancelGroupRename();
            ApplyInputCapture(capture: false);
        }

        private void StartRename(Assets.Scripts.Objects.Thing target)
        {
            if (target == null || target.IsBeingDestroyed) return;
            _renamingTargetId = target.ReferenceId;
            _renameBuffer = DiegeticLabelKit.TryGetCustomLabel(target, out string custom)
                ? custom
                : (target.DisplayName ?? string.Empty);
            _renameFocusPending = true;
        }

        private void CommitRename(Assets.Scripts.Objects.Thing target)
        {
            if (target != null && !target.IsBeingDestroyed && _activeMotherboard != null)
            {
                _activeMotherboard.SendRenameThing(target, _renameBuffer);
                RefreshSnapshot(force: true);
            }
            CancelRename();
        }

        private void CancelRename()
        {
            _renamingTargetId = 0L;
            _renameBuffer = string.Empty;
            _renameFocusPending = false;
        }

        private void StartGroupRename(string currentName)
        {
            if (string.IsNullOrEmpty(currentName)) return;
            _isRenamingGroup = true;
            _renameGroupBuffer = currentName;
            _renameGroupFocusPending = true;
        }

        private void CancelGroupRename()
        {
            _isRenamingGroup = false;
            _renameGroupBuffer = string.Empty;
            _renameGroupFocusPending = false;
        }

        private void SetGroupFeedback(string msg)
        {
            _groupFeedbackText = msg ?? string.Empty;
            _groupFeedbackExpireTime = Time.unscaledTime + 4.0f;
        }

        private void SetContractFeedback(string msg)
        {
            _contractFeedbackText = msg ?? string.Empty;
            _contractFeedbackExpireTime = Time.unscaledTime + 5.0f;
        }

        private void SetResumedMode(bool resumed)
        {
            _isResumed = resumed;
            ApplyInputCapture(capture: !resumed);
        }

        private void ApplyInputCapture(bool capture)
        {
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

        private void RefreshWirelessScan(bool force)
        {
            if (_activeMotherboard == null || !_activeMotherboard.IsLaptopHost) return;
            if (!force && Time.unscaledTime < _nextWirelessScanTime) return;
            _nextWirelessScanTime = Time.unscaledTime + WirelessScanInterval;
            _wirelessEndpoints = MsrLaptopBridge.DiscoverWirelessNetworks(_activeMotherboard.GetHostWorldPosition());
        }

        private void RefreshSnapshot(bool force)
        {
            if (_activeMotherboard == null) return;
            if (!force && Time.unscaledTime < _nextSnapshotTime) return;
            _nextSnapshotTime = Time.unscaledTime + SnapshotRefreshInterval;

            _snapshot = _activeMotherboard.CaptureSnapshot();
            _activeMotherboard.RefreshMonitorNow(force: force);
            SyncFirewallEditBuffer();
            EnsureValidSelections();
        }

        private void SyncFirewallEditBuffer()
        {
            MsrFirewallModuleItem fw = _snapshot?.PrimaryFirewall;
            if (fw == null)
            {
                _secEditFirewallId = 0;
                return;
            }
            if (_secEditFirewallId != fw.ReferenceId)
            {
                _secEditFirewallId = fw.ReferenceId;
                _secEditNetworkId = fw.MgmtNetworkId ?? MsrFirewallModuleItem.DefaultNetworkId;
                _secEditPin = fw.AccessPin ?? string.Empty;
                _secEditWireless = fw.WirelessEnabled;
                _secEditHideId = fw.HideNetworkId;
            }
        }

        private void EnsureValidSelections()
        {
            if (_snapshot == null)
            {
                _selectedRackId = 0;
                _selectedUnitId = 0;
                _selectedGroupName = string.Empty;
                return;
            }

            // Keep Server Group selection valid (default to first defined Group if user hasn't picked Unassigned explicitly)
            if (!_hasExplicitGroupSelection)
            {
                _selectedGroupName = _snapshot.Groups.Count > 0 ? _snapshot.Groups[0].GroupName : string.Empty;
            }
            else if (!string.IsNullOrEmpty(_selectedGroupName) && FindGroup(_selectedGroupName) == null)
            {
                _selectedGroupName = _snapshot.Groups.Count > 0 ? _snapshot.Groups[0].GroupName : string.Empty;
            }

            if (_snapshot.Racks.Count == 0)
            {
                _selectedRackId = 0;
                _selectedUnitId = 0;
                return;
            }

            MsrRackSnapshot rack = FindRack(_selectedRackId);
            if (rack == null)
            {
                rack = _snapshot.Racks[0];
                _selectedRackId = rack.ReferenceId;
            }

            if (rack.Units.Count == 0)
                _selectedUnitId = 0;
            else if (FindUnit(rack, _selectedUnitId) == null)
                _selectedUnitId = rack.Units[0].ReferenceId;
        }

        private MsrGroupSnapshot FindGroup(string name)
        {
            if (_snapshot == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < _snapshot.Groups.Count; i++)
                if (string.Equals(_snapshot.Groups[i].GroupName, name, StringComparison.OrdinalIgnoreCase))
                    return _snapshot.Groups[i];
            return null;
        }

        private MsrRack12U GetAnchorRackForGroupOps()
        {
            if (_snapshot == null || _snapshot.Racks.Count == 0) return null;
            for (int i = 0; i < _snapshot.Racks.Count; i++)
            {
                var r = _snapshot.Racks[i].RackRef;
                if (r != null && !r.IsBeingDestroyed) return r;
            }
            return null;
        }

        private MsrRackSnapshot FindRack(long refId)
        {
            if (_snapshot == null) return null;
            for (int i = 0; i < _snapshot.Racks.Count; i++)
                if (_snapshot.Racks[i].ReferenceId == refId) return _snapshot.Racks[i];
            return null;
        }

        private static MsrUnitSnapshot FindUnit(MsrRackSnapshot rack, long refId)
        {
            if (rack == null) return null;
            for (int i = 0; i < rack.Units.Count; i++)
                if (rack.Units[i].ReferenceId == refId) return rack.Units[i];
            return null;
        }

        private void SetLaptopStatus(string msg)
        {
            _laptopStatusBanner = msg ?? string.Empty;
            _laptopStatusExpireTime = Time.unscaledTime + 5.0f;
        }

        private void SetSecurityFeedback(string msg)
        {
            _secFeedbackText = msg ?? string.Empty;
            _secFeedbackExpireTime = Time.unscaledTime + 4.0f;
        }

        // =====================================================================
        // MAIN IMGUI FRAME RENDER (Hooked into Stationeers ImGuiWindowManager.Draw)
        // =====================================================================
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
                RefreshWirelessScan(force: false);

            RefreshSnapshot(force: false);
            if (_snapshot == null) return;

            _wantTextInput = ImGui.GetIO().WantTextInput;
            _viewOnly = !_activeMotherboard.CanControl(out _viewOnlyReason);
            if (_viewOnly)
            {
                CancelRename();
                CancelGroupRename();
            }

            bool laptopUnlinked = isLaptop && _activeMotherboard.ActiveLaptopMode == MsrLaptopLinkMode.None;
            bool laptopOutOfRange = isLaptop && _activeMotherboard.IsWirelessOutOfRange;
            bool requiresPinAuth = isLaptop && !laptopUnlinked && !laptopOutOfRange && !_activeMotherboard.IsAuthorizedFor(_snapshot.PrimaryFirewall);

            using (MsrImGuiStyle.PushConsoleStyle())
            {
                // Generous spacious default window sized smoothly to viewport (keeps user resize while open)
                float maxW = Screen.width * 0.95f;
                float maxH = Screen.height * 0.93f;
                float initW = Mathf.Clamp(Screen.width * 0.88f, Mathf.Min(1380f, maxW), Mathf.Min(1680f, maxW));
                float initH = Mathf.Clamp(Screen.height * 0.86f, Mathf.Min(820f, maxH), Mathf.Min(1040f, maxH));
                float minW = Mathf.Min(980f, maxW);
                float minH = Mathf.Min(600f, maxH);

                ImGui.SetNextWindowSize(new Vector2(initW, initH), ImGuiCond.FirstUseEver);
                ImGui.SetNextWindowPos(new Vector2((Screen.width - initW) * 0.5f, (Screen.height - initH) * 0.5f), ImGuiCond.FirstUseEver);
                ImGui.SetNextWindowSizeConstraints(new Vector2(minW, minH), new Vector2(maxW, maxH));

                string prefix = isLaptop ? "Laptop Datacenter Console" : "Datacenter Console";
                string title = $"{prefix}  —  {_snapshot.NetworkName}###MsrDatacenterConsoleV2";
                bool keepOpen = _isOpen;

                bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings);
                if (!keepOpen)
                {
                    ImGui.End();
                    CloseInternal();
                    return;
                }

                if (expanded)
                {
                    DrawTopToolbar(isLaptop, showTabs: !laptopUnlinked && !laptopOutOfRange && !requiresPinAuth);

                    // Close was clicked: the motherboard is already unbound, so draw nothing more this frame.
                    if (!_isOpen)
                    {
                        ImGui.End();
                        return;
                    }

                    if (_viewOnly)
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"VIEW ONLY  —  {_viewOnlyReason}");

                    if (isLaptop)
                    {
                        ImGui.Separator();
                        DrawLaptopConnectionBar();
                    }

                    if (MsrLocateBeacon.IsActive)
                    {
                        ImGui.Separator();
                        DrawLocateBeaconBanner();
                    }

                    ImGui.Separator();

                    float footerReserve = MsrImGuiWidgets.LineHeight + 20f;
                    float availH = Mathf.Max(160f, ImGui.GetContentRegionAvail().y - footerReserve);
                    if (ImGui.BeginChild("##MainBody", new Vector2(0f, availH), false))
                    {
                        if (laptopUnlinked)
                        {
                            DrawLaptopConnectionHub();
                        }
                        else if (laptopOutOfRange)
                        {
                            DrawLaptopSignalLostView();
                        }
                        else if (requiresPinAuth)
                        {
                            DrawFirewallPinAuthGate(_snapshot.PrimaryFirewall);
                        }
                        else
                        {
                            switch (_activeTab)
                            {
                                case ConsoleTab.Overview:
                                    DrawOverviewTab();
                                    break;
                                case ConsoleTab.RacksAndServers:
                                    DrawRacksAndServersTab();
                                    break;
                                case ConsoleTab.Groups:
                                    DrawGroupsTab();
                                    break;
                                case ConsoleTab.Security:
                                    DrawSecurityTab(isLaptop);
                                    break;
                                case ConsoleTab.Workloads:
                                    DrawWorkloadsTab();
                                    break;
                                case ConsoleTab.Contracts:
                                    DrawContractsTab();
                                    break;
                                case ConsoleTab.Research:
                                    DrawResearchTab();
                                    break;
                            }
                        }
                    }
                    ImGui.EndChild();

                    ImGui.Separator();
                    DrawBottomStatusBar(isLaptop, requiresPinAuth, laptopUnlinked, laptopOutOfRange);
                }

                ImGui.End();
            }
        }

        // =====================================================================
        // TOP ROUNDED PILL TOOLBAR (Dynamically Measured — Zero Clipping!)
        // =====================================================================
        private void DrawTopToolbar(bool isLaptop, bool showTabs)
        {
            if (showTabs)
            {
                DrawTabPill("Overview", ConsoleTab.Overview);
                ImGui.SameLine();
                DrawTabPill("Racks & Servers", ConsoleTab.RacksAndServers);
                ImGui.SameLine();
                string grpTabLbl = _snapshot.Groups.Count > 0 ? $"Groups ({_snapshot.Groups.Count})" : "Groups";
                DrawTabPill(grpTabLbl, ConsoleTab.Groups);
                ImGui.SameLine();
                DrawTabPill(_snapshot.HasFirewall && _snapshot.HasPin ? "Security (PIN)" : "Security", ConsoleTab.Security);
                ImGui.SameLine();
                DrawTabPill("Workloads", ConsoleTab.Workloads);
                ImGui.SameLine();
                List<MsrActiveContract> tabContracts = MsrHypervisorEngine.GetContractsForSnapshot(_snapshot);
                int pendingOrders = 0;
                for (int i = 0; i < tabContracts.Count; i++)
                    if (tabContracts[i].PendingOrder != null) pendingOrders++;
                string contractsLbl = pendingOrders > 0
                    ? $"Contracts (!{pendingOrders})"
                    : tabContracts.Count > 0 ? $"Contracts ({tabContracts.Count})" : "Contracts";
                DrawTabPill(contractsLbl, ConsoleTab.Contracts);
                ImGui.SameLine();
                MsrResearchNode actRes = MsrResearchEngine.GetActiveNode();
                int unlockedCnt = MsrResearchEngine.CountUnlockedNodes();
                int verifyingCnt = MsrResearchEngine.CountVerifyingNodes();
                string resLbl = actRes != null
                    ? (actRes.IsStorageStalled ? "Research (SAN!)" : $"Research ({actRes.OverallFraction * 100f:F0}%)")
                    : verifyingCnt > 0 ? $"Research (Lab {verifyingCnt})"
                    : unlockedCnt > 0 ? $"Research ({unlockedCnt}/9)" : "Research";
                DrawTabPill(resLbl, ConsoleTab.Research);
            }
            else
            {
                MsrImGuiWidgets.Badge(isLaptop ? "MOBILE NOC" : "DATACENTER NOC", MsrImGuiStyle.AccentCyan);
            }

            string resumeLabel = _isResumed ? "Interact" : "Resume";
            float sp = ImGui.GetStyle().ItemSpacing.x;
            float wRefresh = MsrImGuiWidgets.MeasureButtonWidth("Refresh");
            float wResume = MsrImGuiWidgets.MeasureButtonWidth(resumeLabel);
            float wClose = MsrImGuiWidgets.MeasureButtonWidth("Close");
            float totalRightW = wRefresh + sp + wResume + sp + wClose + 4f;

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(totalRightW);

            if (MsrImGuiWidgets.Button("Refresh", MsrImGuiStyle.ToneDark))
            {
                RefreshWirelessScan(force: true);
                RefreshSnapshot(force: true);
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button(resumeLabel, _isResumed ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                SetResumedMode(!_isResumed);
            if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, _isResumed ? "Return Cursor Focus" : "Walk Around (Live Pinned Window)");
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, _isResumed
                    ? "Re-lock input to this console for typing & clicking."
                    : "Release mouse & movement while keeping this window live on screen.\nHold ALT anytime to click window controls again.");
                ImGui.EndTooltip();
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Close", MsrImGuiStyle.ToneDanger))
                CloseInternal();
        }

        /// <summary>Button that changes the datacenter: drawn muted and inert while the console is view-only.</summary>
        private bool ControlButton(string label, MsrButtonTone tone, float minWidth = 0f)
        {
            if (!_viewOnly) return MsrImGuiWidgets.Button(label, tone, minWidth);

            var muted = new MsrButtonTone(MsrImGuiStyle.ToneDark.Normal, MsrImGuiStyle.ToneDark.Normal, MsrImGuiStyle.ToneDark.Normal);
            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
            MsrImGuiWidgets.Button(label, muted, minWidth);
            ImGui.PopStyleColor();
            return false;
        }

        private void DrawTabPill(string label, ConsoleTab tab)
        {
            bool active = _activeTab == tab;
            if (MsrImGuiWidgets.Button(label, active ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                _activeTab = tab;
        }

        // =====================================================================
        // LAPTOP CONNECTION STRIP, WIRELESS HUB & PIN AUTH GATE
        // =====================================================================
        private void DrawLaptopConnectionBar()
        {
            var mode = _activeMotherboard.ActiveLaptopMode;
            if (mode == MsrLaptopLinkMode.DirectTap)
                MsrImGuiWidgets.Badge(_snapshot.IsLocalSingleRack ? "LOCAL TAP" : "DIRECT TAP", MsrImGuiStyle.AccentCyan);
            else if (mode == MsrLaptopLinkMode.Wireless)
                MsrImGuiWidgets.Badge(
                    _activeMotherboard.IsWirelessOutOfRange
                        ? "NO SIGNAL"
                        : $"WIRELESS  {_activeMotherboard.LastWirelessDistance:F0}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m",
                    _activeMotherboard.IsWirelessOutOfRange ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk);
            else
                MsrImGuiWidgets.Badge("UNLINKED", MsrImGuiStyle.StatusWarn);

            ImGui.SameLine();
            ImGui.SetNextItemWidth(260f);
            string preview = _wirelessEndpoints.Count > 0
                ? $"Nearby Wireless ({_wirelessEndpoints.Count})..."
                : "No visible Wireless in 35m";
            if (mode == MsrLaptopLinkMode.Wireless && _activeMotherboard.WirelessFirewall != null)
                preview = _activeMotherboard.WirelessFirewall.MgmtNetworkId;

            if (ImGui.BeginCombo("##NearbyWifiCombo", preview))
            {
                if (_wirelessEndpoints.Count == 0)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No visible Firewall Modules within 35 m.");
                }
                else
                {
                    for (int i = 0; i < _wirelessEndpoints.Count; i++)
                    {
                        MsrWirelessEndpoint ep = _wirelessEndpoints[i];
                        bool isCur = mode == MsrLaptopLinkMode.Wireless && _activeMotherboard.WirelessFirewall == ep.Firewall;
                        string lockStr = ep.HasPin ? (_activeMotherboard.IsAuthorizedFor(ep.Firewall) ? "Saved Key" : "PIN") : "Open";
                        string itemLabel = $"{ep.NetworkId}  ({ep.DistanceMeters:F0}m · {lockStr} · {ep.RackCount}R)##wifi_{ep.Firewall.ReferenceId}";
                        if (ImGui.Selectable(itemLabel, isCur))
                            ConnectWirelessEndpoint(ep);
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Scan", MsrImGuiStyle.ToneDark))
                RefreshWirelessScan(force: true);

            ImGui.SameLine();
            ImGui.SetNextItemWidth(175f);
            bool submitManual = ImGui.InputText("##HiddenNetIdBar", ref _manualNetworkIdInput, 24, ImGuiInputTextFlags.EnterReturnsTrue);
            if (string.IsNullOrEmpty(_manualNetworkIdInput) && !ImGui.IsItemActive())
            {
                Vector2 p = ImGui.GetItemRectMin();
                ImGui.GetWindowDrawList().AddText(
                    p + MsrImGuiStyle.FramePadding,
                    MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    "Hidden Net ID...");
            }

            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Join", MsrImGuiStyle.TonePrimary) || submitManual)
                TryConnectManualWireless(_manualNetworkIdInput);

            if (mode != MsrLaptopLinkMode.None)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Disconnect", MsrImGuiStyle.ToneDanger))
                {
                    _activeMotherboard.DisconnectLaptop();
                    _pinEntryInput = string.Empty;
                    _pinErrorText = string.Empty;
                    RefreshSnapshot(force: true);
                }
            }

            if (!string.IsNullOrEmpty(_laptopStatusBanner) && Time.unscaledTime < _laptopStatusExpireTime)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, _laptopStatusBanner);
            }
        }

        private void ConnectWirelessEndpoint(MsrWirelessEndpoint ep)
        {
            if (ep == null || ep.Firewall == null) return;
            _pinEntryInput = string.Empty;
            _pinErrorText = string.Empty;
            _authPromptFirewallId = ep.Firewall.ReferenceId;
            _activeMotherboard.BindWireless(ep.Firewall);
            _selectedRackId = 0;
            _selectedUnitId = 0;
            RefreshSnapshot(force: true);
        }

        private void TryConnectManualWireless(string rawId)
        {
            string query = (rawId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(query))
            {
                SetLaptopStatus("Enter a Network ID to join.");
                return;
            }

            if (MsrLaptopBridge.TryFindWirelessByNetworkId(
                    _activeMotherboard.GetHostWorldPosition(),
                    query,
                    MsrLaptopBridge.WirelessRangeMeters,
                    out MsrWirelessEndpoint match))
            {
                _manualNetworkIdInput = string.Empty;
                _laptopStatusBanner = string.Empty;
                ConnectWirelessEndpoint(match);
            }
            else
            {
                SetLaptopStatus($"No wireless Firewall '{query}' within {MsrLaptopBridge.WirelessRangeMeters:F0}m.");
            }
        }

        private void DrawLaptopConnectionHub()
        {
            float availW = ImGui.GetContentRegionAvail().x;
            float leftW = Mathf.Max(420f, availW * 0.56f);

            if (ImGui.BeginChild("##WifiListPane", new Vector2(leftW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader(
                    $"WIRELESS NETWORKS ({_wirelessEndpoints.Count})",
                    $"Range: {MsrLaptopBridge.WirelessRangeMeters:F0} m",
                    MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                if (_wirelessEndpoints.Count == 0)
                {
                    MsrImGuiWidgets.InfoBox(
                        "NoWifiInfo",
                        "No visible Firewall wireless beacons detected in range",
                        "To enable wireless roaming on a datacenter:\n" +
                        "  1. Plug a Hot-Swap Firewall & Mgmt Module into any 1U Modular Network Chassis.\n" +
                        "  2. Power on the host 12U Server Rack.\n" +
                        "  3. Open the Security tab on a wired Desktop Computer to set your Network ID & PIN.\n\n" +
                        "If your target network has Stealth (Hide Network ID) enabled, type its exact ID on the right.",
                        MsrImGuiStyle.StatusWarn,
                        badgeText: "SCANNING",
                        drawFooter: () =>
                        {
                            if (MsrImGuiWidgets.Button("Rescan Wireless", MsrImGuiStyle.TonePrimary))
                                RefreshWirelessScan(force: true);
                        });
                }
                else
                {
                    for (int i = 0; i < _wirelessEndpoints.Count; i++)
                    {
                        MsrWirelessEndpoint ep = _wirelessEndpoints[i];
                        bool hasSavedKey = ep.HasPin && _activeMotherboard.IsAuthorizedFor(ep.Firewall);
                        Vector4 dotCol = !ep.HasPin ? MsrImGuiStyle.StatusOk
                                       : hasSavedKey ? MsrImGuiStyle.AccentCyan
                                       : MsrImGuiStyle.StatusWarn;
                        string rightTag = !ep.HasPin ? "OPEN"
                                        : hasSavedKey ? "SAVED KEY"
                                        : "PIN LOCKED";
                        string sub = $"{ep.DistanceMeters:F1}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m  ·  {ep.RackCount} Rack(s)  ·  Host: {ep.HostRack.DisplayName}";

                        if (MsrImGuiWidgets.SelectableCard(
                                $"wifi_{ep.Firewall.ReferenceId}",
                                ep.NetworkId,
                                sub,
                                dotCol,
                                selected: false,
                                rightTag: rightTag,
                                rightTagColor: dotCol))
                        {
                            ConnectWirelessEndpoint(ep);
                        }
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            if (ImGui.BeginChild("##LaptopToolsPane", Vector2.zero, true))
            {
                MsrImGuiWidgets.InfoBox(
                    "StealthJoinBox",
                    "Join Hidden (Stealth) Network",
                    "Networks with 'Hide Network ID' enabled do not appear in wireless scans. Enter the exact Network ID while within 35 m:",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "STEALTH",
                    drawFooter: () =>
                    {
                        float joinBtnW = MsrImGuiWidgets.MeasureButtonWidth("Connect");
                        ImGui.SetNextItemWidth(Mathf.Max(140f, ImGui.GetContentRegionAvail().x - joinBtnW - MsrImGuiStyle.ItemSpacing.x));
                        bool enterJoin = ImGui.InputText("##HiddenNetInputHub", ref _manualNetworkIdInput, 24, ImGuiInputTextFlags.EnterReturnsTrue);
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Connect", MsrImGuiStyle.TonePrimary) || enterJoin)
                            TryConnectManualWireless(_manualNetworkIdInput);

                        if (!string.IsNullOrEmpty(_laptopStatusBanner) && Time.unscaledTime < _laptopStatusExpireTime)
                        {
                            ImGui.Spacing();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, _laptopStatusBanner);
                        }
                    });

                ImGui.Spacing();

                MsrImGuiWidgets.InfoBox(
                    "DirectTapInfoBox",
                    "Direct Crash-Cart Tap (Physical)",
                    "Need to troubleshoot a rack without wireless or with a broken Data Cable? Close this window and Left-Click any 12U Server Rack or mounted Server while holding this powered Laptop. You will tap directly into that rack's Data Cable network (or local single-rack mode if unwired) and jump straight to the server you clicked.",
                    MsrImGuiStyle.AccentCyan,
                    badgeText: "DIRECT TAP");

                ImGui.Spacing();

                MsrImGuiWidgets.InfoBox(
                    "SavedKeysBox",
                    $"Saved Laptop Credentials: {_activeMotherboard.SavedCredentialCount}",
                    "Authenticated Firewall PIN tokens are stored on this Laptop's Rack Control Motherboard and survive Save/Load until rotated or revoked.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: _activeMotherboard.SavedCredentialCount > 0 ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("Forget All Saved PINs", MsrImGuiStyle.ToneDanger))
                        {
                            _activeMotherboard.ClearSavedCredentials();
                            SetLaptopStatus("Cleared all saved Laptop PIN tokens.");
                        }
                    }) : null);
            }
            ImGui.EndChild();
        }

        private void DrawLaptopSignalLostView()
        {
            ImGui.Spacing();
            float cardW = Mathf.Min(600f, ImGui.GetContentRegionAvail().x - 40f);
            ImGui.SetCursorPosX(Mathf.Max(12f, (ImGui.GetContentRegionAvail().x - cardW) * 0.5f));

            if (ImGui.BeginChild("##SignalLostWrap", new Vector2(cardW, 0f), false))
            {
                MsrImGuiWidgets.InfoBox(
                    "SignalLostInfo",
                    $"Network: {_snapshot.NetworkName}",
                    string.IsNullOrEmpty(_activeMotherboard.LaptopLinkWarning)
                        ? "Lost wireless connection to the Firewall Module."
                        : _activeMotherboard.LaptopLinkWarning,
                    MsrImGuiStyle.StatusErr,
                    badgeText: "WIRELESS SIGNAL LOST",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Back to Network Scanner", MsrImGuiStyle.ToneOrange))
                        {
                            _activeMotherboard.DisconnectLaptop();
                            RefreshWirelessScan(force: true);
                            RefreshSnapshot(force: true);
                        }
                    });
            }
            ImGui.EndChild();
        }

        private void DrawFirewallPinAuthGate(MsrFirewallModuleItem fw)
        {
            if (fw == null) return;
            if (_authPromptFirewallId != fw.ReferenceId)
            {
                _authPromptFirewallId = fw.ReferenceId;
                _pinEntryInput = string.Empty;
                _pinErrorText = string.Empty;
            }

            ImGui.Spacing();
            float cardW = Mathf.Min(560f, ImGui.GetContentRegionAvail().x - 40f);
            ImGui.SetCursorPosX(Mathf.Max(12f, (ImGui.GetContentRegionAvail().x - cardW) * 0.5f));

            if (ImGui.BeginChild("##AuthGateWrap", new Vector2(cardW, 0f), false))
            {
                string linkInfo = _activeMotherboard.ActiveLaptopMode == MsrLaptopLinkMode.DirectTap
                    ? "Link: Direct Crash-Cart Tap"
                    : $"Link: Wireless ({_activeMotherboard.LastWirelessDistance:F1}m / {MsrLaptopBridge.WirelessRangeMeters:F0}m)";

                MsrImGuiWidgets.InfoBox(
                    "PinAuthBox",
                    $"Network ID: {fw.MgmtNetworkId}",
                    $"{linkInfo}\n\nEnter the Network Access PIN configured on this datacenter's Hot-Swap Firewall Module. Once authenticated, this Laptop remembers the token across saves until the PIN is rotated or revoked.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "PIN REQUIRED",
                    drawFooter: () =>
                    {
                        ImGuiInputTextFlags pinFlags = ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CharsNoBlank;
                        if (!_showPinEntry) pinFlags |= ImGuiInputTextFlags.Password;

                        ImGui.SetNextItemWidth(220f);
                        bool pressedEnter = ImGui.InputText("##FirewallPinInput", ref _pinEntryInput, 8, pinFlags);
                        ImGui.SameLine();
                        ImGui.Checkbox("Show PIN", ref _showPinEntry);

                        ImGui.Spacing();
                        if (ControlButton("Authenticate", MsrImGuiStyle.ToneOrange) || (pressedEnter && !_viewOnly))
                        {
                            if (_activeMotherboard.TryAuthenticateLaptop(fw, _pinEntryInput))
                            {
                                _pinEntryInput = string.Empty;
                                _pinErrorText = string.Empty;
                                RefreshSnapshot(force: true);
                            }
                            else
                            {
                                _pinErrorText = "Access denied — invalid Network PIN.";
                                _pinEntryInput = string.Empty;
                            }
                        }

                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Cancel / Disconnect", MsrImGuiStyle.ToneDark))
                        {
                            _pinEntryInput = string.Empty;
                            _pinErrorText = string.Empty;
                            _activeMotherboard.DisconnectLaptop();
                            RefreshSnapshot(force: true);
                        }

                        if (!string.IsNullOrEmpty(_pinErrorText))
                        {
                            ImGui.Spacing();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, _pinErrorText);
                        }
                    });
            }
            ImGui.EndChild();
        }

        // =====================================================================
        // TAB 1: OVERVIEW (KPI Strip + Search + Dark Zebra Table + Live Temps!)
        // =====================================================================
        private void DrawOverviewTab()
        {
            string wanSummary = _snapshot.TotalWanBandwidthGbps > 0f
                ? $"{MsrHardwareSpecs.FormatBandwidthGbps(_snapshot.TotalWanBandwidthGbps)} · {_snapshot.BestWanLatencyMs}ms"
                : "No WAN Uplink";
            string lanSummary = _snapshot.LanCapacityShortfall
                ? $"LAN {_snapshot.ManagedServers}/{_snapshot.TotalLanMaxServers} OVER!"
                : $"LAN {_snapshot.ManagedServers}/{_snapshot.TotalLanMaxServers} Srv · {MsrHardwareSpecs.FormatSecurityLevelShort(_snapshot.SecurityLevel)}";

            string pwrSub = _snapshot.EnvFaultRacks > 0
                ? $"{_snapshot.EnvFaultRacks} RACK ENV FAULT!"
                : _snapshot.ThermalShutdownRacks > 0
                    ? $"{_snapshot.ThermalShutdownRacks} RACK OVERHEAT!"
                    : _snapshot.ThrottlingRacks > 0
                        ? $"{_snapshot.ThrottlingRacks} throttling · Peak {MsrHardwareSpecs.FormatPower(_snapshot.TotalPeakWatts)}"
                        : _snapshot.UnpoweredRacks > 0
                            ? $"{_snapshot.UnpoweredRacks} rack(s) no power"
                            : $"Peak {MsrHardwareSpecs.FormatPower(_snapshot.TotalPeakWatts)} · Max {_snapshot.MaxRackTempC:F0}°C";

            Vector4 pwrAccent = (_snapshot.EnvFaultRacks > 0 || _snapshot.ThermalShutdownRacks > 0 || _snapshot.UnpoweredRacks > 0) ? MsrImGuiStyle.StatusErr
                              : (_snapshot.ThrottlingRacks > 0 || _snapshot.WarmRacks > 0) ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("RACKS ONLINE", $"{_snapshot.OnlineRacks} / {_snapshot.TotalRacks}",
                    $"{_snapshot.UsedU}/{_snapshot.TotalU} U · Max {_snapshot.MaxRackTempC:F0}°C", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("COMPUTE POOL", $"{_snapshot.TotalCpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(_snapshot.TotalCpuMhz)}",
                    $"{MsrHardwareSpecs.FormatCapacityGb(_snapshot.TotalRamGb)} RAM · {_snapshot.TotalGpuTflops:F0} TF ({_snapshot.ComputeServers} Srv)", MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("STORAGE SAN", $"{MsrHardwareSpecs.FormatStorageTb(_snapshot.TotalStorageTb)} · {_snapshot.TotalStorageThroughputGbps:F0} GB/s",
                    $"{_snapshot.StorageServers} Server(s) · {_snapshot.TotalSsds} SSDs", MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("NETWORK FABRIC", wanSummary,
                    lanSummary, _snapshot.LanCapacityShortfall ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitNetwork),
                new MsrKpiItem("ACTIVE POWER", MsrHardwareSpecs.FormatPower(_snapshot.TotalWatts),
                    pwrSub, pwrAccent));

            ImGui.Spacing();

            // Filter + Batch Power Controls
            MsrImGuiWidgets.SearchInput("OverviewRackFilter", ref _rackFilter, "Filter racks or groups...", width: 290f);

            if (_snapshot.Racks.Count > 0)
            {
                ImGui.SameLine();
                if (ControlButton("All Power ON", MsrImGuiStyle.ToneOk))
                {
                    for (int i = 0; i < _snapshot.Racks.Count; i++)
                    {
                        var r = _snapshot.Racks[i];
                        if (r.IsCompleted && !r.IsOn) MsrNetworkSnapshot.ToggleRackPower(r.RackRef, _activeMotherboard);
                    }
                    RefreshSnapshot(force: true);
                }
                ImGui.SameLine();
                if (ControlButton("All Power OFF", MsrImGuiStyle.ToneDanger))
                {
                    for (int i = 0; i < _snapshot.Racks.Count; i++)
                    {
                        var r = _snapshot.Racks[i];
                        if (r.IsCompleted && r.IsOn) MsrNetworkSnapshot.ToggleRackPower(r.RackRef, _activeMotherboard);
                    }
                    RefreshSnapshot(force: true);
                }
            }

            ImGui.Spacing();

            if (_snapshot.Racks.Count == 0)
            {
                DrawNoRacksNotice();
                return;
            }

            // Dynamically measure fixed column widths from actual live Stationeers font + scrollbar metrics!
            ImGuiStylePtr st = ImGui.GetStyle();
            float colStatusW   = Mathf.Max(108f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float colSlotsW    = Mathf.Max(148f, ImGui.CalcTextSize("12 / 12 U").x + 52f);
            float colTempW     = Mathf.Max(92f, ImGui.CalcTextSize("99.9°C").x + st.CellPadding.x * 2f + 10f);
            float colPowerW    = Mathf.Max(102f, ImGui.CalcTextSize("99.99 kW").x + st.CellPadding.x * 2f + 10f);
            float pwrBtnW      = Mathf.Max(MsrImGuiWidgets.MeasureButtonWidth("Pwr OFF"), MsrImGuiWidgets.MeasureButtonWidth("Pwr ON"));
            float inspectBtnW  = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            // Reserve ScrollbarSize on the rightmost column so ScrollY's vertical scrollbar NEVER clips Inspect!
            float colControlsW = pwrBtnW + st.ItemSpacing.x + inspectBtnW + st.CellPadding.x * 2f + st.ScrollbarSize + 14f;

            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

            if (ImGui.BeginTable("##RacksOverviewTable", 7, tblFlags))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Rack Name", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("U-Slots", ImGuiTableColumnFlags.WidthFixed, colSlotsW);
                ImGui.TableSetupColumn("Installed Servers", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                ImGui.TableSetupColumn("Temp", ImGuiTableColumnFlags.WidthFixed, colTempW);
                ImGui.TableSetupColumn("Power", ImGuiTableColumnFlags.WidthFixed, colPowerW);
                ImGui.TableSetupColumn("Controls", ImGuiTableColumnFlags.WidthFixed, colControlsW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);

                for (int i = 0; i < _snapshot.Racks.Count; i++)
                {
                    MsrRackSnapshot rack = _snapshot.Racks[i];
                    if (!RackMatchesFilter(rack, _rackFilter))
                        continue;

                    ImGui.PushID((int)(rack.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    // Col 0: Status Pill
                    ImGui.TableSetColumnIndex(0);
                    (string stTxt, Vector4 stCol) = GetRackStatus(rack);
                    MsrImGuiWidgets.Badge(stTxt, stCol);

                    // Col 1: Rack Name
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                        MsrImGuiWidgets.TruncateToWidth(rack.DisplayName, ImGui.GetContentRegionAvail().x));
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        DrawRackHoverTooltip(rack);

                    // Col 2: Crisp Vector U-Slot Usage Bar
                    ImGui.TableSetColumnIndex(2);
                    Vector4 barCol = rack.UsedU >= 12 ? MsrImGuiStyle.AccentCyan
                                   : rack.UsedU > 0 ? MsrImGuiStyle.TonePrimary.Hover
                                   : MsrImGuiStyle.StatusOff;
                    MsrImGuiWidgets.UsageBar(rack.UsedU / 12f, $"{rack.UsedU} / 12 U", barCol);

                    // Col 3: Server Breakdown
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                        MsrImGuiWidgets.TruncateToWidth(FormatRackServerSummary(rack), ImGui.GetContentRegionAvail().x));
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        DrawRackHoverTooltip(rack);

                    // Col 4: Live Chassis Temperature
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(GetThermalColor(rack.ThermalStatus), $"{rack.ChassisTempC:F1}°C");

                    // Col 5: Watts
                    ImGui.TableSetColumnIndex(5);
                    MsrImGuiWidgets.TextColored(rack.IsOnline ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        MsrHardwareSpecs.FormatPower(rack.Watts));

                    // Col 6: Power Toggle + Inspect (Auto-Measured, Zero Clipping!)
                    ImGui.TableSetColumnIndex(6);
                    if (rack.IsCompleted)
                    {
                        bool isOn = rack.IsOn;
                        if (ControlButton(isOn ? "Pwr OFF" : "Pwr ON",
                                isOn ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneOk, minWidth: pwrBtnW))
                        {
                            MsrNetworkSnapshot.ToggleRackPower(rack.RackRef, _activeMotherboard);
                            RefreshSnapshot(force: true);
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge("FRAME", MsrImGuiStyle.StatusWarn);
                    }

                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectBtnW))
                    {
                        _selectedRackId = rack.ReferenceId;
                        _selectedUnitId = 0;
                        _activeTab = ConsoleTab.RacksAndServers;
                        EnsureValidSelections();
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        // =====================================================================
        // TAB 2: RACKS & SERVERS (Responsive 3-Pane Split + Crisp 12U Elevation!)
        // =====================================================================
        private void DrawRacksAndServersTab()
        {
            if (_snapshot.Racks.Count == 0)
            {
                DrawNoRacksNotice();
                return;
            }

            MsrRackSnapshot selRack = FindRack(_selectedRackId) ?? _snapshot.Racks[0];
            MsrUnitSnapshot selUnit = FindUnit(selRack, _selectedUnitId);

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minRackW = Mathf.Ceil(ImGui.CalcTextSize("CUST-Storage-01  -34°C").x + 68f);
            float minElevW = Mathf.Ceil(ImGui.CalcTextSize("U11  2U Compute Server  14/14").x + 86f);
            float maxCombinedLeft = Mathf.Max(460f, Mathf.Floor(totalAvailW * 0.54f));

            float rackListW  = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.20f), minRackW, Mathf.Max(minRackW + 80f, Mathf.Floor(totalAvailW * 0.24f)));
            float elevationW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.25f), minElevW, Mathf.Max(minElevW + 100f, Mathf.Floor(totalAvailW * 0.30f)));
            if (rackListW + elevationW > maxCombinedLeft)
            {
                float scale = maxCombinedLeft / (rackListW + elevationW);
                rackListW = Mathf.Floor(rackListW * scale);
                elevationW = Mathf.Floor(elevationW * scale);
            }

            // --- PANE 1: Rack Selector List (Flat or Grouped by Server Cluster) ---
            if (ImGui.BeginChild("##RackListPane", new Vector2(rackListW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader($"RACKS ({_snapshot.Racks.Count})", _racksListGrouped ? "By Group" : "All");
                ImGui.Spacing();

                float halfBtnW = Mathf.Max(60f, Mathf.Floor((ImGui.GetContentRegionAvail().x - ImGui.GetStyle().ItemSpacing.x) * 0.5f));
                if (MsrImGuiWidgets.Button("Flat##RackViewFlat", !_racksListGrouped ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: halfBtnW))
                    _racksListGrouped = false;
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Grouped##RackViewGrouped", _racksListGrouped ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: halfBtnW))
                    _racksListGrouped = true;

                ImGui.Spacing();

                if (!_racksListGrouped)
                {
                    for (int i = 0; i < _snapshot.Racks.Count; i++)
                        DrawRackListCard(_snapshot.Racks[i], ref selRack, ref selUnit, hideGroupInRow2: false);
                }
                else
                {
                    DrawGroupedRackList(ref selRack, ref selUnit);
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Interactive Vector 12U Front Rack Elevation Diagram ---
            if (ImGui.BeginChild("##ElevationPane", new Vector2(elevationW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader("12U RACK ELEVATION", "click to inspect");
                ImGui.Spacing();

                float lineH = MsrImGuiWidgets.LineHeight;
                float railW = Mathf.Ceil(ImGui.CalcTextSize("U11").x + 14f);
                float slotGap = 4f;
                float availH = ImGui.GetContentRegionAvail().y;
                float minUnitH = Mathf.Ceil(lineH * 1.85f);
                float fittedUnitH = Mathf.Floor((availH - slotGap * 11f - 4f) / 12f);
                float unitH = Mathf.Clamp(fittedUnitH, minUnitH, Mathf.Ceil(lineH * 3.1f));

                for (int u = RackSpecs.TotalUnits - 1; u >= 0; u--)
                {
                    MsrUnitSnapshot unit = selRack.UnitByU[u];
                    if (unit != null)
                    {
                        int topU = unit.BottomU + unit.SpanU - 1;
                        if (u != topU) continue;

                        float blockH = unit.SpanU >= 2 ? (unitH * 2f + slotGap) : unitH;
                        bool isSel = selUnit != null && selUnit.ReferenceId == unit.ReferenceId;
                        if (DrawElevationUnitBlock(unit, railW, blockH, lineH, isSel, selRack.IsOnline && !selRack.IsHalted))
                        {
                            _selectedUnitId = unit.ReferenceId;
                            selUnit = unit;
                        }
                    }
                    else
                    {
                        DrawElevationEmptySlot(u, railW, unitH, lineH);
                    }
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 3: Live Rack Controls + Selected Server Hardware Inspector ---
            if (ImGui.BeginChild("##InspectorPane", Vector2.zero, true))
            {
                DrawRackControlHeader(selRack);
                ImGui.Separator();
                ImGui.Spacing();

                if (selUnit == null)
                {
                    MsrImGuiWidgets.InfoBox(
                        "EmptyRackInspectorInfo",
                        "No server selected or rack is empty",
                        "Mount 2U Compute Servers, 2U Storage Servers, or 1U Modular Network Chassis onto this rack's U-rails, then click any block in the 12U Elevation diagram to inspect every installed CPU, RAM DIMM, GPU, SSD, LAN/WAN, and Firewall module.",
                        MsrImGuiStyle.TextSecondary);
                }
                else
                {
                    DrawUnitHardwareInspector(selRack, selUnit);
                }
            }
            ImGui.EndChild();
        }

        private void DrawRackListCard(MsrRackSnapshot r, ref MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit, bool hideGroupInRow2)
        {
            bool isSel = r.ReferenceId == selRack.ReferenceId;
            (_, Vector4 dotCol) = GetRackStatus(r);

            // Row 1 right tag already shows live status/temp, so Row 2 shows U-slots, Power & fault/cluster cleanly
            string row2Extra = string.Empty;
            if (!r.IsCompleted) row2Extra = "  ·  Build";
            else if (!r.IsOn) row2Extra = "  ·  OFF";
            else if (r.HasPowerFault) row2Extra = "  ·  No Pwr";
            else if (!r.IsInSealedRoom) row2Extra = "  ·  Outdoors!";
            else if (r.IsLowPressureShutdown) row2Extra = $"  ·  {r.AmbientPressureKpa:F0} kPa!";
            else if (r.ThermalStatus == MsrThermalStatus.Throttling) row2Extra = "  ·  Throttle";
            else if (!hideGroupInRow2)
            {
                string grpState = DescribeRackGroupState(r);
                if (!string.IsNullOrEmpty(grpState) && grpState != "UNASSIGNED" && grpState != "MIXED GROUPS")
                    row2Extra = $"  ·  {grpState}";
                else if (grpState == "MIXED GROUPS")
                    row2Extra = "  ·  Mixed";
                else if (CountGroupableServers(r) == 0 && r.Specs.NetworkChassisCount > 0)
                    row2Extra = "  ·  Network";
            }

            string rightTag = (r.IsOnline && !r.IsInSealedRoom) ? "NO ROOM"
                            : (r.IsOnline && r.IsLowPressureShutdown) ? "LOW AIR"
                            : r.IsThermalShutdown ? "HOT!"
                            : $"{r.ChassisTempC:F0}°C";

            if (MsrImGuiWidgets.SelectableCard(
                    $"rack_{r.ReferenceId}",
                    r.DisplayName,
                    $"{r.UsedU}/12 U  ·  {MsrHardwareSpecs.FormatPower(r.Watts)}{row2Extra}",
                    dotCol,
                    selected: isSel,
                    rightTag: rightTag,
                    rightTagColor: GetThermalColor(r.ThermalStatus),
                    drawHoverTooltip: () => DrawRackHoverTooltip(r)))
            {
                _selectedRackId = r.ReferenceId;
                _selectedUnitId = 0;
                EnsureValidSelections();
                selRack = r;
                selUnit = FindUnit(selRack, _selectedUnitId);
            }
        }

        private void DrawGroupedRackList(ref MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit)
        {
            var namedBuckets = new Dictionary<string, List<MsrRackSnapshot>>(StringComparer.OrdinalIgnoreCase);
            var mixedRacks = new List<MsrRackSnapshot>();
            var networkRacks = new List<MsrRackSnapshot>();
            var unassignedRacks = new List<MsrRackSnapshot>();

            for (int i = 0; i < _snapshot.Racks.Count; i++)
            {
                MsrRackSnapshot r = _snapshot.Racks[i];
                int groupable = CountGroupableServers(r);
                if (groupable == 0)
                {
                    if (r.Specs.NetworkChassisCount > 0) networkRacks.Add(r);
                    else unassignedRacks.Add(r);
                    continue;
                }

                string state = DescribeRackGroupState(r);
                if (state == "UNASSIGNED")
                    unassignedRacks.Add(r);
                else if (state == "MIXED GROUPS")
                    mixedRacks.Add(r);
                else
                {
                    if (!namedBuckets.TryGetValue(state, out var list))
                    {
                        list = new List<MsrRackSnapshot>();
                        namedBuckets[state] = list;
                    }
                    list.Add(r);
                }
            }

            // 1. Named Server Groups in snapshot order
            var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int g = 0; g < _snapshot.Groups.Count; g++)
            {
                string gName = _snapshot.Groups[g].GroupName;
                if (namedBuckets.TryGetValue(gName, out var list) && list.Count > 0)
                {
                    emitted.Add(gName);
                    DrawRackGroupBucket($"GRP:{gName}", gName, list, MsrImGuiStyle.AccentOrange, ref selRack, ref selUnit, hideGroupInRow2: true);
                }
            }
            foreach (var kv in namedBuckets)
            {
                if (!emitted.Contains(kv.Key) && kv.Value.Count > 0)
                    DrawRackGroupBucket($"GRP:{kv.Key}", kv.Key, kv.Value, MsrImGuiStyle.AccentOrange, ref selRack, ref selUnit, hideGroupInRow2: true);
            }

            // 2. Mixed-Group Racks
            if (mixedRacks.Count > 0)
                DrawRackGroupBucket("__MIXED__", "Mixed Groups", mixedRacks, MsrImGuiStyle.StatusWarn, ref selRack, ref selUnit, hideGroupInRow2: true);

            // 3. Dedicated Network / Shared Fabric Racks
            if (networkRacks.Count > 0)
                DrawRackGroupBucket("__NETWORK__", "Network / Shared", networkRacks, MsrImGuiStyle.UnitNetwork, ref selRack, ref selUnit, hideGroupInRow2: true);

            // 4. Unassigned / Empty Racks
            if (unassignedRacks.Count > 0)
                DrawRackGroupBucket("__UNASSIGNED__", "Unassigned", unassignedRacks, MsrImGuiStyle.TextSecondary, ref selRack, ref selUnit, hideGroupInRow2: true);
        }

        private void DrawRackGroupBucket(
            string bucketKey, string title, List<MsrRackSnapshot> racks, Vector4 accent,
            ref MsrRackSnapshot selRack, ref MsrUnitSnapshot selUnit, bool hideGroupInRow2)
        {
            float totalWatts = 0f;
            bool containsSel = false;
            for (int i = 0; i < racks.Count; i++)
            {
                totalWatts += racks[i].Watts;
                if (selRack != null && racks[i].ReferenceId == selRack.ReferenceId)
                    containsSel = true;
            }

            bool isCollapsed = _collapsedRackGroups.Contains(bucketKey);

            // Custom crash-safe collapsible header (zero printf risk, exact pixel truncation!)
            ImGui.PushID($"rkbkt_{bucketKey}");
            float w = ImGui.GetContentRegionAvail().x;
            float lineH = MsrImGuiWidgets.LineHeight;
            float h = Mathf.Ceil(lineH + 10f);
            Vector2 pos = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton("##RackBucketHdr", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.ChildBg;
            Vector4 bdr = (isCollapsed && containsSel) ? MsrImGuiStyle.AccentOrange
                        : hovered ? accent
                        : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bdr), 4f, (isCollapsed && containsSel) ? 1.5f : 1f);
            dl.AddRectFilled(pos + new Vector2(1f, 3f), pos + new Vector2(4.5f, h - 3f), MsrImGuiStyle.ToU32(accent), 2f);

            string rightTxt = $"{racks.Count} · {MsrHardwareSpecs.FormatPower(totalWatts)}";
            float rightW = ImGui.CalcTextSize(rightTxt).x;
            float ty = pos.y + Mathf.Floor((h - lineH) * 0.5f);
            string leftRaw = $"{(isCollapsed ? ">" : "v")}  {title}";
            float leftBudget = Mathf.Max(40f, w - 24f - rightW - 8f);
            dl.AddText(new Vector2(pos.x + 10f, ty), MsrImGuiStyle.ToU32(accent), MsrImGuiWidgets.TruncateToWidth(leftRaw, leftBudget));
            dl.AddText(new Vector2(pos.x + w - rightW - 8f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), rightTxt);
            ImGui.PopID();

            if (clicked)
            {
                if (isCollapsed) _collapsedRackGroups.Remove(bucketKey);
                else _collapsedRackGroups.Add(bucketKey);
                isCollapsed = !isCollapsed;
            }

            if (!isCollapsed)
            {
                for (int i = 0; i < racks.Count; i++)
                    DrawRackListCard(racks[i], ref selRack, ref selUnit, hideGroupInRow2);
                ImGui.Spacing();
            }
        }

        private bool DrawElevationUnitBlock(
            MsrUnitSnapshot unit, float railW, float blockH, float lineH, bool selected, bool rackOnline)
        {
            ImGui.PushID((int)(unit.ReferenceId & 0x7FFFFFFF));
            Vector2 pos = ImGui.GetCursorScreenPos();
            float totalW = ImGui.GetContentRegionAvail().x;

            bool clicked = ImGui.InvisibleButton("##UnitBlock", new Vector2(totalW, blockH));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 accent = MsrImGuiStyle.GetUnitVec(unit.Kind);

            // Left U-number rail column (guaranteed clear of boxMin.x!)
            if (unit.SpanU >= 2)
            {
                dl.AddText(pos + new Vector2(2f, 6f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), $"U{unit.BottomU + 1:00}");
                dl.AddText(pos + new Vector2(2f, blockH - lineH - 6f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), $"U{unit.BottomU:00}");
            }
            else
            {
                float uY = Mathf.Floor((blockH - lineH) * 0.5f);
                dl.AddText(pos + new Vector2(2f, uY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), $"U{unit.BottomU:00}");
            }

            // Server faceplate rectangle
            Vector2 boxMin = pos + new Vector2(railW, 0f);
            Vector2 boxMax = pos + new Vector2(totalW, blockH);
            float boxW = Mathf.Max(80f, boxMax.x - boxMin.x);

            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.CardBg;
            Vector4 border = selected ? MsrImGuiStyle.AccentOrange
                           : hovered ? accent
                           : MsrImGuiStyle.Border;

            dl.AddRectFilled(boxMin, boxMax, MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(boxMin, boxMax, MsrImGuiStyle.ToU32(border), 4f, selected ? 1.8f : 1f);
            dl.AddRectFilled(boxMin + new Vector2(1f, 3f), new Vector2(boxMin.x + 6f, boxMax.y - 3f), MsrImGuiStyle.ToU32(accent), 2f);

            float ledReserve = 12f;
            if (unit.Kind != MsrUnitKind.Blanking1U)
            {
                Vector4 ledCol = rackOnline ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusOff;
                dl.AddCircleFilled(new Vector2(boxMax.x - 11f, boxMin.y + 11f), 3.5f, MsrImGuiStyle.ToU32(ledCol), 10);
                ledReserve = 24f;
                if (unit.FirewallCount > 0)
                {
                    dl.AddCircleFilled(new Vector2(boxMax.x - 23f, boxMin.y + 11f), 3.5f, MsrImGuiStyle.ToU32(MsrImGuiStyle.StatusWarn), 10);
                    ledReserve = 36f;
                }
            }

            float textLeft = boxMin.x + 12f;
            float textRightEdge = boxMax.x - 10f;
            float titleBudget = Mathf.Max(40f, boxW - 20f - ledReserve);
            float rowContentW = Mathf.Max(40f, textRightEdge - textLeft);
            string summary = FormatUnitShortSummary(unit);

            if (unit.SpanU >= 2)
            {
                bool showThirdLine = blockH >= (lineH * 3.25f + 16f);
                if (showThirdLine)
                {
                    float y1 = boxMin.y + 6f;
                    float y2 = y1 + lineH + 3f;
                    float y3 = boxMax.y - lineH - 6f;

                    // Row 1: Server name + LEDs
                    dl.AddText(new Vector2(textLeft, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));

                    // Row 2: Hardware summary (left) + socket/capacity count (right-aligned, never collides with Group!)
                    string r2Right = unit.Kind == MsrUnitKind.Storage2U
                        ? MsrHardwareSpecs.FormatStorageTb(unit.Specs.StorageTb)
                        : $"{unit.PopulatedSlots}/{unit.TotalSlots}";
                    Vector4 r2RightCol = unit.PopulatedSlots >= unit.TotalSlots ? accent : MsrImGuiStyle.TextMuted;
                    float r2RightW = ImGui.CalcTextSize(r2Right).x;
                    float r2LeftBudget = Mathf.Max(40f, rowContentW - r2RightW - 10f);
                    dl.AddText(new Vector2(textLeft, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                        MsrImGuiWidgets.TruncateToWidth(summary, r2LeftBudget));
                    dl.AddText(new Vector2(textRightEdge - r2RightW, y2), MsrImGuiStyle.ToU32(r2RightCol), r2Right);

                    // Row 3: Assigned Server Group (left) + live VM/Load or SAN I/O indicator (right-aligned)
                    string r3Left = !string.IsNullOrEmpty(unit.GroupName) ? $"[{unit.GroupName}]" : "Unassigned";
                    Vector4 r3LeftCol = !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextMuted;

                    string r3Right = string.Empty;
                    Vector4 r3RightCol = MsrImGuiStyle.TextMuted;
                    if (unit.Kind == MsrUnitKind.Compute2U)
                    {
                        if (rackOnline)
                        {
                            List<MsrVmInstance> hosted = MsrHypervisorEngine.GetHostedVms(unit.ReferenceId);
                            int vmCnt = hosted != null ? hosted.Count : 0;
                            float uLoad = MsrHypervisorEngine.GetUnitLoad(unit.ReferenceId);
                            if (vmCnt > 0)
                            {
                                r3Right = $"{vmCnt} VM · {uLoad * 100f:F0}%";
                                r3RightCol = uLoad > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
                            }
                            else
                            {
                                r3Right = "Idle";
                            }
                        }
                        else
                        {
                            r3Right = "Offline";
                        }
                    }
                    else if (unit.Kind == MsrUnitKind.Storage2U && unit.Specs.StorageThroughputGbps > 0.01f)
                    {
                        r3Right = $"{unit.Specs.StorageThroughputGbps:F0} GB/s";
                        r3RightCol = rackOnline ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted;
                    }

                    if (!string.IsNullOrEmpty(r3Right))
                    {
                        float r3RightW = ImGui.CalcTextSize(r3Right).x;
                        float r3LeftBudget = Mathf.Max(40f, rowContentW - r3RightW - 10f);
                        dl.AddText(new Vector2(textLeft, y3), MsrImGuiStyle.ToU32(r3LeftCol),
                            MsrImGuiWidgets.TruncateToWidth(r3Left, r3LeftBudget));
                        dl.AddText(new Vector2(textRightEdge - r3RightW, y3), MsrImGuiStyle.ToU32(r3RightCol), r3Right);
                    }
                    else
                    {
                        dl.AddText(new Vector2(textLeft, y3), MsrImGuiStyle.ToU32(r3LeftCol),
                            MsrImGuiWidgets.TruncateToWidth(r3Left, rowContentW));
                    }
                }
                else
                {
                    // Compact 2-line centered layout when viewport is short (zero vertical collision!)
                    float blockTextH = lineH * 2f + 4f;
                    float y1 = boxMin.y + Mathf.Floor((blockH - blockTextH) * 0.5f);
                    float y2 = y1 + lineH + 4f;
                    dl.AddText(new Vector2(textLeft, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));
                    string r2Right = !string.IsNullOrEmpty(unit.GroupName)
                        ? $"[{unit.GroupName}]"
                        : $"{unit.PopulatedSlots}/{unit.TotalSlots}";
                    Vector4 r2RightCol = !string.IsNullOrEmpty(unit.GroupName) ? MsrImGuiStyle.AccentOrange : accent;
                    float r2RightW = ImGui.CalcTextSize(r2Right).x;
                    float r2LeftBudget = Mathf.Max(40f, rowContentW - r2RightW - 10f);
                    dl.AddText(new Vector2(textLeft, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary),
                        MsrImGuiWidgets.TruncateToWidth(summary, r2LeftBudget));
                    dl.AddText(new Vector2(textRightEdge - r2RightW, y2), MsrImGuiStyle.ToU32(r2RightCol),
                        MsrImGuiWidgets.TruncateToWidth(r2Right, Mathf.Max(40f, rowContentW * 0.55f)));
                }
            }
            else
            {
                float ty = boxMin.y + Mathf.Floor((blockH - lineH) * 0.5f);
                if (unit.Kind == MsrUnitKind.Network1U)
                {
                    float sumW = ImGui.CalcTextSize(summary).x;
                    float sumRightX = boxMax.x - ledReserve - 4f;
                    float nameBudget = sumRightX - sumW - 10f - textLeft;
                    if (nameBudget >= 70f)
                    {
                        dl.AddText(new Vector2(textLeft, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, nameBudget));
                        dl.AddText(new Vector2(sumRightX - sumW, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), summary);
                    }
                    else
                    {
                        dl.AddText(new Vector2(textLeft, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary),
                            MsrImGuiWidgets.TruncateToWidth($"{unit.DisplayName} ({summary})", titleBudget));
                    }
                }
                else
                {
                    dl.AddText(new Vector2(textLeft, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, titleBudget));
                }
            }

            if (hovered && Cursor.visible)
                DrawUnitHoverTooltip(unit);

            ImGui.PopID();
            return clicked;
        }

        private static void DrawElevationEmptySlot(int uIndex, float railW, float unitH, float lineH)
        {
            Vector2 pos = ImGui.GetCursorScreenPos();
            float totalW = ImGui.GetContentRegionAvail().x;
            float ty = Mathf.Floor((unitH - lineH) * 0.5f);

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddText(pos + new Vector2(2f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), $"U{uIndex:00}");

            Vector2 boxMin = pos + new Vector2(railW, 0f);
            Vector2 boxMax = pos + new Vector2(totalW, unitH);
            dl.AddRectFilled(boxMin, boxMax, MsrImGuiStyle.ToU32(new Vector4(0.068f, 0.076f, 0.088f, 0.78f)), 3f);
            dl.AddRect(boxMin, boxMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.45f), 3f, 1f);
            dl.AddText(boxMin + new Vector2(12f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), "— empty 1U —");

            ImGui.Dummy(new Vector2(totalW, unitH));
        }

        private void DrawRackControlHeader(MsrRackSnapshot rack)
        {
            (string stTxt, Vector4 stCol) = GetRackStatus(rack);
            ImGuiStylePtr st = ImGui.GetStyle();
            string pwrLabel = rack.IsOn ? "Turn Rack OFF" : "Turn Rack ON";
            float pwrBtnW = rack.IsCompleted ? MsrImGuiWidgets.MeasureButtonWidth(pwrLabel) : 0f;

            if (rack.RackRef != null && _renamingTargetId == rack.RackRef.ReferenceId)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, "Rename Rack:");
                ImGui.SameLine();
                if (_renameFocusPending)
                {
                    ImGui.SetKeyboardFocusHere();
                    _renameFocusPending = false;
                }
                ImGui.SetNextItemWidth(Mathf.Clamp(MsrImGuiWidgets.LineHeight * 16f, 240f, 420f));
                bool enterSave = ImGui.InputText("##RenameRackInput", ref _renameBuffer, 32, ImGuiInputTextFlags.EnterReturnsTrue);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Save##SaveRackName", MsrImGuiStyle.ToneOk) || enterSave)
                    CommitRename(rack.RackRef);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Cancel##CancelRackName", MsrImGuiStyle.ToneDark))
                    CancelRename();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Leave blank and click Save to restore default name. Updates physical rack nameplate immediately.");
            }
            else
            {
                bool locatingThisRack = MsrLocateBeacon.IsTargetRack(rack.ReferenceId) && MsrLocateBeacon.TargetUnitRefId == 0L;
                string locateLbl = locatingThisRack ? "Stop Locate" : "Locate";
                float locateBtnW = MsrImGuiWidgets.MeasureButtonWidth(locateLbl);
                float renameBtnW = MsrImGuiWidgets.MeasureButtonWidth("Rename");
                float rightControlsW = locateBtnW + st.ItemSpacing.x + renameBtnW + (rack.IsCompleted ? (st.ItemSpacing.x + pwrBtnW) : 0f) + 6f;
                float badgeW = MsrImGuiWidgets.MeasureBadgeWidth(stTxt);
                float availW = ImGui.GetContentRegionAvail().x;
                float nameBudget = Mathf.Max(80f, availW - badgeW - rightControlsW - 24f);

                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, MsrImGuiWidgets.TruncateToWidth(rack.DisplayName, nameBudget));
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(stTxt, stCol);

                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightControlsW);

                if (MsrImGuiWidgets.Button($"{locateLbl}##RackLocateBtn", locatingThisRack ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                {
                    if (locatingThisRack) MsrLocateBeacon.Stop();
                    else MsrLocateBeacon.StartLocateRack(rack.ReferenceId, rack.DisplayName);
                }

                ImGui.SameLine();
                if (ControlButton("Rename##RackRenameBtn", MsrImGuiStyle.ToneDark))
                    StartRename(rack.RackRef);

                if (rack.IsCompleted)
                {
                    ImGui.SameLine();
                    if (ControlButton(pwrLabel, rack.IsOn ? MsrImGuiStyle.ToneDanger : MsrImGuiStyle.ToneOk))
                    {
                        MsrNetworkSnapshot.ToggleRackPower(rack.RackRef, _activeMotherboard);
                        RefreshSnapshot(force: true);
                    }
                }
            }

            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                $"{rack.UsedU}/12 U   ·   Power: {MsrHardwareSpecs.FormatPower(rack.Watts)} (Peak {MsrHardwareSpecs.FormatPower(rack.PeakWatts)})   ·   {(rack.IsOnline ? "Grid OK" : rack.HasPowerFault ? "No Grid Power" : "Standby")}");

            string airNote;
            if (!rack.IsInSealedRoom)
                airNote = $"OUTDOORS / UNSEALED ({rack.AmbientPressureKpa:F0} kPa) — Must be inside a sealed Room! (Servers Halted)";
            else if (rack.IsLowPressureShutdown)
                airNote = $"LOW PRESSURE ({rack.AmbientPressureKpa:F1} kPa < {MsrRackThermalState.MinOperatingPressureKpa:F0} kPa min) — Pressurize room >= {MsrRackThermalState.PressureRecoveryKpa:F0} kPa! (Servers Halted)";
            else if (rack.AmbientPressureKpa < MsrRackThermalState.LowPressureWarnKpa)
                airNote = $"Thin Air {rack.AmbientTempC:F1}°C @ {rack.AmbientPressureKpa:F0} kPa ({rack.ConvectionEfficiency * 100f:F0}% cooling — pressurize to 80+ kPa!)";
            else if (rack.AmbientPressureKpa < MsrRackThermalState.FullConvectionKpa)
                airNote = $"Reduced Air {rack.AmbientTempC:F1}°C @ {rack.AmbientPressureKpa:F0} kPa ({rack.ConvectionEfficiency * 100f:F0}% cooling)";
            else
                airNote = $"Sealed Room {rack.AmbientTempC:F1}°C @ {rack.AmbientPressureKpa:F0} kPa (100% cooling)";

            string perfNote = rack.ThermalStatus == MsrThermalStatus.Throttling
                ? $"   ·   THROTTLED ({rack.PerformanceScale * 100f:F0}%)"
                : rack.IsThermalShutdown ? "   ·   THERMAL SHUTDOWN (cool below 60°C)" : string.Empty;
            Vector4 envCol = (!rack.IsInSealedRoom || rack.IsLowPressureShutdown) ? MsrImGuiStyle.StatusErr
                           : (rack.AmbientPressureKpa < MsrRackThermalState.LowPressureWarnKpa && rack.ThermalStatus == MsrThermalStatus.Nominal) ? MsrImGuiStyle.StatusWarn
                           : GetThermalColor(rack.ThermalStatus);
            ImGui.PushTextWrapPos(0f);
            MsrImGuiWidgets.TextColored(envCol, $"Chassis: {rack.ChassisTempC:F1}°C   ·   {airNote}{perfNote}");
            ImGui.PopTextWrapPos();

            int groupableCount = CountGroupableServers(rack);
            if (groupableCount > 0)
            {
                string rackGrpState = DescribeRackGroupState(rack);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Rack Cluster:");
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(rackGrpState,
                    rackGrpState == "UNASSIGNED" ? MsrImGuiStyle.StatusOff
                    : rackGrpState == "MIXED GROUPS" ? MsrImGuiStyle.StatusWarn
                    : MsrImGuiStyle.AccentOrange);

                if (!_viewOnly && _snapshot.Groups.Count > 0)
                {
                    ImGui.SameLine();
                    const string assignRackLabel = "Assign Rack to Group...";
                    float rackComboW = MsrImGuiWidgets.MeasureComboWidth(assignRackLabel, minWidth: 220f,
                        maxWidth: Mathf.Max(220f, ImGui.GetContentRegionAvail().x - 4f));
                    ImGui.SetNextItemWidth(rackComboW);
                    if (ImGui.BeginCombo("##RackBulkGroupCombo", assignRackLabel))
                    {
                        for (int g = 0; g < _snapshot.Groups.Count; g++)
                        {
                            string gName = _snapshot.Groups[g].GroupName;
                            bool isAll = string.Equals(rackGrpState, gName, StringComparison.OrdinalIgnoreCase);
                            if (ImGui.Selectable($"{gName}##rgrp_{g}", isAll))
                            {
                                _activeMotherboard.SendSetRackGroup(rack.RackRef, gName);
                                RefreshSnapshot(force: true);
                            }
                        }
                        ImGui.Separator();
                        if (ImGui.Selectable("(Unassign All in Rack)##rgrp_clear", rackGrpState == "UNASSIGNED"))
                        {
                            _activeMotherboard.SendSetRackGroup(rack.RackRef, string.Empty);
                            RefreshSnapshot(force: true);
                        }
                        ImGui.EndCombo();
                    }
                }
            }
        }

        private void DrawUnitHardwareInspector(MsrRackSnapshot parentRack, MsrUnitSnapshot unit)
        {
            Vector4 accent = MsrImGuiStyle.GetUnitVec(unit.Kind);
            string posStr = unit.SpanU >= 2 ? $"U{unit.BottomU:00}–U{unit.BottomU + 1:00}" : $"U{unit.BottomU:00}";
            bool canRenameUnit = unit.UnitRef != null && unit.Kind != MsrUnitKind.Blanking1U;

            if (canRenameUnit && _renamingTargetId == unit.UnitRef.ReferenceId)
            {
                MsrImGuiWidgets.TextColored(accent, "Rename Server:");
                ImGui.SameLine();
                if (_renameFocusPending)
                {
                    ImGui.SetKeyboardFocusHere();
                    _renameFocusPending = false;
                }
                ImGui.SetNextItemWidth(Mathf.Clamp(MsrImGuiWidgets.LineHeight * 16f, 240f, 420f));
                bool enterSave = ImGui.InputText("##RenameUnitInput", ref _renameBuffer, 32, ImGuiInputTextFlags.EnterReturnsTrue);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Save##SaveUnitName", MsrImGuiStyle.ToneOk) || enterSave)
                    CommitRename(unit.UnitRef);
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Cancel##CancelUnitName", MsrImGuiStyle.ToneDark))
                    CancelRename();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Leave blank and click Save to restore default name. Updates physical server nameplate immediately.");
            }
            else
            {
                ImGuiStylePtr st = ImGui.GetStyle();
                string posBadge = $"{unit.SpanU}U  @  {posStr}";
                float badgeW = MsrImGuiWidgets.MeasureBadgeWidth(posBadge);
                bool locatingUnit = MsrLocateBeacon.IsTargetUnit(unit.ReferenceId);
                string locLbl = locatingUnit ? "Stop Locate" : "Locate";
                float locBtnW = canRenameUnit ? MsrImGuiWidgets.MeasureButtonWidth(locLbl) : 0f;
                float renameBtnW = canRenameUnit ? MsrImGuiWidgets.MeasureButtonWidth("Rename") : 0f;
                float rightBtnsW = canRenameUnit ? (locBtnW + st.ItemSpacing.x + renameBtnW + 6f) : 0f;
                float nameBudget = Mathf.Max(80f, ImGui.GetContentRegionAvail().x - badgeW - rightBtnsW - 24f);

                MsrImGuiWidgets.TextColored(accent, MsrImGuiWidgets.TruncateToWidth(unit.DisplayName, nameBudget));
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(posBadge, accent);

                if (canRenameUnit)
                {
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightBtnsW);
                    if (MsrImGuiWidgets.Button($"{locLbl}##UnitLocateBtn", locatingUnit ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                    {
                        if (locatingUnit) MsrLocateBeacon.Stop();
                        else if (parentRack != null) MsrLocateBeacon.StartLocateUnit(parentRack.ReferenceId, unit.ReferenceId, $"{unit.DisplayName} ({posStr} on {parentRack.DisplayName})");
                    }
                    ImGui.SameLine();
                    if (ControlButton("Rename##UnitRenameBtn", MsrImGuiStyle.ToneDark))
                        StartRename(unit.UnitRef);
                }
            }
            ImGui.Spacing();

            if (unit.Kind == MsrUnitKind.Compute2U || unit.Kind == MsrUnitKind.Storage2U)
            {
                bool hasGroup = !string.IsNullOrEmpty(unit.GroupName);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Server Group:");
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(hasGroup ? unit.GroupName : "UNASSIGNED",
                    hasGroup ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusOff);

                if (!_viewOnly)
                {
                    ImGui.SameLine();
                    string comboPreview = hasGroup ? unit.GroupName : "(Unassigned)";
                    float openBtnReserve = hasGroup
                        ? (MsrImGuiWidgets.MeasureButtonWidth("Open Group") + ImGui.GetStyle().ItemSpacing.x + 6f)
                        : 4f;
                    float maxComboW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - openBtnReserve);
                    float unitComboW = MsrImGuiWidgets.MeasureComboWidth(comboPreview, minWidth: 180f, maxWidth: maxComboW);
                    ImGui.SetNextItemWidth(unitComboW);
                    if (ImGui.BeginCombo("##UnitGroupCombo", comboPreview))
                    {
                        if (ImGui.Selectable("(Unassigned)##ugrp_none", !hasGroup))
                        {
                            _activeMotherboard.SendSetUnitGroup(unit.UnitRef, string.Empty);
                            RefreshSnapshot(force: true);
                        }
                        if (_snapshot.Groups.Count > 0)
                        {
                            ImGui.Separator();
                            for (int g = 0; g < _snapshot.Groups.Count; g++)
                            {
                                string gName = _snapshot.Groups[g].GroupName;
                                bool isCur = string.Equals(unit.GroupName, gName, StringComparison.OrdinalIgnoreCase);
                                if (ImGui.Selectable($"{gName}##ugrp_{g}", isCur))
                                {
                                    _activeMotherboard.SendSetUnitGroup(unit.UnitRef, gName);
                                    RefreshSnapshot(force: true);
                                }
                            }
                        }
                        else
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Create a group in the Groups tab.");
                        }
                        ImGui.EndCombo();
                    }
                }

                if (hasGroup)
                {
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Open Group##JumpUnitGroup", MsrImGuiStyle.TonePrimary))
                    {
                        _selectedGroupName = unit.GroupName;
                        _hasExplicitGroupSelection = true;
                        _activeTab = ConsoleTab.Groups;
                    }
                }
                ImGui.Spacing();
            }

            if (unit.Kind == MsrUnitKind.Compute2U)
            {
                float uLoad = MsrHypervisorEngine.GetUnitLoad(unit.ReferenceId);
                float hostLiveMhz = MsrHypervisorEngine.GetHostLiveCpuMhz(unit.ReferenceId);
                int hostAllocVcpu = MsrHypervisorEngine.GetHostAllocatedVcpu(unit.ReferenceId);
                float hostRatio = unit.Specs.CpuCores > 0 ? (float)hostAllocVcpu / unit.Specs.CpuCores : 0f;
                List<MsrVmInstance> hostedVms = MsrHypervisorEngine.GetHostedVms(unit.ReferenceId);
                int vmCount = hostedVms != null ? hostedVms.Count : 0;

                string cpuSub = unit.Specs.CpuCores > 0
                    ? (hostAllocVcpu > 0
                        ? $"Live {MsrHardwareSpecs.FormatCpuFreqMhz(hostLiveMhz)} · {hostAllocVcpu} vCPU ({hostRatio:F1}:1)"
                        : $"{unit.Specs.AvgCpuClockGhz:F1} GHz base · {unit.CpuCount}/2 CPUs")
                    : "No CPU installed";

                MsrImGuiWidgets.KpiStrip(
                    new MsrKpiItem("COMPUTE CPU", $"{unit.Specs.CpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                        cpuSub, MsrImGuiStyle.UnitCompute),
                    new MsrKpiItem("ECC MEMORY", MsrHardwareSpecs.FormatCapacityGb(unit.Specs.RamGb),
                        $"{unit.RamCount} / 8 DIMMs", MsrImGuiStyle.AccentCyan),
                    new MsrKpiItem("GPU ACCEL", $"{unit.Specs.GpuTflops:F0} TF",
                        $"{unit.Specs.GpuVramGb} GB VRAM ({unit.GpuCount}/4)", MsrImGuiStyle.AccentOrange),
                    new MsrKpiItem("LIVE LOAD", $"{uLoad * 100f:F0}%",
                        $"{vmCount} VM(s) · {MsrHardwareSpecs.FormatCpuFreqMhz(hostLiveMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(unit.Specs.CpuMhz)}",
                        uLoad > 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk));
                ImGui.Spacing();

                if (vmCount > 0)
                {
                    MsrImGuiWidgets.SectionHeader($"HOSTED VMs ON THIS SERVER ({vmCount})", $"Load {uLoad * 100f:F0}%", MsrImGuiStyle.AccentCyan);
                    ImGuiTableFlags vmFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                              ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                    if (ImGui.BeginTable("##UnitHostedVmsTbl", 4, vmFlags))
                    {
                        float stW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + ImGui.GetStyle().CellPadding.x * 2f);
                        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                        ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                        ImGui.TableSetupColumn("Footprint", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                        ImGui.TableSetupColumn("Note", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                        ImGui.TableHeadersRow();

                        float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                        for (int v = 0; v < hostedVms.Count; v++)
                        {
                            MsrVmInstance vm = hostedVms[v];
                            (string vst, Vector4 vcol) = GetVmStatusBadge(vm.Status);
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.Badge(vst, vcol);
                            ImGui.TableSetColumnIndex(1);
                            DrawVmNameWithClassBadge(vm, MsrImGuiStyle.TextPrimary);

                            ImGui.TableSetColumnIndex(2);
                            string footRaw = FormatVmFootprint(vm);
                            string footFit = MsrImGuiWidgets.TruncateToWidth(footRaw, Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, footFit);
                            if (footFit != footRaw && ImGui.IsItemHovered())
                                MsrImGuiWidgets.ShowTooltip(footRaw);

                            ImGui.TableSetColumnIndex(3);
                            string noteRaw = vm.StatusNote ?? string.Empty;
                            string noteFit = MsrImGuiWidgets.TruncateToWidth(noteRaw, Mathf.Max(60f, ImGui.GetContentRegionAvail().x));
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, noteFit);
                            if (noteFit != noteRaw && ImGui.IsItemHovered())
                                MsrImGuiWidgets.ShowTooltip(noteRaw);
                        }
                        ImGui.EndTable();
                    }
                    ImGui.Spacing();
                }

                MsrImGuiWidgets.SlotGridTable("##Tbl_CPU", "CPU Sockets", $"{unit.CpuCount} / 2",
                    unit.Slots, MsrComputeServer.SlotIndexCpuFirst, 2, FormatPartWithSpecs);
                ImGui.Spacing();
                MsrImGuiWidgets.SlotGridTable("##Tbl_RAM", "Memory DIMMs", $"{unit.RamCount} / 8",
                    unit.Slots, MsrComputeServer.SlotIndexRamFirst, 8, FormatPartWithSpecs);
                ImGui.Spacing();
                MsrImGuiWidgets.SlotGridTable("##Tbl_GPU", "PCIe GPU Bays", $"{unit.GpuCount} / 4",
                    unit.Slots, MsrComputeServer.SlotIndexGpuFirst, 4, FormatPartWithSpecs);
            }
            else if (unit.Kind == MsrUnitKind.Storage2U)
            {
                MsrImGuiWidgets.KpiStrip(
                    new MsrKpiItem("SAN CAPACITY", MsrHardwareSpecs.FormatStorageTb(unit.Specs.StorageTb),
                        $"{unit.SsdCount} / 8 Enterprise SSDs", MsrImGuiStyle.UnitStorage),
                    new MsrKpiItem("THROUGHPUT", $"{unit.Specs.StorageThroughputGbps:F1} GB/s",
                        "Sustained SAN I/O", MsrImGuiStyle.AccentCyan),
                    new MsrKpiItem("POWER DRAW", $"{MsrHardwareSpecs.FormatPower(unit.Specs.IdleWatts)} idle",
                        $"Peak {MsrHardwareSpecs.FormatPower(unit.Specs.PeakLoadWatts)}", MsrImGuiStyle.StatusOk));
                ImGui.Spacing();

                MsrImGuiWidgets.SlotGridTable("##Tbl_SSD", "Front Hot-Swap SSD Bays", $"{unit.SsdCount} / 8",
                    unit.Slots, 0, unit.Slots.Count, FormatPartWithSpecs);
            }
            else if (unit.Kind == MsrUnitKind.Network1U)
            {
                string wanCardVal = unit.Specs.WanBandwidthGbps > 0f
                    ? $"{MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.WanBandwidthGbps)}"
                    : "None";
                string wanCardSub = unit.Specs.WanMaxUplinks > 0
                    ? $"{unit.Specs.WanMaxUplinks} Uplinks · {unit.Specs.BestWanLatencyMs}ms"
                    : "Install WAN Module";

                MsrImGuiWidgets.KpiStrip(
                    new MsrKpiItem("LAN FABRIC", $"{unit.Specs.LanMaxServers} Servers",
                        MsrHardwareSpecs.FormatBandwidthGbps(unit.Specs.LanFabricGbps), MsrImGuiStyle.UnitNetwork),
                    new MsrKpiItem("WAN UPLINK", wanCardVal,
                        wanCardSub, MsrImGuiStyle.AccentCyan),
                    new MsrKpiItem("FIREWALL", unit.FirewallCount > 0 ? $"{unit.FirewallCount} Installed" : "None",
                        unit.FirewallCount > 0 ? "Security & Wireless" : "Optional bay", MsrImGuiStyle.StatusErr),
                    new MsrKpiItem("POWER DRAW", $"{MsrHardwareSpecs.FormatPower(unit.Specs.IdleWatts)} idle",
                        $"Peak {MsrHardwareSpecs.FormatPower(unit.Specs.PeakLoadWatts)}", MsrImGuiStyle.StatusOk));
                ImGui.Spacing();

                string netBadge = unit.FirewallCount > 0
                    ? $"{unit.LanCount} LAN · {unit.WanCount} WAN · {unit.FirewallCount} FW"
                    : $"{unit.LanCount} LAN · {unit.WanCount} WAN";
                MsrImGuiWidgets.SlotGridTable("##Tbl_NET", "Universal Hot-Swap Module Bays", netBadge,
                    unit.Slots, 0, unit.Slots.Count, FormatPartWithSpecs);
            }
            else
            {
                MsrImGuiWidgets.InfoBox(
                    "BlankingPlateInfo",
                    "1U Enterprise Blanking Plate",
                    "Passive enterprise airflow baffle sealing unused rack elevation.",
                    MsrImGuiStyle.UnitBlank);
            }
        }

        // =====================================================================
        // TAB 3: SERVER GROUPS / POOLED CLUSTERS (N+1 REDUNDANCY)
        // =====================================================================
        private void DrawGroupsTab()
        {
            if (_snapshot.Racks.Count == 0 && _snapshot.Groups.Count == 0)
            {
                DrawNoRacksNotice();
                return;
            }

            float totalAvailW = ImGui.GetContentRegionAvail().x;
            float minLeftW = Mathf.Ceil(ImGui.CalcTextSize("29C · 12S · 1.11 THz · 384 TB").x + 64f);
            float maxLeftW = Mathf.Max(minLeftW + 60f, Mathf.Floor(totalAvailW * 0.28f));
            float leftW = Mathf.Clamp(Mathf.Floor(totalAvailW * 0.23f), minLeftW, maxLeftW);
            float hardCapLeftW = Mathf.Max(260f, Mathf.Floor(totalAvailW * 0.34f));
            if (leftW > hardCapLeftW) leftW = hardCapLeftW;

            // --- PANE 1: Server Group List + Create Input + Unassigned Pool ---
            if (ImGui.BeginChild("##GroupListPane", new Vector2(leftW, 0f), true))
            {
                MsrImGuiWidgets.SectionHeader($"SERVER GROUPS ({_snapshot.Groups.Count})", "N+1 Pools", MsrImGuiStyle.AccentOrange);
                ImGui.Spacing();

                float createBtnW = MsrImGuiWidgets.MeasureButtonWidth("Create");
                float inputW = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - createBtnW - MsrImGuiStyle.ItemSpacing.x);
                ImGui.SetNextItemWidth(inputW);
                bool enterCreate = ImGui.InputText("##NewGroupInput", ref _newGroupNameInput, MsrServerGroups.MaxGroupNameLength, ImGuiInputTextFlags.EnterReturnsTrue);
                if (string.IsNullOrEmpty(_newGroupNameInput) && !ImGui.IsItemActive())
                {
                    Vector2 p = ImGui.GetItemRectMin();
                    float phBudget = Mathf.Max(40f, inputW - MsrImGuiStyle.FramePadding.x * 2f);
                    ImGui.GetWindowDrawList().AddText(
                        p + MsrImGuiStyle.FramePadding,
                        MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                        MsrImGuiWidgets.TruncateToWidth("New group name...", phBudget));
                }
                ImGui.SameLine();
                if (ControlButton("Create##CreateGrpBtn", MsrImGuiStyle.ToneOk) || (enterCreate && !_viewOnly))
                {
                    string clean = MsrServerGroups.SanitizeGroupName(_newGroupNameInput);
                    if (string.IsNullOrEmpty(clean))
                    {
                        SetGroupFeedback("Enter a group name (1–24 chars).");
                    }
                    else
                    {
                        bool existed = FindGroup(clean) != null;
                        _activeMotherboard.SendDefineGroup(clean);
                        _selectedGroupName = clean;
                        _hasExplicitGroupSelection = true;
                        _newGroupNameInput = string.Empty;
                        CancelGroupRename();
                        SetGroupFeedback(existed ? $"Selected existing group '{clean}'." : $"Created group '{clean}'.");
                        RefreshSnapshot(force: true);
                    }
                }

                if (!string.IsNullOrEmpty(_groupFeedbackText) && Time.unscaledTime < _groupFeedbackExpireTime)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, MsrImGuiWidgets.TruncateToWidth(_groupFeedbackText, ImGui.GetContentRegionAvail().x));
                }

                ImGui.Spacing();

                if (_snapshot.Groups.Count == 0)
                {
                    MsrImGuiWidgets.InfoBox(
                        "NoGroupsYetInfo",
                        "No Server Groups defined",
                        "Create a Group above (e.g. 'Cloud-Prod', 'AI-Cluster', 'Archive-SAN') to pool Compute and Storage Servers for multi-contract allocation and N+1 failover.",
                        MsrImGuiStyle.TextSecondary);
                }
                else
                {
                    for (int i = 0; i < _snapshot.Groups.Count; i++)
                    {
                        MsrGroupSnapshot grp = _snapshot.Groups[i];
                        bool isSel = !string.IsNullOrEmpty(_selectedGroupName) &&
                                     string.Equals(_selectedGroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase);

                        Vector4 dotCol = grp.HasOverheatMember ? MsrImGuiStyle.StatusErr
                                       : (grp.MemberCount == 0 || grp.HasOfflineMember) ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.StatusOk;

                        string rightTag;
                        Vector4 rightCol;
                        if (grp.HasOverheatMember)
                        {
                            rightTag = "HOT!";
                            rightCol = MsrImGuiStyle.StatusErr;
                        }
                        else if (grp.MemberCount == 0)
                        {
                            rightTag = "EMPTY";
                            rightCol = MsrImGuiStyle.TextMuted;
                        }
                        else if (grp.HasComputeRedundancy || grp.HasStorageRedundancy)
                        {
                            rightTag = "N+1";
                            rightCol = MsrImGuiStyle.AccentCyan;
                        }
                        else
                        {
                            rightTag = $"{grp.MemberCount} SRV";
                            rightCol = MsrImGuiStyle.TextSecondary;
                        }

                        string sub = grp.MemberCount == 0
                            ? "No servers assigned yet"
                            : $"{grp.ComputeCount}C · {grp.StorageCount}S  ·  {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}  ·  {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}";

                        if (MsrImGuiWidgets.SelectableCard(
                                $"grp_{i}_{grp.GroupName}",
                                grp.GroupName,
                                sub,
                                dotCol,
                                selected: isSel,
                                rightTag: rightTag,
                                rightTagColor: rightCol))
                        {
                            _selectedGroupName = grp.GroupName;
                            _hasExplicitGroupSelection = true;
                            CancelGroupRename();
                        }
                    }
                }

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                MsrGroupSnapshot un = _snapshot.UnassignedGroup;
                bool unSel = string.IsNullOrEmpty(_selectedGroupName);
                if (MsrImGuiWidgets.SelectableCard(
                        "grp_unassigned_pool",
                        "Unassigned Servers",
                        $"{un.ComputeCount} Compute · {un.StorageCount} Storage",
                        un.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOff,
                        selected: unSel,
                        rightTag: $"{un.MemberCount} SRV",
                        rightTagColor: un.MemberCount > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted))
                {
                    _selectedGroupName = string.Empty;
                    _hasExplicitGroupSelection = true;
                    CancelGroupRename();
                }
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- PANE 2: Selected Group Detail / Pooled Capacity / Members / 8-Path Eligibility ---
            if (ImGui.BeginChild("##GroupDetailPane", Vector2.zero, true))
            {
                MsrGroupSnapshot selGrp = FindGroup(_selectedGroupName);
                if (selGrp != null)
                    DrawSelectedGroupDetail(selGrp);
                else
                    DrawUnassignedPoolDetail(_snapshot.UnassignedGroup);
            }
            ImGui.EndChild();
        }

        private void DrawSelectedGroupDetail(MsrGroupSnapshot grp)
        {
            ImGuiStylePtr st = ImGui.GetStyle();

            // 1. Header Bar with Rename + Delete + Redundancy Badges
            if (_isRenamingGroup)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, "Rename Group:");
                ImGui.SameLine();
                if (_renameGroupFocusPending)
                {
                    ImGui.SetKeyboardFocusHere();
                    _renameGroupFocusPending = false;
                }
                ImGui.SetNextItemWidth(Mathf.Clamp(MsrImGuiWidgets.LineHeight * 16f, 240f, 420f));
                bool enterSave = ImGui.InputText("##RenameGroupInput", ref _renameGroupBuffer, MsrServerGroups.MaxGroupNameLength, ImGuiInputTextFlags.EnterReturnsTrue);
                ImGui.SameLine();
                if (ControlButton("Save##SaveGrpName", MsrImGuiStyle.ToneOk) || (enterSave && !_viewOnly))
                {
                    string cleanNew = MsrServerGroups.SanitizeGroupName(_renameGroupBuffer);
                    if (!string.IsNullOrEmpty(cleanNew))
                    {
                        _activeMotherboard.SendRenameGroup(GetAnchorRackForGroupOps(), grp.GroupName, cleanNew);
                        _selectedGroupName = cleanNew;
                        _hasExplicitGroupSelection = true;
                        SetGroupFeedback($"Renamed group to '{cleanNew}'.");
                        RefreshSnapshot(force: true);
                    }
                    CancelGroupRename();
                }
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button("Cancel##CancelGrpName", MsrImGuiStyle.ToneDark))
                    CancelGroupRename();
            }
            else
            {
                (string stTxt, Vector4 stCol) = grp.HasOverheatMember ? ("OVERHEAT", MsrImGuiStyle.StatusErr)
                                              : grp.MemberCount == 0 ? ("EMPTY", MsrImGuiStyle.StatusOff)
                                              : grp.HasOfflineMember ? ("DEGRADED", MsrImGuiStyle.StatusWarn)
                                              : ("ONLINE", MsrImGuiStyle.StatusOk);

                float renameW = MsrImGuiWidgets.MeasureButtonWidth("Rename");
                float deleteW = MsrImGuiWidgets.MeasureButtonWidth("Delete");
                float rightW = renameW + st.ItemSpacing.x + deleteW + 6f;

                long netScopeId = MsrHypervisorEngine.GetNetworkScopeId(_snapshot);
                int hdrOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(netScopeId, grp.GroupName);
                string ovcBadgeTxt = hdrOvc == 1 ? "1:1 DEDICATED" : $"{hdrOvc}:1 vCPU";
                Vector4 ovcBadgeCol = hdrOvc == 1 ? MsrImGuiStyle.StatusOk : (hdrOvc >= 6 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitCompute);
                bool hdrRdOn = MsrResearchEngine.IsGroupRdEnabled(netScopeId, grp.GroupName);

                // Measure all capability badges so they never collide with Rename/Delete on narrow viewports
                float extraBadgesW = 0f;
                if (grp.HasComputeRedundancy) extraBadgesW += st.ItemSpacing.x + MsrImGuiWidgets.MeasureBadgeWidth("N+1 COMPUTE");
                if (grp.HasStorageRedundancy) extraBadgesW += st.ItemSpacing.x + MsrImGuiWidgets.MeasureBadgeWidth("N+1 STORAGE");
                if (hdrRdOn) extraBadgesW += st.ItemSpacing.x + MsrImGuiWidgets.MeasureBadgeWidth("R&D ON");
                extraBadgesW += st.ItemSpacing.x + MsrImGuiWidgets.MeasureBadgeWidth(ovcBadgeTxt);

                float availHdrW = ImGui.GetContentRegionAvail().x;
                float stBadgeW = MsrImGuiWidgets.MeasureBadgeWidth(stTxt);
                float nameW = ImGui.CalcTextSize(grp.GroupName).x;
                bool badgesFitRow1 = (nameW + st.ItemSpacing.x + stBadgeW + extraBadgesW + rightW + 24f) <= availHdrW;
                float nameBudget = badgesFitRow1
                    ? nameW + 4f
                    : Mathf.Max(80f, availHdrW - stBadgeW - rightW - 24f);

                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, MsrImGuiWidgets.TruncateToWidth(grp.GroupName, nameBudget));
                ImGui.SameLine();
                MsrImGuiWidgets.Badge(stTxt, stCol);

                if (badgesFitRow1)
                {
                    if (grp.HasComputeRedundancy) { ImGui.SameLine(); MsrImGuiWidgets.Badge("N+1 COMPUTE", MsrImGuiStyle.AccentCyan); }
                    if (grp.HasStorageRedundancy) { ImGui.SameLine(); MsrImGuiWidgets.Badge("N+1 STORAGE", MsrImGuiStyle.UnitStorage); }
                    if (hdrRdOn)                  { ImGui.SameLine(); MsrImGuiWidgets.Badge("R&D ON", MsrImGuiStyle.AccentOrange); }
                    ImGui.SameLine();
                    MsrImGuiWidgets.Badge(ovcBadgeTxt, ovcBadgeCol);
                }

                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                if (ControlButton("Rename##GrpRenameBtn", MsrImGuiStyle.ToneDark))
                    StartGroupRename(grp.GroupName);
                ImGui.SameLine();
                if (ControlButton("Delete##GrpDelBtn", MsrImGuiStyle.ToneDanger))
                {
                    string deletedName = grp.GroupName;
                    _activeMotherboard.SendDeleteGroup(GetAnchorRackForGroupOps(), deletedName);
                    _selectedGroupName = string.Empty;
                    SetGroupFeedback($"Deleted '{deletedName}' — members returned to Unassigned.");
                    RefreshSnapshot(force: true);
                    return;
                }

                if (!badgesFitRow1)
                {
                    bool firstB = true;
                    if (grp.HasComputeRedundancy) { MsrImGuiWidgets.Badge("N+1 COMPUTE", MsrImGuiStyle.AccentCyan); firstB = false; }
                    if (grp.HasStorageRedundancy) { if (!firstB) ImGui.SameLine(); MsrImGuiWidgets.Badge("N+1 STORAGE", MsrImGuiStyle.UnitStorage); firstB = false; }
                    if (hdrRdOn)                  { if (!firstB) ImGui.SameLine(); MsrImGuiWidgets.Badge("R&D ON", MsrImGuiStyle.AccentOrange); firstB = false; }
                    if (!firstB) ImGui.SameLine();
                    MsrImGuiWidgets.Badge(ovcBadgeTxt, ovcBadgeCol);
                }
            }

            string netNote = _snapshot.LanCapacityShortfall
                ? $"SHARED FABRIC WARNING: Network LAN over-subscribed ({_snapshot.ManagedServers}/{_snapshot.TotalLanMaxServers} servers) — add LAN Switch Modules!"
                : $"Pooled Compute + Storage Cluster  ·  Shared Network Fabric: LAN {_snapshot.ManagedServers}/{_snapshot.TotalLanMaxServers} Srv · WAN {(_snapshot.TotalWanBandwidthGbps > 0f ? MsrHardwareSpecs.FormatBandwidthGbps(_snapshot.TotalWanBandwidthGbps) : "None")} · {MsrHardwareSpecs.FormatSecurityLevelShort(_snapshot.SecurityLevel)}";
            ImGui.PushTextWrapPos(0f);
            MsrImGuiWidgets.TextColored(_snapshot.LanCapacityShortfall ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextSecondary, netNote);
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            // 2. Pooled Cluster KPI Strip (Online vs Total Capacity)
            string compSub = grp.OnlineComputeCount < grp.ComputeCount
                ? $"{grp.OnlineComputeCount}/{grp.ComputeCount} Compute online · {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM"
                : $"{MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)} RAM · {grp.OnlineComputeCount} Compute Srv";
            string storSub = grp.OnlineStorageCount < grp.StorageCount
                ? $"{grp.OnlineStorageCount}/{grp.StorageCount} Storage online · {grp.OnlineStorageThroughputGbps:F1} GB/s"
                : $"{grp.OnlineStorageThroughputGbps:F1} GB/s · {grp.OnlineStorageCount} Storage Server(s)";
            string pwrSub = grp.MemberCount > 0
                ? $"Peak {MsrHardwareSpecs.FormatPower(grp.PeakWatts)} · Max {grp.MaxTempC:F0}°C"
                : "Assign servers to pool capacity";
            Vector4 pwrAccent = grp.HasOverheatMember ? MsrImGuiStyle.StatusErr
                              : grp.HasOfflineMember ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.StatusOk;

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("POOLED COMPUTE", $"{grp.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}", compSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("POOLED GPU", $"{grp.OnlineGpuTflops:F0} TF", $"{grp.OnlineGpuVramGb} GB VRAM", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("POOLED STORAGE", MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb), storSub, MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("POWER & THERMAL", $"{MsrHardwareSpecs.FormatPower(grp.ActiveWatts)} idle", pwrSub, pwrAccent));

            ImGui.Spacing();

            // 2B. Live Cluster Workload Allocation + 1-Click Evacuate Group (Live Migration!)
            MsrGroupAllocation grpAlloc = MsrHypervisorEngine.ComputeGroupAllocation(_snapshot, grp.GroupName);
            if (grpAlloc.ActiveContractCount > 0 || grpAlloc.IncomingMigrationCount > 0 || grpAlloc.RdVmCount > 0 || grpAlloc.RdStorageTb > 0.01f)
            {
                string allocHint;
                if (grpAlloc.ActiveContractCount > 0 && grpAlloc.RdVmCount > 0)
                    allocHint = $"{grpAlloc.ActiveContractCount} Contract(s) · {grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} VMs + {grpAlloc.RdVmCount} R&D VMs";
                else if (grpAlloc.RdVmCount > 0)
                    allocHint = $"{grpAlloc.RdVmCount} R&D Worker VM(s)";
                else
                    allocHint = $"{grpAlloc.ActiveContractCount} Active Contract(s) · {grpAlloc.RunningVmCount}/{grpAlloc.TotalVmCount} VMs";

                if (grpAlloc.CommittedCpuCores > 0 && grp.OnlineCpuCores > 0)
                {
                    float liveRatio = (float)grpAlloc.CommittedCpuCores / grp.OnlineCpuCores;
                    allocHint += $" · {grpAlloc.CommittedCpuCores} vCPU ({liveRatio:F1}:1 / {grpAlloc.OvercommitCapRatio}:1)";
                }
                if (grpAlloc.HasCpuContention) allocHint += " · CPU CONTENTION!";
                if (grpAlloc.IncomingMigrationCount > 0) allocHint += $" · +{grpAlloc.IncomingMigrationCount} Migrating In";
                if (grpAlloc.RdStorageTb > 0.01f) allocHint += $" · {MsrHardwareSpecs.FormatStorageTb(grpAlloc.RdStorageTb)} R&D Data";
                MsrImGuiWidgets.SectionHeader("CLUSTER WORKLOAD ALLOCATION", allocHint,
                    grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentCyan);
                ImGui.Spacing();

                ImGuiTableFlags allocFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                if (ImGui.BeginTable("##GrpAllocBars", 4, allocFlags))
                {
                    ImGui.TableSetupColumn("CPU Clock Pool (Live)", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableSetupColumn("RAM Pool (1:1)", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableSetupColumn("GPU Pool", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableSetupColumn("SAN Storage", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableHeadersRow();

                    float cpuMhzFrac = grp.OnlineCpuMhz > 1f ? grpAlloc.TotalDemandCpuMhz / grp.OnlineCpuMhz : 0f;
                    Vector4 cpuBarCol = grpAlloc.HasCpuContention ? MsrImGuiStyle.StatusErr
                                      : cpuMhzFrac > 0.90f ? MsrImGuiStyle.StatusWarn
                                      : MsrImGuiStyle.UnitCompute;
                    string cpuBarTxt = grpAlloc.HasCpuContention
                        ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.ContractDemandCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} (OVER!)"
                        : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grpAlloc.TotalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)}";

                    ImGui.TableNextRow(ImGuiTableRowFlags.None, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f));
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.UsageBar(cpuMhzFrac, cpuBarTxt, cpuBarCol);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.UsageBar(grp.OnlineRamGb > 0 ? (float)grpAlloc.TotalUsedRamGb / grp.OnlineRamGb : 0f,
                        $"{MsrHardwareSpecs.FormatCapacityGb(grpAlloc.TotalUsedRamGb)} / {MsrHardwareSpecs.FormatCapacityGb(grp.OnlineRamGb)}", MsrImGuiStyle.AccentCyan);
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.UsageBar(grp.OnlineGpuTflops > 0.01f ? grpAlloc.TotalUsedGpuTflops / grp.OnlineGpuTflops : 0f,
                        $"{grpAlloc.TotalUsedGpuTflops:F0} / {grp.OnlineGpuTflops:F0} TF", MsrImGuiStyle.AccentOrange);
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.UsageBar(grp.OnlineStorageTb > 0.01f ? grpAlloc.CommittedStorageTb / grp.OnlineStorageTb : 0f,
                        $"{MsrHardwareSpecs.FormatStorageTb(grpAlloc.CommittedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}", MsrImGuiStyle.UnitStorage);
                    ImGui.EndTable();
                }

                bool hasEvacuate = !_viewOnly && grpAlloc.ActiveContractCount > 0 && _snapshot.Groups.Count > 1;
                bool hasAnyVms = grpAlloc.TotalVmCount > 0 || grpAlloc.RdVmCount > 0;
                if (hasEvacuate || hasAnyVms)
                {
                    ImGui.Spacing();
                    bool drewAction = false;
                    if (hasEvacuate)
                    {
                        const string evacLabel = "Evacuate All Contracts to Group...";
                        float evacW = MsrImGuiWidgets.MeasureComboWidth(evacLabel, minWidth: 260f,
                            maxWidth: Mathf.Max(260f, ImGui.GetContentRegionAvail().x - 4f));
                        ImGui.SetNextItemWidth(evacW);
                        if (ImGui.BeginCombo("##EvacuateGrpCombo", evacLabel))
                        {
                            for (int g = 0; g < _snapshot.Groups.Count; g++)
                            {
                                string dst = _snapshot.Groups[g].GroupName;
                                if (string.Equals(dst, grp.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                                if (ImGui.Selectable($"Migrate all -> {dst}##evac_{g}", false))
                                {
                                    _activeMotherboard.SendEvacuateGroup(GetAnchorRackForGroupOps(), grp.GroupName, dst);
                                    SetGroupFeedback($"Started evacuating '{grp.GroupName}' -> '{dst}'.");
                                    RefreshSnapshot(force: true);
                                }
                            }
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("View Contracts##GrpToContracts", MsrImGuiStyle.TonePrimary))
                        {
                            _contractsSubTab = ContractsSubTab.Active;
                            _activeTab = ConsoleTab.Contracts;
                        }
                        drewAction = true;
                    }
                    if (hasAnyVms)
                    {
                        string vmsBtnLabel = $"Inspect Live VMs ({grpAlloc.TotalVmCount + grpAlloc.RdVmCount})##GrpToVms";
                        if (drewAction)
                        {
                            float needBtnW = MsrImGuiWidgets.MeasureButtonWidth(vmsBtnLabel) + st.ItemSpacing.x;
                            if (ImGui.GetContentRegionAvail().x >= needBtnW)
                                ImGui.SameLine();
                        }
                        if (MsrImGuiWidgets.Button(vmsBtnLabel, MsrImGuiStyle.ToneOrange))
                        {
                            _workloadsGroupFilter = grp.GroupName;
                            _activeTab = ConsoleTab.Workloads;
                        }
                        if (grpAlloc.RdVmCount > 0)
                        {
                            const string rdYieldHint = "R&D VMs use spare headroom and yield automatically to Contracts.";
                            float hintW = ImGui.CalcTextSize(rdYieldHint).x + st.ItemSpacing.x;
                            if (ImGui.GetContentRegionAvail().x >= hintW)
                            {
                                ImGui.SameLine();
                                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, rdYieldHint);
                            }
                            else
                            {
                                ImGui.PushTextWrapPos(0f);
                                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, rdYieldHint);
                                ImGui.PopTextWrapPos();
                            }
                        }
                    }
                }
                ImGui.Spacing();
            }

            // 3. Quick Bulk Assignment Strip (Font-Measured Widths + Smart Line Wrap)
            if (!_viewOnly)
            {
                float stripAvailW = ImGui.GetContentRegionAvail().x;
                const string assignRackLbl = "Assign Entire Rack to Group...";
                float assignRackW = MsrImGuiWidgets.MeasureComboWidth(assignRackLbl, minWidth: 230f, maxWidth: Mathf.Max(230f, stripAvailW - 4f));
                string addUnLbl = _snapshot.UnassignedGroup.MemberCount > 0
                    ? $"Add Unassigned Server ({_snapshot.UnassignedGroup.MemberCount})..."
                    : "No Unassigned Servers";
                float addUnW = MsrImGuiWidgets.MeasureComboWidth(addUnLbl, minWidth: 210f, maxWidth: Mathf.Max(210f, stripAvailW - 4f));
                long stripScopeId = MsrHypervisorEngine.GetNetworkScopeId(_snapshot);
                bool rdOn = MsrResearchEngine.IsGroupRdEnabled(stripScopeId, grp.GroupName);
                string rdBtnLbl = rdOn ? "R&D: ON##GrpRdTog" : "R&D: OFF##GrpRdTog";
                float rdBtnW = MsrImGuiWidgets.MeasureButtonWidth(rdBtnLbl);
                int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(stripScopeId, grp.GroupName);
                string ovcPrev = $"vCPU Cap: {curOvc}:1";
                float ovcW = MsrImGuiWidgets.MeasureComboWidth(ovcPrev, minWidth: 155f, maxWidth: Mathf.Max(155f, stripAvailW - 4f));

                float rowUsedW = assignRackW;
                ImGui.SetNextItemWidth(assignRackW);
                if (ImGui.BeginCombo("##AssignRackToGrpCombo", assignRackLbl))
                {
                    int shownRacks = 0;
                    for (int r = 0; r < _snapshot.Racks.Count; r++)
                    {
                        MsrRackSnapshot rack = _snapshot.Racks[r];
                        int cnt = CountGroupableServers(rack);
                        if (cnt == 0) continue;
                        shownRacks++;
                        string curState = DescribeRackGroupState(rack);
                        bool alreadyAll = string.Equals(curState, grp.GroupName, StringComparison.OrdinalIgnoreCase);
                        string lbl = $"{rack.DisplayName}  ({cnt} Srv · {curState})##add_rack_{rack.ReferenceId}";
                        if (ImGui.Selectable(lbl, alreadyAll))
                        {
                            _activeMotherboard.SendSetRackGroup(rack.RackRef, grp.GroupName);
                            SetGroupFeedback($"Assigned {cnt} server(s) in '{rack.DisplayName}' to '{grp.GroupName}'.");
                            RefreshSnapshot(force: true);
                        }
                    }
                    if (shownRacks == 0)
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No racks contain Compute or Storage servers.");
                    ImGui.EndCombo();
                }

                if (rowUsedW + st.ItemSpacing.x + addUnW <= stripAvailW)
                {
                    ImGui.SameLine();
                    rowUsedW += st.ItemSpacing.x + addUnW;
                }
                else
                {
                    rowUsedW = addUnW;
                }
                ImGui.SetNextItemWidth(addUnW);
                if (ImGui.BeginCombo("##AddUnassignedToGrpCombo", addUnLbl))
                {
                    if (_snapshot.UnassignedGroup.Members.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "All Compute & Storage servers are already assigned.");
                    }
                    else
                    {
                        for (int m = 0; m < _snapshot.UnassignedGroup.Members.Count; m++)
                        {
                            MsrGroupMemberSnapshot mem = _snapshot.UnassignedGroup.Members[m];
                            string uPos = $"U{mem.Unit.BottomU:00}-U{mem.Unit.BottomU + 1:00}";
                            string lbl = $"{mem.Unit.DisplayName}  ({mem.Rack.DisplayName} {uPos})##add_un_{mem.Unit.ReferenceId}";
                            if (ImGui.Selectable(lbl, false))
                            {
                                _activeMotherboard.SendSetUnitGroup(mem.Unit.UnitRef, grp.GroupName);
                                SetGroupFeedback($"Added '{mem.Unit.DisplayName}' to '{grp.GroupName}'.");
                                RefreshSnapshot(force: true);
                            }
                        }
                    }
                    ImGui.EndCombo();
                }

                if (rowUsedW + st.ItemSpacing.x + rdBtnW <= stripAvailW)
                {
                    ImGui.SameLine();
                    rowUsedW += st.ItemSpacing.x + rdBtnW;
                }
                else
                {
                    rowUsedW = rdBtnW;
                }
                if (ControlButton(rdBtnLbl, rdOn ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                {
                    _activeMotherboard.SendSetGroupRd(GetAnchorRackForGroupOps(), grp.GroupName, !rdOn);
                    SetGroupFeedback(!rdOn
                        ? $"Enabled R&D on '{grp.GroupName}' — unused physical GHz & SAN headroom now contribute to Research."
                        : $"Disabled R&D on '{grp.GroupName}'.");
                }

                if (rowUsedW + st.ItemSpacing.x + ovcW <= stripAvailW)
                {
                    ImGui.SameLine();
                }
                ImGui.SetNextItemWidth(ovcW);
                if (ImGui.BeginCombo("##GrpOvcCombo", ovcPrev))
                {
                    int[] ratios = { 1, 2, 4, 6 };
                    string[] labels =
                    {
                        "1:1 Dedicated (Zero contention — HFT / AI / Batch)",
                        "2:1 Conservative (Light sharing + high burst room)",
                        "4:1 Enterprise (Standard Cloud Web / API density)",
                        "6:1 High Density (Max profit — watch MHz spikes!)"
                    };
                    for (int ri = 0; ri < ratios.Length; ri++)
                    {
                        if (ImGui.Selectable($"{labels[ri]}##ovc_{ratios[ri]}", curOvc == ratios[ri]))
                        {
                            _activeMotherboard.SendSetGroupOvercommit(GetAnchorRackForGroupOps(), grp.GroupName, ratios[ri]);
                            SetGroupFeedback($"Set '{grp.GroupName}' CPU overcommit cap to {ratios[ri]}:1 ({grp.OnlineCpuCores * ratios[ri]} max vCPU).");
                        }
                    }
                    ImGui.EndCombo();
                }

                ImGui.Spacing();
            }

            // 4. Members Table
            MsrImGuiWidgets.SectionHeader(
                $"CLUSTER MEMBERS ({grp.MemberCount})",
                $"{grp.OnlineComputeCount}/{grp.ComputeCount} Compute · {grp.OnlineStorageCount}/{grp.StorageCount} Storage");
            ImGui.Spacing();

            if (grp.Members.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "EmptyGroupMembersInfo",
                    $"Group '{grp.GroupName}' has no servers yet",
                    "Use 'Assign Entire Rack to Group...' or 'Add Unassigned Server...' above, or assign individual Compute & Storage servers from the Racks & Servers tab. 1U Network Chassis remain shared across the whole Data Cable network.",
                    MsrImGuiStyle.TextSecondary);
            }
            else
            {
                float colStatusW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
                float colTempW   = Mathf.Max(86f, ImGui.CalcTextSize("-99.9°C").x + st.CellPadding.x * 2f + 10f);
                float locateW    = MsrImGuiWidgets.MeasureButtonWidth("Locate");
                float inspectW   = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
                float removeW    = MsrImGuiWidgets.MeasureButtonWidth("Remove");
                float colActW    = locateW + st.ItemSpacing.x + inspectW + st.ItemSpacing.x + removeW + st.CellPadding.x * 2f + 10f;

                ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                           ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                if (ImGui.BeginTable("##GroupMembersTable", 6, tblFlags))
                {
                    ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                    ImGui.TableSetupColumn("Server", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                    ImGui.TableSetupColumn("Rack & Slot", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                    ImGui.TableSetupColumn("Specs", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                    ImGui.TableSetupColumn("Temp", ImGuiTableColumnFlags.WidthFixed, colTempW);
                    ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, colActW);
                    ImGui.TableHeadersRow();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                    for (int i = 0; i < grp.Members.Count; i++)
                    {
                        MsrGroupMemberSnapshot m = grp.Members[i];
                        ImGui.PushID((int)(m.Unit.ReferenceId & 0x7FFFFFFF));
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        ImGui.TableSetColumnIndex(0);
                        (string mst, Vector4 mcol) = GetRackStatus(m.Rack);
                        MsrImGuiWidgets.Badge(mst, mcol);

                        ImGui.TableSetColumnIndex(1);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetUnitVec(m.Unit.Kind),
                            MsrImGuiWidgets.TruncateToWidth(m.Unit.DisplayName, ImGui.GetContentRegionAvail().x));
                        if (ImGui.IsItemHovered() && Cursor.visible)
                            DrawUnitHoverTooltip(m.Unit);

                        ImGui.TableSetColumnIndex(2);
                        string loc = $"{m.Rack.DisplayName}  (U{m.Unit.BottomU:00}-U{m.Unit.BottomU + 1:00})";
                        string locFit = MsrImGuiWidgets.TruncateToWidth(loc, ImGui.GetContentRegionAvail().x);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, locFit);
                        if (locFit != loc && ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip(loc);

                        ImGui.TableSetColumnIndex(3);
                        string specsRaw = FormatMemberCompactSpecs(m.Unit);
                        string specsFit = MsrImGuiWidgets.TruncateToWidth(specsRaw, ImGui.GetContentRegionAvail().x);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, specsFit);
                        if (specsFit != specsRaw && ImGui.IsItemHovered())
                            MsrImGuiWidgets.ShowTooltip(specsRaw);

                        ImGui.TableSetColumnIndex(4);
                        MsrImGuiWidgets.TextColored(GetThermalColor(m.Rack.ThermalStatus), $"{m.Rack.ChassisTempC:F1}°C");

                        ImGui.TableSetColumnIndex(5);
                        bool locRow = MsrLocateBeacon.IsTargetUnit(m.Unit.ReferenceId);
                        if (MsrImGuiWidgets.Button(locRow ? "Stop" : "Locate", locRow ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: locateW))
                        {
                            if (locRow) MsrLocateBeacon.Stop();
                            else MsrLocateBeacon.StartLocateUnit(m.Rack.ReferenceId, m.Unit.ReferenceId,
                                $"{m.Unit.DisplayName} (U{m.Unit.BottomU:00}–U{m.Unit.BottomU + 1:00} on {m.Rack.DisplayName})");
                        }
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                        {
                            _selectedRackId = m.Rack.ReferenceId;
                            _selectedUnitId = m.Unit.ReferenceId;
                            _activeTab = ConsoleTab.RacksAndServers;
                        }
                        ImGui.SameLine();
                        if (ControlButton("Remove", MsrImGuiStyle.ToneDanger, minWidth: removeW))
                        {
                            _activeMotherboard.SendSetUnitGroup(m.Unit.UnitRef, string.Empty);
                            RefreshSnapshot(force: true);
                        }

                        ImGui.PopID();
                    }

                    ImGui.EndTable();
                }
            }

            ImGui.Spacing();
            ImGui.Spacing();

            // 5. Eligible Hosting Paths for THIS Group (Group Pooled Hardware + Shared Network Fabric)
            MsrImGuiWidgets.SectionHeader("ELIGIBLE HOSTING PATHS FOR THIS GROUP", "Group Pool + Shared LAN/WAN/FW", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            var groupPaths = MsrServerGroups.EvaluateHostingPaths(
                grp.OnlineCpuCores,
                grp.OnlineRamGb,
                grp.OnlineGpuTflops,
                grp.OnlineGpuVramGb,
                grp.OnlineStorageTb,
                grp.OnlineStorageThroughputGbps,
                _snapshot.TotalLanMaxServers,
                _snapshot.LanCapacityShortfall,
                _snapshot.TotalWanBandwidthGbps,
                _snapshot.BestWanTier,
                _snapshot.HasFirewall && _snapshot.HasPin && _snapshot.PrimaryFirewallRackOnline,
                _snapshot.SecurityLevel);

            DrawHostingPathsTable("##GroupHostingPathsTable", groupPaths);
        }

        private void DrawUnassignedPoolDetail(MsrGroupSnapshot un)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            MsrImGuiWidgets.SectionHeader($"UNASSIGNED SERVERS ({un.MemberCount})", "Not in any Cluster", MsrImGuiStyle.StatusWarn);
            ImGui.Spacing();

            MsrImGuiWidgets.InfoBox(
                "UnassignedPoolInfo",
                "Pooled Server Groups & N+1 Failover",
                "Group your 2U Compute Servers and 2U Storage Servers into dedicated clusters (e.g. 'Cloud-Prod', 'AI-Farm', 'Archive-SAN'). Multiple client Contracts allocate against a Group's pooled online capacity, so adding spare servers provides N+1 failover during Workbench upgrades or rack maintenance.\n\n" +
                "1U Modular Network Chassis (LAN, WAN, Firewall) serve the entire Data Cable network automatically and do not need to be assigned to a Group.",
                MsrImGuiStyle.AccentCyan,
                badgeText: "HOW GROUPS WORK");

            ImGui.Spacing();

            if (un.Members.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "All mounted Compute and Storage servers on this network are assigned to a Server Group.");
                return;
            }

            float colStatusW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("OVERHEAT") + st.CellPadding.x * 2f);
            float locateW    = MsrImGuiWidgets.MeasureButtonWidth("Locate");
            float inspectW   = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float assignW    = (!_viewOnly && _snapshot.Groups.Count > 0)
                ? MsrImGuiWidgets.MeasureComboWidth("Assign Group...", minWidth: 165f)
                : 0f;
            float colActW    = (assignW > 0f ? assignW + st.ItemSpacing.x : 0f) + locateW + st.ItemSpacing.x + inspectW + st.CellPadding.x * 2f + 10f;

            ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                       ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##UnassignedMembersTable", 5, tblFlags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, colStatusW);
                ImGui.TableSetupColumn("Server", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                ImGui.TableSetupColumn("Rack & Slot", ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn("Specs", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                ImGui.TableSetupColumn("Assign / Inspect", ImGuiTableColumnFlags.WidthFixed, colActW);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < un.Members.Count; i++)
                {
                    MsrGroupMemberSnapshot m = un.Members[i];
                    ImGui.PushID((int)(m.Unit.ReferenceId & 0x7FFFFFFF));
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex(0);
                    (string mst, Vector4 mcol) = GetRackStatus(m.Rack);
                    MsrImGuiWidgets.Badge(mst, mcol);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetUnitVec(m.Unit.Kind),
                        MsrImGuiWidgets.TruncateToWidth(m.Unit.DisplayName, ImGui.GetContentRegionAvail().x));
                    if (ImGui.IsItemHovered() && Cursor.visible)
                        DrawUnitHoverTooltip(m.Unit);

                    ImGui.TableSetColumnIndex(2);
                    string loc = $"{m.Rack.DisplayName}  (U{m.Unit.BottomU:00}-U{m.Unit.BottomU + 1:00})";
                    string locFit = MsrImGuiWidgets.TruncateToWidth(loc, ImGui.GetContentRegionAvail().x);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, locFit);
                    if (locFit != loc && ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip(loc);

                    ImGui.TableSetColumnIndex(3);
                    string specsRaw = FormatMemberCompactSpecs(m.Unit);
                    string specsFit = MsrImGuiWidgets.TruncateToWidth(specsRaw, ImGui.GetContentRegionAvail().x);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, specsFit);
                    if (specsFit != specsRaw && ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip(specsRaw);

                    ImGui.TableSetColumnIndex(4);
                    if (assignW > 0f)
                    {
                        ImGui.SetNextItemWidth(assignW);
                        if (ImGui.BeginCombo("##AssignRowCombo", "Assign Group..."))
                        {
                            for (int g = 0; g < _snapshot.Groups.Count; g++)
                            {
                                string gName = _snapshot.Groups[g].GroupName;
                                if (ImGui.Selectable($"{gName}##ag_{g}", false))
                                {
                                    _activeMotherboard.SendSetUnitGroup(m.Unit.UnitRef, gName);
                                    RefreshSnapshot(force: true);
                                }
                            }
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                    }

                    bool locUnRow = MsrLocateBeacon.IsTargetUnit(m.Unit.ReferenceId);
                    if (MsrImGuiWidgets.Button(locUnRow ? "Stop" : "Locate", locUnRow ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth: locateW))
                    {
                        if (locUnRow) MsrLocateBeacon.Stop();
                        else MsrLocateBeacon.StartLocateUnit(m.Rack.ReferenceId, m.Unit.ReferenceId,
                            $"{m.Unit.DisplayName} (U{m.Unit.BottomU:00}–U{m.Unit.BottomU + 1:00} on {m.Rack.DisplayName})");
                    }
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Inspect", MsrImGuiStyle.TonePrimary, minWidth: inspectW))
                    {
                        _selectedRackId = m.Rack.ReferenceId;
                        _selectedUnitId = m.Unit.ReferenceId;
                        _activeTab = ConsoleTab.RacksAndServers;
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        // =====================================================================
        // TAB 4: FIREWALL & NETWORK SECURITY (Desktop Admin + Laptop Status)
        // =====================================================================
        private void DrawSecurityTab(bool isLaptop)
        {
            if (!_snapshot.HasFirewall)
            {
                MsrImGuiWidgets.InfoBox(
                    "AirGappedBox",
                    "No Hot-Swap Firewall & Mgmt Module installed on this network",
                    "Without a Firewall Module, this datacenter network has no Access PIN protection and does not broadcast wirelessly to handheld Laptops.\n\n" +
                    "How to enable Network Security & Wireless Laptop Troubleshooting:\n" +
                    "  1. Print a Hot-Swap Firewall & Mgmt Module in the Electronics Printer.\n" +
                    "  2. Plug it into any open bay of a 1U Modular Network Chassis inside any 12U Rack on this Data Cable network.\n" +
                    "  3. Return to this Security tab from a physically wired Desktop Computer to configure your Network ID, PIN lock, Stealth mode, and 35 m wireless access.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "AIR-GAPPED NETWORK");
                return;
            }

            MsrFirewallModuleItem fw = _snapshot.PrimaryFirewall;
            SyncFirewallEditBuffer();

            // Status Badges
            MsrImGuiWidgets.Badge(
                _snapshot.PrimaryFirewallRackOnline ? "FIREWALL ONLINE" : "HOST RACK STANDBY",
                _snapshot.PrimaryFirewallRackOnline ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(
                fw.HasPin ? "PIN LOCKED" : "OPEN ACCESS",
                fw.HasPin ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge(
                fw.WirelessEnabled ? (fw.HideNetworkId ? "WIRELESS STEALTH (35m)" : "WIRELESS ON (35m)") : "WIRELESS OFF",
                fw.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusOff);

            ImGui.Spacing();
            string hostRackName = _snapshot.PrimaryFirewallRack != null ? _snapshot.PrimaryFirewallRack.DisplayName : "Unknown Rack";
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                $"Primary Firewall Host: {hostRackName}   ·   Network ID: '{fw.MgmtNetworkId}'   ·   Auth Token Epoch: #{fw.AuthEpoch}");

            if (_snapshot.TotalFirewallModules > 1)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                    $"Note: {_snapshot.TotalFirewallModules} Firewall Modules detected on this Data Cable network — managing primary module on {hostRackName}.");
            if (!_snapshot.PrimaryFirewallRackOnline)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn,
                    "Host rack is currently OFF or unpowered: wireless beacons are paused until the rack is powered on (PIN protection remains enforced).");

            ImGui.Spacing();

            if (isLaptop)
            {
                MsrImGuiWidgets.InfoBox(
                    "LaptopReadOnlySec",
                    "Security Policy Administration",
                    "For multiplayer security, Firewall Network ID, PIN changes, wireless toggles, and token revocations can only be modified from a physically wired Desktop Computer on this Data Cable network.",
                    MsrImGuiStyle.AccentCyan,
                    badgeText: "READ-ONLY ON LAPTOP");

                ImGui.Spacing();
                MsrImGuiWidgets.KeyValueTable("##LaptopSecSummary", 260f,
                    new MsrKeyValueRow("Network ID", fw.MgmtNetworkId, MsrImGuiStyle.TextPrimary),
                    new MsrKeyValueRow("PIN Protection", fw.HasPin ? "Enabled (Authenticated on this Laptop)" : "Disabled (Open Network)", fw.HasPin ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn),
                    new MsrKeyValueRow("Wireless Management (35m)", fw.WirelessEnabled ? "Enabled" : "Disabled (Direct Tap only)", fw.WirelessEnabled ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted),
                    new MsrKeyValueRow("Stealth Mode (Hide ID)", fw.HideNetworkId ? "Hidden from wireless scans" : "Visible in wireless scans", MsrImGuiStyle.TextSecondary),
                    new MsrKeyValueRow("Token Epoch", $"#{fw.AuthEpoch}", MsrImGuiStyle.AccentCyan));

                if (_activeMotherboard.SavedCredentialCount > 0)
                {
                    ImGui.Spacing();
                    if (MsrImGuiWidgets.Button("Forget Saved PINs on This Laptop", MsrImGuiStyle.ToneDanger))
                    {
                        _activeMotherboard.ClearSavedCredentials();
                        RefreshSnapshot(force: true);
                    }
                }
                return;
            }

            // Wired Desktop Admin Policy Panel (auto-height via InfoBox!)
            MsrImGuiWidgets.InfoBox(
                "WiredAdminSecurityPanel",
                "Network Identity & Access Policy",
                "Changes sync immediately to the Hot-Swap Firewall Module across multiplayer and persist in your world save.",
                MsrImGuiStyle.AccentOrange,
                badgeText: "WIRED ADMIN",
                drawFooter: () =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Network ID (1–24 characters, broadcast name for wireless Laptops):");
                    ImGui.SetNextItemWidth(340f);
                    ImGui.InputText("##SecNetId", ref _secEditNetworkId, 24);

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Access PIN (optional, up to 8 chars — leave blank for Open network):");
                    ImGuiInputTextFlags pinFlags = ImGuiInputTextFlags.CharsNoBlank;
                    if (!_secShowPin) pinFlags |= ImGuiInputTextFlags.Password;
                    ImGui.SetNextItemWidth(220f);
                    ImGui.InputText("##SecPin", ref _secEditPin, 8, pinFlags);
                    ImGui.SameLine();
                    ImGui.Checkbox("Show PIN", ref _secShowPin);
                    ImGui.SameLine();
                    if (MsrImGuiWidgets.Button("Generate 4-Digit", MsrImGuiStyle.ToneDark))
                    {
                        _secEditPin = UnityEngine.Random.Range(1000, 10000).ToString();
                        _secShowPin = true;
                    }

                    ImGui.Spacing();
                    ImGui.Checkbox("Enable Wireless Laptop Management (35 m range)", ref _secEditWireless);
                    ImGui.Checkbox("Hide Network ID (Stealth Mode — requires typing exact ID on Laptop)", ref _secEditHideId);
                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan,
                        "Hosting Policy: PIN ON unlocks Financial Trading  ·  PIN ON + Wireless OFF (Air-Gapped) unlocks Black Box Defense.");

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    if (ControlButton("Save Security Config", MsrImGuiStyle.ToneOk))
                    {
                        _activeMotherboard.SendApplyFirewallConfig(fw, _secEditNetworkId, _secEditPin, _secEditWireless, _secEditHideId, bumpEpoch: false);
                        _secEditNetworkId = MsrFirewallModuleItem.SanitizeNetworkId(_secEditNetworkId);
                        _secEditPin = MsrFirewallModuleItem.SanitizePin(_secEditPin);
                        SetSecurityFeedback("Security configuration saved to Firewall Module.");
                        RefreshSnapshot(force: true);
                    }

                    ImGui.SameLine();
                    if (ControlButton("Rotate PIN & Revoke Laptops", MsrImGuiStyle.ToneOrange))
                    {
                        string freshPin = UnityEngine.Random.Range(1000, 10000).ToString();
                        _secEditPin = freshPin;
                        _secShowPin = true;
                        _activeMotherboard.SendRevokeAllLaptops(fw, freshPin);
                        SetSecurityFeedback($"Rotated PIN to '{freshPin}' and revoked all Laptop sessions (Epoch #{fw.AuthEpoch}).");
                        RefreshSnapshot(force: true);
                    }

                    ImGui.SameLine();
                    if (ControlButton("Revoke All Laptops", MsrImGuiStyle.ToneDanger))
                    {
                        _activeMotherboard.SendRevokeAllLaptops(fw, optionalNewPin: null);
                        SetSecurityFeedback($"Revoked all remembered Laptop sessions (Epoch #{fw.AuthEpoch}).");
                        RefreshSnapshot(force: true);
                    }

                    if (fw.HasPin)
                    {
                        ImGui.SameLine();
                        if (ControlButton("Clear PIN", MsrImGuiStyle.ToneDark))
                        {
                            _secEditPin = string.Empty;
                            _activeMotherboard.SendApplyFirewallConfig(fw, _secEditNetworkId, string.Empty, _secEditWireless, _secEditHideId, bumpEpoch: true);
                            SetSecurityFeedback("Cleared Access PIN — network is now open.");
                            RefreshSnapshot(force: true);
                        }
                    }

                    if (!string.IsNullOrEmpty(_secFeedbackText) && Time.unscaledTime < _secFeedbackExpireTime)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, _secFeedbackText);
                    }
                });
        }

        // =====================================================================
        // TAB 5: LIVE WORKLOADS, HYPERVISOR VMs & NETWORK HARDWARE POOL
        // =====================================================================
        private void DrawWorkloadsTab()
        {
            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(_snapshot);
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(_snapshot);
            int usedContractVcpu = 0, usedRam = 0, usedGpuVram = 0, totalVms = 0, runningVms = 0, runningRdVms = 0;
            float liveContractMhz = 0f, demandContractMhz = 0f, liveRdMhz = 0f;
            float usedGpuTf = 0f, usedStorTb = 0f, usedStorIo = 0f, usedWanGbps = 0f;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                usedContractVcpu += c.TotalCpuCores;
                liveContractMhz += c.TotalLiveCpuMhz;
                demandContractMhz += c.TotalDemandCpuMhz;
                usedRam += c.TotalRamGb;
                usedGpuTf += c.TotalGpuTflops;
                usedGpuVram += c.TotalGpuVramGb;
                usedStorTb += c.TotalStorageTb;
                usedStorIo += c.TotalStorageIoGbps;
                usedWanGbps += c.TotalWanGbps;
                totalVms += c.Vms.Count;
                runningVms += c.RunningVmCount;
            }
            for (int i = 0; i < rdVms.Count; i++)
            {
                MsrVmInstance vm = rdVms[i].Vm;
                if (vm.IsHoldingPoolResources)
                {
                    liveRdMhz += vm.LiveCpuMhz;
                    usedRam += vm.RamGb;
                    usedGpuTf += vm.GpuTflops;
                    usedGpuVram += vm.GpuVramGb;
                }
                if (vm.Status == MsrVmStatus.Running || vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Degraded)
                    runningRdVms++;
            }
            long wkScopeId = MsrHypervisorEngine.GetNetworkScopeId(_snapshot);
            for (int g = 0; g < _snapshot.Groups.Count; g++)
                usedStorTb += MsrResearchEngine.GetGroupRdStorageUsedTb(wkScopeId, _snapshot.Groups[g].GroupName);

            float totalLiveCpuMhz = liveContractMhz + liveRdMhz;
            bool netCpuContention = _snapshot.TotalCpuMhz > 1f && demandContractMhz > _snapshot.TotalCpuMhz * 1.01f;
            float netVcpuRatio = _snapshot.TotalCpuCores > 0 ? (float)usedContractVcpu / _snapshot.TotalCpuCores : 0f;

            int totalAllVms = totalVms + rdVms.Count;
            int runningAllVms = runningVms + runningRdVms;
            string vmSummary = rdVms.Count > 0
                ? $"{runningAllVms}/{totalAllVms} VMs ({rdVms.Count} R&D)"
                : $"{runningVms}/{totalVms} VMs";

            MsrImGuiWidgets.SectionHeader("LIVE NETWORK HARDWARE & UTILIZATION",
                $"{vmSummary} · Active {MsrHardwareSpecs.FormatPower(_snapshot.TotalWatts)} / Peak {MsrHardwareSpecs.FormatPower(_snapshot.TotalPeakWatts)}");
            ImGui.Spacing();

            ImGuiStylePtr stPool = ImGui.GetStyle();
            float poolNameColW = Mathf.Max(190f, ImGui.CalcTextSize("All-Flash SAN Storage").x + stPool.CellPadding.x * 2f + 18f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##PoolTable", 3, flags))
            {
                ImGui.TableSetupColumn("Resource Pool", ImGuiTableColumnFlags.WidthFixed, poolNameColW);
                ImGui.TableSetupColumn("Allocated / Online Capacity", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn("Details & Bottleneck Status", ImGuiTableColumnFlags.WidthStretch, 1.85f);
                ImGui.TableHeadersRow();

                string cpuBarText = netCpuContention
                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(demandContractMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(_snapshot.TotalCpuMhz)} (OVER!)"
                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(totalLiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(_snapshot.TotalCpuMhz)}";
                string cpuDetails = $"{_snapshot.TotalCpus} CPU(s) ({_snapshot.TotalCpuCores} pCPU @ max {_snapshot.MaxCpuClockGhz:F1} GHz) · {usedContractVcpu} customer vCPU ({netVcpuRatio:F2}:1)";
                AddPoolBarRow("Compute CPUs",
                    _snapshot.TotalCpuMhz > 1f ? (netCpuContention ? 1f : totalLiveCpuMhz / _snapshot.TotalCpuMhz) : 0f,
                    cpuBarText,
                    cpuDetails,
                    netCpuContention ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitCompute);
                AddPoolBarRow("ECC Memory",
                    _snapshot.TotalRamGb > 0 ? (float)usedRam / _snapshot.TotalRamGb : 0f,
                    $"{MsrHardwareSpecs.FormatCapacityGb(usedRam)} / {MsrHardwareSpecs.FormatCapacityGb(_snapshot.TotalRamGb)}",
                    $"{_snapshot.TotalRams} DIMM(s) installed across Compute hosts",
                    MsrImGuiStyle.AccentCyan);
                AddPoolBarRow("GPU Accelerators",
                    _snapshot.TotalGpuTflops > 0.01f ? usedGpuTf / _snapshot.TotalGpuTflops : 0f,
                    $"{usedGpuTf:F0} / {_snapshot.TotalGpuTflops:F0} TF",
                    $"VRAM {usedGpuVram}/{_snapshot.TotalGpuVramGb} GB · {_snapshot.TotalGpus} GPU card(s) — Rendering & AI",
                    MsrImGuiStyle.AccentOrange);
                AddPoolBarRow("All-Flash SAN Storage",
                    _snapshot.TotalStorageTb > 0.01f ? usedStorTb / _snapshot.TotalStorageTb : 0f,
                    $"{MsrHardwareSpecs.FormatStorageTb(usedStorTb)} / {MsrHardwareSpecs.FormatStorageTb(_snapshot.TotalStorageTb)}",
                    $"I/O {usedStorIo:F1}/{_snapshot.TotalStorageThroughputGbps:F1} GB/s · {_snapshot.TotalSsds} SSD(s) across {_snapshot.StorageServers} Storage Server(s)",
                    MsrImGuiStyle.UnitStorage);
                AddPoolBarRow("LAN Switch Fabric",
                    _snapshot.TotalLanMaxServers > 0 ? (float)_snapshot.ManagedServers / _snapshot.TotalLanMaxServers : 0f,
                    $"{_snapshot.ManagedServers} / {_snapshot.TotalLanMaxServers} Servers",
                    _snapshot.LanCapacityShortfall
                        ? "OVER-SUBSCRIBED: Add LAN Switch Modules! Controls Live Migration speed."
                        : $"{MsrHardwareSpecs.FormatBandwidthGbps(_snapshot.TotalLanFabricGbps)} ({_snapshot.TotalLanFabricGbps / 8f:F2} GB/s) · {_snapshot.TotalLanModules} LAN module(s)",
                    _snapshot.LanCapacityShortfall ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitNetwork);
                AddPoolBarRow("WAN External Uplinks",
                    _snapshot.TotalWanBandwidthGbps > 0.01f ? usedWanGbps / _snapshot.TotalWanBandwidthGbps : 0f,
                    _snapshot.TotalWanBandwidthGbps > 0.01f
                        ? $"{usedWanGbps:F1} / {_snapshot.TotalWanBandwidthGbps:F1} Gbps"
                        : "0 Gbps (Offline)",
                    _snapshot.BestWanTier > 0
                        ? $"{_snapshot.TotalWanBandwidthGbps / 8f:F2} GB/s · Latency {_snapshot.BestWanLatencyMs} ms (T{_snapshot.BestWanTier}) · Contract & R&D transfers"
                        : "Install a Hot-Swap WAN Uplink Module to download and host Contracts",
                    MsrImGuiStyle.AccentCyan);
                AddPoolRow("Firewall & Security",
                    MsrHardwareSpecs.FormatSecurityLevelShort(_snapshot.SecurityLevel),
                    _snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox
                        ? $"Air-gapped PIN-locked enclave ('{_snapshot.SecurityNetworkId}') — qualifies for Black Box Defense!"
                        : _snapshot.HasFirewall
                            ? $"ID '{_snapshot.SecurityNetworkId}' · PIN {(_snapshot.HasPin ? "ON" : "OFF")} · Wireless {(_snapshot.WirelessEnabled ? "ON" : "OFF")} (configure in Security tab)"
                            : "No Firewall Module installed",
                    _snapshot.SecurityLevel == MsrSecurityLevel.HardenedBlackBox ? MsrImGuiStyle.StatusOk
                        : _snapshot.HasFirewall ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusErr);

                ImGui.EndTable();
            }

            ImGui.Spacing();
            string liveVmsHint = rdVms.Count > 0 && netContracts.Count > 0
                ? $"{runningAllVms} running · {netContracts.Count} contract(s) + {rdVms.Count} R&D worker(s)"
                : rdVms.Count > 0
                    ? $"{runningRdVms} R&D worker VM(s) active across farm"
                    : $"{runningVms} running across {netContracts.Count} contract(s)";
            MsrImGuiWidgets.SectionHeader($"LIVE HYPERVISOR VMs ({totalAllVms})", liveVmsHint, MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (totalAllVms == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NoActiveVmsInfo",
                    "No VMs currently deployed on this network",
                    "Accept a Contract from the Contracts tab or start a Research project on an R&D-enabled Server Group to spawn live VMs onto your farm.",
                    MsrImGuiStyle.TextSecondary,
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Open Contract Offers##WkToOffers", MsrImGuiStyle.ToneOrange))
                        {
                            _contractsSubTab = ContractsSubTab.Offers;
                            _activeTab = ConsoleTab.Contracts;
                        }
                    });
            }
            else
            {
                // Optional Group filter combo
                if (_snapshot.Groups.Count > 1)
                {
                    string fPrev = string.IsNullOrEmpty(_workloadsGroupFilter) ? "Filter: All Groups" : $"Group: {_workloadsGroupFilter}";
                    ImGui.SetNextItemWidth(Mathf.Clamp(ImGui.CalcTextSize(fPrev).x + 56f, 250f, 360f));
                    if (ImGui.BeginCombo("##WorkloadsGrpFilter", fPrev))
                    {
                        if (ImGui.Selectable("All Groups##wkg_all", string.IsNullOrEmpty(_workloadsGroupFilter)))
                            _workloadsGroupFilter = string.Empty;
                        for (int g = 0; g < _snapshot.Groups.Count; g++)
                        {
                            string gn = _snapshot.Groups[g].GroupName;
                            if (ImGui.Selectable($"{gn}##wkg_{g}", string.Equals(_workloadsGroupFilter, gn, StringComparison.OrdinalIgnoreCase)))
                                _workloadsGroupFilter = gn;
                        }
                        ImGui.EndCombo();
                    }
                    ImGui.Spacing();
                }

                ImGuiStylePtr st = ImGui.GetStyle();
                float stColW = Mathf.Max(112f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + st.CellPadding.x * 2f + 6f);
                if (ImGui.BeginTable("##LiveVmsTable", 6, flags))
                {
                    ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stColW);
                    ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                    ImGui.TableSetupColumn("Workload & Group", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                    ImGui.TableSetupColumn("Physical Host Server", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                    ImGui.TableSetupColumn("Allocated Resources", ImGuiTableColumnFlags.WidthStretch, 1.25f);
                    ImGui.TableSetupColumn("State / Progress", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                    ImGui.TableHeadersRow();

                    float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (!string.IsNullOrEmpty(_workloadsGroupFilter) &&
                            !string.Equals(c.GroupName, _workloadsGroupFilter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            MsrVmInstance vm = c.Vms[vi];
                            (string vst, Vector4 vcol) = GetVmStatusBadge(vm.Status);
                            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                            ImGui.TableSetColumnIndex(0);
                            MsrImGuiWidgets.Badge(vst, vcol);

                            ImGui.TableSetColumnIndex(1);
                            DrawVmNameWithClassBadge(vm, MsrImGuiStyle.TextPrimary);

                            ImGui.TableSetColumnIndex(2);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"[{c.GroupName}]");
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                                MsrImGuiWidgets.TruncateToWidth(c.Title, ImGui.GetContentRegionAvail().x));

                            ImGui.TableSetColumnIndex(3);
                            string hostStr = vm.HostComputeRefId != 0L
                                ? $"{vm.HostComputeName} ({vm.HostRackName})"
                                : "— unplaced —";
                            MsrImGuiWidgets.TextColored(vm.HostComputeRefId != 0L ? MsrImGuiStyle.UnitCompute : MsrImGuiStyle.TextMuted,
                                MsrImGuiWidgets.TruncateToWidth(hostStr, ImGui.GetContentRegionAvail().x));

                            ImGui.TableSetColumnIndex(4);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                                MsrImGuiWidgets.TruncateToWidth(FormatVmFootprint(vm), ImGui.GetContentRegionAvail().x));

                            ImGui.TableSetColumnIndex(5);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                                MsrImGuiWidgets.TruncateToWidth(vm.StatusNote, ImGui.GetContentRegionAvail().x));
                        }
                    }

                    // Live Ephemeral R&D Worker VMs
                    for (int ri = 0; ri < rdVms.Count; ri++)
                    {
                        MsrHypervisorEngine.MsrRdVmEntry entry = rdVms[ri];
                        if (!string.IsNullOrEmpty(_workloadsGroupFilter) &&
                            !string.Equals(entry.GroupName, _workloadsGroupFilter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        MsrVmInstance vm = entry.Vm;
                        (string vst, Vector4 vcol) = GetVmStatusBadge(vm.Status);
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.Badge(vst, vcol);

                        ImGui.TableSetColumnIndex(1);
                        DrawVmNameWithClassBadge(vm, MsrImGuiStyle.AccentOrange);

                        ImGui.TableSetColumnIndex(2);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"[R&D · {entry.GroupName}]");
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            MsrImGuiWidgets.TruncateToWidth(entry.ProjectTitle, ImGui.GetContentRegionAvail().x));

                        ImGui.TableSetColumnIndex(3);
                        string hostStr = vm.HostComputeRefId != 0L
                            ? $"{vm.HostComputeName} ({vm.HostRackName})"
                            : "— unplaced —";
                        MsrImGuiWidgets.TextColored(vm.HostComputeRefId != 0L ? MsrImGuiStyle.UnitCompute : MsrImGuiStyle.TextMuted,
                            MsrImGuiWidgets.TruncateToWidth(hostStr, ImGui.GetContentRegionAvail().x));

                        ImGui.TableSetColumnIndex(4);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                            MsrImGuiWidgets.TruncateToWidth(FormatVmFootprint(vm), ImGui.GetContentRegionAvail().x));

                        ImGui.TableSetColumnIndex(5);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                            MsrImGuiWidgets.TruncateToWidth(vm.StatusNote, ImGui.GetContentRegionAvail().x));
                    }

                    ImGui.EndTable();
                }
            }

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader("8 HOSTING PATHS — WHOLE-NETWORK READINESS", "Per-Group readiness in Groups tab", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            var networkPaths = MsrServerGroups.EvaluateHostingPaths(
                _snapshot.TotalCpuCores,
                _snapshot.TotalRamGb,
                _snapshot.TotalGpuTflops,
                _snapshot.TotalGpuVramGb,
                _snapshot.TotalStorageTb,
                _snapshot.TotalStorageThroughputGbps,
                _snapshot.TotalLanMaxServers,
                _snapshot.LanCapacityShortfall,
                _snapshot.TotalWanBandwidthGbps,
                _snapshot.BestWanTier,
                _snapshot.HasFirewall && _snapshot.HasPin && _snapshot.PrimaryFirewallRackOnline,
                _snapshot.SecurityLevel);

            DrawHostingPathsTable("##HostingPathsTable", networkPaths);
        }

        private static void AddPoolBarRow(string name, float fraction, string barText, string notes, Vector4 col)
        {
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextColored(col, name);
            ImGui.TableSetColumnIndex(1);
            Vector4 barCol = col == MsrImGuiStyle.StatusErr ? MsrImGuiStyle.StatusErr
                           : fraction > 0.90f ? MsrImGuiStyle.StatusWarn
                           : col;
            MsrImGuiWidgets.UsageBar(fraction, barText, barCol);
            ImGui.TableSetColumnIndex(2);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                MsrImGuiWidgets.TruncateToWidth(notes, ImGui.GetContentRegionAvail().x));
        }

        private static void DrawHostingPathsTable(string tableId, List<MsrHostingPathReadiness> paths)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float colModeW  = Mathf.Max(118f, ImGui.CalcTextSize("Hardened SLA").x + st.CellPadding.x * 2f + 12f);
            float colReadyW = Mathf.Max(124f, MsrImGuiWidgets.MeasureBadgeWidth("SET POLICY") + st.CellPadding.x * 2f + 8f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(tableId, 4, flags))
            {
                ImGui.TableSetupColumn("Hosting Path", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, colModeW);
                ImGui.TableSetupColumn("Readiness", ImGuiTableColumnFlags.WidthFixed, colReadyW);
                ImGui.TableSetupColumn("Hardware Focus & Missing Requirements", ImGuiTableColumnFlags.WidthStretch, 2.0f);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < paths.Count; i++)
                {
                    MsrHostingPathReadiness p = paths[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
                    ImGui.TableSetColumnIndex(0);
                    string pNameFit = MsrImGuiWidgets.TruncateToWidth(p.Name, Mathf.Max(80f, ImGui.GetContentRegionAvail().x));
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, pNameFit);
                    if (pNameFit != p.Name && ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip(p.Name);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, p.Mode);
                    ImGui.TableSetColumnIndex(2);
                    string readyBadge = p.IsReady ? "READY" : (p.IsPolicyOnly ? "SET POLICY" : "NEEDS HW");
                    Vector4 readyCol  = p.IsReady ? MsrImGuiStyle.StatusOk : (p.IsPolicyOnly ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.StatusWarn);
                    MsrImGuiWidgets.Badge(readyBadge, readyCol);
                    ImGui.TableSetColumnIndex(3);
                    string detailRaw = p.IsReady
                        ? p.FocusSummary
                        : p.IsPolicyOnly
                            ? p.MissingSummary
                            : $"Missing: {p.MissingSummary}";
                    string detailFit = MsrImGuiWidgets.TruncateToWidth(detailRaw, Mathf.Max(80f, ImGui.GetContentRegionAvail().x));
                    MsrImGuiWidgets.TextColored(p.IsReady ? MsrImGuiStyle.TextSecondary : readyCol, detailFit);
                    if (detailFit != detailRaw && ImGui.IsItemHovered())
                        MsrImGuiWidgets.ShowTooltip(detailRaw);
                }

                ImGui.EndTable();
            }
        }

        private static void AddPoolRow(string name, string count, string notes, Vector4 col)
        {
            float rowH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.TextColored(col, name);
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                MsrImGuiWidgets.TruncateToWidth(count, ImGui.GetContentRegionAvail().x));
            ImGui.TableSetColumnIndex(2);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                MsrImGuiWidgets.TruncateToWidth(notes, ImGui.GetContentRegionAvail().x));
        }

        // =====================================================================
        // TAB 6: CONTRACTS, SPAWNED VMs, DOWNLOADS, MIGRATIONS & CHANGE ORDERS
        // =====================================================================
        private void DrawContractsTab()
        {
            MsrHypervisorEngine.EnsureOffersPopulated();
            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(_snapshot);

            int totalVms = 0, runningVms = 0, pendingOrders = 0, activeXfers = 0, slaIncomePerHour = 0;
            float payMult = MsrConfig.ContractPayoutMultiplier;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                totalVms += c.Vms.Count;
                runningVms += c.RunningVmCount;
                if (c.PendingOrder != null) pendingOrders++;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    c.Phase == MsrContractPhase.Migrating || c.Phase == MsrContractPhase.Terminating)
                    activeXfers++;
                if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                    c.Phase != MsrContractPhase.Downloading && c.Phase != MsrContractPhase.Terminating)
                    slaIncomePerHour += Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * payMult));
            }

            // 1. Top Contracts KPI Strip
            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("DATACENTER CREDITS", $"{MsrHypervisorEngine.AccountCredits:N0} Cr",
                    slaIncomePerHour > 0 ? $"+{slaIncomePerHour:N0} Cr/hr active SLA" : "Accept contracts to earn Cr", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("ACTIVE CONTRACTS", $"{netContracts.Count} Active",
                    $"{runningVms} / {totalVms} VMs online", MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("CHANGE ORDERS", pendingOrders > 0 ? $"{pendingOrders} Pending!" : "None",
                    pendingOrders > 0 ? "Approve or decline below" : "All contracts steady",
                    pendingOrders > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk),
                new MsrKpiItem("TRANSFER PIPES", $"WAN {_snapshot.TotalWanBandwidthGbps / 8f:F2} GB/s",
                    $"LAN {_snapshot.TotalLanFabricGbps / 8f:F2} GB/s · {activeXfers} active xfer", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("SECTOR REPUTATION", $"Rank {MsrHypervisorEngine.GetHighestRank()} / 4",
                    $"{MsrHypervisorEngine.AvailableOffers.Count} open offers", MsrImGuiStyle.UnitStorage));

            ImGui.Spacing();

            // 1B. Credit Card Payout Strip (Single Card or Multi-Card Picker + "Fill All Cards" Spillover)
            DrawCreditCardPayoutBar();
            ImGui.Spacing();

            // 2. Sub-Tab Selector Bar
            string actLbl = pendingOrders > 0
                ? $"Active Contracts ({netContracts.Count} · !{pendingOrders})"
                : $"Active Contracts ({netContracts.Count})";
            if (MsrImGuiWidgets.Button(actLbl, _contractsSubTab == ContractsSubTab.Active ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                _contractsSubTab = ContractsSubTab.Active;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Available Offers ({MsrHypervisorEngine.AvailableOffers.Count})", _contractsSubTab == ContractsSubTab.Offers ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                _contractsSubTab = ContractsSubTab.Offers;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Reputation & History", _contractsSubTab == ContractsSubTab.Reputation ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                _contractsSubTab = ContractsSubTab.Reputation;

            if (_contractsSubTab == ContractsSubTab.Offers)
            {
                ImGui.SameLine();
                float refW = MsrImGuiWidgets.MeasureButtonWidth("Refresh Offers") + 6f;
                MsrImGuiWidgets.AlignRight(refW, minGap: 10f);
                if (ControlButton("Refresh Offers##RefOffersBtn", MsrImGuiStyle.ToneDark))
                {
                    _activeMotherboard.SendRefreshOffers();
                    SetContractFeedback("Refreshed available client contract offers.");
                }
            }

            if (!string.IsNullOrEmpty(_contractFeedbackText) && Time.unscaledTime < _contractFeedbackExpireTime)
            {
                ImGui.Spacing();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, _contractFeedbackText);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (_contractsSubTab == ContractsSubTab.Active)
                DrawActiveContractsSubTab(netContracts);
            else if (_contractsSubTab == ContractsSubTab.Offers)
                DrawAvailableOffersSubTab();
            else
                DrawReputationAndHistorySubTab();
        }

        private void DrawCreditCardPayoutBar()
        {
            long availCredits = MsrHypervisorEngine.AccountCredits;
            List<MsrCarriedCreditCard> cards = MsrCreditCardPayout.ScanCarriedCards(InventoryManager.ParentHuman);
            long totalFreeRoom = MsrCreditCardPayout.ComputeTotalFreeRoom(cards);

            if (cards.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "CreditCardPayoutBarEmpty",
                    $"Credit Card Payout   —   Account Balance: {availCredits:N0} Cr",
                    "Carry a Credit Card in your Hands, Uniform, Suit, Belt, or Backpack to withdraw Datacenter Account Credits (vanilla 100,000 Cr cap per card; overflow stays safely in your Datacenter Account).",
                    MsrImGuiStyle.TextMuted,
                    badgeText: "NO CARD");
                return;
            }

            // Ensure selected card stays valid (prefer existing selection, else first non-full card, else first card)
            MsrCarriedCreditCard selected = null;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].ReferenceId == _selectedCreditCardId)
                {
                    selected = cards[i];
                    break;
                }
            }
            if (selected == null || (selected.IsFull && totalFreeRoom > 0))
            {
                selected = cards[0];
                for (int i = 0; i < cards.Count; i++)
                {
                    if (!cards[i].IsFull)
                    {
                        selected = cards[i];
                        break;
                    }
                }
                _selectedCreditCardId = selected.ReferenceId;
            }

            string badgeTxt = cards.Count == 1
                ? (selected.IsFull ? "CARD FULL" : "CREDIT CARD")
                : (totalFreeRoom <= 0 ? "ALL CARDS FULL" : $"{cards.Count} CARDS");
            Vector4 accent = totalFreeRoom <= 0 ? MsrImGuiStyle.StatusWarn
                           : availCredits > 0 ? MsrImGuiStyle.StatusOk
                           : MsrImGuiStyle.AccentCyan;

            string title = cards.Count == 1
                ? $"Credit Card Payout   —   {MsrCreditCardPayout.FormatCardOption(selected)}"
                : $"Credit Card Payout   —   {cards.Count} Carried Cards ({totalFreeRoom:N0} Cr total free room · 100,000 Cr cap/card)";

            MsrImGuiWidgets.InfoBox(
                "CreditCardPayoutBar",
                title,
                null,
                accent,
                badgeText: badgeTxt,
                drawFooter: () =>
                {
                    if (cards.Count > 1)
                    {
                        ImGui.SetNextItemWidth(380f);
                        string comboPrev = MsrCreditCardPayout.FormatCardOption(selected);
                        if (ImGui.BeginCombo("##CreditCardPicker", comboPrev))
                        {
                            for (int i = 0; i < cards.Count; i++)
                            {
                                MsrCarriedCreditCard c = cards[i];
                                bool isCur = c.ReferenceId == selected.ReferenceId;
                                string lbl = $"{MsrCreditCardPayout.FormatCardOption(c)}##cc_{c.ReferenceId}";
                                if (ImGui.Selectable(lbl, isCur))
                                {
                                    _selectedCreditCardId = c.ReferenceId;
                                    selected = c;
                                }
                            }
                            ImGui.EndCombo();
                        }
                        ImGui.SameLine();
                    }

                    long maxToSelected = Math.Min(availCredits, (long)selected.FreeRoom);
                    long maxToAll = Math.Min(availCredits, totalFreeRoom);
                    bool anyButtonDrawn = false;

                    if (maxToSelected > 0L)
                    {
                        if (maxToSelected > 1000L)
                        {
                            if (ControlButton("+1,000 Cr##cc_1k", MsrImGuiStyle.TonePrimary))
                            {
                                _activeMotherboard.SendWithdrawToCards(1000L, new[] { selected.ReferenceId });
                                SetContractFeedback($"Paid out 1,000 Cr -> {selected.LocationLabel} ({selected.CardLabel}).");
                                RefreshSnapshot(force: true);
                            }
                            ImGui.SameLine();
                            anyButtonDrawn = true;
                        }

                        if (maxToSelected > 10000L)
                        {
                            if (ControlButton("+10,000 Cr##cc_10k", MsrImGuiStyle.TonePrimary))
                            {
                                _activeMotherboard.SendWithdrawToCards(10000L, new[] { selected.ReferenceId });
                                SetContractFeedback($"Paid out 10,000 Cr -> {selected.LocationLabel} ({selected.CardLabel}).");
                                RefreshSnapshot(force: true);
                            }
                            ImGui.SameLine();
                            anyButtonDrawn = true;
                        }

                        string maxLbl = cards.Count == 1
                            ? $"Withdraw Max ({maxToSelected:N0} Cr)##cc_max"
                            : $"Withdraw to Card ({maxToSelected:N0} Cr)##cc_max";
                        if (ControlButton(maxLbl, MsrImGuiStyle.ToneOk))
                        {
                            _activeMotherboard.SendWithdrawToCards(maxToSelected, new[] { selected.ReferenceId });
                            SetContractFeedback($"Paid out {maxToSelected:N0} Cr -> {selected.LocationLabel} ({selected.CardLabel}).");
                            RefreshSnapshot(force: true);
                        }
                        anyButtonDrawn = true;
                    }

                    if (cards.Count > 1 && maxToAll > 0L && maxToAll > maxToSelected)
                    {
                        if (anyButtonDrawn) ImGui.SameLine();
                        if (ControlButton($"Fill All Cards ({maxToAll:N0} Cr)##cc_fillall", MsrImGuiStyle.ToneOrange))
                        {
                            // Priority spillover: Selected card first (if non-full), then Hands -> Uniform -> Suit -> Belt -> Backpack
                            var orderedIds = new List<long>(cards.Count);
                            if (!selected.IsFull) orderedIds.Add(selected.ReferenceId);
                            for (int i = 0; i < cards.Count; i++)
                                if (!cards[i].IsFull && cards[i].ReferenceId != selected.ReferenceId)
                                    orderedIds.Add(cards[i].ReferenceId);

                            if (orderedIds.Count > 0)
                            {
                                _activeMotherboard.SendWithdrawToCards(maxToAll, orderedIds.ToArray());
                                SetContractFeedback($"Spilled {maxToAll:N0} Cr across carried Credit Cards (Hands -> Uniform -> Backpack).");
                                RefreshSnapshot(force: true);
                            }
                        }
                        anyButtonDrawn = true;
                    }

                    if (!anyButtonDrawn)
                    {
                        string statusMsg = availCredits <= 0L
                            ? "No Account Credits to withdraw yet — earn Credits from active Contracts."
                            : "All carried Credit Cards are full (100,000 Cr max). Swap in an empty card to withdraw more.";
                        MsrImGuiWidgets.TextColored(availCredits <= 0L ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.StatusWarn, statusMsg);
                    }
                });
        }

        private void DrawActiveContractsSubTab(List<MsrActiveContract> contracts)
        {
            if (contracts.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NoActiveContractsBox",
                    "No Active Contracts on this Data Cable network",
                    "Assign your 2U Compute & 2U Storage Servers into a Server Group, install a LAN Switch + WAN Uplink Module, and accept an offer from Available Offers to download and spawn your first VMs.",
                    MsrImGuiStyle.AccentOrange,
                    badgeText: "READY",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Browse Available Offers##EmptyToOffers", MsrImGuiStyle.ToneOrange))
                            _contractsSubTab = ContractsSubTab.Offers;
                        ImGui.SameLine();
                        if (MsrImGuiWidgets.Button("Manage Server Groups##EmptyToGroups", MsrImGuiStyle.TonePrimary))
                            _activeTab = ConsoleTab.Groups;
                    });
                return;
            }

            for (int i = 0; i < contracts.Count; i++)
            {
                DrawActiveContractCard(contracts[i]);
                ImGui.Spacing();
            }
        }

        private void DrawActiveContractCard(MsrActiveContract c)
        {
            (string phTxt, Vector4 phCol) = GetContractPhaseBadge(c);
            string pathShort = MsrContractGenerator.GetPathShortName(c.Path);
            int dispPayout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            string payoutTxt = c.Phase == MsrContractPhase.Terminating
                ? $"OFFBOARDING  ·  Notice Window {FormatTimeShort(c.BatchDeadlineRemainingSec)}  ·  Earned {c.TotalEarnedCredits:N0} Cr"
                : c.Mode == MsrWorkloadMode.SlaContinuous
                    ? $"SLA {c.SlaHealth:F0}%  ·  +{dispPayout:N0} Cr/hr  ·  Earned {c.TotalEarnedCredits:N0} Cr"
                    : $"BATCH  ·  Reward {dispPayout:N0} Cr  ·  Deadline {FormatTimeShort(c.BatchDeadlineRemainingSec)}";

            float minTotalTb = c.MinVms * c.VmStorageTb + c.MinExtraStorageTb;
            float maxTotalTb = c.MaxVms * c.VmStorageTb + c.MaxExtraStorageTb;
            string boundsLine = c.CanScale
                ? $"VMs: {c.Vms.Count} (Range {c.MinVms}–{c.MaxVms})   ·   SAN: {MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)} (Range {MsrHardwareSpecs.FormatStorageTb(minTotalTb)}–{MsrHardwareSpecs.FormatStorageTb(maxTotalTb)})"
                : $"VMs: {c.Vms.Count} (Fixed)   ·   SAN: {MsrHardwareSpecs.FormatStorageTb(c.TotalStorageTb)}";
            string hwLine = $"{c.TotalCpuCores} vCPU  ·  {MsrHardwareSpecs.FormatCapacityGb(c.TotalRamGb)} RAM" +
                            (c.TotalGpuTflops > 0.01f ? $"  ·  {c.TotalGpuTflops:F0} TF ({c.TotalGpuVramGb} GB VRAM)" : string.Empty) +
                            $"  ·  {c.TotalStorageIoGbps:F1} GB/s I/O  ·  {c.TotalWanGbps:F1} Gbps WAN";

            string groupTag = c.Phase == MsrContractPhase.Migrating
                ? $"Group: {c.GroupName} -> {c.MigratingToGroup}"
                : $"Group: {c.GroupName}";

            bool isExpanded = _expandedContractIds.Contains(c.ContractId);

            MsrImGuiWidgets.InfoBox(
                $"ActiveContractCard_{c.ContractId}",
                $"{c.Title}   —   {c.ClientName}   [{c.VmPrefix}]   [T{c.Tier} {pathShort}]   [{groupTag}]",
                $"{payoutTxt}\n{boundsLine}   |   {hwLine}\nStatus: {c.HealthNote}",
                phCol,
                badgeText: phTxt,
                drawFooter: () =>
                {
                    // Live Progress Bars (WAN Download / LAN Live Migration / Batch Compute / WAN Upload)
                    if (c.Phase == MsrContractPhase.Downloading)
                    {
                        string eta = FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                        MsrImGuiWidgets.UsageBar(c.TransferFraction,
                            $"Downloading {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta}",
                            MsrImGuiStyle.AccentCyan);
                    }
                    else if (c.Phase == MsrContractPhase.Migrating)
                    {
                        string eta = FormatEta(c.MigrationTotalGb - c.MigrationDoneGb, c.LastMigrationRateGBps);
                        MsrImGuiWidgets.UsageBar(c.MigrationFraction,
                            $"Live Migrating -> {c.MigratingToGroup}: {c.MigrationDoneGb:F1} / {c.MigrationTotalGb:F1} GB ({c.MigrationFraction * 100f:F0}%) · {c.MigrationBottleneck} · ETA {eta}",
                            MsrImGuiStyle.AccentOrange);
                    }
                    else if (c.Phase == MsrContractPhase.Uploading)
                    {
                        string eta = FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                        MsrImGuiWidgets.UsageBar(c.TransferFraction,
                            $"Uploading Results {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta}",
                            MsrImGuiStyle.StatusOk);
                    }
                    else if (c.Phase == MsrContractPhase.Terminating)
                    {
                        string eta = FormatEta(c.TransferTotalGb - c.TransferDoneGb, c.LastTransferRateGBps);
                        MsrImGuiWidgets.UsageBar(c.TransferFraction,
                            $"Offboarding {c.TransferDoneGb:F1} / {c.TransferTotalGb:F1} GB ({c.TransferFraction * 100f:F0}%) · {c.TransferBottleneck} · ETA {eta} · Notice {FormatTimeShort(c.BatchDeadlineRemainingSec)}",
                            MsrImGuiStyle.AccentOrange);
                    }
                    else if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        MsrImGuiWidgets.UsageBar(c.BatchFraction,
                            $"Batch Compute {c.BatchFraction * 100f:F0}% · Deadline {FormatTimeShort(c.BatchDeadlineRemainingSec)} remaining",
                            MsrImGuiStyle.UnitCompute);
                    }

                    // Pending Customer Scaling Change Order banner (inside footer, no nested table!)
                    if (c.PendingOrder != null)
                    {
                        MsrChangeOrder ord = c.PendingOrder;
                        ImGui.Spacing();
                        ImGui.Separator();
                        ImGui.Spacing();

                        MsrImGuiWidgets.Badge(ord.IsScaleUp ? "SCALE-UP ORDER" : "SCALE-DOWN ORDER",
                            ord.IsScaleUp ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);
                        ImGui.SameLine();
                        int dispDeltaPay = Mathf.RoundToInt(ord.DeltaPayoutPerCycle * MsrConfig.ContractPayoutMultiplier);
                        string deltaSign = dispDeltaPay >= 0 ? "+" : "";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary,
                            $"{ord.Reason}   ({deltaSign}{dispDeltaPay:N0} Cr/hr  ·  Expires in {FormatTimeShort(ord.ExpiresInSeconds)})");

                        bool canApprove = MsrHypervisorEngine.CanApproveChangeOrder(_snapshot, c, out string blockReason);
                        if (!canApprove)
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Capacity check: {blockReason} — add hardware or migrate another contract first.");

                        if (canApprove)
                        {
                            if (ControlButton($"Approve##app_{c.ContractId}", MsrImGuiStyle.ToneOk))
                            {
                                _activeMotherboard.SendResolveChangeOrder(GetAnchorRackForGroupOps(), c.ContractId, ord.OrderId, approve: true);
                                SetContractFeedback($"Approved Change Order on '{c.Title}'.");
                                RefreshSnapshot(force: true);
                            }
                        }
                        else
                        {
                            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
                            MsrImGuiWidgets.Button($"Approve (Insufficient HW)##appdis_{c.ContractId}", MsrImGuiStyle.ToneDark);
                            ImGui.PopStyleColor();
                        }

                        ImGui.SameLine();
                        if (ControlButton($"{(ord.IsScaleDown ? "Accept Scale-Down" : "Decline")}##dec_{c.ContractId}", MsrImGuiStyle.ToneDark))
                        {
                            _activeMotherboard.SendResolveChangeOrder(GetAnchorRackForGroupOps(), c.ContractId, ord.OrderId, approve: false);
                            SetContractFeedback(ord.IsScaleDown ? $"Applied scale-down on '{c.Title}'." : $"Declined expansion on '{c.Title}'.");
                            RefreshSnapshot(force: true);
                        }
                    }

                    ImGui.Spacing();

                    // Action Bar: Show/Hide VMs + Auto-Approve Toggle + Migrate to Group + Cancel
                    if (MsrImGuiWidgets.Button(isExpanded ? $"Hide VMs ({c.Vms.Count})##vmtog_{c.ContractId}" : $"Show VMs ({c.Vms.Count})##vmtog_{c.ContractId}", MsrImGuiStyle.TonePrimary))
                    {
                        if (isExpanded) _expandedContractIds.Remove(c.ContractId);
                        else _expandedContractIds.Add(c.ContractId);
                    }

                    if (c.CanScale && c.Phase != MsrContractPhase.Terminating)
                    {
                        ImGui.SameLine();
                        bool aa = c.AutoApproveScaling;
                        if (ImGui.Checkbox($"Auto-Approve Scaling##aa_{c.ContractId}", ref aa) && !_viewOnly)
                        {
                            _activeMotherboard.SendSetAutoApprove(c.ContractId, aa);
                            SetContractFeedback(aa ? $"Auto-Approve enabled for '{c.Title}'." : $"Auto-Approve disabled for '{c.Title}'.");
                        }
                    }

                    if (c.Phase == MsrContractPhase.Running && !_viewOnly && _snapshot.Groups.Count > 1)
                    {
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(250f);
                        if (ImGui.BeginCombo($"##MigCombo_{c.ContractId}", "Live Migrate to Group..."))
                        {
                            float payloadGb = c.ComputeMigrationPayloadGb();
                            for (int g = 0; g < _snapshot.Groups.Count; g++)
                            {
                                MsrGroupSnapshot dst = _snapshot.Groups[g];
                                if (string.Equals(dst.GroupName, c.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                                bool canMig = MsrHypervisorEngine.CanMigrateContractTo(_snapshot, c, dst.GroupName, out string mReason);
                                float estSec = EstimateMigrationSeconds(c.GroupName, dst.GroupName, payloadGb);
                                string itemTxt = canMig
                                    ? $"{dst.GroupName}  (READY · {payloadGb:F0} GB · ~{FormatTimeShort(estSec)})##mig_{c.ContractId}_{g}"
                                    : $"{dst.GroupName}  [{mReason}]##mig_{c.ContractId}_{g}";
                                if (ImGui.Selectable(itemTxt, false, canMig ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
                                {
                                    _activeMotherboard.SendMigrateContract(GetAnchorRackForGroupOps(), c.ContractId, dst.GroupName);
                                    SetContractFeedback($"Started Live Migration of '{c.Title}' -> '{dst.GroupName}'.");
                                    RefreshSnapshot(force: true);
                                }
                            }
                            ImGui.EndCombo();
                        }
                    }

                    bool isTerminating = c.Phase == MsrContractPhase.Terminating;
                    bool isLongTermActive = c.Mode == MsrWorkloadMode.SlaContinuous &&
                                            (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
                    string cancelLabel = isTerminating ? "Force Cut (-Rep)"
                                       : isLongTermActive ? "End Contract"
                                       : "Cancel";
                    float cancelW = MsrImGuiWidgets.MeasureButtonWidth(cancelLabel) + 6f;
                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(cancelW, minGap: 8f);
                    if (ControlButton($"{cancelLabel}##can_{c.ContractId}", isTerminating ? MsrImGuiStyle.ToneDanger : (isLongTermActive ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDanger)))
                    {
                        _activeMotherboard.SendCancelContract(c.ContractId, forceImmediate: isTerminating);
                        SetContractFeedback(isTerminating
                            ? $"Force-terminated '{c.Title}' immediately."
                            : isLongTermActive
                                ? $"Termination notice sent for '{c.Title}' — offboarding VMs & SAN over WAN."
                                : $"Terminated contract '{c.Title}'.");
                        RefreshSnapshot(force: true);
                    }
                });

            // Render expanded Spawned VMs Table OUTSIDE InfoBox (avoids nested ImDrawList.ChannelsSplit!)
            if (isExpanded && c.Vms.Count > 0)
            {
                ImGuiStylePtr st = ImGui.GetStyle();
                float stColW = Mathf.Max(112f, MsrImGuiWidgets.MeasureBadgeWidth("DOWNLOADING") + st.CellPadding.x * 2f + 6f);
                ImGuiTableFlags tblFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                           ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
                if (ImGui.BeginTable($"##ContractVmsTbl_{c.ContractId}", 5, tblFlags))
                {
                    ImGui.TableSetupColumn("VM Status", ImGuiTableColumnFlags.WidthFixed, stColW);
                    ImGui.TableSetupColumn("VM Name", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                    ImGui.TableSetupColumn("Physical Host Server", ImGuiTableColumnFlags.WidthStretch, 1.2f);
                    ImGui.TableSetupColumn("Resources", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                    ImGui.TableSetupColumn("Note / Progress", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                    ImGui.TableHeadersRow();

                    float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        MsrVmInstance vm = c.Vms[v];
                        (string vst, Vector4 vcol) = GetVmStatusBadge(vm.Status);
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                        ImGui.TableSetColumnIndex(0);
                        MsrImGuiWidgets.Badge(vst, vcol);
                        ImGui.TableSetColumnIndex(1);
                        DrawVmNameWithClassBadge(vm, MsrImGuiStyle.TextPrimary);
                        ImGui.TableSetColumnIndex(2);
                        string hostStr = vm.HostComputeRefId != 0L ? $"{vm.HostComputeName} ({vm.HostRackName})" : "— pending placement —";
                        MsrImGuiWidgets.TextColored(vm.HostComputeRefId != 0L ? MsrImGuiStyle.UnitCompute : MsrImGuiStyle.TextMuted, hostStr);
                        ImGui.TableSetColumnIndex(3);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, FormatVmFootprint(vm));
                        ImGui.TableSetColumnIndex(4);
                        if (vm.IsDownloadingExpansion)
                            MsrImGuiWidgets.UsageBar(vm.DownloadFraction, $"DL {vm.DownloadFraction * 100f:F0}%", MsrImGuiStyle.AccentCyan);
                        else
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, vm.StatusNote);
                    }
                    ImGui.EndTable();
                }
            }
        }

        private void DrawAvailableOffersSubTab()
        {
            if (_snapshot.Groups.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "NeedGroupForOffers",
                    "Create a Server Group before accepting Contracts",
                    "Contracts spawn VMs onto a Server Group (pooled Compute + Storage). Head to the Groups tab to create your first cluster and assign your servers.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "NO GROUPS",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Go to Groups Tab##OffersToGroups", MsrImGuiStyle.ToneOrange))
                            _activeTab = ConsoleTab.Groups;
                    });
                ImGui.Spacing();
            }

            // Hosting Path Filter Pills (auto-wraps cleanly when window is narrowed)
            if (MsrImGuiWidgets.Button("All Paths##pf_all", _offerPathFilter == -1 ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                _offerPathFilter = -1;
            float pillSpacing = ImGui.GetStyle().ItemSpacing.x;
            for (int p = 0; p < 8; p++)
            {
                string pName = MsrContractGenerator.GetPathShortName((MsrHostingPathKind)p);
                float nextW = MsrImGuiWidgets.MeasureButtonWidth(pName);
                float lastRight = ImGui.GetItemRectMax().x - ImGui.GetWindowPos().x;
                float winRight = ImGui.GetWindowContentRegionMax().x;
                if (lastRight + pillSpacing + nextW <= winRight)
                    ImGui.SameLine();
                if (MsrImGuiWidgets.Button($"{pName}##pf_{p}", _offerPathFilter == p ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark))
                    _offerPathFilter = p;
            }
            // Tier Filter Pills (All Tiers / T1 / T2 / T3 / T4)
            if (MsrImGuiWidgets.Button("All Tiers##tf_0", _offerTierFilter == 0 ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                _offerTierFilter = 0;
            for (int t = 1; t <= 4; t++)
            {
                ImGui.SameLine();
                if (MsrImGuiWidgets.Button($"T{t}##tf_{t}", _offerTierFilter == t ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark))
                    _offerTierFilter = t;
            }
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"  ({MsrContractCatalog.All.Length} contracts in catalog)");
            ImGui.Spacing();

            float wanGBps = _snapshot.TotalWanBandwidthGbps / 8f;
            int shown = 0;

            for (int i = 0; i < MsrHypervisorEngine.AvailableOffers.Count; i++)
            {
                MsrContractOffer o = MsrHypervisorEngine.AvailableOffers[i];
                if (_offerPathFilter >= 0 && (int)o.Path != _offerPathFilter) continue;
                if (_offerTierFilter > 0 && o.Tier != _offerTierFilter) continue;
                shown++;

                // Pick default or remembered target Group (prefer first Group that can fit this Offer!)
                if (!_offerTargetGroupChoice.TryGetValue(o.OfferId, out string selGrp) || FindGroup(selGrp) == null)
                {
                    selGrp = string.Empty;
                    for (int g = 0; g < _snapshot.Groups.Count; g++)
                    {
                        if (MsrHypervisorEngine.CanAcceptOffer(_snapshot, o, _snapshot.Groups[g].GroupName, out _))
                        {
                            selGrp = _snapshot.Groups[g].GroupName;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(selGrp) && _snapshot.Groups.Count > 0)
                        selGrp = _snapshot.Groups[0].GroupName;
                    _offerTargetGroupChoice[o.OfferId] = selGrp;
                }

                string rejectReason = string.Empty;
                bool canAccept = !string.IsNullOrEmpty(selGrp) &&
                                 MsrHypervisorEngine.CanAcceptOffer(_snapshot, o, selGrp, out rejectReason);
                if (string.IsNullOrEmpty(selGrp)) rejectReason = "Create a Server Group first";

                string modeTag = o.Mode == MsrWorkloadMode.SlaContinuous ? "SLA" : "BATCH";
                string pathShort = MsrContractGenerator.GetPathShortName(o.Path);
                int dispOfferPay = Math.Max(1, Mathf.RoundToInt(o.PayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
                string payStr = o.Mode == MsrWorkloadMode.SlaContinuous
                    ? $"+{dispOfferPay:N0} Cr/hr  (+{o.ReputationReward} Rep)"
                    : $"{dispOfferPay:N0} Cr on completion  (+{o.ReputationReward} Rep · Deadline {FormatTimeShort(o.BatchDeadlineSeconds)})";

                string vmMix = MsrContractGenerator.FormatOfferVmClassMix(o);
                string vmRange = o.MaxVms > o.MinVms
                    ? $"VMs: {o.MinVms}–{o.MaxVms} (starts {o.StartVms}: {vmMix})"
                    : $"VMs: {o.StartVms} ({vmMix})";
                float minTb = o.MinTotalStorageTb;
                float maxTb = o.MaxTotalStorageTb;
                string tbRange = maxTb > minTb + 0.5f
                    ? $"Storage: {MsrHardwareSpecs.FormatStorageTb(minTb)}–{MsrHardwareSpecs.FormatStorageTb(maxTb)} (starts {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)})"
                    : $"Storage: {MsrHardwareSpecs.FormatStorageTb(o.StartTotalStorageTb)}";
                string dlEta = wanGBps > 0.001f
                    ? $"~{FormatTimeShort(o.InitialDownloadGb / wanGBps)} on current {_snapshot.TotalWanBandwidthGbps:F0} Gbps WAN"
                    : "Install WAN Uplink Module!";

                MsrVmAggregateSpec startAgg = MsrContractGenerator.ComputeOfferAggregate(o, o.StartVms);
                string startTotals = $"Start Total: {startAgg.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(startAgg.RamGb)} RAM" +
                                     (startAgg.GpuTflops > 0.01f ? $", {startAgg.GpuTflops:F0} TF ({startAgg.GpuVramGb} GB VRAM)" : string.Empty) +
                                     $", {startAgg.WanGbps:F2} Gbps WAN";
                string scaleNote = string.Empty;
                if (o.MaxVms > o.MinVms)
                {
                    MsrVmSpec sw = MsrContractGenerator.GetPrimaryScaleWorkerSpec(o);
                    scaleNote = $"   ·   Scale +1 [{MsrContractGenerator.GetVmClassTag(sw.Class)}]: {sw.CpuCores} vCPU, {MsrHardwareSpecs.FormatCapacityGb(sw.RamGb)}" +
                                (sw.GpuTflops > 0.01f ? $", {sw.GpuTflops:F0} TF" : string.Empty);
                }

                var gates = new List<string>();
                if (o.MinWanTier >= 2) gates.Add($"T{o.MinWanTier}+ WAN (<={MsrHardwareSpecs.GetWan(o.MinWanTier).LatencyMs}ms)");
                if (o.RequiresBlackBoxL2) gates.Add("Firewall Policy: PIN ON + Wireless OFF");
                else if (o.RequiresPinFirewall) gates.Add("Firewall Policy: PIN ON");
                if (o.StrictZeroThrottle) gates.Add("Zero Throttle");
                string gateLine = gates.Count > 0 ? $"  |  Requires: {string.Join(", ", gates)}" : string.Empty;

                MsrImGuiWidgets.InfoBox(
                    $"OfferCard_{o.OfferId}",
                    $"{o.Title}   —   {o.ClientName}   [T{o.Tier} {pathShort}]",
                    $"{payStr}\n{vmRange}   ·   {tbRange}   ·   Download: {o.InitialDownloadGb:F1} GB ({dlEta})\n{startTotals}{scaleNote}{gateLine}",
                    canAccept ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.GetTierVec(o.Tier),
                    badgeText: $"{modeTag} T{o.Tier}",
                    drawFooter: () =>
                    {
                        if (_snapshot.Groups.Count > 0)
                        {
                            ImGui.SetNextItemWidth(220f);
                            string grpPrev = string.IsNullOrEmpty(selGrp) ? "Select Target Group..." : $"Group: {selGrp}";
                            if (ImGui.BeginCombo($"##OfferGrp_{o.OfferId}", grpPrev))
                            {
                                for (int g = 0; g < _snapshot.Groups.Count; g++)
                                {
                                    string gn = _snapshot.Groups[g].GroupName;
                                    bool fits = MsrHypervisorEngine.CanAcceptOffer(_snapshot, o, gn, out string r);
                                    string glbl = fits ? $"{gn}  (READY)##og_{o.OfferId}_{g}" : $"{gn}  [{r}]##og_{o.OfferId}_{g}";
                                    if (ImGui.Selectable(glbl, string.Equals(selGrp, gn, StringComparison.OrdinalIgnoreCase)))
                                        _offerTargetGroupChoice[o.OfferId] = gn;
                                }
                                ImGui.EndCombo();
                            }

                            ImGui.SameLine();
                            if (canAccept)
                            {
                                if (ControlButton($"Accept & Download ({o.InitialDownloadGb:F1} GB)##acc_{o.OfferId}", MsrImGuiStyle.ToneOk))
                                {
                                    _activeMotherboard.SendAcceptContract(GetAnchorRackForGroupOps(), o.OfferId, selGrp);
                                    SetContractFeedback($"Accepted '{o.Title}' onto '{selGrp}' — downloading over WAN!");
                                    _contractsSubTab = ContractsSubTab.Active;
                                    RefreshSnapshot(force: true);
                                }
                            }
                            else
                            {
                                ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.StatusWarn);
                                ImGui.TextUnformatted($"Blocked: {rejectReason}");
                                ImGui.PopStyleColor();
                            }
                        }
                    });

                ImGui.Spacing();
            }

            if (shown == 0)
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No offers match the current Path / Tier filter. Click 'Refresh Offers' or reset filters.");
        }

        private void DrawReputationAndHistorySubTab()
        {
            MsrImGuiWidgets.SectionHeader("8 HOSTING PATHS — SECTOR REPUTATION", "Unlocks harder, higher-paying Contracts (Tiers unlock via Research)", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            ImGuiStylePtr st = ImGui.GetStyle();
            float rankW = Mathf.Max(110f, MsrImGuiWidgets.MeasureBadgeWidth("RANK 4 / 4") + st.CellPadding.x * 2f + 6f);
            float compW = Mathf.Max(115f, ImGui.CalcTextSize("999 Completed").x + st.CellPadding.x * 2f + 10f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##RepTable", 4, flags))
            {
                ImGui.TableSetupColumn("Hosting Path", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Sector Rank", ImGuiTableColumnFlags.WidthFixed, rankW);
                ImGui.TableSetupColumn("XP Progress", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("Completed", ImGuiTableColumnFlags.WidthFixed, compW);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 14f);
                for (int i = 0; i < MsrHypervisorEngine.Reputations.Length; i++)
                {
                    MsrPathReputation rep = MsrHypervisorEngine.Reputations[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, MsrContractGenerator.GetPathShortName(rep.Path));
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.Badge($"RANK {rep.Rank} / 4", MsrImGuiStyle.GetTierVec(rep.Rank));
                    ImGui.TableSetColumnIndex(2);
                    string xpTxt = rep.Rank >= 4 ? $"{rep.Xp} XP (MAX)" : $"{rep.Xp} / {rep.NextRankXp} XP";
                    MsrImGuiWidgets.UsageBar(rep.RankProgress, xpTxt, MsrImGuiStyle.GetTierVec(rep.Rank));
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"{rep.CompletedContracts} Completed");
                }
                ImGui.EndTable();
            }

            ImGui.Spacing();
            MsrImGuiWidgets.SectionHeader($"RECENT CONTRACT HISTORY ({MsrHypervisorEngine.RecentHistory.Count})");
            ImGui.Spacing();

            if (MsrHypervisorEngine.RecentHistory.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No completed or terminated contracts yet.");
            }
            else if (ImGui.BeginTable("##HistoryTable", 5, flags))
            {
                float outW = Mathf.Max(104f, MsrImGuiWidgets.MeasureBadgeWidth("COMPLETED") + st.CellPadding.x * 2f + 6f);
                ImGui.TableSetupColumn("Outcome", ImGuiTableColumnFlags.WidthFixed, outW);
                ImGui.TableSetupColumn("Contract", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Path", ImGuiTableColumnFlags.WidthFixed, 140f);
                ImGui.TableSetupColumn("Earned", ImGuiTableColumnFlags.WidthFixed, 125f);
                ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                ImGui.TableHeadersRow();

                float rH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 12f);
                for (int i = 0; i < MsrHypervisorEngine.RecentHistory.Count; i++)
                {
                    MsrCompletedLogEntry h = MsrHypervisorEngine.RecentHistory[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);
                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.Badge(h.Succeeded ? "COMPLETED" : "ENDED", h.Succeeded ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr);
                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{h.Title} ({h.ClientName})");
                    ImGui.TableSetColumnIndex(2);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, MsrContractGenerator.GetPathShortName(h.Path));
                    ImGui.TableSetColumnIndex(3);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"{h.TotalEarnedCredits:N0} Cr");
                    ImGui.TableSetColumnIndex(4);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, h.OutcomeNote);
                }
                ImGui.EndTable();
            }
        }

        private float EstimateMigrationSeconds(string srcGroup, string dstGroup, float payloadGb)
        {
            MsrGroupSnapshot src = FindGroup(srcGroup);
            MsrGroupSnapshot dst = FindGroup(dstGroup);
            float lanGBps = _snapshot.TotalLanFabricGbps / 8f;
            float srcSan = src != null ? src.OnlineStorageThroughputGbps : 0f;
            float dstSan = dst != null ? dst.OnlineStorageThroughputGbps : 0f;
            float rate = Mathf.Min(lanGBps, Mathf.Min(srcSan, dstSan));
            return rate > 0.01f ? payloadGb / rate : 0f;
        }

        private static (string text, Vector4 color) GetContractPhaseBadge(MsrActiveContract c)
        {
            switch (c.Phase)
            {
                case MsrContractPhase.Downloading: return ("DOWNLOADING", MsrImGuiStyle.AccentCyan);
                case MsrContractPhase.Migrating:   return ("MIGRATING", MsrImGuiStyle.AccentOrange);
                case MsrContractPhase.Uploading:   return ("UPLOADING", MsrImGuiStyle.StatusOk);
                case MsrContractPhase.Terminating: return ("OFFBOARDING", MsrImGuiStyle.AccentOrange);
                case MsrContractPhase.Running:
                {
                    if (c.SlaHealth < 60f) return ("SLA RISK", MsrImGuiStyle.StatusErr);
                    bool anyIssue = false;
                    bool anyProvisioning = false;
                    for (int i = 0; i < c.Vms.Count; i++)
                    {
                        MsrVmStatus st = c.Vms[i].Status;
                        if (st == MsrVmStatus.Offline || st == MsrVmStatus.Degraded) anyIssue = true;
                        else if (st == MsrVmStatus.Provisioning || st == MsrVmStatus.Downloading) anyProvisioning = true;
                    }
                    if (anyIssue) return ("DEGRADED", MsrImGuiStyle.StatusWarn);
                    if (anyProvisioning) return ("DEPLOYING", MsrImGuiStyle.AccentCyan);
                    return ("RUNNING", MsrImGuiStyle.StatusOk);
                }
                default: return ("ENDED", MsrImGuiStyle.StatusOff);
            }
        }

        private static (string text, Vector4 color) GetVmStatusBadge(MsrVmStatus st)
        {
            switch (st)
            {
                case MsrVmStatus.Downloading:  return ("DOWNLOADING", MsrImGuiStyle.AccentCyan);
                case MsrVmStatus.Provisioning: return ("CLONING", MsrImGuiStyle.AccentCyan);
                case MsrVmStatus.Running:      return ("RUNNING", MsrImGuiStyle.StatusOk);
                case MsrVmStatus.Migrating:    return ("MIGRATING", MsrImGuiStyle.AccentOrange);
                case MsrVmStatus.Degraded:     return ("DEGRADED", MsrImGuiStyle.StatusWarn);
                case MsrVmStatus.ShuttingDown: return ("STOPPING", MsrImGuiStyle.StatusWarn);
                default:                       return ("OFFLINE", MsrImGuiStyle.StatusErr);
            }
        }

        private static (string text, Vector4 color, string fullLabel) GetVmClassBadge(MsrVmInstance vm)
        {
            if (vm == null) return ("APP", MsrImGuiStyle.UnitCompute, "App / Service");
            if (vm.VmId < 0) return ("R&D", MsrImGuiStyle.AccentOrange, "Preemptible R&D Worker");
            MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
            string tag = MsrContractGenerator.GetVmClassTag(cls);
            string full = MsrContractGenerator.GetVmClassFullName(cls);
            switch (cls)
            {
                case MsrVmClass.Control:     return (tag, MsrImGuiStyle.TextMuted, full);
                case MsrVmClass.Memory:      return (tag, new Vector4(0.68f, 0.50f, 0.96f, 1f), full);
                case MsrVmClass.Storage:     return (tag, MsrImGuiStyle.UnitStorage, full);
                case MsrVmClass.EdgeNet:     return (tag, MsrImGuiStyle.UnitNetwork, full);
                case MsrVmClass.Compute:     return (tag, MsrImGuiStyle.AccentOrange, full);
                case MsrVmClass.Accelerator: return (tag, MsrImGuiStyle.GetTierVec(4), full);
                default:                     return (tag, MsrImGuiStyle.UnitCompute, full);
            }
        }

        private static void DrawVmNameWithClassBadge(MsrVmInstance vm, Vector4 nameColor)
        {
            (string clsTag, Vector4 clsCol, string clsFull) = GetVmClassBadge(vm);
            MsrImGuiWidgets.Badge(clsTag, clsCol);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip($"{clsTag} — {clsFull}");
            ImGui.SameLine(0f, 5f);
            string raw = vm.Name ?? string.Empty;
            string fit = MsrImGuiWidgets.TruncateToWidth(raw, Mathf.Max(48f, ImGui.GetContentRegionAvail().x));
            MsrImGuiWidgets.TextColored(nameColor, fit);
            if (fit != raw && ImGui.IsItemHovered())
                MsrImGuiWidgets.ShowTooltip($"{raw}  ({clsFull})");
        }

        private static string FormatVmFootprint(MsrVmInstance vm)
        {
            string cpu = vm.LiveCpuMhz > 1f
                ? $"{vm.CpuCores} vCPU ({MsrHardwareSpecs.FormatCpuFreqMhz(vm.LiveCpuMhz)})"
                : $"{vm.CpuCores} vCPU";
            string ram = MsrHardwareSpecs.FormatCapacityGb(vm.RamGb);
            string gpu = vm.GpuTflops > 0.01f ? $" · {vm.GpuTflops:F0} TF ({vm.GpuVramGb}G)" : string.Empty;
            string stor = vm.StorageTb > 0.01f
                ? $" · {MsrHardwareSpecs.FormatStorageTb(vm.StorageTb)}"
                : (vm.VmId < 0 ? " · Shared SAN" : string.Empty);
            return $"{cpu} · {ram}{gpu}{stor}";
        }

        private static string FormatTimeShort(float seconds)
        {
            if (seconds <= 0.5f) return "<1s";
            int s = Mathf.CeilToInt(seconds);
            if (s < 60) return $"{s}s";
            int m = s / 60;
            int rem = s % 60;
            return $"{m}m {rem:00}s";
        }

        private static string FormatEta(float remainingGb, float rateGBps)
        {
            if (remainingGb <= 0.01f) return "0s";
            if (rateGBps <= 0.001f) return "Paused";
            return FormatTimeShort(remainingGb / rateGBps);
        }

        // =====================================================================
        // TAB 7: 4-PHASE SERVER R&D TECH TREE (DOWNLOAD -> COMPUTE+SAN -> UPLOAD -> LAB VERIFY)
        // =====================================================================
        private void DrawResearchTab()
        {
            MsrResearchNode active = MsrResearchEngine.GetActiveNode();
            float speedMult = MsrConfig.ResearchSpeedMultiplier;
            float worldRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * speedMult;
            int unlockedCount = MsrResearchEngine.CountUnlockedNodes();
            int verifyingCount = MsrResearchEngine.CountVerifyingNodes();
            float totalRdStoredTb = MsrResearchEngine.GetTotalAccumulatedRdStorageTb();
            float totalRdPoolTb = MsrResearchEngine.TotalWorldRdFreeStorageTb;

            if (_confirmCancelResearchId != MsrResearchNodeId.None && Time.unscaledTime > _confirmCancelResearchExpireTime)
                _confirmCancelResearchId = MsrResearchNodeId.None;

            if (!string.IsNullOrEmpty(MsrResearchEngine.LastUnlockBanner) &&
                Time.unscaledTime < MsrResearchEngine.LastUnlockBannerExpireTime)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdUnlockBanner",
                    MsrResearchEngine.LastUnlockBanner,
                    "New blueprints are immediately available in all Electronics Printers!",
                    MsrImGuiStyle.StatusOk,
                    badgeText: "LAB CERTIFIED");
                ImGui.Spacing();
            }

            if (!string.IsNullOrEmpty(_researchFeedbackText) && Time.unscaledTime < _researchFeedbackExpireTime)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, _researchFeedbackText);
                ImGui.Spacing();
            }

            // 1. Top 5-Card R&D KPI Strip
            string phaseVal = active != null
                ? (active.IsStorageStalled ? "SAN FULL!" : MsrResearchEngine.GetPhaseLabel(active.Phase))
                : (verifyingCount > 0 ? $"{verifyingCount} Verifying" : "Idle");
            string phaseSub = active != null ? active.Title : "Select a Tier 2–4 project below";
            Vector4 phaseAccent = (active != null && active.IsStorageStalled) ? MsrImGuiStyle.StatusErr
                                : active != null ? MsrImGuiStyle.AccentOrange
                                : verifyingCount > 0 ? MsrImGuiStyle.StatusOk
                                : MsrImGuiStyle.TextMuted;

            string techSub = $"Compute T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Compute)} · SAN T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Storage)} · Net T{MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Networking)}";
            string computeSub = Mathf.Abs(speedMult - 1.0f) > 0.005f
                ? $"Speed {speedMult:0.##}x · {MsrResearchEngine.ContributingGroupCount} R&D group(s)"
                : $"{MsrResearchEngine.ContributingGroupCount} R&D group(s) across all rooms";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("ACTIVE PIPELINE", phaseVal, phaseSub, phaseAccent),
                new MsrKpiItem("WORLD R&D COMPUTE", $"{worldRpPerSec:F1} RP/s",
                    computeSub, MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("R&D SAN DATASET", $"{MsrHardwareSpecs.FormatStorageTb(totalRdStoredTb)} / {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)}",
                    (active != null && active.IsStorageStalled) ? "SAN FULL — Add Storage Servers!" : "Accumulates during Compute; purged on Upload",
                    (active != null && active.IsStorageStalled) ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.UnitStorage),
                new MsrKpiItem("R&D WAN & SAN I/O", $"WAN {MsrResearchEngine.TotalWorldRdWanGBps * speedMult:F2} GB/s",
                    $"SAN I/O {MsrResearchEngine.TotalWorldRdStorageIoGBps:F1} GB/s (DL & Lab Upload)", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("TECH UNLOCKED", $"{unlockedCount} / 9", techSub, MsrImGuiStyle.StatusOk));

            ImGui.Spacing();

            bool customSpeed = Mathf.Abs(speedMult - 1.0f) > 0.005f;
            MsrImGuiWidgets.Badge($"PACING {speedMult:0.##}x", customSpeed ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            ImGui.PushTextWrapPos(0f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                "Default 1.0x R&D is tuned for late-game multi-rack datacenters (~2+ Storage Racks of SAN + multi-rack Compute). Solo/casual players can adjust ResearchSpeedMultiplier (0.1x–100x) anytime in StationeersLaunchPad Mod Config or BepInEx/config/com.modularserverrack.cfg.");
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            // 2. Active 4-Phase Pipeline Card (Stepper + Live Phase Bar + Live Accumulating SAN Bar)
            if (active != null)
            {
                Vector4 actAccent = active.IsStorageStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange;
                string actBadge = active.IsStorageStalled ? "SAN STORAGE FULL" : MsrResearchEngine.GetPhaseLabel(active.Phase);

                MsrImGuiWidgets.InfoBox(
                    "ActiveRdPipelineCard",
                    $"Active Project: {active.Title}",
                    string.IsNullOrEmpty(active.PhaseStatusNote) ? active.UnlocksSummary : active.PhaseStatusNote,
                    actAccent,
                    badgeText: actBadge,
                    drawFooter: () =>
                    {
                        // 4-Step Pipeline Indicator Pills
                        DrawPipelineStepPill("1. Download", active.Phase == MsrResearchPhase.Downloading, active.Phase > MsrResearchPhase.Downloading, false);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "->");
                        ImGui.SameLine();
                        DrawPipelineStepPill("2. Compute + SAN", active.Phase == MsrResearchPhase.Computing, active.Phase > MsrResearchPhase.Computing, active.IsStorageStalled);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "->");
                        ImGui.SameLine();
                        DrawPipelineStepPill("3. Upload to Lab", active.Phase == MsrResearchPhase.Uploading, active.Phase > MsrResearchPhase.Uploading, false);
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "->");
                        ImGui.SameLine();
                        DrawPipelineStepPill("4. Lab Verify", active.Phase == MsrResearchPhase.Verifying, active.Unlocked, false);

                        ImGui.Spacing();

                        // Live Phase Progress Bar
                        if (active.Phase == MsrResearchPhase.Downloading)
                        {
                            string eta = FormatEta(active.DownloadDatasetGb - active.DownloadDoneGb, active.LastTransferRateGBps);
                            MsrImGuiWidgets.UsageBar(active.DownloadFraction,
                                $"Phase 1 Download: {active.DownloadDoneGb:F1} / {active.DownloadDatasetGb:F0} GB ({active.DownloadFraction * 100f:F0}%) · {active.TransferBottleneck} · ETA {eta}",
                                MsrImGuiStyle.AccentCyan);
                        }
                        else if (active.Phase == MsrResearchPhase.Computing)
                        {
                            MsrImGuiWidgets.UsageBar(active.ComputeFraction,
                                $"Phase 2 Compute: {MsrResearchEngine.FormatRp(active.ProgressRp)} / {MsrResearchEngine.FormatRp(active.RequiredRp)} ({active.ComputeFraction * 100f:F1}%) · {worldRpPerSec:F1} RP/s · ETA {FormatResearchEta(active.RemainingRp, worldRpPerSec)}",
                                active.IsStorageStalled ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange);
                        }
                        else if (active.Phase == MsrResearchPhase.Uploading)
                        {
                            string eta = FormatEta(active.UploadTelemetryGb - active.UploadDoneGb, active.LastTransferRateGBps);
                            MsrImGuiWidgets.UsageBar(active.UploadFraction,
                                $"Phase 3 Lab Upload: {active.UploadDoneGb:F1} / {active.UploadTelemetryGb:F0} GB ({active.UploadFraction * 100f:F0}%) · {active.TransferBottleneck} · ETA {eta}",
                                MsrImGuiStyle.StatusOk);
                        }

                        // Live Accumulating Research SAN Dataset Bar
                        float sanFrac = active.RequiredStorageTb > 0.01f ? active.AccumulatedStorageTb / active.RequiredStorageTb : 0f;
                        Vector4 sanCol = active.IsStorageStalled ? MsrImGuiStyle.StatusErr
                                       : (active.AccumulatedStorageTb > totalRdPoolTb * 0.85f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.UnitStorage);
                        MsrImGuiWidgets.UsageBar(sanFrac,
                            $"Accumulated Dataset on R&D SAN: {MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(active.RequiredStorageTb)}  (Available R&D SAN Pool: {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)})",
                            sanCol);

                        ImGui.Spacing();
                        bool confirmActive = _confirmCancelResearchId == active.Id;
                        if (!confirmActive)
                        {
                            if (ControlButton("Pause Research##PauseRdBtn", MsrImGuiStyle.ToneDark))
                            {
                                _confirmCancelResearchId = MsrResearchNodeId.None;
                                _activeMotherboard.SendSelectResearch(MsrResearchNodeId.None);
                            }
                            ImGui.SameLine();
                            if (ControlButton("Cancel Research##CancelActiveRdBtn", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmCancelResearchId = active.Id;
                                _confirmCancelResearchExpireTime = Time.unscaledTime + 6f;
                            }
                            ImGui.SameLine();
                            string freedHint = active.AccumulatedStorageTb > 0.05f
                                ? $"Pause keeps SAN; Cancel wipes all progress & frees {MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} SAN"
                                : "Pause keeps progress; Cancel wipes all progress & resets project";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, freedHint);
                        }
                        else
                        {
                            if (ControlButton("Confirm Wipe & Free SAN##ConfirmCancelActiveRd", MsrImGuiStyle.ToneDanger))
                            {
                                float freed = active.AccumulatedStorageTb;
                                string title = active.Title;
                                _confirmCancelResearchId = MsrResearchNodeId.None;
                                _activeMotherboard.SendCancelResearch(active.Id);
                                _researchFeedbackText = freed > 0.05f
                                    ? $"Cancelled '{title}' — all progress wiped and {MsrHardwareSpecs.FormatStorageTb(freed)} SAN freed."
                                    : $"Cancelled '{title}' — all progress wiped.";
                                _researchFeedbackExpireTime = Time.unscaledTime + 6f;
                            }
                            ImGui.SameLine();
                            if (ControlButton("Keep##KeepActiveRd", MsrImGuiStyle.ToneDark))
                                _confirmCancelResearchId = MsrResearchNodeId.None;
                            ImGui.SameLine();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr,
                                $"Warning: loses ALL progress on {active.Title} & frees {MsrHardwareSpecs.FormatStorageTb(active.AccumulatedStorageTb)} SAN!");
                        }
                    });
                ImGui.Spacing();
            }

            // 2B. Background Phase 4 (Orbital Verification Lab) Banner — local servers are ALREADY free!
            if (verifyingCount > 0)
            {
                for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
                {
                    MsrResearchNode vn = MsrResearchEngine.Nodes[i];
                    if (vn.Unlocked || vn.Phase != MsrResearchPhase.Verifying) continue;
                    MsrImGuiWidgets.InfoBox(
                        $"LabVerifyBar_{(int)vn.Id}",
                        $"Orbital Verification Lab: {vn.Title}",
                        "Dataset uploaded & local SAN purged. Lab is peer-reviewing & signing Electronics Printer blueprints (your R&D servers are free to start another branch!).",
                        MsrImGuiStyle.StatusOk,
                        badgeText: "4. LAB VERIFYING",
                        drawFooter: () =>
                        {
                            float remSec = speedMult > 0.01f ? vn.RemainingVerifySec / speedMult : vn.RemainingVerifySec;
                            MsrImGuiWidgets.UsageBar(vn.VerifyFraction,
                                $"Blueprint Certification: {vn.VerifyFraction * 100f:F0}% · ETA {FormatTimeShort(remSec)}",
                                MsrImGuiStyle.StatusOk);
                        });
                    ImGui.Spacing();
                }
            }

            if (WorldManager.IsCreative() && !_viewOnly)
            {
                MsrImGuiWidgets.Badge("CREATIVE MODE", MsrImGuiStyle.AccentCyan);
                ImGui.SameLine();
                if (ControlButton("Unlock All T2–T4 Blueprints##CrUnlAll", MsrImGuiStyle.ToneOk))
                    _activeMotherboard.SendCreativeSetResearch(unlockAll: true);
                ImGui.SameLine();
                if (ControlButton("Reset R&D to T1 Only##CrResAll", MsrImGuiStyle.ToneDanger))
                    _activeMotherboard.SendCreativeSetResearch(unlockAll: false);
                ImGui.Spacing();
            }

            // 3. Three-Column Exponential Tech Tree (Compute / Storage / Networking)
            MsrImGuiWidgets.SectionHeader("HARDWARE ARCHITECTURE TECH TREE (T1 -> T4)",
                "4-Phase Pipeline: Download -> Compute + SAN Storage -> Upload -> Lab Verification", MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            float availW = ImGui.GetContentRegionAvail().x;
            float colGap = ImGui.GetStyle().ItemSpacing.x;
            float colW = Mathf.Max(220f, Mathf.Floor((availW - colGap * 2f) / 3f));
            float treeH = Mathf.Max(560f, MsrImGuiWidgets.LineHeight * 28f + 150f);

            DrawResearchBranchColumn("COMPUTE ARCHITECTURE", "T1: CPU / RAM / GPU",
                MsrImGuiStyle.UnitCompute, colW, treeH, worldRpPerSec,
                MsrResearchNodeId.ComputeT2, MsrResearchNodeId.ComputeT3, MsrResearchNodeId.ComputeT4);

            ImGui.SameLine();
            DrawResearchBranchColumn("ALL-FLASH STORAGE", "T1: Enterprise SSD",
                MsrImGuiStyle.UnitStorage, colW, treeH, worldRpPerSec,
                MsrResearchNodeId.StorageT2, MsrResearchNodeId.StorageT3, MsrResearchNodeId.StorageT4);

            ImGui.SameLine();
            DrawResearchBranchColumn("SPINE NETWORKING", "T1: LAN & WAN",
                MsrImGuiStyle.UnitNetwork, colW, treeH, worldRpPerSec,
                MsrResearchNodeId.NetworkT2, MsrResearchNodeId.NetworkT3, MsrResearchNodeId.NetworkT4);

            ImGui.Spacing();

            // 4. Server Groups on This Network Contributing to R&D (Free-Headroom Absorption)
            MsrImGuiWidgets.SectionHeader($"SERVER GROUPS ON THIS NETWORK — R&D ALLOCATION ({_snapshot.Groups.Count})",
                "Absorbs free Compute/GPU + SAN Storage · Runs R&D racks at real Peak Watts & Heat", MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            if (_snapshot.Groups.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "RdNoGroupsInfo",
                    "Create a Server Group to assign servers to R&D",
                    "Build a Compute + Storage cluster in the Groups tab and toggle R&D ON. Free Compute/GPU/RAM/SAN headroom across all R&D-enabled Groups (even across separate Datacenter rooms!) feeds directly into your active Research project.",
                    MsrImGuiStyle.StatusWarn,
                    badgeText: "NO GROUPS",
                    drawFooter: () =>
                    {
                        if (MsrImGuiWidgets.Button("Go to Groups Tab##RdToGroups", MsrImGuiStyle.ToneOrange))
                            _activeTab = ConsoleTab.Groups;
                    });
                return;
            }

            ImGuiStylePtr st = ImGui.GetStyle();
            float stW  = Mathf.Max(94f, MsrImGuiWidgets.MeasureBadgeWidth("R&D ON") + st.CellPadding.x * 2f + 6f);
            float rpW  = Mathf.Max(112f, ImGui.CalcTextSize("99,999 RP/s").x + st.CellPadding.x * 2f + 10f);
            float actW = Mathf.Max(MsrImGuiWidgets.MeasureButtonWidth("Disable R&D"), MsrImGuiWidgets.MeasureButtonWidth("Enable R&D")) + st.CellPadding.x * 2f + 8f;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable("##RdGroupsTable", 6, flags))
            {
                ImGui.TableSetupColumn("Server Group", ImGuiTableColumnFlags.WidthStretch, 0.95f);
                ImGui.TableSetupColumn("R&D State", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn("Free Compute & SAN Pool", ImGuiTableColumnFlags.WidthStretch, 1.45f);
                ImGui.TableSetupColumn("Output", ImGuiTableColumnFlags.WidthFixed, rpW);
                ImGui.TableSetupColumn("Efficiency & Guidance", ImGuiTableColumnFlags.WidthStretch, 1.3f);
                ImGui.TableSetupColumn("Control", ImGuiTableColumnFlags.WidthFixed, actW);
                ImGui.TableHeadersRow();

                long rdScopeId = MsrHypervisorEngine.GetNetworkScopeId(_snapshot);
                float rH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 10f);
                for (int i = 0; i < _snapshot.Groups.Count; i++)
                {
                    MsrGroupSnapshot grp = _snapshot.Groups[i];
                    bool rdOn = MsrResearchEngine.IsGroupRdEnabled(rdScopeId, grp.GroupName);
                    bool hasTel = MsrResearchEngine.TryGetGroupTelemetry(rdScopeId, grp.GroupName, out MsrGroupRdTelemetry tel);

                    ImGui.PushID($"rdg_{i}_{grp.GroupName}");
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rH);

                    ImGui.TableSetColumnIndex(0);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, grp.GroupName);

                    ImGui.TableSetColumnIndex(1);
                    MsrImGuiWidgets.Badge(rdOn ? "R&D ON" : "OFF", rdOn ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.StatusOff);

                    ImGui.TableSetColumnIndex(2);
                    string freeStr = hasTel
                        ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(tel.FreeCpuCores * MsrHardwareSpecs.ReferenceCoreClockMhz)} · {tel.FreeGpuTflops:F0} TF · SAN {tel.FreeStorageTb:F1} TB" +
                          (tel.ReservedRdStorageTb > 0.01f ? $" ({tel.ReservedRdStorageTb:F1} TB R&D)" : string.Empty)
                        : $"{MsrHardwareSpecs.FormatCpuFreqMhz(grp.OnlineCpuMhz)} · {grp.OnlineGpuTflops:F0} TF · SAN {grp.OnlineStorageTb:F1} TB";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, freeStr);

                    ImGui.TableSetColumnIndex(3);
                    float effRp = hasTel ? tel.RpPerSec * speedMult : 0f;
                    MsrImGuiWidgets.TextColored(rdOn && effRp > 0.01f ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        rdOn ? $"{effRp:F1} RP/s" : $"({effRp:F1} est.)");

                    ImGui.TableSetColumnIndex(4);
                    string note = hasTel ? tel.StatusNote : "Waiting for online servers";
                    MsrImGuiWidgets.TextColored(hasTel && tel.Efficiency >= 0.99f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn, note);

                    ImGui.TableSetColumnIndex(5);
                    if (ControlButton(rdOn ? "Disable R&D" : "Enable R&D",
                            rdOn ? MsrImGuiStyle.ToneDark : MsrImGuiStyle.ToneOk, minWidth: actW - st.CellPadding.x * 2f - 4f))
                    {
                        _activeMotherboard.SendSetGroupRd(GetAnchorRackForGroupOps(), grp.GroupName, !rdOn);
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        private static void DrawPipelineStepPill(string label, bool isCurrent, bool isDone, bool isError)
        {
            Vector4 col = isError ? MsrImGuiStyle.StatusErr
                        : isCurrent ? MsrImGuiStyle.AccentOrange
                        : isDone ? MsrImGuiStyle.StatusOk
                        : MsrImGuiStyle.StatusOff;
            MsrImGuiWidgets.Badge(isDone ? $"{label} [OK]" : label, col);
        }

        private void DrawResearchBranchColumn(
            string headerTitle, string t1Sub, Vector4 accent, float colW, float colH, float worldRpPerSec,
            MsrResearchNodeId t2Id, MsrResearchNodeId t3Id, MsrResearchNodeId t4Id)
        {
            if (ImGui.BeginChild($"##RdCol_{headerTitle}", new Vector2(colW, colH), true))
            {
                MsrImGuiWidgets.SectionHeader(headerTitle, null, accent);
                MsrImGuiWidgets.Badge("T1 UNLOCKED", MsrImGuiStyle.StatusOk);
                ImGui.SameLine();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, t1Sub);
                ImGui.Spacing();

                DrawResearchNodeCard(MsrResearchEngine.GetNode(t2Id), worldRpPerSec);
                ImGui.Spacing();
                DrawResearchNodeCard(MsrResearchEngine.GetNode(t3Id), worldRpPerSec);
                ImGui.Spacing();
                DrawResearchNodeCard(MsrResearchEngine.GetNode(t4Id), worldRpPerSec);
            }
            ImGui.EndChild();
        }

        private void DrawResearchNodeCard(MsrResearchNode node, float worldRpPerSec)
        {
            if (node == null) return;
            bool isActive = MsrResearchEngine.ActiveNodeId == node.Id;
            bool isVerifying = !node.Unlocked && node.Phase == MsrResearchPhase.Verifying;
            bool isCancelable = MsrResearchEngine.CanCancelNode(node.Id);
            bool isPausedInProgress = !isActive && isCancelable;
            bool canStart = MsrResearchEngine.CanStartNode(node.Id, out string lockReason);

            string badge = node.Unlocked ? "UNLOCKED"
                         : isVerifying ? "4. LAB VERIFYING"
                         : (isActive && node.IsStorageStalled) ? "SAN FULL!"
                         : isActive ? MsrResearchEngine.GetPhaseLabel(node.Phase)
                         : isPausedInProgress ? "PAUSED"
                         : canStart ? $"TIER {node.TargetTier}"
                         : "LOCKED";
            Vector4 cardAccent = node.Unlocked ? MsrImGuiStyle.StatusOk
                               : isVerifying ? MsrImGuiStyle.StatusOk
                               : (isActive && node.IsStorageStalled) ? MsrImGuiStyle.StatusErr
                               : isActive ? MsrImGuiStyle.AccentOrange
                               : isPausedInProgress ? MsrImGuiStyle.StatusWarn
                               : canStart ? MsrImGuiStyle.GetTierVec(node.TargetTier)
                               : MsrImGuiStyle.StatusOff;

            string etaLine = (!node.Unlocked && !isVerifying && worldRpPerSec > 0.01f && node.Phase <= MsrResearchPhase.Computing)
                ? $"  ·  Compute ETA: {FormatResearchEta(node.RemainingRp, worldRpPerSec)}"
                : string.Empty;
            string reqLine = $"DL {node.DownloadDatasetGb:F0} GB · {MsrResearchEngine.FormatRp(node.RequiredRp)} · SAN {MsrHardwareSpecs.FormatStorageTb(node.RequiredStorageTb)} · UL {node.UploadTelemetryGb:F0} GB · Lab {FormatTimeShort(node.VerificationSeconds)}";
            string body = $"{node.UnlocksSummary}\nAlloys: {node.AlloyHint}\n{reqLine}{etaLine}";

            MsrImGuiWidgets.InfoBox(
                $"RdNode_{(int)node.Id}",
                node.Title,
                body,
                cardAccent,
                badgeText: badge,
                drawFooter: () =>
                {
                    if (node.Unlocked)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusOk, "Certified — Available in Electronics Printer");
                        return;
                    }

                    if (isVerifying)
                    {
                        float mult = MsrConfig.ResearchSpeedMultiplier;
                        float rem = mult > 0.01f ? node.RemainingVerifySec / mult : node.RemainingVerifySec;
                        MsrImGuiWidgets.UsageBar(node.VerifyFraction,
                            $"Orbital Lab Verifying {node.VerifyFraction * 100f:F0}% · {FormatTimeShort(rem)} left",
                            MsrImGuiStyle.StatusOk);
                        return;
                    }

                    if (node.Phase != MsrResearchPhase.Idle || isActive)
                    {
                        if (node.Phase == MsrResearchPhase.Downloading)
                        {
                            MsrImGuiWidgets.UsageBar(node.DownloadFraction,
                                $"1. Download {node.DownloadDoneGb:F1}/{node.DownloadDatasetGb:F0} GB ({node.DownloadFraction * 100f:F0}%)",
                                MsrImGuiStyle.AccentCyan);
                        }
                        else if (node.Phase == MsrResearchPhase.Uploading)
                        {
                            MsrImGuiWidgets.UsageBar(node.UploadFraction,
                                $"3. Lab Upload {node.UploadDoneGb:F1}/{node.UploadTelemetryGb:F0} GB ({node.UploadFraction * 100f:F0}%)",
                                MsrImGuiStyle.StatusOk);
                        }
                        else
                        {
                            MsrImGuiWidgets.UsageBar(node.ComputeFraction,
                                $"2. Compute {node.ComputeFraction * 100f:F1}% · SAN {MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(node.RequiredStorageTb)}",
                                node.IsStorageStalled ? MsrImGuiStyle.StatusErr : (isActive ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.AccentCyan));
                        }
                    }

                    bool confirmCard = _confirmCancelResearchId == node.Id;
                    if (confirmCard && isCancelable)
                    {
                        if (ControlButton($"Confirm Wipe?##rdcw_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                        {
                            float freed = node.AccumulatedStorageTb;
                            string title = node.Title;
                            _confirmCancelResearchId = MsrResearchNodeId.None;
                            _activeMotherboard.SendCancelResearch(node.Id);
                            _researchFeedbackText = freed > 0.05f
                                ? $"Cancelled '{title}' — all progress wiped and {MsrHardwareSpecs.FormatStorageTb(freed)} SAN freed."
                                : $"Cancelled '{title}' — all progress wiped.";
                            _researchFeedbackExpireTime = Time.unscaledTime + 6f;
                        }
                        ImGui.SameLine();
                        if (ControlButton($"Keep##rdk_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                            _confirmCancelResearchId = MsrResearchNodeId.None;
                    }
                    else if (isActive)
                    {
                        if (ControlButton($"Pause##rdp_{(int)node.Id}", MsrImGuiStyle.ToneDark))
                        {
                            _confirmCancelResearchId = MsrResearchNodeId.None;
                            _activeMotherboard.SendSelectResearch(MsrResearchNodeId.None);
                        }
                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ControlButton($"Cancel##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmCancelResearchId = node.Id;
                                _confirmCancelResearchExpireTime = Time.unscaledTime + 6f;
                            }
                        }
                    }
                    else if (canStart)
                    {
                        string lbl = node.Phase != MsrResearchPhase.Idle ? $"Resume Research##rds_{(int)node.Id}" : $"Start Research##rds_{(int)node.Id}";
                        if (ControlButton(lbl, MsrImGuiStyle.ToneOrange))
                        {
                            _confirmCancelResearchId = MsrResearchNodeId.None;
                            _activeMotherboard.SendSelectResearch(node.Id);
                        }
                        if (isCancelable)
                        {
                            ImGui.SameLine();
                            if (ControlButton($"Cancel##rdc_{(int)node.Id}", MsrImGuiStyle.ToneDanger))
                            {
                                _confirmCancelResearchId = node.Id;
                                _confirmCancelResearchExpireTime = Time.unscaledTime + 6f;
                            }
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, lockReason);
                    }
                });
        }

        private static string FormatResearchEta(double remainingRp, float rpPerSec)
        {
            if (remainingRp <= 0.1) return "Done";
            if (rpPerSec <= 0.01f) return "0 RP/s (Enable R&D)";
            double sec = remainingRp / rpPerSec;
            double days = sec / 1200.0; // Standard Stationeers 20-minute day
            if (sec < 60.0) return $"{sec:F0}s";
            if (sec < 3600.0)
            {
                int m = (int)(sec / 60.0);
                int s = (int)(sec % 60.0);
                return days >= 0.5 ? $"{m}m {s:00}s (~{days:F1}d)" : $"{m}m {s:00}s";
            }
            if (sec < 86400.0)
            {
                int h = (int)(sec / 3600.0);
                int m = (int)((sec % 3600.0) / 60.0);
                return $"{h}h {m:00}m (~{days:F0}d)";
            }
            double hrs = sec / 3600.0;
            return $"{hrs:F0}h (~{days:F0} days)";
        }

        // =====================================================================
        // BOTTOM STATUS BAR (Exact Measured Tier Counters — Never Clipped!)
        // =====================================================================
        private void DrawBottomStatusBar(bool isLaptop, bool locked, bool unlinked, bool outOfRange)
        {
            if (locked)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Firewall Locked: {_snapshot.SecurityNetworkId}   |   Enter PIN to unlock telemetry");
                return;
            }
            if (unlinked)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                    $"Laptop Mobile NOC   |   Nearby Wireless: {_wirelessEndpoints.Count}   |   Saved Keys: {_activeMotherboard.SavedCredentialCount}");
                return;
            }
            if (outOfRange)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"Wireless Link Interrupted   |   {_activeMotherboard.LaptopLinkWarning}");
                return;
            }

            // Pre-measure exact pixel width of T1..T4 tier summary on the right (+24px clear of window resize grip!)
            float gap = 12f;
            string[] tierStrs = new string[4];
            float tierTotalW = 0f;
            for (int t = 0; t < 4; t++)
            {
                tierStrs[t] = $"T{t + 1}:{_snapshot.HardwareByTier[t]}";
                tierTotalW += ImGui.CalcTextSize(tierStrs[t]).x;
                if (t > 0) tierTotalW += gap;
            }
            const float resizeGripClearance = 24f;
            float rightBlockW = tierTotalW + resizeGripClearance;

            string secTag = _snapshot.HasFirewall
                ? (_snapshot.HasPin ? $"FW:{_snapshot.SecurityNetworkId} (PIN)" : $"FW:{_snapshot.SecurityNetworkId}")
                : "Air-Gapped";
            List<MsrActiveContract> barContracts = MsrHypervisorEngine.GetContractsForSnapshot(_snapshot);
            int barVms = MsrHypervisorEngine.GetRdVmsForSnapshot(_snapshot).Count;
            for (int i = 0; i < barContracts.Count; i++) barVms += barContracts[i].Vms.Count;
            string leftFull = $"{(isLaptop ? "Laptop" : "Network")}: {_snapshot.NetworkName}   |   {secTag}   |   Racks: {_snapshot.OnlineRacks}/{_snapshot.TotalRacks}   |   VMs: {barVms}   |   Credits: {MsrHypervisorEngine.AccountCredits:N0} Cr   |   Power: {MsrHardwareSpecs.FormatPower(_snapshot.TotalWatts)}";

            float availW = ImGui.GetContentRegionAvail().x;
            float leftBudget = Mathf.Max(140f, availW - rightBlockW - 20f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, MsrImGuiWidgets.TruncateToWidth(leftFull, leftBudget));

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(rightBlockW, minGap: 12f);
            for (int t = 0; t < 4; t++)
            {
                if (t > 0) ImGui.SameLine(0f, gap);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetTierVec(t + 1), tierStrs[t]);
            }
        }

        // =====================================================================
        // RICH HOVER TOOLTIPS & FORMATTERS
        // =====================================================================
        private static void DrawRackHoverTooltip(MsrRackSnapshot rack)
        {
            ImGui.BeginTooltip();
            (string stTxt, Vector4 stCol) = GetRackStatus(rack);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, rack.DisplayName);
            ImGui.SameLine();
            MsrImGuiWidgets.TextColored(stCol, $"[{stTxt}]");
            ImGui.Separator();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary,
                $"Slots: {rack.UsedU}/12 U   ·   Temp: {rack.ChassisTempC:F1}°C   ·   Power: {MsrHardwareSpecs.FormatPower(rack.Watts)} (Peak {MsrHardwareSpecs.FormatPower(rack.PeakWatts)})");
            if (rack.Units.Count == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "No units mounted.");
            }
            else
            {
                for (int i = 0; i < rack.Units.Count; i++)
                {
                    MsrUnitSnapshot u = rack.Units[i];
                    string uPos = u.SpanU >= 2 ? $"U{u.BottomU:00}-{u.BottomU + 1:00}" : $"U{u.BottomU:00}   ";
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetUnitVec(u.Kind), $"{uPos}  {u.DisplayName}");
                    ImGui.SameLine();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, $"({FormatUnitShortSummary(u)})");
                    if (!string.IsNullOrEmpty(u.GroupName))
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"[{u.GroupName}]");
                    }
                }
            }
            ImGui.EndTooltip();
        }

        private static void DrawUnitHoverTooltip(MsrUnitSnapshot unit)
        {
            ImGui.BeginTooltip();
            Vector4 accent = MsrImGuiStyle.GetUnitVec(unit.Kind);
            string posStr = unit.SpanU >= 2 ? $"U{unit.BottomU:00}–U{unit.BottomU + 1:00}" : $"U{unit.BottomU:00}";
            MsrImGuiWidgets.TextColored(accent, $"{unit.DisplayName}  ({unit.SpanU}U @ {posStr})");
            if (!string.IsNullOrEmpty(unit.GroupName))
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"Server Group: {unit.GroupName}");
            ImGui.Separator();

            if (unit.TotalSlots == 0)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Passive airflow blanking plate.");
            }
            else
            {
                int shown = 0;
                for (int i = 0; i < unit.Slots.Count; i++)
                {
                    MsrSlotSnapshot ss = unit.Slots[i];
                    if (!ss.IsOccupied) continue;
                    shown++;
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{ss.SlotLabel,-9}");
                    ImGui.SameLine();
                    if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                    {
                        string fwId = ss.FirewallRef != null ? ss.FirewallRef.MgmtNetworkId : "Firewall";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusErr, $"[FW] Firewall & Mgmt ({fwId})");
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.GetTierVec(ss.InstalledTier), $"[T{ss.InstalledTier}] {FormatPartWithSpecs(ss)}");
                    }
                }
                if (shown == 0)
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"All {unit.TotalSlots} slot(s) currently empty.");
            }
            ImGui.EndTooltip();
        }

        private void DrawLocateBeaconBanner()
        {
            Vector4 pulseCol = MsrLocateBeacon.IsBlinkPhaseOn ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange;
            MsrImGuiWidgets.Badge("UID BEACON", pulseCol);
            ImGui.SameLine();
            float stopW = MsrImGuiWidgets.MeasureButtonWidth("Stop Locate") + 8f;
            string info = $"Locating: {MsrLocateBeacon.TargetLabel}   ·   {MsrLocateBeacon.RemainingSeconds:F0}s   (Click Resume to walk over)";
            float budget = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - stopW - 10f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, MsrImGuiWidgets.TruncateToWidth(info, budget));
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(stopW);
            if (MsrImGuiWidgets.Button("Stop Locate##StopUidBanner", MsrImGuiStyle.ToneOrange))
                MsrLocateBeacon.Stop();
        }

        private void DrawNoRacksNotice()
        {
            MsrImGuiWidgets.InfoBox(
                "NoRacksNotice",
                _snapshot.HasDataNetwork ? "No 12U Server Racks detected on this Data Cable network" : "Computer Data port is not connected to a Cable Network",
                "Wire a Data Cable from this Computer to the rear-right DATA port of one or more 12U Server Racks. Separate Computers on separate Data Cable networks control completely independent datacenter zones.",
                MsrImGuiStyle.StatusWarn,
                badgeText: "NO RACKS");
        }

        private static (string text, Vector4 color) GetRackStatus(MsrRackSnapshot rack)
        {
            if (rack.IsOnline && !rack.IsInSealedRoom) return ("NO ROOM", MsrImGuiStyle.StatusErr);
            if (rack.IsOnline && rack.IsLowPressureShutdown) return ("LOW AIR", MsrImGuiStyle.StatusErr);
            if (rack.IsThermalShutdown) return ("OVERHEAT", MsrImGuiStyle.StatusErr);
            if (rack.ThermalStatus == MsrThermalStatus.Throttling) return ("THROTTLE", MsrImGuiStyle.StatusWarn);
            if (rack.IsOnline) return ("ONLINE", MsrImGuiStyle.StatusOk);
            if (!rack.IsCompleted) return ("FRAME", MsrImGuiStyle.StatusWarn);
            if (rack.HasPowerFault) return ("NO PWR", MsrImGuiStyle.StatusErr);
            return ("STANDBY", MsrImGuiStyle.StatusOff);
        }

        private static Vector4 GetThermalColor(MsrThermalStatus status)
        {
            switch (status)
            {
                case MsrThermalStatus.NoRoom:
                case MsrThermalStatus.LowPressure:
                case MsrThermalStatus.Shutdown:   return MsrImGuiStyle.StatusErr;
                case MsrThermalStatus.Throttling: return MsrImGuiStyle.AccentOrange;
                case MsrThermalStatus.Warm:       return MsrImGuiStyle.StatusWarn;
                case MsrThermalStatus.Nominal:    return MsrImGuiStyle.StatusOk;
                default:                          return MsrImGuiStyle.TextMuted;
            }
        }

        private static bool RackMatchesFilter(MsrRackSnapshot rack, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            if (rack.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                string grp = rack.Units[i].GroupName;
                if (!string.IsNullOrEmpty(grp) && grp.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static int CountGroupableServers(MsrRackSnapshot rack)
        {
            int count = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                var k = rack.Units[i].Kind;
                if (k == MsrUnitKind.Compute2U || k == MsrUnitKind.Storage2U) count++;
            }
            return count;
        }

        private static string DescribeRackGroupState(MsrRackSnapshot rack)
        {
            string found = null;
            bool hasUnassigned = false;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                MsrUnitSnapshot u = rack.Units[i];
                if (u.Kind != MsrUnitKind.Compute2U && u.Kind != MsrUnitKind.Storage2U) continue;
                if (string.IsNullOrEmpty(u.GroupName))
                {
                    hasUnassigned = true;
                }
                else if (found == null)
                {
                    found = u.GroupName;
                }
                else if (!string.Equals(found, u.GroupName, StringComparison.OrdinalIgnoreCase))
                {
                    return "MIXED GROUPS";
                }
            }
            if (found == null) return "UNASSIGNED";
            return hasUnassigned ? "MIXED GROUPS" : found;
        }

        private static string FormatMemberCompactSpecs(MsrUnitSnapshot u)
        {
            if (u.Kind == MsrUnitKind.Compute2U)
            {
                string gpu = u.Specs.GpuTflops > 0f ? $" · {u.Specs.GpuTflops:F0} TF ({u.Specs.GpuVramGb} GB)" : string.Empty;
                return $"{u.Specs.CpuCores} pCPU ({MsrHardwareSpecs.FormatCpuFreqMhz(u.Specs.CpuMhz)}) · {MsrHardwareSpecs.FormatCapacityGb(u.Specs.RamGb)}{gpu}";
            }
            if (u.Kind == MsrUnitKind.Storage2U)
                return $"{MsrHardwareSpecs.FormatStorageTb(u.Specs.StorageTb)} · {u.Specs.StorageThroughputGbps:F1} GB/s ({u.SsdCount}/8 SSD)";
            return FormatUnitShortSummary(u);
        }

        private static string FormatRackServerSummary(MsrRackSnapshot rack)
        {
            int c = 0, s = 0, n = 0;
            for (int i = 0; i < rack.Units.Count; i++)
            {
                if (rack.Units[i].Kind == MsrUnitKind.Compute2U) c++;
                else if (rack.Units[i].Kind == MsrUnitKind.Storage2U) s++;
                else if (rack.Units[i].Kind == MsrUnitKind.Network1U) n++;
            }
            if (c == 0 && s == 0 && n == 0) return "Empty";
            return $"{c} Compute · {s} Storage · {n} Net";
        }

        private static string FormatUnitShortSummary(MsrUnitSnapshot u)
        {
            switch (u.Kind)
            {
                case MsrUnitKind.Compute2U: return $"{u.CpuCount}C · {u.RamCount}R · {u.GpuCount}G";
                case MsrUnitKind.Storage2U: return $"{u.SsdCount}/8 SSDs";
                case MsrUnitKind.Network1U:
                    return u.FirewallCount > 0
                        ? $"{u.LanCount} LAN · {u.WanCount} WAN · {u.FirewallCount} FW"
                        : $"{u.LanCount} LAN · {u.WanCount} WAN";
                case MsrUnitKind.Blanking1U: return "Blanking";
                default: return "Unit";
            }
        }

        private static string FormatPartWithSpecs(MsrSlotSnapshot ss)
        {
            string baseName = FormatCompactPart(ss);
            string spec = MsrHardwareSpecs.FormatComponentSpecBadge(ss.InstalledKind, ss.InstalledTier);
            return string.IsNullOrEmpty(spec) ? baseName : $"{baseName}  ·  {spec}";
        }

        private static string FormatCompactPart(MsrSlotSnapshot ss)
        {
            switch (ss.InstalledKind)
            {
                case MsrComponentKind.Cpu: return "Server CPU";
                case MsrComponentKind.Ram: return "ECC RAM";
                case MsrComponentKind.Gpu: return "Compute GPU";
                case MsrComponentKind.Drive: return "Enterprise SSD";
                case MsrComponentKind.LanModule: return "LAN Switch Module";
                case MsrComponentKind.WanModule: return "WAN Uplink Module";
                case MsrComponentKind.FirewallModule: return "Firewall & Mgmt";
                default: return ss.InstalledName ?? "Part";
            }
        }
    }

    /// <summary>
    /// Renders MsrDatacenterConsole inside Stationeers' native ImGuiManager overlay frame every LateUpdate.
    /// </summary>
    [HarmonyPatch(typeof(ImGuiWindowManager), nameof(ImGuiWindowManager.Draw))]
    internal static class DatacenterConsoleImGuiDrawPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            MsrDatacenterConsole.DrawIfOpen();
        }
    }

    /// <summary>
    /// Intercepts ESC on KeyUp while MsrDatacenterConsole is focused so pressing ESC closes ONLY
    /// our floating console and NEVER opens the Stationeers Pause Menu behind it!
    /// (In Resume/walk-around mode, IsCapturingInput is false so ESC works normally for Stationeers.)
    /// </summary>
    [HarmonyPatch(typeof(InventoryManager))]
    internal static class DatacenterConsoleCancelPatches
    {
        [HarmonyPatch(nameof(InventoryManager.CancelKeyActionsTypingState))]
        [HarmonyPrefix]
        private static bool CancelTypingPrefix()
        {
            if (MsrDatacenterConsole.IsCapturingInput || MsrDatacenterConsole.ClosedRecently)
            {
                MsrDatacenterConsole.Close();
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(InventoryManager.CancelKeyActions))]
        [HarmonyPrefix]
        private static bool CancelGamePrefix()
        {
            if (MsrDatacenterConsole.IsCapturingInput || MsrDatacenterConsole.ClosedRecently)
            {
                MsrDatacenterConsole.Close();
                return false;
            }
            return true;
        }

        /// <summary>
        /// Blocks InventoryManager.RunGameState() hotkeys while the Datacenter Console is focused or
        /// an ImGui text box is active (prevents '-' from opening the Creative Spawn Menu, Enter from
        /// opening Chat, F2 from hiding the HUD, etc.).
        /// </summary>
        [HarmonyPatch("RunGameState")]
        [HarmonyPrefix]
        private static bool BlockRunGameStateHotkeysPrefix()
        {
            return !MsrDatacenterConsole.ShouldBlockGameHotkeys;
        }
    }

    /// <summary>
    /// Prevents F1 (Stationpedia) from popping open while typing or navigating inside MsrDatacenterConsole.
    /// </summary>
    [HarmonyPatch(typeof(Stationpedia), nameof(Stationpedia.HelpOnKeyDown))]
    internal static class DatacenterConsoleBlockStationpediaPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            return !MsrDatacenterConsole.ShouldBlockGameHotkeys;
        }
    }

    /// <summary>
    /// Shields ALL KeyManager.GetButton* polling (Creative Menu '-', Chat, UI toggles, etc.) while
    /// MsrDatacenterConsole is focused or actively capturing ImGui text input. Allows ESC, Console,
    /// and MouseControl (Alt) through so Resume mode and ESC close continue working smoothly.
    /// </summary>
    [HarmonyPatch(typeof(KeyManager))]
    internal static class DatacenterConsoleKeyManagerGuardPatches
    {
        private static bool ShouldSwallow(KeyCode key)
        {
            if (!MsrDatacenterConsole.ShouldBlockGameHotkeys) return false;
            if (key == KeyMap.Cancel || key == KeyMap.ToggleConsole || key == KeyMap.MouseControl)
                return false;
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButtonDown))]
        [HarmonyPrefix]
        private static bool GetButtonDownPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButtonUp))]
        [HarmonyPrefix]
        private static bool GetButtonUpPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(nameof(KeyManager.GetButton))]
        [HarmonyPrefix]
        private static bool GetButtonPrefix(KeyCode key, ref bool __result)
        {
            if (ShouldSwallow(key))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
