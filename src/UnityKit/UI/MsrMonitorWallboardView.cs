using System;
using System.Collections.Generic;
using System.Globalization;
using ModularServerRack.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModularServerRack.UI
{
    internal enum MsrWallboardMode : byte
    {
        NocCommand      = 0, // Card 1: Rack Control Motherboard (Orange) — NOC Alerts, KPIs & Clusters
        LiveMonitoring  = 1, // Card 2: Datacenter Monitoring Motherboard (Cyan) — 5 Live Util Bars & Rack Watchlist
        OperationsAndRd = 2  // Card 3: Operations & R&D Motherboard (Violet) — Adaptive Economy, Contracts & R&D Progress
    }

    /// <summary>
    /// Card 2: Dedicated Live Telemetry &amp; Thermal Watchlist wallboard motherboard (ItemMsrMonitoringMotherboard).
    /// Inherits full Multiplayer RPC, SaveData, PIN security, and Console support from <see cref="MsrRackControlMotherboard"/>.
    /// </summary>
    public class MsrMonitoringMotherboard : MsrRackControlMotherboard
    {
        internal override MsrWallboardMode WallboardMode => MsrWallboardMode.LiveMonitoring;
        internal override MsrConsoleTabId DefaultConsoleTab => MsrConsoleTabId.Monitoring;
    }

    /// <summary>
    /// Card 3: Dedicated Economy, Contracts &amp; Living R&amp;D wallboard motherboard (ItemMsrOperationsMotherboard).
    /// Inherits full Multiplayer RPC, SaveData, PIN security, and Console support from <see cref="MsrRackControlMotherboard"/>.
    /// </summary>
    public class MsrOperationsMotherboard : MsrRackControlMotherboard
    {
        internal override MsrWallboardMode WallboardMode => MsrWallboardMode.OperationsAndRd;
        internal override MsrConsoleTabId DefaultConsoleTab =>
            MsrResearchEngine.ActiveNodeId != MsrResearchNodeId.None && MsrHypervisorEngine.ActiveContracts.Count == 0
                ? MsrConsoleTabId.Research
                : MsrConsoleTabId.Contracts;
    }

    /// <summary>
    /// Zero-GC, pre-allocated 862x584 Unity uGUI 3D Computer &amp; Laptop wallboard renderer powering all 3 MSR Motherboards.
    /// All visual panels, KPI cards, utilization bars, and row slots are instantiated once at build time and mutated in-place.
    /// </summary>
    internal sealed class MsrMonitorWallboardView
    {
        private const int NocRowCount = 5;
        private const int MonitorBarCount = 5;
        private const int MonitorRackRowCount = 4;
        private const int OpsRdSlotCount = 2;
        private const int OpsContractRowCount = 4;

        private static void SetTmp(TextMeshProUGUI lbl, string text)
        {
            if (lbl == null) return;
            string s = text ?? string.Empty;
            if (!string.Equals(lbl.text, s, StringComparison.Ordinal))
                lbl.text = s;
        }

        private static void SetTmp(TextMeshProUGUI lbl, string text, Color col)
        {
            if (lbl == null) return;
            string s = text ?? string.Empty;
            if (!string.Equals(lbl.text, s, StringComparison.Ordinal))
                lbl.text = s;
            if (lbl.color != col)
                lbl.color = col;
        }

        private static readonly Comparison<MsrRackSnapshot> RackUrgencyComparison = (a, b) =>
        {
            int sa = GetRackUrgencyScore(a);
            int sb = GetRackUrgencyScore(b);
            int cmp = sb.CompareTo(sa);
            if (cmp != 0) return cmp;
            cmp = b.ChassisTempC.CompareTo(a.ChassisTempC);
            if (cmp != 0) return cmp;
            return b.Watts.CompareTo(a.Watts);
        };

        private static readonly Comparison<MsrActiveContract> ContractUrgencyComparison = (a, b) =>
        {
            int ua = GetContractUrgencyScore(a);
            int ub = GetContractUrgencyScore(b);
            int cmp = ub.CompareTo(ua);
            if (cmp != 0) return cmp;
            return a.SlaHealth.CompareTo(b.SlaHealth);
        };

        private sealed class KpiCardSlot
        {
            public Image AccentImg;
            public TextMeshProUGUI TitleLbl;
            public TextMeshProUGUI ValLbl;
            public TextMeshProUGUI SubLbl;

            public void Set(string value, string sub, Color accent, Color? valColor = null, Color? subColor = null)
            {
                if (AccentImg != null && AccentImg.color != accent) AccentImg.color = accent;
                SetTmp(ValLbl, value, valColor ?? MsrUiTheme.TextPrimary);
                SetTmp(SubLbl, sub, subColor ?? MsrUiTheme.TextSecondary);
            }
        }

        private sealed class BoardRowSlot
        {
            public GameObject Root;
            public Image StripeImg;
            public TextMeshProUGUI LeftLbl;
            public GameObject TagRoot;
            public Image TagBg;
            public TextMeshProUGUI TagLbl;
            public TextMeshProUGUI MidLbl;
            public Image BadgeBg;
            public TextMeshProUGUI BadgeLbl;

            public void Hide()
            {
                if (Root != null && Root.activeSelf) Root.SetActive(false);
            }

            public void Show(
                Color stripeCol,
                string leftText,
                Color leftCol,
                string tagText,
                Color tagBg,
                Color tagFg,
                string midText,
                Color midCol,
                string badgeText,
                Color badgeBg,
                Color badgeFg)
            {
                if (Root != null && !Root.activeSelf) Root.SetActive(true);
                if (StripeImg != null && StripeImg.color != stripeCol) StripeImg.color = stripeCol;
                SetTmp(LeftLbl, leftText, leftCol);
                if (TagRoot != null)
                {
                    bool hasTag = !string.IsNullOrEmpty(tagText);
                    if (TagRoot.activeSelf != hasTag) TagRoot.SetActive(hasTag);
                    if (hasTag)
                    {
                        if (TagBg != null && TagBg.color != tagBg) TagBg.color = tagBg;
                        SetTmp(TagLbl, tagText, tagFg);
                    }
                }
                SetTmp(MidLbl, midText, midCol);
                if (BadgeBg != null && BadgeBg.color != badgeBg) BadgeBg.color = badgeBg;
                SetTmp(BadgeLbl, badgeText, badgeFg);
            }
        }

        private sealed class UtilBarSlot
        {
            public TextMeshProUGUI NameLbl;
            public Image FillImg;
            public TextMeshProUGUI PctLbl;
            public TextMeshProUGUI DetailLbl;

            public void Set(float frac01, Color barCol, string pctText, string detailText, Color? detailCol = null)
            {
                MsrUiBuilder.SetProgressBarFill(FillImg, frac01, barCol);
                SetTmp(PctLbl, pctText, barCol);
                SetTmp(DetailLbl, detailText, detailCol ?? MsrUiTheme.TextSecondary);
            }
        }

        private sealed class RackWatchRowSlot
        {
            public GameObject Root;
            public Image StripeImg;
            public TextMeshProUGUI NameLbl;
            public TextMeshProUGUI LoadLbl;
            public TextMeshProUGUI TempLbl;
            public TextMeshProUGUI PowerLbl;
            public Image BadgeBg;
            public TextMeshProUGUI BadgeLbl;

            public void Hide()
            {
                if (Root != null && Root.activeSelf) Root.SetActive(false);
            }

            public void Show(
                Color stripeCol, string name, string loadText, Color loadCol,
                string tempText, Color tempCol, string pwrText,
                string badgeText, Color badgeBg, Color badgeFg)
            {
                if (Root != null && !Root.activeSelf) Root.SetActive(true);
                if (StripeImg != null && StripeImg.color != stripeCol) StripeImg.color = stripeCol;
                SetTmp(NameLbl, name);
                SetTmp(LoadLbl, loadText, loadCol);
                SetTmp(TempLbl, tempText, tempCol);
                SetTmp(PowerLbl, pwrText);
                if (BadgeBg != null && BadgeBg.color != badgeBg) BadgeBg.color = badgeBg;
                SetTmp(BadgeLbl, badgeText, badgeFg);
            }
        }

        private sealed class RdProjectSlot
        {
            public GameObject Root;
            public TextMeshProUGUI TitleLbl;
            public TextMeshProUGUI RightLbl;
            public Image FillImg;
            public TextMeshProUGUI SubLbl;

            public void Hide()
            {
                if (Root != null && Root.activeSelf) Root.SetActive(false);
            }

            public void Show(string title, string right, float frac01, Color barCol, string sub, Color subCol)
            {
                if (Root != null && !Root.activeSelf) Root.SetActive(true);
                SetTmp(TitleLbl, title);
                SetTmp(RightLbl, right, barCol);
                MsrUiBuilder.SetProgressBarFill(FillImg, frac01, barCol);
                SetTmp(SubLbl, sub, subCol);
            }
        }

        private sealed class ContractRowSlot
        {
            public GameObject Root;
            public Image StripeImg;
            public TextMeshProUGUI TitleLbl;
            public Image BarFillImg;
            public TextMeshProUGUI MetricLbl;
            public Image BadgeBg;
            public TextMeshProUGUI BadgeLbl;

            public void Hide()
            {
                if (Root != null && Root.activeSelf) Root.SetActive(false);
            }

            public void Show(
                Color stripeCol, string title, float barFrac, Color barCol,
                string metricText, Color metricCol, string badgeText, Color badgeBg, Color badgeFg)
            {
                if (Root != null && !Root.activeSelf) Root.SetActive(true);
                if (StripeImg != null && StripeImg.color != stripeCol) StripeImg.color = stripeCol;
                SetTmp(TitleLbl, title);
                MsrUiBuilder.SetProgressBarFill(BarFillImg, barFrac, barCol);
                SetTmp(MetricLbl, metricText, metricCol);
                if (BadgeBg != null && BadgeBg.color != badgeBg) BadgeBg.color = badgeBg;
                SetTmp(BadgeLbl, badgeText, badgeFg);
            }
        }

        private struct SiteMetricsSummary
        {
            public int ActiveContracts;
            public int LiveCustVms;
            public int LiveRdVms;
            public float TotalRateCrHr;
            public float WorstSlaHealth;
            public int SevereContracts;
            public int DegradedContracts;
            public int PendingOrders;
            public int PendingRenewals;
            public int SanFullClusters;
            public int SplitQuorumClusters;
            public int AwaitingFailoverContracts;
            public int StaleReplicaPools;
            public int DegradedHaPools;
            public int OnlineUpTunnels;
            public float LiveCpuMhz;
            public float LiveRamGb;
            public float LiveGpuMhz;
            public float LiveSanIoGBps;
            public float LiveWanGbps;
            public float WorstHostDelayMs;
            public float MinRackPressureKpa;
            public int ActiveRdCount;
            public int UnlockedRdCount;
            public int TotalRdCount;
            public bool AnyRdStalled;
            public int TotalRdQueuedVms;
            public float TotalRdRpPerSec;
        }

        private struct IncidentEntry
        {
            public bool IsCritical;
            public string Tag;
            public string Title;
            public string Detail;
            public string Badge;
        }

        // Reusable static scratch collections so 0.75 s wallboard refreshes stay near-zero GC
        private static readonly List<MsrResearchNode> _activeRdScratch = new List<MsrResearchNode>(2);
        private static readonly List<IncidentEntry> _incidentsScratch = new List<IncidentEntry>(10);
        private static readonly List<MsrRackSnapshot> _sortedRacksScratch = new List<MsrRackSnapshot>(64);
        private static readonly List<MsrActiveContract> _sortedContractsScratch = new List<MsrActiveContract>(32);
        private static readonly List<MsrGroupSnapshot> _sortedGroupsScratch = new List<MsrGroupSnapshot>(16);

        private readonly MsrWallboardMode _mode;
        public GameObject RootObject { get; private set; }

        // Shared Header & Special Notice Overlay
        private TextMeshProUGUI _titleText;
        private GameObject _secPillRoot;
        private Image _secPillBg;
        private TextMeshProUGUI _secPillText;
        private Image _statusBadgeBg;
        private TextMeshProUGUI _statusBadgeText;

        private GameObject _noticePanel;
        private TextMeshProUGUI _noticeHeaderText;
        private TextMeshProUGUI _noticeBodyText;
        private TextMeshProUGUI _noticeFooterText;

        private GameObject _bodyContainer;

        // Mode 0: NOC Command & Alerts
        private readonly KpiCardSlot[] _nocKpis = new KpiCardSlot[4];
        private TextMeshProUGUI _nocBoardHeader;
        private readonly BoardRowSlot[] _nocRows = new BoardRowSlot[NocRowCount];
        private TextMeshProUGUI _nocBoardFooter;

        // Mode 1: Live Monitoring & Thermal Watchlist
        private readonly UtilBarSlot[] _monBars = new UtilBarSlot[MonitorBarCount];
        private TextMeshProUGUI _monWatchHeader;
        private readonly RackWatchRowSlot[] _monRackRows = new RackWatchRowSlot[MonitorRackRowCount];
        private TextMeshProUGUI _monWatchFooter;

        // Mode 2: Operations & Living R&D
        private readonly KpiCardSlot[] _opsKpis = new KpiCardSlot[3];
        private GameObject _opsRdPanel;
        private TextMeshProUGUI _opsRdHeader;
        private readonly RdProjectSlot[] _opsRdSlots = new RdProjectSlot[OpsRdSlotCount];
        private TextMeshProUGUI _opsRdEmptyText;
        private TextMeshProUGUI _opsRdAdviceText;
        private GameObject _opsConPanel;
        private TextMeshProUGUI _opsConHeader;
        private readonly ContractRowSlot[] _opsConRows = new ContractRowSlot[OpsContractRowCount];
        private TextMeshProUGUI _opsConEmptyText;

        public MsrMonitorWallboardView(MsrWallboardMode mode)
        {
            _mode = mode;
        }

        public GameObject Build(
            Transform parent,
            Action<MsrConsoleTabId?, bool> onOpenConsole,
            Action onRefresh)
        {
            var rootRt = MsrUiBuilder.CreateRect(parent, "MsrNocMonitorScreen_" + _mode);
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            rootRt.sizeDelta = new Vector2(862f, 584f);

            MsrUiBuilder.AddImage(rootRt, MsrUiTheme.BgMonitor, raycastTarget: true);
            MsrUiBuilder.AddBorder(rootRt, MsrUiTheme.BorderStrong);

            MsrUiBuilder.AddVLayout(rootRt, spacing: 8f, padLeft: 14, padTop: 10, padRight: 14, padBottom: 12,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);

            Color modeAccent = GetModeAccent();
            MsrUiBuilder.AddAccentStripe(rootRt, modeAccent, height: 4f);

            // 1. Shared Header Bar (50 px)
            BuildHeaderBar(rootRt);

            // 2. Shared Privacy / Empty Notice Panel (toggled on only when Locked / Unlinked / 0 Racks)
            BuildNoticePanel(rootRt);

            // 3. Mode-Specific Operational Body Container (flexHeight = 1)
            var bodyRt = MsrUiBuilder.CreateRect(rootRt, "OperationalBody");
            MsrUiBuilder.AddLayoutElement(bodyRt, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(bodyRt, spacing: 8f, forceExpandW: true, forceExpandH: false);
            _bodyContainer = bodyRt.gameObject;

            switch (_mode)
            {
                case MsrWallboardMode.LiveMonitoring:
                    BuildLiveMonitoringBody(bodyRt);
                    break;
                case MsrWallboardMode.OperationsAndRd:
                    BuildOperationsAndRdBody(bodyRt);
                    break;
                default:
                    BuildNocCommandBody(bodyRt);
                    break;
            }

            // 4. Bottom Action Bar
            BuildFooterActionBar(rootRt, onOpenConsole, onRefresh);

            RootObject = rootRt.gameObject;
            RootObject.SetActive(false);
            return RootObject;
        }

        private Color GetModeAccent()
        {
            switch (_mode)
            {
                case MsrWallboardMode.LiveMonitoring:  return MsrUiTheme.AccentCyan;
                case MsrWallboardMode.OperationsAndRd: return MsrUiTheme.AccentViolet;
                default:                               return MsrUiTheme.AccentOrange;
            }
        }

        private void BuildHeaderBar(RectTransform parent)
        {
            var header = MsrUiBuilder.AddPanel(parent, "Header", MsrUiTheme.BgHeader, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(header, minHeight: 50f, prefHeight: 50f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(header, spacing: 8f, padLeft: 12, padTop: 6, padRight: 12, padBottom: 6,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            _titleText = MsrUiBuilder.AddLabel(header, "DATACENTER NOC", 23f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_titleText.rectTransform, flexWidth: 1f, minWidth: 200f);

            var (secRt, secLbl, secBg) = MsrUiBuilder.AddBadge(header, "L0", MsrUiTheme.StatusOffBg,
                MsrUiTheme.StatusOff, fontSize: 14f, prefWidth: 54f, prefHeight: 30f, borderColor: MsrUiTheme.BorderSubtle);
            _secPillRoot = secRt.gameObject;
            _secPillText = secLbl;
            _secPillBg = secBg;

            var (_, badgeLbl, badgeBg) = MsrUiBuilder.AddBadge(header, "SCANNING", MsrUiTheme.StatusOffBg,
                MsrUiTheme.StatusOff, fontSize: 15f, prefWidth: 168f, prefHeight: 32f, borderColor: MsrUiTheme.BorderStrong);
            _statusBadgeText = badgeLbl;
            _statusBadgeBg = badgeBg;
        }

        private void BuildNoticePanel(RectTransform parent)
        {
            var panel = MsrUiBuilder.AddPanel(parent, "NoticePanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(panel, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(panel, spacing: 12f, padLeft: 18, padTop: 18, padRight: 18, padBottom: 16,
                forceExpandW: true, forceExpandH: false);

            _noticeHeaderText = MsrUiBuilder.AddLabel(panel, "NOTICE", 20f, MsrUiTheme.AccentOrange,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_noticeHeaderText.rectTransform, minHeight: 28f, prefHeight: 28f);

            _noticeBodyText = MsrUiBuilder.AddLabel(panel, string.Empty, 18f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft, wrap: true);
            MsrUiBuilder.AddLayoutElement(_noticeBodyText.rectTransform, flexWidth: 1f, flexHeight: 1f);

            _noticeFooterText = MsrUiBuilder.AddLabel(panel, string.Empty, 15f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_noticeFooterText.rectTransform, minHeight: 22f, prefHeight: 22f);

            _noticePanel = panel.gameObject;
            _noticePanel.SetActive(false);
        }

        // =====================================================================
        // MODE 0: CARD 1 — RACK CONTROL MOTHERBOARD (NOC COMMAND & ALERTS)
        // =====================================================================
        private void BuildNocCommandBody(RectTransform parent)
        {
            // 4 Strictly Equal-Width KPI Cards
            var kpiRow = MsrUiBuilder.CreateRect(parent, "NocKpiRow");
            MsrUiBuilder.AddLayoutElement(kpiRow, minHeight: 102f, prefHeight: 102f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(kpiRow, spacing: 8f, forceExpandW: true, forceExpandH: true);

            _nocKpis[0] = BuildEqualKpiCard(kpiRow, "REVENUE", MsrUiTheme.StatusOk, valSize: 24f);
            _nocKpis[1] = BuildEqualKpiCard(kpiRow, "WORKLOADS", MsrUiTheme.AccentCyan, valSize: 24f);
            _nocKpis[2] = BuildEqualKpiCard(kpiRow, "ACTIVE R&D", MsrUiTheme.AccentViolet, valSize: 24f);
            _nocKpis[3] = BuildEqualKpiCard(kpiRow, "SITE INFRA", MsrUiTheme.AccentOrange, valSize: 24f);

            // Center Operational Board (Incidents + Clusters)
            var board = MsrUiBuilder.AddPanel(parent, "NocOpsBoard", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(board, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(board, spacing: 6f, padLeft: 12, padTop: 9, padRight: 12, padBottom: 9,
                forceExpandW: true, forceExpandH: false);

            _nocBoardHeader = MsrUiBuilder.AddLabel(board, "OPERATIONAL STATUS & MSR-VE CLUSTERS", 15f,
                MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_nocBoardHeader.rectTransform, minHeight: 20f, prefHeight: 20f);

            var rowsRt = MsrUiBuilder.CreateRect(board, "NocRows");
            MsrUiBuilder.AddLayoutElement(rowsRt, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(rowsRt, spacing: 5f, forceExpandW: true, forceExpandH: false);

            for (int i = 0; i < NocRowCount; i++)
                _nocRows[i] = BuildBoardRowSlot(rowsRt, rowHeight: 40f);

            _nocBoardFooter = MsrUiBuilder.AddLabel(board, string.Empty, 14f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_nocBoardFooter.rectTransform, minHeight: 20f, prefHeight: 20f);
        }

        // =====================================================================
        // MODE 1: CARD 2 — DATACENTER MONITORING MOTHERBOARD (TELEMETRY & THERMAL)
        // =====================================================================
        private void BuildLiveMonitoringBody(RectTransform parent)
        {
            // Top Panel: 5 Full-Width Live Utilization Bars
            var utilPanel = MsrUiBuilder.AddPanel(parent, "UtilPanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(utilPanel, minHeight: 214f, prefHeight: 214f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(utilPanel, spacing: 5f, padLeft: 12, padTop: 8, padRight: 12, padBottom: 8,
                forceExpandW: true, forceExpandH: false);

            var uHdr = MsrUiBuilder.AddLabel(utilPanel, "LIVE SITE UTILIZATION  (CPU · RAM · GPU · SAN · WAN)", 15f,
                MsrUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(uHdr.rectTransform, minHeight: 20f, prefHeight: 20f);

            string[] names = { "CPU", "RAM", "GPU", "SAN", "WAN" };
            for (int i = 0; i < MonitorBarCount; i++)
                _monBars[i] = BuildUtilBarRow(utilPanel, names[i]);

            // Bottom Panel: Auto-Sorted Thermal & Power Rack Watchlist
            var watchPanel = MsrUiBuilder.AddPanel(parent, "WatchPanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(watchPanel, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(watchPanel, spacing: 5f, padLeft: 12, padTop: 8, padRight: 12, padBottom: 8,
                forceExpandW: true, forceExpandH: false);

            _monWatchHeader = MsrUiBuilder.AddLabel(watchPanel, "RACK THERMAL & POWER WATCHLIST", 15f,
                MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_monWatchHeader.rectTransform, minHeight: 20f, prefHeight: 20f);

            var rowsRt = MsrUiBuilder.CreateRect(watchPanel, "WatchRows");
            MsrUiBuilder.AddLayoutElement(rowsRt, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(rowsRt, spacing: 5f, forceExpandW: true, forceExpandH: false);

            for (int i = 0; i < MonitorRackRowCount; i++)
                _monRackRows[i] = BuildRackWatchRow(rowsRt);

            _monWatchFooter = MsrUiBuilder.AddLabel(watchPanel, string.Empty, 14f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_monWatchFooter.rectTransform, minHeight: 20f, prefHeight: 20f);
        }

        // =====================================================================
        // MODE 2: CARD 3 — OPERATIONS & R&D MOTHERBOARD (ADAPTIVE PROGRESS BOARD)
        // =====================================================================
        private void BuildOperationsAndRdBody(RectTransform parent)
        {
            // Top Ticker: 3 Equal-Width Economy & Market Cards
            var kpiRow = MsrUiBuilder.CreateRect(parent, "OpsKpiRow");
            MsrUiBuilder.AddLayoutElement(kpiRow, minHeight: 74f, prefHeight: 74f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(kpiRow, spacing: 8f, forceExpandW: true, forceExpandH: true);

            _opsKpis[0] = BuildEqualKpiCard(kpiRow, "REVENUE RATE", MsrUiTheme.StatusOk, valSize: 22f, compact: true);
            _opsKpis[1] = BuildEqualKpiCard(kpiRow, "TREASURY", MsrUiTheme.AccentOrange, valSize: 22f, compact: true);
            _opsKpis[2] = BuildEqualKpiCard(kpiRow, "SOLAR MARKET", MsrUiTheme.AccentCyan, valSize: 22f, compact: true);

            // Section A: Active R&D Lab Pipeline
            var rdPanel = MsrUiBuilder.AddPanel(parent, "OpsRdPanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(rdPanel, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(rdPanel, spacing: 5f, padLeft: 12, padTop: 8, padRight: 12, padBottom: 8,
                forceExpandW: true, forceExpandH: false);
            _opsRdPanel = rdPanel.gameObject;

            _opsRdHeader = MsrUiBuilder.AddLabel(rdPanel, "LIVING R&D LAB", 15f, MsrUiTheme.AccentViolet,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_opsRdHeader.rectTransform, minHeight: 20f, prefHeight: 20f);

            for (int i = 0; i < OpsRdSlotCount; i++)
                _opsRdSlots[i] = BuildRdProjectSlot(rdPanel);

            _opsRdEmptyText = MsrUiBuilder.AddLabel(rdPanel, string.Empty, 15f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_opsRdEmptyText.rectTransform, minHeight: 24f, prefHeight: 24f);

            _opsRdAdviceText = MsrUiBuilder.AddLabel(rdPanel, string.Empty, 14f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_opsRdAdviceText.rectTransform, minHeight: 20f, prefHeight: 20f);

            // Section B: Active Client Contracts & SLA / Batch Progress
            var conPanel = MsrUiBuilder.AddPanel(parent, "OpsConPanel", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(conPanel, flexWidth: 1f, flexHeight: 1f);
            MsrUiBuilder.AddVLayout(conPanel, spacing: 5f, padLeft: 12, padTop: 8, padRight: 12, padBottom: 8,
                forceExpandW: true, forceExpandH: false);
            _opsConPanel = conPanel.gameObject;

            _opsConHeader = MsrUiBuilder.AddLabel(conPanel, "ACTIVE CLIENT CONTRACTS", 15f, MsrUiTheme.AccentOrange,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_opsConHeader.rectTransform, minHeight: 20f, prefHeight: 20f);

            for (int i = 0; i < OpsContractRowCount; i++)
                _opsConRows[i] = BuildContractRowSlot(conPanel);

            _opsConEmptyText = MsrUiBuilder.AddLabel(conPanel, string.Empty, 15f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(_opsConEmptyText.rectTransform, minHeight: 24f, prefHeight: 24f);
        }

        private void BuildFooterActionBar(
            RectTransform parent,
            Action<MsrConsoleTabId?, bool> onOpenConsole,
            Action onRefresh)
        {
            float barH = _mode == MsrWallboardMode.NocCommand ? 60f : 46f;
            var actionRow = MsrUiBuilder.CreateRect(parent, "ActionRow");
            MsrUiBuilder.AddLayoutElement(actionRow, minHeight: barH, prefHeight: barH, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(actionRow, spacing: 10f, forceExpandW: false, forceExpandH: true);

            if (_mode == MsrWallboardMode.LiveMonitoring)
            {
                var monBtn = MsrUiBuilder.AddButton(actionRow, "OPEN MONITORING TAB",
                    MsrUiTheme.AccentCyan, MsrUiTheme.AccentCyanHover, MsrUiTheme.TextDark,
                    fontSize: 19f, onClick: () => onOpenConsole?.Invoke(MsrConsoleTabId.Monitoring, false),
                    borderColor: MsrUiTheme.TextPrimary, bold: true);
                MsrUiBuilder.AddLayoutElement(monBtn.GetComponent<RectTransform>(), flexWidth: 1f);

                var chartBtn = MsrUiBuilder.AddButton(actionRow, "TELEMETRY CHARTS",
                    MsrUiTheme.BgCard, MsrUiTheme.BgCardActive, MsrUiTheme.AccentCyan,
                    fontSize: 17f, onClick: () => onOpenConsole?.Invoke(MsrConsoleTabId.Monitoring, true),
                    borderColor: MsrUiTheme.AccentCyan, bold: true);
                MsrUiBuilder.AddLayoutElement(chartBtn.GetComponent<RectTransform>(), minWidth: 230f, prefWidth: 230f);
            }
            else if (_mode == MsrWallboardMode.OperationsAndRd)
            {
                var rdBtn = MsrUiBuilder.AddButton(actionRow, "OPEN RESEARCH LAB",
                    MsrUiTheme.AccentViolet, MsrUiTheme.AccentVioletHover, MsrUiTheme.TextPrimary,
                    fontSize: 18f, onClick: () => onOpenConsole?.Invoke(MsrConsoleTabId.Research, false),
                    borderColor: MsrUiTheme.TextPrimary, bold: true);
                MsrUiBuilder.AddLayoutElement(rdBtn.GetComponent<RectTransform>(), flexWidth: 1f);

                var conBtn = MsrUiBuilder.AddButton(actionRow, "OPEN CONTRACTS",
                    MsrUiTheme.AccentOrange, MsrUiTheme.AccentOrangeHover, MsrUiTheme.TextDark,
                    fontSize: 18f, onClick: () => onOpenConsole?.Invoke(MsrConsoleTabId.Contracts, false),
                    borderColor: MsrUiTheme.TextPrimary, bold: true);
                MsrUiBuilder.AddLayoutElement(conBtn.GetComponent<RectTransform>(), flexWidth: 1f);
            }
            else
            {
                var openBtn = MsrUiBuilder.AddButton(actionRow, "OPEN DATACENTER CONSOLE",
                    MsrUiTheme.AccentOrange, MsrUiTheme.AccentOrangeHover, MsrUiTheme.TextDark,
                    fontSize: 23f, onClick: () => onOpenConsole?.Invoke(null, false),
                    borderColor: MsrUiTheme.TextPrimary, bold: true);
                MsrUiBuilder.AddLayoutElement(openBtn.GetComponent<RectTransform>(), flexWidth: 1f);
            }

            var refreshBtn = MsrUiBuilder.AddButton(actionRow, "REFRESH",
                MsrUiTheme.BgCard, MsrUiTheme.BgCardActive, MsrUiTheme.TextPrimary,
                fontSize: 17f, onClick: () => onRefresh?.Invoke(),
                borderColor: MsrUiTheme.BorderStrong, bold: true);
            MsrUiBuilder.AddLayoutElement(refreshBtn.GetComponent<RectTransform>(), minWidth: 126f, prefWidth: 126f);
        }

        // =====================================================================
        // WIDGET BUILDERS (Strictly Equal-Width & Zero-Clipping Layouts)
        // =====================================================================
        private static KpiCardSlot BuildEqualKpiCard(
            RectTransform parent, string title, Color accent, float valSize = 24f, bool compact = false)
        {
            var card = MsrUiBuilder.AddPanel(parent, "Kpi_" + title, MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            // Explicit identical preferredWidth + flexibleWidth guarantees equal card widths regardless of text length!
            MsrUiBuilder.AddLayoutElement(card, minWidth: 100f, prefWidth: 100f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(card, spacing: compact ? 2f : 4f, padLeft: 10, padTop: compact ? 6 : 7,
                padRight: 10, padBottom: compact ? 6 : 7, forceExpandW: true, forceExpandH: false);

            var stripeRt = MsrUiBuilder.AddAccentStripe(card, accent, height: 3f);
            var stripeImg = stripeRt.GetComponent<Image>();

            var titleLbl = MsrUiBuilder.AddLabel(card, title, 13f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(titleLbl.rectTransform, minHeight: 16f, prefHeight: 16f);

            var valLbl = MsrUiBuilder.AddLabel(card, "—", valSize, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(valLbl.rectTransform, minHeight: compact ? 26f : 32f, prefHeight: compact ? 26f : 32f);

            var subLbl = MsrUiBuilder.AddLabel(card, string.Empty, 13f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(subLbl.rectTransform, minHeight: 17f, prefHeight: 17f);

            return new KpiCardSlot
            {
                AccentImg = stripeImg,
                TitleLbl = titleLbl,
                ValLbl = valLbl,
                SubLbl = subLbl
            };
        }

        private static BoardRowSlot BuildBoardRowSlot(RectTransform parent, float rowHeight)
        {
            var row = MsrUiBuilder.AddPanel(parent, "BoardRow", MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(row, minHeight: rowHeight, prefHeight: rowHeight, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(row, spacing: 8f, padLeft: 8, padTop: 4, padRight: 8, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            var stripeRt = MsrUiBuilder.CreateRect(row, "Stripe");
            Image stripeImg = MsrUiBuilder.AddImage(stripeRt, MsrUiTheme.StatusOk);
            MsrUiBuilder.AddLayoutElement(stripeRt, minWidth: 7f, prefWidth: 7f, minHeight: 22f, prefHeight: 22f);

            var leftLbl = MsrUiBuilder.AddLabel(row, string.Empty, 16f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(leftLbl.rectTransform, minWidth: 165f, prefWidth: 215f, flexWidth: 1f);

            var (tagRt, tagLbl, tagBg) = MsrUiBuilder.AddBadge(row, "PROD", MsrUiTheme.StatusOffBg,
                MsrUiTheme.TextSecondary, fontSize: 12f, prefWidth: 74f, prefHeight: 24f);

            var midLbl = MsrUiBuilder.AddLabel(row, string.Empty, 14f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(midLbl.rectTransform, minWidth: 220f, prefWidth: 310f, flexWidth: 1.2f);

            var (_, badgeLbl, badgeBg) = MsrUiBuilder.AddBadge(row, "OK", MsrUiTheme.StatusOkBg,
                MsrUiTheme.StatusOk, fontSize: 13f, prefWidth: 96f, prefHeight: 26f);

            row.gameObject.SetActive(false);
            return new BoardRowSlot
            {
                Root = row.gameObject,
                StripeImg = stripeImg,
                LeftLbl = leftLbl,
                TagRoot = tagRt.gameObject,
                TagBg = tagBg,
                TagLbl = tagLbl,
                MidLbl = midLbl,
                BadgeBg = badgeBg,
                BadgeLbl = badgeLbl
            };
        }

        private static UtilBarSlot BuildUtilBarRow(RectTransform parent, string name)
        {
            var row = MsrUiBuilder.AddPanel(parent, "Util_" + name, MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(row, minHeight: 32f, prefHeight: 32f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(row, spacing: 10f, padLeft: 10, padTop: 4, padRight: 10, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: false);

            var nameLbl = MsrUiBuilder.AddLabel(row, name, 15f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(nameLbl.rectTransform, minWidth: 46f, prefWidth: 46f, minHeight: 22f, prefHeight: 22f);

            var (_, fillImg) = MsrUiBuilder.AddProgressBar(row, MsrUiTheme.StatusOk, height: 14f);

            var pctLbl = MsrUiBuilder.AddLabel(row, "0%", 15f, MsrUiTheme.StatusOk,
                TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(pctLbl.rectTransform, minWidth: 52f, prefWidth: 52f, minHeight: 22f, prefHeight: 22f);

            var detailLbl = MsrUiBuilder.AddLabel(row, "—", 14f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(detailLbl.rectTransform, minWidth: 270f, prefWidth: 290f, minHeight: 22f, prefHeight: 22f);

            return new UtilBarSlot
            {
                NameLbl = nameLbl,
                FillImg = fillImg,
                PctLbl = pctLbl,
                DetailLbl = detailLbl
            };
        }

        private static RackWatchRowSlot BuildRackWatchRow(RectTransform parent)
        {
            var row = MsrUiBuilder.AddPanel(parent, "RackWatchRow", MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(row, minHeight: 34f, prefHeight: 34f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(row, spacing: 8f, padLeft: 8, padTop: 4, padRight: 8, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            var stripeRt = MsrUiBuilder.CreateRect(row, "Stripe");
            Image stripeImg = MsrUiBuilder.AddImage(stripeRt, MsrUiTheme.StatusOk);
            MsrUiBuilder.AddLayoutElement(stripeRt, minWidth: 7f, prefWidth: 7f, minHeight: 20f, prefHeight: 20f);

            var nameLbl = MsrUiBuilder.AddLabel(row, string.Empty, 16f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(nameLbl.rectTransform, flexWidth: 1f);

            var loadLbl = MsrUiBuilder.AddLabel(row, "0%", 15f, MsrUiTheme.AccentCyan,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(loadLbl.rectTransform, minWidth: 88f, prefWidth: 88f);

            var tempLbl = MsrUiBuilder.AddLabel(row, "20°C", 15f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(tempLbl.rectTransform, minWidth: 68f, prefWidth: 68f);

            var pwrLbl = MsrUiBuilder.AddLabel(row, "15 W", 15f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(pwrLbl.rectTransform, minWidth: 86f, prefWidth: 86f);

            var (_, badgeLbl, badgeBg) = MsrUiBuilder.AddBadge(row, "NOMINAL", MsrUiTheme.StatusOkBg,
                MsrUiTheme.StatusOk, fontSize: 13f, prefWidth: 96f, prefHeight: 24f);

            row.gameObject.SetActive(false);
            return new RackWatchRowSlot
            {
                Root = row.gameObject,
                StripeImg = stripeImg,
                NameLbl = nameLbl,
                LoadLbl = loadLbl,
                TempLbl = tempLbl,
                PowerLbl = pwrLbl,
                BadgeBg = badgeBg,
                BadgeLbl = badgeLbl
            };
        }

        private static RdProjectSlot BuildRdProjectSlot(RectTransform parent)
        {
            var card = MsrUiBuilder.AddPanel(parent, "RdProjSlot", MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(card, minHeight: 68f, prefHeight: 68f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(card, spacing: 4f, padLeft: 10, padTop: 6, padRight: 10, padBottom: 6,
                forceExpandW: true, forceExpandH: false);

            var topRow = MsrUiBuilder.CreateRect(card, "Top");
            MsrUiBuilder.AddLayoutElement(topRow, minHeight: 20f, prefHeight: 20f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(topRow, spacing: 8f, forceExpandW: false, forceExpandH: true);

            var titleLbl = MsrUiBuilder.AddLabel(topRow, string.Empty, 16f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(titleLbl.rectTransform, flexWidth: 1f);

            var rightLbl = MsrUiBuilder.AddLabel(topRow, string.Empty, 15f, MsrUiTheme.AccentViolet,
                TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(rightLbl.rectTransform, minWidth: 210f, prefWidth: 230f);

            var (_, fillImg) = MsrUiBuilder.AddProgressBar(card, MsrUiTheme.AccentViolet, height: 12f);

            var subLbl = MsrUiBuilder.AddLabel(card, string.Empty, 13f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(subLbl.rectTransform, minHeight: 17f, prefHeight: 17f);

            card.gameObject.SetActive(false);
            return new RdProjectSlot
            {
                Root = card.gameObject,
                TitleLbl = titleLbl,
                RightLbl = rightLbl,
                FillImg = fillImg,
                SubLbl = subLbl
            };
        }

        private static ContractRowSlot BuildContractRowSlot(RectTransform parent)
        {
            var row = MsrUiBuilder.AddPanel(parent, "ConRow", MsrUiTheme.BgCard, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(row, minHeight: 35f, prefHeight: 35f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(row, spacing: 8f, padLeft: 8, padTop: 4, padRight: 8, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: false);

            var stripeRt = MsrUiBuilder.CreateRect(row, "Stripe");
            Image stripeImg = MsrUiBuilder.AddImage(stripeRt, MsrUiTheme.StatusOk);
            MsrUiBuilder.AddLayoutElement(stripeRt, minWidth: 7f, prefWidth: 7f, minHeight: 22f, prefHeight: 22f);

            var titleLbl = MsrUiBuilder.AddLabel(row, string.Empty, 15f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(titleLbl.rectTransform, flexWidth: 1f, minHeight: 24f, prefHeight: 24f);

            var (barRt, barFill) = MsrUiBuilder.AddProgressBar(row, MsrUiTheme.StatusOk, height: 10f);
            MsrUiBuilder.AddLayoutElement(barRt, minWidth: 112f, prefWidth: 112f, flexWidth: 0f, minHeight: 10f, prefHeight: 10f);

            var metricLbl = MsrUiBuilder.AddLabel(row, string.Empty, 14f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(metricLbl.rectTransform, minWidth: 165f, prefWidth: 175f, minHeight: 24f, prefHeight: 24f);

            var (_, badgeLbl, badgeBg) = MsrUiBuilder.AddBadge(row, "NOMINAL", MsrUiTheme.StatusOkBg,
                MsrUiTheme.StatusOk, fontSize: 13f, prefWidth: 92f, prefHeight: 24f);

            row.gameObject.SetActive(false);
            return new ContractRowSlot
            {
                Root = row.gameObject,
                StripeImg = stripeImg,
                TitleLbl = titleLbl,
                BarFillImg = barFill,
                MetricLbl = metricLbl,
                BadgeBg = badgeBg,
                BadgeLbl = badgeLbl
            };
        }

        // =====================================================================
        // LIVE UPDATE ENTRYPOINT
        // =====================================================================
        public void UpdateView(
            MsrRackControlMotherboard mobo,
            MsrNetworkSnapshot snap,
            bool authorized,
            int nearbyWirelessCount)
        {
            if (RootObject == null || mobo == null || snap == null) return;

            UpdateHeaderTitle(mobo, snap);

            // 1. Laptop PIN Lock — strict privacy wall (never reveals operational data!)
            if (mobo.IsLaptopHost && !authorized)
            {
                SetSecPill(visible: false, string.Empty, MsrUiTheme.StatusOff, MsrUiTheme.StatusOffBg);
                SetStatusBadge("PIN LOCKED", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
                ShowNotice(
                    "FIREWALL AUTHENTICATION REQUIRED",
                    MsrUiTheme.StatusWarn,
                    $"Network '{snap.SecurityNetworkId}' is protected by a Hot-Swap Firewall Module PIN.\n\nOpen the Datacenter Console (Left-Click Laptop or click below) to authenticate.",
                    "Remembered Laptop credentials are invalidated immediately when the Firewall PIN is rotated.");
                return;
            }

            // 2. Unlinked Handheld Laptop
            if (mobo.IsLaptopHost && mobo.ActiveLaptopMode == MsrLaptopLinkMode.None)
            {
                SetSecPill(visible: false, string.Empty, MsrUiTheme.StatusOff, MsrUiTheme.StatusOffBg);
                if (nearbyWirelessCount > 0)
                    SetStatusBadge($"{nearbyWirelessCount} WIRELESS", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
                else
                    SetStatusBadge("MOBILE READY", MsrUiTheme.AccentCyan, MsrUiTheme.BgCard);

                ShowNotice(
                    "HANDHELD DATACENTER LINK",
                    MsrUiTheme.AccentCyan,
                    "• DIRECT TAP: Left-Click any 12U Server Rack or mounted Server while holding this powered Laptop.\n\n• WIRELESS ROAMING: Left-Click in open air (or click below) to scan Firewall-enabled networks within 35 m.",
                    $"Nearby Wireless Networks: {nearbyWirelessCount}  ·  Saved Firewall Tokens: {mobo.SavedCredentialCount}");
                return;
            }

            // 3. No Signal / No Data Cable / 0 Connected Racks
            if ((mobo.IsLaptopHost && mobo.IsWirelessOutOfRange) ||
                (!snap.HasDataNetwork && !snap.IsLocalSingleRack) ||
                snap.TotalRacks == 0)
            {
                SetSecPill(visible: false, string.Empty, MsrUiTheme.StatusOff, MsrUiTheme.StatusOffBg);
                if (mobo.IsLaptopHost && mobo.IsWirelessOutOfRange)
                    SetStatusBadge("NO SIGNAL", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
                else if (!snap.HasDataNetwork && !snap.IsLocalSingleRack)
                    SetStatusBadge("NO DATA CABLE", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
                else
                    SetStatusBadge("NO RACKS", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);

                string noticeBody = !string.IsNullOrEmpty(mobo.LaptopLinkWarning)
                    ? mobo.LaptopLinkWarning
                    : snap.HasDataNetwork
                        ? "No 12U Server Racks detected on this Data Cable network.\n\nConnect the rear DATA port of any 12U Server Rack to this Computer's Data Cable network."
                        : "Computer Data port is not connected to a Data Cable Network.\n\nWire a Data Cable between this Computer and your 12U Server Racks.";

                ShowNotice(
                    "AWAITING DATACENTER LINK",
                    MsrUiTheme.StatusWarn,
                    noticeBody,
                    "Isolated per-network NOC: each wired Computer monitors its own Data Cable network (plus federated WAN tunnels).");
                return;
            }

            // 4. Operational Wallboard Active!
            HideNotice();

            List<MsrActiveContract> siteContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> siteRdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            SiteMetricsSummary metrics = CollectSiteMetrics(snap, siteContracts, siteRdVms);

            UpdateSecurityPill(snap);
            UpdateOperationalVerdictBadge(snap, in metrics);

            switch (_mode)
            {
                case MsrWallboardMode.LiveMonitoring:
                    UpdateLiveMonitoringView(snap, in metrics);
                    break;
                case MsrWallboardMode.OperationsAndRd:
                    UpdateOperationsAndRdView(snap, siteContracts, in metrics);
                    break;
                default:
                    UpdateNocCommandView(snap, siteContracts, siteRdVms, in metrics);
                    break;
            }
        }

        private void UpdateHeaderTitle(MsrRackControlMotherboard mobo, MsrNetworkSnapshot snap)
        {
            if (_titleText == null) return;
            string netName = string.IsNullOrWhiteSpace(snap.NetworkName) ? "NET-01" : snap.NetworkName.ToUpperInvariant();
            if (mobo.IsLaptopHost)
            {
                string modeTag = mobo.ActiveLaptopMode == MsrLaptopLinkMode.DirectTap ? "TAP"
                               : mobo.ActiveLaptopMode == MsrLaptopLinkMode.Wireless ? "WIFI"
                               : "MOBILE";
                _titleText.text = $"LAPTOP [{modeTag}] // {netName}";
                return;
            }

            string prefix = _mode == MsrWallboardMode.LiveMonitoring ? "MONITOR"
                          : _mode == MsrWallboardMode.OperationsAndRd ? "OPS & R&D"
                          : "NOC";

            // Only show Firewall Network ID in brackets when it actually differs from the site name (eliminates "CUST-NET [CUST-NET]"!)
            bool showDistinctFw = snap.HasFirewall &&
                                  !string.IsNullOrWhiteSpace(snap.SecurityNetworkId) &&
                                  !string.Equals(snap.SecurityNetworkId, snap.NetworkName, StringComparison.OrdinalIgnoreCase);
            _titleText.text = showDistinctFw
                ? $"{prefix} // {netName} [{snap.SecurityNetworkId.ToUpperInvariant()}]"
                : $"{prefix} // {netName}";
        }

        private void UpdateSecurityPill(MsrNetworkSnapshot snap)
        {
            switch (snap.SecurityLevel)
            {
                case MsrSecurityLevel.HardenedBlackBox:
                    SetSecPill(true, "L2", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
                    break;
                case MsrSecurityLevel.EncryptedPerimeter:
                    SetSecPill(true, snap.HasPin ? "L1+" : "L1", MsrUiTheme.AccentCyan, MsrUiTheme.AccentCyanDark);
                    break;
                default:
                    SetSecPill(true, "L0", MsrUiTheme.StatusOff, MsrUiTheme.StatusOffBg);
                    break;
            }
        }

        private void UpdateOperationalVerdictBadge(MsrNetworkSnapshot snap, in SiteMetricsSummary m)
        {
            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
                SetStatusBadge("BRIDGED NET", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (m.AwaitingFailoverContracts > 0)
                SetStatusBadge("FAILOVER REQ", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (m.SevereContracts > 0 || (m.ActiveContracts > 0 && m.WorstSlaHealth < 80f))
                SetStatusBadge("SLA BREACH", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.ThermalShutdownRacks > 0)
                SetStatusBadge("OVERHEAT", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.EnvFaultRacks > 0)
                SetStatusBadge("ENV FAULT", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.UnpoweredRacks > 0)
                SetStatusBadge("PWR FAULT", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (m.SanFullClusters > 0)
                SetStatusBadge("SAN FULL", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (m.SplitQuorumClusters > 0)
                SetStatusBadge("NO QUORUM", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (snap.IsBridgedAirGapBroken)
                SetStatusBadge("AIR-GAP BRK", MsrUiTheme.StatusErr, MsrUiTheme.StatusErrBg);
            else if (m.PendingOrders > 0 || m.PendingRenewals > 0)
                SetStatusBadge("! ACTION REQ", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (m.DegradedContracts > 0)
                SetStatusBadge("DEGRADED", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (m.DegradedHaPools > 0)
                SetStatusBadge("HA DEGRADED", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (m.StaleReplicaPools > 0)
                SetStatusBadge("REPLICA STALE", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (m.AnyRdStalled || m.TotalRdQueuedVms > 0)
                SetStatusBadge("LAB STALLED", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (snap.ThrottlingRacks > 0 || snap.WarmRacks > 0)
                SetStatusBadge("THERMAL WARN", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (snap.LanCapacityShortfall)
                SetStatusBadge("LAN SHORT", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (snap.OnlineRacks < snap.TotalRacks)
                SetStatusBadge("PARTIAL", MsrUiTheme.StatusWarn, MsrUiTheme.StatusWarnBg);
            else if (m.ActiveContracts > 0)
                SetStatusBadge("ALL NOMINAL", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
            else if (m.ActiveRdCount > 0 && m.LiveRdVms > 0)
                SetStatusBadge("LAB ACTIVE", MsrUiTheme.AccentViolet, MsrUiTheme.AccentVioletBg);
            else
                SetStatusBadge("ONLINE OK", MsrUiTheme.StatusOk, MsrUiTheme.StatusOkBg);
        }

        private SiteMetricsSummary CollectSiteMetrics(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            var m = new SiteMetricsSummary
            {
                WorstSlaHealth = 100f,
                MinRackPressureKpa = 999f,
                TotalRdCount = MsrResearchEngine.Nodes.Length
            };

            // Contracts
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                    m.ActiveContracts++;
                    m.TotalRateCrHr += Math.Max(0f, c.LiveRateCrHr);
                    if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < m.WorstSlaHealth)
                        m.WorstSlaHealth = c.SlaHealth;
                    if (c.AwaitingReplicaFailover) m.AwaitingFailoverContracts++;
                    if (c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault) m.SevereContracts++;
                    else if (c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble) m.DegradedContracts++;
                    if (c.PendingOrder != null) m.PendingOrders++;
                    if (c.RenewalState == MsrRenewalState.OfferPending) m.PendingRenewals++;

                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        MsrVmInstance vm = c.Vms[v];
                        if (vm.IsHoldingPoolResources)
                        {
                            m.LiveCustVms++;
                            m.LiveRamGb += vm.LiveRamGb;
                            m.LiveSanIoGBps += vm.LiveStorageIoGbps;
                            m.LiveWanGbps += vm.LiveWanGbps;
                        }
                    }

                    // Include active contract WAN ingest/upload/offboard (excluding local LAN replica restores from WAN) and live SAN migration throughput
                    if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                        (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    {
                        float xfer = Math.Max(0f, c.LastTransferRateGBps);
                        if (c.IsReplicaLanRestore)
                        {
                            m.LiveSanIoGBps += xfer * 2f; // Local Replica read + Primary write (0 WAN!)
                        }
                        else
                        {
                            m.LiveSanIoGBps += xfer;
                            m.LiveWanGbps += xfer * 8f;
                        }
                    }
                    if (c.Phase == MsrContractPhase.Migrating && c.LastMigrationRateGBps > 0.001f)
                        m.LiveSanIoGBps += c.LastMigrationRateGBps;
                }
            }

            // R&D VMs on this site
            if (rdVms != null)
            {
                for (int i = 0; i < rdVms.Count; i++)
                {
                    MsrVmInstance vm = rdVms[i]?.Vm;
                    if (vm == null) continue;
                    m.LiveRdVms++;
                    m.LiveRamGb += vm.LiveRamGb;
                    m.LiveSanIoGBps += vm.LiveStorageIoGbps;
                    m.LiveWanGbps += vm.LiveWanGbps;
                }
            }

            // Host-level delivered MHz & worst scheduling delay + Rack pressure
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rs = snap.Racks[r];
                if (rs.IsOnline && rs.AmbientPressureKpa < m.MinRackPressureKpa)
                    m.MinRackPressureKpa = rs.AmbientPressureKpa;

                for (int u = 0; u < rs.Units.Count; u++)
                {
                    MsrUnitSnapshot us = rs.Units[u];
                    if (us.Kind == MsrUnitKind.BladeChassis4U && us.Blades != null)
                    {
                        for (int b = 0; b < us.Blades.Length; b++)
                        {
                            MsrUnitSnapshot bl = us.Blades[b];
                            if (bl == null) continue;
                            AccumulateHostTelemetry(bl.ReferenceId, ref m);
                        }
                    }
                    else if (us.IsCompute)
                    {
                        AccumulateHostTelemetry(us.ReferenceId, ref m);
                    }
                }
            }
            if (m.MinRackPressureKpa > 990f) m.MinRackPressureKpa = 0f;

            // Cluster-level flags (SAN Full, Split Quorum)
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                MsrGroupSnapshot gs = snap.Groups[g];
                if (gs.IsSplitQuorumFault) m.SplitQuorumClusters++;
                string sanKey = MsrHypervisorContext.MakeScopedGroupKey(snap.ScopeId, gs.GroupName);
                bool grpArrayFull = false;
                for (int mi = 0; mi < gs.Members.Count; mi++)
                {
                    MsrGroupMemberSnapshot gm = gs.Members[mi];
                    MsrUnitSnapshot mu = gm.Unit;
                    if (mu == null || mu.Kind != MsrUnitKind.Storage2U) continue;
                    if (gm.Rack != null && (!gm.Rack.IsOnline || gm.Rack.IsHalted)) continue;
                    if (mu.IsDraining || mu.IsInMaintenance) continue;
                    if (mu.ArrayIsSanFull)
                    {
                        grpArrayFull = true;
                        break;
                    }
                }
                if (grpArrayFull || (!string.IsNullOrEmpty(sanKey) && MsrHypervisorContext.GroupSanFullActive.Contains(sanKey)))
                    m.SanFullClusters++;

                // Stage 2 Stale Replicas & Stage 3 Under-Replicated HA Pools (zero-GC scan)
                for (int mi = 0; mi < gs.Members.Count; mi++)
                {
                    MsrUnitSnapshot mu = gs.Members[mi].Unit;
                    if (mu == null || mu.Kind != MsrUnitKind.Storage2U) continue;
                    string pk = MsrStorageArrayMath.SanitizePoolName(mu.ArrayPoolName);
                    bool seenBefore = false;
                    for (int prev = 0; prev < mi; prev++)
                    {
                        MsrUnitSnapshot pm = gs.Members[prev].Unit;
                        if (pm != null && pm.Kind == MsrUnitKind.Storage2U &&
                            string.Equals(MsrStorageArrayMath.SanitizePoolName(pm.ArrayPoolName), pk, StringComparison.OrdinalIgnoreCase))
                        {
                            seenBefore = true;
                            break;
                        }
                    }
                    if (seenBefore) continue;

                    MsrZpoolReplicationState repl = MsrHypervisorEngine.FindReplicationState(snap.ScopeId, gs.GroupName, pk);
                    if (repl != null && repl.IsPausedStale) m.StaleReplicaPools++;

                    MsrStoragePoolRedundancyMode rMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, gs.GroupName, pk);
                    if (rMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                    {
                        int rf = MsrStorageHaMirrorMath.GetReplicationFactor(rMode);
                        int onlineShelves = 0;
                        for (int mj = 0; mj < gs.Members.Count; mj++)
                        {
                            MsrGroupMemberSnapshot gm2 = gs.Members[mj];
                            MsrUnitSnapshot u2 = gm2.Unit;
                            if (u2 == null || u2.Kind != MsrUnitKind.Storage2U) continue;
                            if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(u2.ArrayPoolName), pk, StringComparison.OrdinalIgnoreCase)) continue;
                            if (u2.IsInMaintenance || u2.IsDraining || u2.ArrayHealth == MsrArrayHealth.Offline) continue;
                            if (gm2.Rack != null && (!gm2.Rack.IsOnline || gm2.Rack.IsHalted)) continue;
                            if ((u2.ArrayUsableTb > 0.01f ? u2.ArrayUsableTb : u2.Specs.StorageTb) > 0.05f) onlineShelves++;
                        }
                        if (onlineShelves < rf) m.DegradedHaPools++;
                    }
                }
            }

            // Up tunnels for this site's Primary Firewall (zero-alloc via last sim tick buckets)
            if (snap.PrimaryFirewall != null)
            {
                long localFwId = snap.PrimaryFirewall.ReferenceId;
                var tunnels = MsrHypervisorContext.SiteTunnels;
                var buckets = MsrHypervisorNetworkTopology.LastBuckets;
                if (tunnels.Count > 0 && buckets != null && buckets.Count > 0)
                {
                    for (int i = 0; i < tunnels.Count; i++)
                    {
                        MsrSiteTunnelRecord rec = tunnels[i];
                        if (rec == null || !rec.Involves(localFwId)) continue;
                        long peerFwId = rec.GetPeerRefId(localFwId);
                        MsrNetworkBucket peerBucket = null;
                        for (int b = 0; b < buckets.Count; b++)
                        {
                            MsrNetworkBucket cand = buckets[b];
                            if (cand != null && cand.PrimaryFirewall != null && cand.PrimaryFirewall.ReferenceId == peerFwId)
                            {
                                peerBucket = cand;
                                break;
                            }
                        }
                        if (peerBucket == null) continue;
                        MsrSiteTunnelService.EvaluateTunnel(
                            rec,
                            snap.PrimaryFirewall, snap.PrimaryFirewallRackOnline, snap.SecurityLevel, snap.IsBridgedAirGapBroken, snap.TotalWanBandwidthGbps,
                            peerBucket.PrimaryFirewall, peerBucket.PrimaryFirewallOnline, peerBucket.SecurityLevel, peerBucket.IsBridgedAirGapBroken, peerBucket.TotalWanBandwidthGbps,
                            out MsrTunnelStatus st, out _);
                        if (MsrSiteTunnelService.IsTunnelUp(st))
                            m.OnlineUpTunnels++;
                    }
                }
            }

            // Research summary
            var activeRd = MsrResearchEngine.FillActiveNodes(_activeRdScratch);
            m.ActiveRdCount = activeRd.Count;
            for (int i = 0; i < MsrResearchEngine.Nodes.Length; i++)
                if (MsrResearchEngine.Nodes[i].Unlocked) m.UnlockedRdCount++;
            for (int i = 0; i < activeRd.Count; i++)
            {
                if (activeRd[i].IsStorageStalled) m.AnyRdStalled = true;
                m.TotalRdQueuedVms += activeRd[i].QueuedVms.Count;
            }
            m.TotalRdRpPerSec = MsrResearchEngine.TotalWorldRpPerSec * MsrDifficultyProfile.EffectiveResearchSpeedMult;

            return m;
        }

        private static void AccumulateHostTelemetry(long hostRefId, ref SiteMetricsSummary m)
        {
            m.LiveCpuMhz += MsrHypervisorEngine.GetHostLiveCpuMhz(hostRefId);
            m.LiveGpuMhz += MsrHypervisorEngine.GetHostLiveGpuMhz(hostRefId);
            float cd = MsrHypervisorEngine.GetHostCpuDelayMs(hostRefId);
            float gd = MsrHypervisorEngine.GetHostGpuDelayMs(hostRefId);
            if (cd > m.WorstHostDelayMs) m.WorstHostDelayMs = cd;
            if (gd > m.WorstHostDelayMs) m.WorstHostDelayMs = gd;
        }

        // =====================================================================
        // UPDATE MODE 0: CARD 1 — NOC COMMAND & ALERTS
        // =====================================================================
        private void UpdateNocCommandView(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms,
            in SiteMetricsSummary m)
        {
            // KPI 1: Revenue & Balance
            long bal = MsrHypervisorEngine.AccountCredits;
            bool inDebt = bal < 0L;
            string revVal = inDebt
                ? $"{FormatCompactCredits(bal)} Cr"
                : (m.TotalRateCrHr >= 1f ? $"+{FormatCompactCredits((long)Mathf.Round(m.TotalRateCrHr))}/h" : "0 Cr/h");
            string revSub = inDebt ? "SLA Debt Active!" : $"Bal {FormatCompactCredits(bal)} Cr";
            Color revAccent = inDebt ? MsrUiTheme.StatusErr : (m.TotalRateCrHr >= 1f ? MsrUiTheme.StatusOk : MsrUiTheme.StatusOff);
            _nocKpis[0].Set(revVal, revSub, revAccent, inDebt ? MsrUiTheme.StatusErr : MsrUiTheme.TextPrimary,
                inDebt ? MsrUiTheme.StatusErr : MsrUiTheme.TextSecondary);

            // KPI 2: Workloads & SLA
            string wkVal;
            string wkSub;
            Color wkAccent = MsrUiTheme.AccentCyan;
            Color wkSubCol = MsrUiTheme.TextSecondary;
            if (m.ActiveContracts > 0)
            {
                wkVal = $"{m.ActiveContracts}C · {m.LiveCustVms + m.LiveRdVms} VM";
                if (m.SevereContracts > 0 || m.WorstSlaHealth < 80f)
                {
                    wkAccent = MsrUiTheme.StatusErr;
                    wkSubCol = MsrUiTheme.StatusErr;
                    wkSub = $"SLA {m.WorstSlaHealth:F0}% · BREACH";
                }
                else if (m.PendingOrders > 0 || m.PendingRenewals > 0)
                {
                    wkAccent = MsrUiTheme.StatusWarn;
                    wkSubCol = MsrUiTheme.StatusWarn;
                    wkSub = $"! {m.PendingOrders + m.PendingRenewals} Action(s)";
                }
                else if (m.DegradedContracts > 0)
                {
                    wkAccent = MsrUiTheme.StatusWarn;
                    wkSubCol = MsrUiTheme.StatusWarn;
                    wkSub = $"SLA {m.WorstSlaHealth:F0}% · Degr";
                }
                else
                {
                    wkAccent = MsrUiTheme.StatusOk;
                    wkSub = $"SLA {m.WorstSlaHealth:F0}% · OK";
                }
            }
            else if (m.LiveRdVms > 0)
            {
                wkVal = $"{m.LiveRdVms} Lab VM";
                wkAccent = m.WorstHostDelayMs >= 18f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentViolet;
                wkSubCol = m.WorstHostDelayMs >= 18f ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary;
                wkSub = $"0 Con · {m.WorstHostDelayMs:F0} ms max";
            }
            else
            {
                wkVal = "0 Active";
                wkAccent = MsrUiTheme.StatusOff;
                wkSub = "Ready for RFPs";
            }
            _nocKpis[1].Set(wkVal, wkSub, wkAccent, MsrUiTheme.TextPrimary, wkSubCol);

            // KPI 3: Active R&D
            var activeRd = _activeRdScratch;
            if (activeRd.Count > 0)
            {
                MsrResearchNode lead = activeRd[0];
                string rdVal = FormatResearchHeadline(lead);
                string rdSub = lead.IsStorageStalled
                    ? "SAN FULL — Add SSD"
                    : lead.QueuedVms.Count > 0
                        ? $"{lead.ShortLabel} · {lead.QueuedVms.Count} Queued"
                        : $"{lead.ShortLabel} · {MsrResearchEngine.FormatRp(m.TotalRdRpPerSec)}/s";
                Color rdCol = (lead.IsStorageStalled || lead.QueuedVms.Count > 0) ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentViolet;
                _nocKpis[2].Set(rdVal, rdSub, rdCol, MsrUiTheme.TextPrimary,
                    (lead.IsStorageStalled || lead.QueuedVms.Count > 0) ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary);
            }
            else
            {
                string rdVal = m.UnlockedRdCount >= m.TotalRdCount ? "COMPLETE" : $"{m.UnlockedRdCount}/{m.TotalRdCount}";
                _nocKpis[2].Set(rdVal, m.UnlockedRdCount >= m.TotalRdCount ? "All Tech Unlocked" : "Lab Idle",
                    m.UnlockedRdCount >= m.TotalRdCount ? MsrUiTheme.StatusOk : MsrUiTheme.StatusOff);
            }

            // KPI 4: Site Infra (Power, Max Temp, Racks, LAN)
            string infVal = $"{MsrHardwareSpecs.FormatPower(snap.TotalWatts)} · {snap.MaxRackTempC:F0}°C";
            string infSub = $"{snap.OnlineRacks}/{snap.TotalRacks} R · {snap.ManagedServers}/{snap.TotalLanMaxServers} LAN";
            bool infErr = snap.ThermalShutdownRacks > 0 || snap.EnvFaultRacks > 0 || snap.UnpoweredRacks > 0;
            bool infWarn = snap.ThrottlingRacks > 0 || snap.WarmRacks > 0 || snap.LanCapacityShortfall || snap.OnlineRacks < snap.TotalRacks;
            Color infCol = infErr ? MsrUiTheme.StatusErr : (infWarn ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk);
            _nocKpis[3].Set(infVal, infSub, infCol,
                infErr ? MsrUiTheme.StatusErr : (infWarn ? MsrUiTheme.StatusWarn : MsrUiTheme.TextPrimary),
                snap.LanCapacityShortfall ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary);

            // Center Board: Priority Incidents first (up to 3), then MSR-VE Clusters
            CollectIncidents(snap, contracts, in m, _incidentsScratch);

            if (_nocBoardHeader != null)
            {
                _nocBoardHeader.text = _incidentsScratch.Count > 0
                    ? $"ACTIVE ALERTS ({_incidentsScratch.Count}) & MSR-VE CLUSTERS ({snap.Groups.Count})"
                    : $"MSR-VE CLUSTERS ON THIS NETWORK ({snap.Groups.Count})";
                _nocBoardHeader.color = _incidentsScratch.Count > 0 ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary;
            }

            int rowIdx = 0;
            int maxAlerts = Math.Min(_incidentsScratch.Count, snap.Groups.Count > 0 ? 3 : NocRowCount);
            for (int i = 0; i < maxAlerts && rowIdx < NocRowCount; i++)
            {
                IncidentEntry inc = _incidentsScratch[i];
                Color col = inc.IsCritical ? MsrUiTheme.StatusErr : MsrUiTheme.StatusWarn;
                Color bg = inc.IsCritical ? MsrUiTheme.StatusErrBg : MsrUiTheme.StatusWarnBg;
                _nocRows[rowIdx++].Show(
                    col, inc.Title, MsrUiTheme.TextPrimary,
                    inc.Tag, bg, col,
                    inc.Detail, col,
                    inc.Badge, bg, col);
            }

            // Sort clusters: R&D Lab & Active Production first
            _sortedGroupsScratch.Clear();
            for (int g = 0; g < snap.Groups.Count; g++)
                _sortedGroupsScratch.Add(snap.Groups[g]);
            _sortedGroupsScratch.Sort((a, b) =>
            {
                int pa = a.IsSplitQuorumFault ? 3 : (a.Role == MsrClusterRole.ResearchLab ? 2 : 1);
                int pb = b.IsSplitQuorumFault ? 3 : (b.Role == MsrClusterRole.ResearchLab ? 2 : 1);
                int cmp = pb.CompareTo(pa);
                return cmp != 0 ? cmp : string.Compare(a.GroupName, b.GroupName, StringComparison.OrdinalIgnoreCase);
            });

            int shownClusters = 0;
            for (int g = 0; g < _sortedGroupsScratch.Count && rowIdx < NocRowCount; g++)
            {
                MsrGroupSnapshot gs = _sortedGroupsScratch[g];
                PopulateClusterBoardRow(_nocRows[rowIdx++], snap, gs, contracts, rdVms);
                shownClusters++;
            }

            if (rowIdx < NocRowCount && snap.UnassignedGroup.MemberCount > 0)
            {
                _nocRows[rowIdx++].Show(
                    MsrUiTheme.StatusOff, "Unassigned Hardware", MsrUiTheme.TextSecondary,
                    "POOL", MsrUiTheme.StatusOffBg, MsrUiTheme.StatusOff,
                    $"{snap.UnassignedGroup.ComputeCount} Compute · {snap.UnassignedGroup.StorageCount} Storage — assign in MSR-VE",
                    MsrUiTheme.TextMuted,
                    "UNASSIGN", MsrUiTheme.StatusOffBg, MsrUiTheme.StatusOff);
            }

            for (int i = rowIdx; i < NocRowCount; i++)
                _nocRows[i].Hide();

            if (_nocBoardFooter != null)
            {
                int cpuPct = snap.TotalCpuMhz > 1f ? Mathf.RoundToInt(Mathf.Clamp01(m.LiveCpuMhz / snap.TotalCpuMhz) * 100f) : 0;
                int ramPct = snap.TotalRamGb > 0 ? Mathf.RoundToInt(Mathf.Clamp01(m.LiveRamGb / snap.TotalRamGb) * 100f) : 0;
                int gpuPct = snap.TotalGpuMhz > 1f ? Mathf.RoundToInt(Mathf.Clamp01(m.LiveGpuMhz / snap.TotalGpuMhz) * 100f) : 0;
                int hiddenClusters = Math.Max(0, _sortedGroupsScratch.Count - shownClusters);
                string extra = hiddenClusters > 0 ? $"  ·  +{hiddenClusters} more cluster(s)" : string.Empty;
                string tunStr = m.OnlineUpTunnels > 0 ? $"  ·  {m.OnlineUpTunnels} Tunnel UP" : string.Empty;
                _nocBoardFooter.text = $"Site Load: CPU {cpuPct}% · RAM {ramPct}% · GPU {gpuPct}% · WAN {m.LiveWanGbps:F1}/{snap.TotalWanBandwidthGbps:F0} Gbps{tunStr}{extra}";
            }
        }

        private static void PopulateClusterBoardRow(
            BoardRowSlot slot,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot gs,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(snap.ScopeId, gs.GroupName);
            bool arrayOffline = gs.OfflineArrayCount > 0;
            bool arrayDegraded = gs.DegradedArrayCount > 0;
            bool sanFull = !string.IsNullOrEmpty(scopedKey) && MsrHypervisorContext.GroupSanFullActive.Contains(scopedKey);
            for (int mi = 0; mi < gs.Members.Count; mi++)
            {
                if (gs.Members[mi].Unit != null && gs.Members[mi].Unit.ArrayIsSanFull)
                {
                    sanFull = true;
                    break;
                }
            }

            if (gs.Role == MsrClusterRole.ResearchLab)
            {
                MsrGroupRdTelemetry tel = default;
                bool hasTel = !string.IsNullOrEmpty(scopedKey) && MsrResearchEngine.GroupTelemetry.TryGetValue(scopedKey, out tel);
                int labVms = hasTel ? tel.RunningVmCount : 0;
                float rp = hasTel ? tel.RpPerSec * MsrDifficultyProfile.EffectiveResearchSpeedMult : 0f;
                float avgDel = hasTel ? tel.AvgDelayMs : 0f;
                bool hot = avgDel >= 18f;

                Color stCol = (arrayOffline || sanFull) ? MsrUiTheme.StatusErr
                            : (arrayDegraded || hot) ? MsrUiTheme.StatusWarn
                            : (labVms > 0 ? MsrUiTheme.AccentViolet : MsrUiTheme.StatusOk);
                Color stBg = (arrayOffline || sanFull) ? MsrUiTheme.StatusErrBg
                           : (arrayDegraded || hot) ? MsrUiTheme.StatusWarnBg
                           : (labVms > 0 ? MsrUiTheme.AccentVioletBg : MsrUiTheme.StatusOkBg);
                string badge = arrayOffline ? "VDEV OFF"
                             : sanFull ? "ZPOOL FULL"
                             : arrayDegraded ? "VDEV DEGR"
                             : (hot ? $"{avgDel:F0}ms DLY" : (labVms > 0 ? "LAB RUN" : "READY"));
                string mid = labVms > 0
                    ? $"{gs.OnlineComputeCount}/{gs.ComputeCount} H · {labVms} VM · {MsrResearchEngine.FormatRp(rp)}/s · {avgDel:F0}ms"
                    : $"{gs.OnlineComputeCount}/{gs.ComputeCount} H · {MsrHardwareSpecs.FormatStorageTb(gs.OnlineStorageTb)} SAN";

                slot.Show(stCol, gs.GroupName, MsrUiTheme.TextPrimary,
                    "R&D LAB", MsrUiTheme.AccentVioletBg, MsrUiTheme.AccentViolet,
                    mid, MsrUiTheme.TextSecondary, badge, stBg, stCol);
                return;
            }

            // Production cluster
            int conCount = 0;
            int vmCount = 0;
            bool hasSev = false;
            bool hasDegr = false;
            float liveCpuMhz = 0f;
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c == null || !string.Equals(c.GroupName, gs.GroupName, StringComparison.OrdinalIgnoreCase)) continue;
                    conCount++;
                    vmCount += c.Vms.Count;
                    liveCpuMhz += c.TotalLiveCpuMhz;
                    if (c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault) hasSev = true;
                    else if (c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble) hasDegr = true;
                }
            }

            int cpuPct = gs.OnlineCpuMhz > 1f ? Mathf.RoundToInt(Mathf.Clamp01(liveCpuMhz / gs.OnlineCpuMhz) * 100f) : 0;
            Color pCol = (arrayOffline || sanFull || gs.IsSplitQuorumFault || hasSev) ? MsrUiTheme.StatusErr
                       : (arrayDegraded || hasDegr || gs.HasOverheatMember || gs.HasOfflineMember) ? MsrUiTheme.StatusWarn
                       : (conCount > 0 ? MsrUiTheme.StatusOk : MsrUiTheme.StatusOff);
            Color pBg = (arrayOffline || sanFull || gs.IsSplitQuorumFault || hasSev) ? MsrUiTheme.StatusErrBg
                      : (arrayDegraded || hasDegr || gs.HasOverheatMember || gs.HasOfflineMember) ? MsrUiTheme.StatusWarnBg
                      : (conCount > 0 ? MsrUiTheme.StatusOkBg : MsrUiTheme.StatusOffBg);
            string pBadge = arrayOffline ? "VDEV OFF"
                          : sanFull ? "ZPOOL FULL"
                          : gs.IsSplitQuorumFault ? "NO QUORUM"
                          : hasSev ? "SLA FAULT"
                          : arrayDegraded ? "VDEV DEGR"
                          : hasDegr ? "DEGRADED"
                          : gs.HasOverheatMember ? "OVERHEAT"
                          : conCount > 0 ? "NOMINAL" : "IDLE";

            string pMid = conCount > 0
                ? $"{gs.OnlineComputeCount}/{gs.ComputeCount} H · {conCount} Con ({vmCount} VM) · CPU {cpuPct}%"
                : $"{gs.OnlineComputeCount}/{gs.ComputeCount} H · {gs.OnlineCpuCores} pCPU · {MsrHardwareSpecs.FormatStorageTb(gs.OnlineStorageTb)}";

            slot.Show(pCol, gs.GroupName, MsrUiTheme.TextPrimary,
                "PROD", MsrUiTheme.AccentCyanDark, MsrUiTheme.AccentCyan,
                pMid, MsrUiTheme.TextSecondary, pBadge, pBg, pCol);
        }

        // =====================================================================
        // UPDATE MODE 1: CARD 2 — LIVE MONITORING & THERMAL WATCHLIST
        // =====================================================================
        private void UpdateLiveMonitoringView(MsrNetworkSnapshot snap, in SiteMetricsSummary m)
        {
            // 1. CPU Bar
            float cpuFrac = snap.TotalCpuMhz > 1f ? Mathf.Clamp01(m.LiveCpuMhz / snap.TotalCpuMhz) : 0f;
            Color cpuCol = (m.WorstHostDelayMs >= 25f || cpuFrac >= 0.92f) ? MsrUiTheme.StatusErr
                         : (m.WorstHostDelayMs >= 15f || cpuFrac >= 0.75f) ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk;
            _monBars[0].Set(cpuFrac, cpuCol, $"{cpuFrac * 100f:F0}%",
                $"{MsrHardwareSpecs.FormatCpuFreqMhz(m.LiveCpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snap.TotalCpuMhz)} · {m.WorstHostDelayMs:F0}ms",
                m.WorstHostDelayMs >= 18f ? cpuCol : MsrUiTheme.TextSecondary);

            // 2. RAM Bar
            float ramFrac = snap.TotalRamGb > 0 ? Mathf.Clamp01(m.LiveRamGb / snap.TotalRamGb) : 0f;
            Color ramCol = ramFrac >= 0.92f ? MsrUiTheme.StatusErr : (ramFrac >= 0.80f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan);
            _monBars[1].Set(ramFrac, ramCol, $"{ramFrac * 100f:F0}%",
                $"{MsrHardwareSpecs.FormatCapacityGb(Mathf.RoundToInt(m.LiveRamGb))} / {MsrHardwareSpecs.FormatCapacityGb(snap.TotalRamGb)} ECC");

            // 3. GPU Bar
            if (snap.TotalGpuMhz > 1f)
            {
                float gpuFrac = Mathf.Clamp01(m.LiveGpuMhz / snap.TotalGpuMhz);
                Color gpuCol = gpuFrac >= 0.92f ? MsrUiTheme.StatusErr : (gpuFrac >= 0.78f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentViolet);
                _monBars[2].Set(gpuFrac, gpuCol, $"{gpuFrac * 100f:F0}%",
                    $"{MsrHardwareSpecs.FormatCpuFreqMhz(m.LiveGpuMhz)} / {MsrHardwareSpecs.FormatCpuFreqMhz(snap.TotalGpuMhz)} · {snap.TotalGpuCores} pGPU");
            }
            else
            {
                _monBars[2].Set(0f, MsrUiTheme.StatusOff, "—", "No GPU Accelerators installed", MsrUiTheme.TextMuted);
            }

            // 4. SAN I/O Bar
            if (snap.TotalStorageThroughputGbps > 0.01f)
            {
                float sanFrac = Mathf.Clamp01(m.LiveSanIoGBps / snap.TotalStorageThroughputGbps);
                Color sanCol = (m.SanFullClusters > 0 || sanFrac >= 0.90f || snap.FailedSsds > 0) ? MsrUiTheme.StatusErr
                             : ((sanFrac >= 0.75f || snap.WarnSsds > 0) ? MsrUiTheme.StatusWarn : MsrUiTheme.UnitStorageAccent);
                string ssdSuffix = snap.FailedSsds > 0
                    ? $" · {snap.FailedSsds} SSD FAIL"
                    : (snap.WarnSsds > 0 ? $" · {snap.WarnSsds} SSD WARN" : string.Empty);
                string sanNote = m.SanFullClusters > 0
                    ? $"SAN FULL ({m.SanFullClusters} grp) · {m.LiveSanIoGBps:F1}/{snap.TotalStorageThroughputGbps:F0} GB/s"
                    : $"{m.LiveSanIoGBps:F1} / {snap.TotalStorageThroughputGbps:F0} GB/s · {MsrHardwareSpecs.FormatStorageTb(snap.TotalStorageTb)}{ssdSuffix}";
                Color sanNoteCol = (m.SanFullClusters > 0 || snap.FailedSsds > 0)
                    ? MsrUiTheme.StatusErr
                    : (snap.WarnSsds > 0 ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary);
                _monBars[3].Set(sanFrac, sanCol, $"{sanFrac * 100f:F0}%", sanNote, sanNoteCol);
            }
            else
            {
                _monBars[3].Set(0f, MsrUiTheme.StatusOff, "—", "No Storage Servers online", MsrUiTheme.TextMuted);
            }

            // 5. WAN Fabric Bar
            if (snap.TotalWanBandwidthGbps > 0.01f)
            {
                float wanFrac = Mathf.Clamp01(m.LiveWanGbps / snap.TotalWanBandwidthGbps);
                Color wanCol = (snap.LanCapacityShortfall || wanFrac >= 0.92f) ? MsrUiTheme.StatusErr
                             : (wanFrac >= 0.75f ? MsrUiTheme.StatusWarn : MsrUiTheme.UnitNetworkAccent);
                _monBars[4].Set(wanFrac, wanCol, $"{wanFrac * 100f:F0}%",
                    $"{m.LiveWanGbps:F1} / {snap.TotalWanBandwidthGbps:F0} Gbps · LAN {snap.ManagedServers}/{snap.TotalLanMaxServers}",
                    snap.LanCapacityShortfall ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary);
            }
            else
            {
                _monBars[4].Set(0f, MsrUiTheme.StatusOff, "—",
                    $"No WAN Uplink · LAN {snap.ManagedServers}/{snap.TotalLanMaxServers}", MsrUiTheme.TextMuted);
            }

            // Rack Watchlist: sort faulted -> hottest -> highest load first!
            if (_monWatchHeader != null)
            {
                string pressStr = m.MinRackPressureKpa > 0.1f ? $" · Min {m.MinRackPressureKpa:F0} kPa" : string.Empty;
                SetTmp(_monWatchHeader, $"RACK THERMAL WATCHLIST  ({MsrHardwareSpecs.FormatPower(snap.TotalWatts)} · Max {snap.MaxRackTempC:F0}°C{pressStr})");
            }

            _sortedRacksScratch.Clear();
            for (int i = 0; i < snap.Racks.Count; i++)
                _sortedRacksScratch.Add(snap.Racks[i]);
            _sortedRacksScratch.Sort(RackUrgencyComparison);

            int showRacks = Math.Min(_sortedRacksScratch.Count, MonitorRackRowCount);
            for (int i = 0; i < showRacks; i++)
            {
                MsrRackSnapshot rk = _sortedRacksScratch[i];
                float loadFrac = (rk.PeakWatts - rk.IdleWatts) > 1f
                    ? Mathf.Clamp01((rk.Watts - rk.IdleWatts) / (rk.PeakWatts - rk.IdleWatts))
                    : 0f;
                string stText;
                Color stCol;
                Color stBg;
                ResolveRackStatusBadge(rk, out stText, out stCol, out stBg);
                Color tempCol = rk.ChassisTempC >= 60f ? MsrUiTheme.StatusErr
                              : rk.ChassisTempC >= 45f ? MsrUiTheme.StatusWarn
                              : MsrUiTheme.TextPrimary;
                _monRackRows[i].Show(
                    stCol, rk.DisplayName,
                    $"Load {loadFrac * 100f:F0}%", loadFrac >= 0.85f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan,
                    $"{rk.ChassisTempC:F0}°C", tempCol,
                    MsrHardwareSpecs.FormatPower(rk.Watts),
                    stText, stBg, stCol);
            }
            for (int i = showRacks; i < MonitorRackRowCount; i++)
                _monRackRows[i].Hide();

            if (_monWatchFooter != null)
            {
                string tunStr = m.OnlineUpTunnels > 0 ? $" · {m.OnlineUpTunnels} Tunnel UP" : string.Empty;
                SetTmp(_monWatchFooter, $"Top {showRacks} critical/hottest of {snap.TotalRacks} rack(s) · {snap.ComputeServers}C/{snap.StorageServers}S · {m.LiveCustVms + m.LiveRdVms} Live VMs{tunStr}");
            }
        }

        // =====================================================================
        // UPDATE MODE 2: CARD 3 — OPERATIONS & LIVING R&D WALLBOARD
        // =====================================================================
        private void UpdateOperationsAndRdView(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            in SiteMetricsSummary m)
        {
            // Top 3 Economy & Market Cards
            _opsKpis[0].Set(
                m.TotalRateCrHr >= 1f ? $"+{FormatCompactCredits((long)Mathf.Round(m.TotalRateCrHr))}/h" : "0 Cr/h",
                m.ActiveContracts > 0 ? $"{m.ActiveContracts} Active Contract(s)" : (m.LiveRdVms > 0 ? "R&D Lab Mode" : "No Contracts"),
                m.TotalRateCrHr >= 1f ? MsrUiTheme.StatusOk : MsrUiTheme.StatusOff);

            long bal = MsrHypervisorEngine.AccountCredits;
            int rank = MsrHypervisorEngine.GetHighestRank();
            _opsKpis[1].Set(
                $"{FormatCompactCredits(bal)} Cr",
                bal < 0L ? "Pay SLA Debt in Console!" : $"Top Standing: Rank R{rank}",
                bal < 0L ? MsrUiTheme.StatusErr : MsrUiTheme.AccentOrange,
                bal < 0L ? MsrUiTheme.StatusErr : MsrUiTheme.TextPrimary,
                bal < 0L ? MsrUiTheme.StatusErr : MsrUiTheme.TextSecondary);

            float mkt = MsrGlobalMarketEngine.CompositeMarketMultiplier;
            Color mktCol = mkt >= 1.06f ? MsrUiTheme.StatusOk : (mkt <= 0.94f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan);
            string mktSub;
            if (MsrGlobalMarketEngine.ActiveEvents.Count > 0)
                mktSub = MsrGlobalMarketEngine.GetEventDef(MsrGlobalMarketEngine.ActiveEvents[0].CatalogId).Title;
            else
            {
                MsrCalendarDate date = MsrGlobalMarketEngine.GetCurrentDate();
                mktSub = $"Y{date.Year} M{date.MonthOfYear} D{date.DayOfMonth} · Stable";
            }
            _opsKpis[2].Set($"{mkt:F2}x IDX", mktSub, mktCol, mktCol, MsrUiTheme.TextSecondary);

            // Section A: Active R&D Lab Pipeline
            var activeRd = _activeRdScratch;
            if (_opsRdHeader != null)
            {
                string rpTag = activeRd.Count > 0 ? $" · {MsrResearchEngine.FormatRp(m.TotalRdRpPerSec)}/s · {MsrResearchEngine.TotalLabRunningVms} Lab VMs" : string.Empty;
                SetTmp(_opsRdHeader, $"LIVING R&D LAB  ({m.UnlockedRdCount}/{m.TotalRdCount} Unlocked{rpTag})");
            }

            if (activeRd.Count > 0)
            {
                if (_opsRdEmptyText != null && _opsRdEmptyText.gameObject.activeSelf)
                    _opsRdEmptyText.gameObject.SetActive(false);

                for (int i = 0; i < OpsRdSlotCount; i++)
                {
                    if (i < activeRd.Count)
                    {
                        MsrResearchNode n = activeRd[i];
                        float frac = n.OverallFraction;
                        Color barCol = n.IsStorageStalled ? MsrUiTheme.StatusErr
                                     : (n.QueuedVms.Count > 0 || n.AvgLabHostDelayMs >= 18f) ? MsrUiTheme.StatusWarn
                                     : MsrUiTheme.AccentViolet;
                        string fundTag = n.FundingTier != MsrResearchFundingTier.Standard
                            ? $" · {MsrResearchEngine.GetFundingTierShort(n.FundingTier)}"
                            : string.Empty;
                        string title = $"{n.Title}  [{FormatResearchStageShort(n)}{fundTag}]";
                        string right = $"{frac * 100f:F1}% · {FormatResearchEta(n)}";
                        string sub = n.IsStorageStalled
                            ? $"SAN FULL ({MsrHardwareSpecs.FormatStorageTb(n.AccumulatedStorageTb)}/{MsrHardwareSpecs.FormatStorageTb(n.EffectiveStorageTb)}) — Add Lab Storage!"
                            : n.Phase == MsrResearchPhase.Computing
                                ? $"Clean Cert {n.CleanScaleScore * 100f:F0}% · SAN {MsrHardwareSpecs.FormatStorageTb(n.AccumulatedStorageTb)}/{MsrHardwareSpecs.FormatStorageTb(n.EffectiveStorageTb)} · {n.CoreFleetRunning + n.SweepWorkerCount} VM ({n.AvgLabHostDelayMs:F0}ms)"
                                : n.PhaseStatusNote;
                        _opsRdSlots[i].Show(title, right, frac, barCol, sub,
                            n.IsStorageStalled ? MsrUiTheme.StatusErr : MsrUiTheme.TextSecondary);
                    }
                    else
                    {
                        _opsRdSlots[i].Hide();
                    }
                }

                // Show Scale-Out Advisor line when active project has advice
                string adv = activeRd[0].ScaleOutAdvice;
                if (_opsRdAdviceText != null)
                {
                    bool showAdv = !string.IsNullOrEmpty(adv);
                    if (_opsRdAdviceText.gameObject.activeSelf != showAdv) _opsRdAdviceText.gameObject.SetActive(showAdv);
                    if (showAdv)
                    {
                        SetTmp(_opsRdAdviceText, $"Lab Advisor: {adv}",
                            (activeRd[0].QueuedVms.Count > 0 || activeRd[0].ContendedVmCount > 0)
                                ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk);
                    }
                }
            }
            else
            {
                for (int i = 0; i < OpsRdSlotCount; i++) _opsRdSlots[i].Hide();
                if (_opsRdAdviceText != null && _opsRdAdviceText.gameObject.activeSelf)
                    _opsRdAdviceText.gameObject.SetActive(false);
                if (_opsRdEmptyText != null)
                {
                    if (!_opsRdEmptyText.gameObject.activeSelf) _opsRdEmptyText.gameObject.SetActive(true);
                    SetTmp(_opsRdEmptyText, m.UnlockedRdCount >= m.TotalRdCount
                        ? $"All {m.TotalRdCount} Tech Tree hardware & firmware milestones certified!"
                        : "No active R&D project — open Research Lab to launch the next tier.");
                }
            }

            // Section B: Active Client Contracts (Adaptive Row Budget!)
            int maxConRows = activeRd.Count == 0 ? OpsContractRowCount
                           : activeRd.Count == 1 ? 3
                           : 2;

            _sortedContractsScratch.Clear();
            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c != null && c.Phase != MsrContractPhase.Completed && c.Phase != MsrContractPhase.Failed)
                        _sortedContractsScratch.Add(c);
                }
            }
            _sortedContractsScratch.Sort(ContractUrgencyComparison);

            if (_opsConHeader != null)
            {
                int extraCon = Math.Max(0, _sortedContractsScratch.Count - maxConRows);
                string moreStr = extraCon > 0 ? $"  (+{extraCon} more)" : string.Empty;
                _opsConHeader.text = $"ACTIVE CLIENT CONTRACTS ({_sortedContractsScratch.Count}){moreStr}";
            }

            int shownCon = Math.Min(_sortedContractsScratch.Count, maxConRows);
            for (int i = 0; i < shownCon; i++)
            {
                MsrActiveContract c = _sortedContractsScratch[i];
                PopulateContractRow(_opsConRows[i], c);
            }
            for (int i = shownCon; i < OpsContractRowCount; i++)
                _opsConRows[i].Hide();

            if (_opsConEmptyText != null)
            {
                bool showEmpty = shownCon == 0;
                if (_opsConEmptyText.gameObject.activeSelf != showEmpty) _opsConEmptyText.gameObject.SetActive(showEmpty);
                if (showEmpty)
                    _opsConEmptyText.text = "No active client contracts on this network — review Client RFPs in Contracts.";
            }
        }

        private static void PopulateContractRow(ContractRowSlot slot, MsrActiveContract c)
        {
            bool isBatch = c.Mode == MsrWorkloadMode.BatchJob;
            float barFrac = c.Phase == MsrContractPhase.Downloading ? c.TransferFraction
                          : c.Phase == MsrContractPhase.Uploading ? c.TransferFraction
                          : isBatch ? c.BatchFraction
                          : Mathf.Clamp01(c.SlaHealth / 100f);

            string badge;
            Color col;
            Color bg;
            if (c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault || (!isBatch && c.SlaHealth < 80f))
            {
                badge = "BREACH!"; col = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg;
            }
            else if (c.PendingOrder != null)
            {
                badge = "ORDER!"; col = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg;
            }
            else if (c.RenewalState == MsrRenewalState.OfferPending)
            {
                badge = "RENEW!"; col = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg;
            }
            else if (c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble)
            {
                badge = "DEGRADED"; col = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg;
            }
            else if (c.Phase == MsrContractPhase.Downloading)
            {
                badge = "DLOAD"; col = MsrUiTheme.AccentCyan; bg = MsrUiTheme.AccentCyanDark;
            }
            else if (c.Phase == MsrContractPhase.Uploading)
            {
                badge = "UPLOAD"; col = MsrUiTheme.AccentCyan; bg = MsrUiTheme.AccentCyanDark;
            }
            else if (c.Phase == MsrContractPhase.Migrating)
            {
                badge = "MIGRATE"; col = MsrUiTheme.AccentCyan; bg = MsrUiTheme.AccentCyanDark;
            }
            else if (isBatch)
            {
                badge = "BATCH"; col = MsrUiTheme.AccentViolet; bg = MsrUiTheme.AccentVioletBg;
            }
            else
            {
                badge = "NOMINAL"; col = MsrUiTheme.StatusOk; bg = MsrUiTheme.StatusOkBg;
            }

            string title = string.IsNullOrEmpty(c.GroupName) ? c.Title : $"{c.Title} ({c.GroupName})";
            string metric = isBatch
                ? $"{barFrac * 100f:F0}% · {FormatDurationShort(c.BatchDeadlineRemainingSec)} left"
                : $"{c.SlaHealth:F0}% · +{FormatCompactCredits((long)Mathf.Round(c.LiveRateCrHr))}/h";

            slot.Show(col, title, barFrac, col, metric, col == MsrUiTheme.StatusErr ? col : MsrUiTheme.TextSecondary, badge, bg, col);
        }

        // =====================================================================
        // INCIDENT COLLECTOR & COMPACT FORMATTERS
        // =====================================================================
        private static void CollectIncidents(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            in SiteMetricsSummary m,
            List<IncidentEntry> dst)
        {
            dst.Clear();

            if (snap.SdnDiagnostics.HasPendingBridgeMerge)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "BRIDGE",
                    Title = "Bridged Networks — Hold Active",
                    Detail = string.IsNullOrEmpty(snap.SdnDiagnostics.BridgedNetworksSummary)
                        ? "Snip bridge cable or Merge in Network & SDN"
                        : snap.SdnDiagnostics.BridgedNetworksSummary,
                    Badge = "MERGE REQ"
                });
            }

            if (m.AwaitingFailoverContracts > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "ZFS DR",
                    Title = $"{m.AwaitingFailoverContracts} Contract(s) Awaiting Replica Failover",
                    Detail = "Primary zpool lost — open MSR-VE Storage to Failover (~4s RTO)",
                    Badge = "FAILOVER"
                });
            }

            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count && dst.Count < 4; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                    if (c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault || (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < 80f))
                    {
                        dst.Add(new IncidentEntry
                        {
                            IsCritical = true,
                            Tag = "SLA",
                            Title = c.Title,
                            Detail = $"{c.SlaHealth:F0}% SLA — {c.HealthNote}",
                            Badge = "BREACH!"
                        });
                    }
                }
            }

            if (snap.ThermalShutdownRacks > 0 || snap.EnvFaultRacks > 0 || snap.UnpoweredRacks > 0)
            {
                string kind = snap.ThermalShutdownRacks > 0 ? $"{snap.ThermalShutdownRacks} Overheat"
                            : snap.EnvFaultRacks > 0 ? $"{snap.EnvFaultRacks} Room/Air Fault"
                            : $"{snap.UnpoweredRacks} Power Fault";
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "RACK",
                    Title = $"Hardware Fault: {kind}",
                    Detail = $"Max {snap.MaxRackTempC:F0}°C · {snap.OnlineRacks}/{snap.TotalRacks} Racks Online",
                    Badge = "FAULT"
                });
            }

            if (snap.FailedSsds > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "SSD",
                    Title = $"{snap.FailedSsds} Enterprise SSD{(snap.FailedSsds == 1 ? "" : "s")} Failed",
                    Detail = "0% SMART — Hot-swap fresh SSD and recycle dead drive",
                    Badge = "SSD FAIL"
                });
            }

            if (snap.WarnSsds > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "SMART",
                    Title = $"{snap.WarnSsds} SSD{(snap.WarnSsds == 1 ? "" : "s")} Below 15% SMART",
                    Detail = "Approaching TBW endurance limit — plan hot-swap replacement",
                    Badge = "SMART WARN"
                });
            }

            if (m.SanFullClusters > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "SAN",
                    Title = $"{m.SanFullClusters} Cluster SAN 100% FULL",
                    Detail = "Add 2U Storage Server / SSDs to resume writes",
                    Badge = "SAN FULL"
                });
            }

            if (m.SplitQuorumClusters > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = true,
                    Tag = "HA",
                    Title = $"{m.SplitQuorumClusters} Cluster Lost HA Quorum",
                    Detail = "Restore offline compute hosts or recover in MSR-VE",
                    Badge = "NO QUORUM"
                });
            }

            if (m.DegradedHaPools > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "HA SAN",
                    Title = $"{m.DegradedHaPools} HA Storage Pool(s) Degraded",
                    Detail = "Under-replicated RF=2/RF=3 zpool — restore or add 2U VDEV",
                    Badge = "HA DEGR"
                });
            }

            if (m.StaleReplicaPools > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "REPLICA",
                    Title = $"{m.StaleReplicaPools} ZFS Replica Stream(s) Stale",
                    Detail = "Target backup pool offline or full — check MSR-VE Storage",
                    Badge = "STALE"
                });
            }

            if (m.PendingOrders > 0 || m.PendingRenewals > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "ACTION",
                    Title = "Client Requests Awaiting Review",
                    Detail = $"{m.PendingOrders} Change Order(s) · {m.PendingRenewals} Renewal Offer(s)",
                    Badge = "REVIEW"
                });
            }

            if (m.AnyRdStalled || m.TotalRdQueuedVms > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "R&D",
                    Title = m.AnyRdStalled ? "R&D Lab SAN Storage Full" : $"{m.TotalRdQueuedVms} Lab VM(s) Queued",
                    Detail = m.AnyRdStalled ? "Add Storage Server to an R&D Lab cluster" : "Add Compute / GPU hosts to R&D Lab",
                    Badge = "LAB WARN"
                });
            }

            if (snap.LanCapacityShortfall)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "FABRIC",
                    Title = "LAN Switch Capacity Shortfall",
                    Detail = $"{snap.ManagedServers}/{snap.TotalLanMaxServers} ports — add LAN Switch module",
                    Badge = "LAN SHORT"
                });
            }

            if (snap.ThrottlingRacks > 0)
            {
                dst.Add(new IncidentEntry
                {
                    IsCritical = false,
                    Tag = "TEMP",
                    Title = $"{snap.ThrottlingRacks} Rack(s) Thermal Throttling",
                    Detail = $"Max {snap.MaxRackTempC:F0}°C — improve room cooling / pressure",
                    Badge = "THROTTLE"
                });
            }
        }

        private static int GetRackUrgencyScore(MsrRackSnapshot rk)
        {
            if (rk.IsThermalShutdown) return 100;
            if (rk.IsOnline && rk.IsEnvironmentFault) return 95;
            if (rk.HasPowerFault) return 90;
            if (rk.IsOnline && rk.Specs.FailedDriveCount > 0) return 80;
            if (rk.ThermalStatus == MsrThermalStatus.Throttling) return 75;
            if (rk.IsOnline && rk.Specs.WarnDriveCount > 0) return 60;
            if (rk.ThermalStatus == MsrThermalStatus.Warm) return 50;
            if (!rk.IsCompleted) return 30;
            if (!rk.IsOnline) return 10;
            return 20;
        }

        private static int GetContractUrgencyScore(MsrActiveContract c)
        {
            if (c.SlaFaultSeverity == MsrSlaFaultSeverity.SevereFault) return 100;
            if (c.Mode == MsrWorkloadMode.SlaContinuous && c.SlaHealth < 80f) return 95;
            if (c.PendingOrder != null) return 80;
            if (c.RenewalState == MsrRenewalState.OfferPending) return 75;
            if (c.SlaFaultSeverity == MsrSlaFaultSeverity.MildTrouble) return 60;
            if (c.Mode == MsrWorkloadMode.BatchJob) return 40;
            return 20;
        }

        private static void ResolveRackStatusBadge(MsrRackSnapshot rk, out string text, out Color fg, out Color bg)
        {
            if (rk.IsOnline && !rk.IsInSealedRoom) { text = "NO ROOM"; fg = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg; return; }
            if (rk.IsOnline && rk.IsLowPressureShutdown) { text = "LOW AIR"; fg = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg; return; }
            if (rk.IsThermalShutdown) { text = "OVERHEAT"; fg = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg; return; }
            if (rk.HasPowerFault) { text = "NO PWR"; fg = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg; return; }
            if (rk.ThermalStatus == MsrThermalStatus.Throttling) { text = "THROTTLE"; fg = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg; return; }
            if (rk.IsOnline && rk.Specs.FailedDriveCount > 0) { text = "SSD FAIL"; fg = MsrUiTheme.StatusErr; bg = MsrUiTheme.StatusErrBg; return; }
            if (rk.IsOnline && rk.Specs.WarnDriveCount > 0) { text = "SSD WARN"; fg = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg; return; }
            if (rk.ThermalStatus == MsrThermalStatus.Warm) { text = "WARM"; fg = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg; return; }
            if (rk.IsOnline) { text = "NOMINAL"; fg = MsrUiTheme.StatusOk; bg = MsrUiTheme.StatusOkBg; return; }
            if (!rk.IsCompleted) { text = "FRAME"; fg = MsrUiTheme.StatusWarn; bg = MsrUiTheme.StatusWarnBg; return; }
            text = "STANDBY"; fg = MsrUiTheme.StatusOff; bg = MsrUiTheme.StatusOffBg;
        }

        private static string FormatResearchHeadline(MsrResearchNode n)
        {
            switch (n.Phase)
            {
                case MsrResearchPhase.Downloading: return $"DL {n.DownloadFraction * 100f:F0}%";
                case MsrResearchPhase.Computing:   return $"{n.ComputeFraction * 100f:F1}%";
                case MsrResearchPhase.Uploading:   return $"UL {n.UploadFraction * 100f:F0}%";
                case MsrResearchPhase.Verifying:   return $"VER {n.VerifyFraction * 100f:F0}%";
                default:                           return "IDLE";
            }
        }

        private static string FormatResearchStageShort(MsrResearchNode n)
        {
            switch (n.Phase)
            {
                case MsrResearchPhase.Downloading: return "1. Download";
                case MsrResearchPhase.Computing:
                    return n.ComputeStageIndex == 0 ? "2A. Model"
                         : n.ComputeStageIndex == 1 ? "2B. Sweep"
                         : "2C. Validate";
                case MsrResearchPhase.Uploading:   return "3. Upload";
                case MsrResearchPhase.Verifying:   return "4. Verify";
                default:                           return "Idle";
            }
        }

        private static string FormatResearchEta(MsrResearchNode n)
        {
            float speed = MsrDifficultyProfile.EffectiveResearchSpeedMult;
            switch (n.Phase)
            {
                case MsrResearchPhase.Downloading:
                    return n.LastTransferRateGBps > 0.001f
                        ? FormatDurationShort((n.DownloadDatasetGb - n.DownloadDoneGb) / n.LastTransferRateGBps)
                        : "Paused";
                case MsrResearchPhase.Computing:
                {
                    float effRp = n.LiveRpPerSec * speed;
                    return effRp > 0.01f
                        ? "ETA " + FormatDurationShort((float)(n.RemainingRp / effRp))
                        : (n.IsStorageStalled ? "STALLED" : "Paused");
                }
                case MsrResearchPhase.Uploading:
                    return n.LastTransferRateGBps > 0.001f
                        ? FormatDurationShort((n.UploadTelemetryGb - n.UploadDoneGb) / n.LastTransferRateGBps)
                        : "Paused";
                case MsrResearchPhase.Verifying:
                    return "ETA " + FormatDurationShort(n.RemainingVerifySec / Math.Max(0.1f, speed));
                default:
                    return "—";
            }
        }

        private static string FormatDurationShort(float seconds)
        {
            if (seconds <= 1f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return "<1m";
            int totalSec = Mathf.CeilToInt(seconds);
            if (totalSec < 60) return $"{totalSec}s";
            int mins = totalSec / 60;
            if (mins < 60) return $"{mins}m {totalSec % 60:D2}s";
            int hrs = mins / 60;
            if (hrs < 48) return $"{hrs}h {mins % 60:D2}m";
            return $"{hrs / 24}d {hrs % 24}h";
        }

        private static string FormatCompactCredits(long cr)
        {
            long abs = Math.Abs(cr);
            string sign = cr < 0L ? "-" : string.Empty;
            if (abs >= 1_000_000L) return string.Format(CultureInfo.InvariantCulture, "{0}{1:F2}M", sign, abs / 1_000_000.0);
            if (abs >= 10_000L) return string.Format(CultureInfo.InvariantCulture, "{0}{1:F1}k", sign, abs / 1_000.0);
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:N0}", sign, abs);
        }

        private void ShowNotice(string header, Color headerCol, string body, string footer)
        {
            if (_bodyContainer != null && _bodyContainer.activeSelf) _bodyContainer.SetActive(false);
            if (_noticePanel != null && !_noticePanel.activeSelf) _noticePanel.SetActive(true);
            SetTmp(_noticeHeaderText, header, headerCol);
            SetTmp(_noticeBodyText, body);
            SetTmp(_noticeFooterText, footer);
        }

        private void HideNotice()
        {
            if (_noticePanel != null && _noticePanel.activeSelf) _noticePanel.SetActive(false);
            if (_bodyContainer != null && !_bodyContainer.activeSelf) _bodyContainer.SetActive(true);
        }

        private void SetSecPill(bool visible, string text, Color fg, Color bg)
        {
            if (_secPillRoot != null && _secPillRoot.activeSelf != visible) _secPillRoot.SetActive(visible);
            if (!visible) return;
            SetTmp(_secPillText, text, fg);
            if (_secPillBg != null && _secPillBg.color != bg) _secPillBg.color = bg;
        }

        private void SetStatusBadge(string text, Color fg, Color bg)
        {
            SetTmp(_statusBadgeText, text, fg);
            if (_statusBadgeBg != null && _statusBadgeBg.color != bg) _statusBadgeBg.color = bg;
        }
    }
}
