using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using ModularServerRack.Models;
using ModularServerRack.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModularServerRack.UI
{
    internal enum MsrTabletTargetKind : byte
    {
        None = 0,
        Rack12U = 1,
        ComputeHost = 2,      // Rack-mounted 1U/2U Compute OR individual seated 4U Blade (B1..B8)
        BladeEnclosure4U = 3, // 4U Blade Chassis midplane / aggregate view
        StorageServer2U = 4,  // Rack-mounted 2U All-Flash Storage Server
        NetworkChassis1U = 5, // Rack-mounted 1U Modular Network Chassis
        BenchOrPortable = 6   // Open-lid server/blade on Workbench OR packed Portable Server / loose Blade
    }

    internal struct MsrTabletDiagTarget
    {
        public MsrTabletTargetKind Kind;
        public MsrRack12U RackRef;
        public MsrRackUnit UnitRef;
        public MsrBladeChassis4U ParentEnclosure;
        public MsrComputeBladeItem BladeRef;
        public MsrPortableComputeServer PortableRef;
        public int BladeBayIndex;
        public bool IsHeldTarget;
        public float HoldRemainingSec;
        public long TargetRefId;

        public bool IsThingAlive()
        {
            switch (Kind)
            {
                case MsrTabletTargetKind.Rack12U:
                    return RackRef != null && !RackRef.IsBeingDestroyed;
                case MsrTabletTargetKind.ComputeHost:
                    if (BladeRef != null)
                        return !BladeRef.IsBeingDestroyed && ParentEnclosure != null && !ParentEnclosure.IsBeingDestroyed;
                    return UnitRef != null && !UnitRef.IsBeingDestroyed;
                case MsrTabletTargetKind.BladeEnclosure4U:
                case MsrTabletTargetKind.StorageServer2U:
                case MsrTabletTargetKind.NetworkChassis1U:
                    return UnitRef != null && !UnitRef.IsBeingDestroyed;
                case MsrTabletTargetKind.BenchOrPortable:
                    if (PortableRef != null) return !PortableRef.IsBeingDestroyed;
                    return UnitRef != null && !UnitRef.IsBeingDestroyed;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// Pre-allocated, zero-GC pooled uGUI renderer for the handheld Diagnostic Tablet Cartridge.
    /// Renders onto a centered 360 x 280 virtual canvas that auto-scales cleanly to both standard
    /// Tablet and AdvancedTablet screens, supporting Standby + UID Locate Rangefinder + 3 scroll pages.
    /// </summary>
    internal sealed class MsrTabletDiagScreenView
    {
        public const float VirtualWidth = 360f;
        public const float VirtualHeight = 280f;
        private const int MaxListRows = 8;
        private const int MaxWifiRows = 3;

        private struct VitalRowWidgets
        {
            public GameObject Root;
            public TextMeshProUGUI LeftLabel;
            public TextMeshProUGUI MidLabel;
            public TextMeshProUGUI RightLabel;
            public Image BarFill;
        }

        private struct CompactRowWidgets
        {
            public GameObject Root;
            public Image Dot;
            public TextMeshProUGUI LeftLabel;
            public TextMeshProUGUI MidLabel;
            public TextMeshProUGUI RightLabel;
        }

        private struct HardwareRowWidgets
        {
            public GameObject Root;
            public Image TierDot;
            public TextMeshProUGUI BayLabel;
            public TextMeshProUGUI SpecLabel;
            public TextMeshProUGUI ExtraLabel;
        }

        private readonly RectTransform _virtualCanvas;
        private readonly Image _topStripe;

        // Shared Chrome
        private readonly Image _typeBadgeBg;
        private readonly TextMeshProUGUI _typeBadgeText;
        private readonly TextMeshProUGUI _titleText;
        private readonly Image _statusBadgeBg;
        private readonly TextMeshProUGUI _statusBadgeText;
        private readonly TextMeshProUGUI _subHeaderLeft;
        private readonly TextMeshProUGUI _subHeaderRight;

        // Footer
        private readonly TextMeshProUGUI _footerLeft;
        private readonly TextMeshProUGUI _footerRight;

        // Body Panels
        private readonly GameObject _standbyRoot;
        private readonly TextMeshProUGUI _standbyPromptText;
        private readonly Image _locateCardBg;
        private readonly TextMeshProUGUI _locateTitleText;
        private readonly TextMeshProUGUI _locateDistText;
        private readonly TextMeshProUGUI _wifiHeaderText;
        private readonly CompactRowWidgets[] _wifiRows = new CompactRowWidgets[MaxWifiRows];

        private readonly GameObject _vitalsRoot;
        private readonly VitalRowWidgets[] _vitalRows = new VitalRowWidgets[4];
        private readonly Image _faultBoxBg;
        private readonly TextMeshProUGUI _faultLine1;
        private readonly TextMeshProUGUI _faultLine2;

        private readonly GameObject _workloadsRoot;
        private readonly TextMeshProUGUI _workloadsHeaderLeft;
        private readonly TextMeshProUGUI _workloadsHeaderRight;
        private readonly CompactRowWidgets[] _workloadRows = new CompactRowWidgets[MaxListRows];

        private readonly GameObject _hardwareRoot;
        private readonly TextMeshProUGUI _hardwareHeaderLeft;
        private readonly TextMeshProUGUI _hardwareHeaderRight;
        private readonly HardwareRowWidgets[] _hardwareRows = new HardwareRowWidgets[MaxListRows];

        // Reusable zero-GC scratch containers (only mutated during 4 Hz updates)
        private readonly List<MsrRackUnit> _unitScratch = new List<MsrRackUnit>(16);
        private readonly List<IMsrComputeHost> _hostScratch = new List<IMsrComputeHost>(16);
        private readonly List<MsrActiveContract> _contractScratch = new List<MsrActiveContract>(16);
        private readonly List<MsrSiteTunnelRecord> _tunnelScratch = new List<MsrSiteTunnelRecord>(8);
        private readonly List<MsrRack12U> _netRacksScratch = new List<MsrRack12U>(16);
        private readonly List<IMsrFirewallEndpoint> _netFwScratch = new List<IMsrFirewallEndpoint>(8);
        private readonly List<MsrWirelessEndpoint> _wifiScratch = new List<MsrWirelessEndpoint>(8);
        private readonly List<string> _poolKeysScratch = new List<string>(8);
        private readonly int[] _tierCountA = new int[5];
        private readonly int[] _tierCountB = new int[5];
        private readonly int[] _tierCountC = new int[5];

        private Vector2 _lastFitSize = new Vector2(-1f, -1f);

        public MsrTabletDiagScreenView(RectTransform root)
        {
            // Full-bleed dark backdrop stretching 0..1 on Tablet.Screen
            MsrUiBuilder.Stretch(root);
            MsrUiBuilder.AddImage(root, MsrUiTheme.BgMonitor, raycastTarget: false);

            // Centered fixed-coordinate virtual design canvas
            _virtualCanvas = MsrUiBuilder.CreateRect(root, "VirtualCanvas");
            _virtualCanvas.anchorMin = new Vector2(0.5f, 0.5f);
            _virtualCanvas.anchorMax = new Vector2(0.5f, 0.5f);
            _virtualCanvas.pivot = new Vector2(0.5f, 0.5f);
            _virtualCanvas.sizeDelta = new Vector2(VirtualWidth, VirtualHeight);
            _virtualCanvas.anchoredPosition = Vector2.zero;
            MsrUiBuilder.AddBorder(_virtualCanvas, MsrUiTheme.BorderSubtle);

            MsrUiBuilder.AddVLayout(_virtualCanvas, spacing: 3f, padLeft: 6, padTop: 4, padRight: 6, padBottom: 4,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);

            // 1. Top 2px accent bar
            var stripeRt = MsrUiBuilder.AddAccentStripe(_virtualCanvas, MsrUiTheme.AccentOrange, height: 2f);
            _topStripe = stripeRt.GetComponent<Image>();

            // 2. Shared Header Bar (26 px)
            var header = MsrUiBuilder.AddPanel(_virtualCanvas, "Header", MsrUiTheme.BgHeader, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(header, minHeight: 26f, prefHeight: 26f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(header, spacing: 5f, padLeft: 5, padTop: 2, padRight: 5, padBottom: 2,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: false);

            var (_, typeLbl, typeBg) = MsrUiBuilder.AddBadge(header, "SCANNER", MsrUiTheme.AccentCyanDark, MsrUiTheme.AccentCyan,
                fontSize: 9.5f, prefWidth: 74f, prefHeight: 20f, borderColor: MsrUiTheme.AccentCyan);
            _typeBadgeBg = typeBg;
            _typeBadgeText = typeLbl;

            _titleText = MsrUiBuilder.AddLabel(header, "MSR DIAGNOSTICS", 12.5f, MsrUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_titleText.rectTransform, flexWidth: 1f, minHeight: 20f, prefHeight: 20f);

            var (_, stLbl, stBg) = MsrUiBuilder.AddBadge(header, "READY", MsrUiTheme.StatusOffBg, MsrUiTheme.TextSecondary,
                fontSize: 9.5f, prefWidth: 66f, prefHeight: 20f, borderColor: MsrUiTheme.BorderStrong);
            _statusBadgeBg = stBg;
            _statusBadgeText = stLbl;

            // 3. Location & Cluster Sub-Header (18 px)
            var subBar = MsrUiBuilder.AddPanel(_virtualCanvas, "SubHeader", MsrUiTheme.BgSidebar, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(subBar, minHeight: 18f, prefHeight: 18f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(subBar, spacing: 4f, padLeft: 5, padTop: 1, padRight: 5, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            _subHeaderLeft = MsrUiBuilder.AddLabel(subBar, "Ready — Aim at MSR Hardware", 10f, MsrUiTheme.TextSecondary,
                TextAlignmentOptions.MidlineLeft);
            MsrUiBuilder.AddLayoutElement(_subHeaderLeft.rectTransform, flexWidth: 1f);

            _subHeaderRight = MsrUiBuilder.AddLabel(subBar, "", 10f, MsrUiTheme.AccentOrange,
                TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_subHeaderRight.rectTransform, minWidth: 64f, prefWidth: 80f);

            // 4. Main Body Container (fills remaining ~196 px)
            var body = MsrUiBuilder.CreateRect(_virtualCanvas, "Body");
            MsrUiBuilder.AddLayoutElement(body, flexWidth: 1f, flexHeight: 1f, minHeight: 180f);

            // Build Standby Panel
            var standbyRt = MsrUiBuilder.CreateRect(body, "StandbyRoot");
            MsrUiBuilder.Stretch(standbyRt);
            MsrUiBuilder.AddVLayout(standbyRt, spacing: 5f, padLeft: 0, padTop: 2, padRight: 0, padBottom: 2,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);
            _standbyRoot = standbyRt.gameObject;

            var promptCard = MsrUiBuilder.AddPanel(standbyRt, "PromptCard", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(promptCard, minHeight: 36f, prefHeight: 36f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(promptCard, spacing: 1f, padLeft: 8, padTop: 4, padRight: 8, padBottom: 4,
                childAlignment: TextAnchor.MiddleCenter, controlW: true, controlH: true, forceExpandW: true, forceExpandH: true);
            _standbyPromptText = MsrUiBuilder.AddLabel(promptCard, "AIM AT ANY 12U RACK, SERVER, 4U BLADE OR WORKBENCH",
                10.5f, MsrUiTheme.AccentCyan, TextAlignmentOptions.Center, bold: true, wrap: true);

            var locCard = MsrUiBuilder.AddPanel(standbyRt, "LocateCard", MsrUiTheme.BgPanel, MsrUiTheme.BorderStrong);
            MsrUiBuilder.AddLayoutElement(locCard, minHeight: 42f, prefHeight: 42f, flexWidth: 1f);
            _locateCardBg = locCard.GetComponent<Image>();
            MsrUiBuilder.AddHLayout(locCard, spacing: 6f, padLeft: 8, padTop: 4, padRight: 8, padBottom: 4,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);
            _locateTitleText = MsrUiBuilder.AddLabel(locCard, "UID LOCATE BEACON: IDLE", 10.5f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_locateTitleText.rectTransform, flexWidth: 1f);
            _locateDistText = MsrUiBuilder.AddLabel(locCard, "—", 13.5f, MsrUiTheme.AccentOrange,
                TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_locateDistText.rectTransform, minWidth: 74f, prefWidth: 82f);

            _wifiHeaderText = MsrUiBuilder.AddLabel(standbyRt, "NEARBY WIRELESS FIREWALLS (<= 35 m)", 10f,
                MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_wifiHeaderText.rectTransform, minHeight: 16f, prefHeight: 16f, flexWidth: 1f);

            for (int i = 0; i < MaxWifiRows; i++)
                _wifiRows[i] = CreateCompactRow(standbyRt, $"WifiRow{i}", 24f);

            // Build Page 1: Vitals Panel
            var vitalsRt = MsrUiBuilder.CreateRect(body, "VitalsRoot");
            MsrUiBuilder.Stretch(vitalsRt);
            MsrUiBuilder.AddVLayout(vitalsRt, spacing: 3f, padLeft: 0, padTop: 1, padRight: 0, padBottom: 1,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);
            _vitalsRoot = vitalsRt.gameObject;

            for (int i = 0; i < 4; i++)
                _vitalRows[i] = CreateVitalRow(vitalsRt, $"Vital{i}");

            var faultCard = MsrUiBuilder.AddPanel(vitalsRt, "FaultCard", MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(faultCard, minHeight: 46f, prefHeight: 48f, flexHeight: 1f, flexWidth: 1f);
            _faultBoxBg = faultCard.GetComponent<Image>();
            MsrUiBuilder.AddVLayout(faultCard, spacing: 2f, padLeft: 6, padTop: 3, padRight: 6, padBottom: 3,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);

            _faultLine1 = MsrUiBuilder.AddLabel(faultCard, "", 10.5f, MsrUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_faultLine1.rectTransform, minHeight: 16f, prefHeight: 16f, flexWidth: 1f);
            _faultLine2 = MsrUiBuilder.AddLabel(faultCard, "", 10f, MsrUiTheme.StatusOk, TextAlignmentOptions.TopLeft, wrap: true);
            MsrUiBuilder.AddLayoutElement(_faultLine2.rectTransform, minHeight: 22f, prefHeight: 24f, flexWidth: 1f, flexHeight: 1f);

            // Build Page 2: Workloads / VMs Panel
            var workRt = MsrUiBuilder.CreateRect(body, "WorkloadsRoot");
            MsrUiBuilder.Stretch(workRt);
            MsrUiBuilder.AddVLayout(workRt, spacing: 1f, padLeft: 0, padTop: 1, padRight: 0, padBottom: 1,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);
            _workloadsRoot = workRt.gameObject;

            var wHdr = MsrUiBuilder.AddPanel(workRt, "WorkHdr", MsrUiTheme.BgSidebar, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(wHdr, minHeight: 18f, prefHeight: 18f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(wHdr, spacing: 4f, padLeft: 5, padTop: 1, padRight: 5, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);
            _workloadsHeaderLeft = MsrUiBuilder.AddLabel(wHdr, "WORKLOADS", 10f, MsrUiTheme.AccentOrange, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_workloadsHeaderLeft.rectTransform, flexWidth: 1f);
            _workloadsHeaderRight = MsrUiBuilder.AddLabel(wHdr, "", 10f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(_workloadsHeaderRight.rectTransform, minWidth: 80f, prefWidth: 120f);

            for (int i = 0; i < MaxListRows; i++)
                _workloadRows[i] = CreateCompactRow(workRt, $"WorkRow{i}", 21f);

            // Build Page 3: Hardware Bays Panel
            var hwRt = MsrUiBuilder.CreateRect(body, "HardwareRoot");
            MsrUiBuilder.Stretch(hwRt);
            MsrUiBuilder.AddVLayout(hwRt, spacing: 1f, padLeft: 0, padTop: 1, padRight: 0, padBottom: 1,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);
            _hardwareRoot = hwRt.gameObject;

            var hHdr = MsrUiBuilder.AddPanel(hwRt, "HwHdr", MsrUiTheme.BgSidebar, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(hHdr, minHeight: 18f, prefHeight: 18f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(hHdr, spacing: 4f, padLeft: 5, padTop: 1, padRight: 5, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);
            _hardwareHeaderLeft = MsrUiBuilder.AddLabel(hHdr, "HARDWARE BAYS", 10f, MsrUiTheme.AccentCyan, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(_hardwareHeaderLeft.rectTransform, flexWidth: 1f);
            _hardwareHeaderRight = MsrUiBuilder.AddLabel(hHdr, "", 10f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(_hardwareHeaderRight.rectTransform, minWidth: 80f, prefWidth: 120f);

            for (int i = 0; i < MaxListRows; i++)
                _hardwareRows[i] = CreateHardwareRow(hwRt, $"HwRow{i}", 21f);

            // 5. Bottom Footer Strip (18 px)
            var footer = MsrUiBuilder.AddPanel(_virtualCanvas, "Footer", MsrUiTheme.BgHeader, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(footer, minHeight: 18f, prefHeight: 18f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(footer, spacing: 4f, padLeft: 6, padTop: 1, padRight: 6, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);
            _footerLeft = MsrUiBuilder.AddLabel(footer, "[* o o] 1/3 VITALS", 9.5f, MsrUiTheme.AccentOrange,
                TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(_footerLeft.rectTransform, flexWidth: 1f);
            _footerRight = MsrUiBuilder.AddLabel(footer, "Scroll Wheel: Page", 9.5f, MsrUiTheme.TextMuted,
                TextAlignmentOptions.MidlineRight);
            MsrUiBuilder.AddLayoutElement(_footerRight.rectTransform, minWidth: 96f, prefWidth: 118f);
        }

        private static VitalRowWidgets CreateVitalRow(Transform parent, string name)
        {
            var card = MsrUiBuilder.AddPanel(parent, name, MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(card, minHeight: 32f, prefHeight: 32f, flexWidth: 1f);
            MsrUiBuilder.AddVLayout(card, spacing: 2f, padLeft: 5, padTop: 2, padRight: 5, padBottom: 3,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);

            var top = MsrUiBuilder.CreateRect(card, "Top");
            MsrUiBuilder.AddLayoutElement(top, minHeight: 16f, prefHeight: 16f, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(top, spacing: 4f, padLeft: 0, padTop: 0, padRight: 0, padBottom: 0,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: true);

            var left = MsrUiBuilder.AddLabel(top, "", 10f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(left.rectTransform, minWidth: 52f, prefWidth: 66f);

            var mid = MsrUiBuilder.AddLabel(top, "", 10f, MsrUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, mono: true);
            MsrUiBuilder.AddLayoutElement(mid.rectTransform, flexWidth: 1f);

            var right = MsrUiBuilder.AddLabel(top, "", 10f, MsrUiTheme.AccentCyan, TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(right.rectTransform, minWidth: 72f, prefWidth: 102f);

            var (barRt, fillImg) = MsrUiBuilder.AddProgressBar(card, MsrUiTheme.AccentCyan, height: 7f);
            MsrUiBuilder.AddLayoutElement(barRt, minHeight: 7f, prefHeight: 7f, flexWidth: 1f);

            return new VitalRowWidgets
            {
                Root = card.gameObject,
                LeftLabel = left,
                MidLabel = mid,
                RightLabel = right,
                BarFill = fillImg
            };
        }

        private static CompactRowWidgets CreateCompactRow(Transform parent, string name, float height)
        {
            var card = MsrUiBuilder.AddPanel(parent, name, MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(card, minHeight: height, prefHeight: height, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(card, spacing: 4f, padLeft: 5, padTop: 1, padRight: 5, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: false);

            var dotRt = MsrUiBuilder.CreateRect(card, "Dot");
            var dotImg = MsrUiBuilder.AddImage(dotRt, MsrUiTheme.StatusOk, raycastTarget: false);
            MsrUiBuilder.AddLayoutElement(dotRt, minWidth: 7f, prefWidth: 7f, minHeight: 11f, prefHeight: 11f);

            var left = MsrUiBuilder.AddLabel(card, "", 10f, MsrUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, bold: true);
            MsrUiBuilder.AddLayoutElement(left.rectTransform, minWidth: 88f, prefWidth: 120f, minHeight: height - 4f, prefHeight: height - 4f);

            var mid = MsrUiBuilder.AddLabel(card, "", 9.5f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
            MsrUiBuilder.AddLayoutElement(mid.rectTransform, flexWidth: 1f, minHeight: height - 4f, prefHeight: height - 4f);

            var right = MsrUiBuilder.AddLabel(card, "", 9.5f, MsrUiTheme.AccentCyan, TextAlignmentOptions.MidlineRight, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(right.rectTransform, minWidth: 82f, prefWidth: 108f, minHeight: height - 4f, prefHeight: height - 4f);

            return new CompactRowWidgets
            {
                Root = card.gameObject,
                Dot = dotImg,
                LeftLabel = left,
                MidLabel = mid,
                RightLabel = right
            };
        }

        private static HardwareRowWidgets CreateHardwareRow(Transform parent, string name, float height)
        {
            var card = MsrUiBuilder.AddPanel(parent, name, MsrUiTheme.BgPanel, MsrUiTheme.BorderSubtle);
            MsrUiBuilder.AddLayoutElement(card, minHeight: height, prefHeight: height, flexWidth: 1f);
            MsrUiBuilder.AddHLayout(card, spacing: 4f, padLeft: 5, padTop: 1, padRight: 5, padBottom: 1,
                childAlignment: TextAnchor.MiddleLeft, forceExpandW: false, forceExpandH: false);

            var dotRt = MsrUiBuilder.CreateRect(card, "TierBar");
            var dotImg = MsrUiBuilder.AddImage(dotRt, MsrUiTheme.Tier1Color, raycastTarget: false);
            MsrUiBuilder.AddLayoutElement(dotRt, minWidth: 6f, prefWidth: 6f, minHeight: 13f, prefHeight: 13f);

            var bay = MsrUiBuilder.AddLabel(card, "", 10f, MsrUiTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, bold: true, mono: true);
            MsrUiBuilder.AddLayoutElement(bay.rectTransform, minWidth: 62f, prefWidth: 74f, minHeight: height - 4f, prefHeight: height - 4f);

            var spec = MsrUiBuilder.AddLabel(card, "", 10f, MsrUiTheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            MsrUiBuilder.AddLayoutElement(spec.rectTransform, flexWidth: 1f, minHeight: height - 4f, prefHeight: height - 4f);

            var extra = MsrUiBuilder.AddLabel(card, "", 9.5f, MsrUiTheme.AccentCyan, TextAlignmentOptions.MidlineRight, mono: true);
            MsrUiBuilder.AddLayoutElement(extra.rectTransform, minWidth: 64f, prefWidth: 90f, minHeight: height - 4f, prefHeight: height - 4f);

            return new HardwareRowWidgets
            {
                Root = card.gameObject,
                TierDot = dotImg,
                BayLabel = bay,
                SpecLabel = spec,
                ExtraLabel = extra
            };
        }

        public void AutoFitToScreen(RectTransform screenRect)
        {
            if (screenRect == null) return;
            Vector2 sz = screenRect.rect.size;
            if (sz.x < 32f || sz.y < 32f) sz = new Vector2(VirtualWidth, VirtualHeight);
            if (Mathf.Abs(sz.x - _lastFitSize.x) < 0.5f && Mathf.Abs(sz.y - _lastFitSize.y) < 0.5f)
                return;
            _lastFitSize = sz;
            float scale = Mathf.Min(sz.x / VirtualWidth, sz.y / VirtualHeight);
            if (scale <= 0.01f) scale = 1f;
            _virtualCanvas.localScale = new Vector3(scale, scale, 1f);
        }

        public void Render(
            in MsrTabletDiagTarget target,
            int pageIndex,
            bool isDocked,
            Vector3 observerWorldPos)
        {
            bool hasTarget = target.Kind != MsrTabletTargetKind.None && target.IsThingAlive();

            SetActive(_standbyRoot, !hasTarget);
            SetActive(_vitalsRoot, hasTarget && pageIndex == 0);
            SetActive(_workloadsRoot, hasTarget && pageIndex == 1);
            SetActive(_hardwareRoot, hasTarget && pageIndex == 2);

            if (!hasTarget)
            {
                RenderStandby(isDocked, observerWorldPos);
                return;
            }

            SetFooterPage(pageIndex);

            switch (target.Kind)
            {
                case MsrTabletTargetKind.ComputeHost:
                    RenderComputeHost(in target, pageIndex);
                    break;
                case MsrTabletTargetKind.BladeEnclosure4U:
                    RenderBladeEnclosure(in target, pageIndex);
                    break;
                case MsrTabletTargetKind.StorageServer2U:
                    RenderStorageServer(in target, pageIndex);
                    break;
                case MsrTabletTargetKind.NetworkChassis1U:
                    RenderNetworkChassis(in target, pageIndex);
                    break;
                case MsrTabletTargetKind.Rack12U:
                    RenderRack12U(in target, pageIndex);
                    break;
                case MsrTabletTargetKind.BenchOrPortable:
                    RenderBenchOrPortable(in target, pageIndex);
                    break;
            }
        }

        private void SetFooterPage(int pageIndex)
        {
            switch (pageIndex)
            {
                case 0:
                    SetText(_footerLeft, "[* o o]  1/3 VITALS & FAULTS", MsrUiTheme.AccentOrange);
                    break;
                case 1:
                    SetText(_footerLeft, "[o * o]  2/3 WORKLOADS & VMs", MsrUiTheme.AccentCyan);
                    break;
                default:
                    SetText(_footerLeft, "[o o *]  3/3 HARDWARE BAYS", MsrUiTheme.UnitNetworkAccent);
                    break;
            }
            SetText(_footerRight, "Scroll Wheel: Next Page", MsrUiTheme.TextMuted);
        }

        // =====================================================================
        // STANDBY SCANNER + UID LOCATE BEACON RANGEFINDER + NEARBY WIRELESS
        // =====================================================================
        private void RenderStandby(bool isDocked, Vector3 observerWorldPos)
        {
            SetChrome("SCANNER", MsrUiTheme.AccentCyanDark, MsrUiTheme.AccentCyan,
                "MSR DIAGNOSTIC CARTRIDGE", "STANDBY", MsrUiTheme.StatusOffBg, MsrUiTheme.TextSecondary, MsrUiTheme.AccentCyan);
            SetText(_subHeaderLeft,
                isDocked ? "Docked Mode — Showing Nearby Rack / Scanner" : "Ready — Crosshair Aim Inspects Server / Blade",
                MsrUiTheme.TextSecondary);
            SetText(_subHeaderRight,
                MsrLocateBeacon.IsActive ? "LOCATE ON" : "4 Hz LIVE",
                MsrLocateBeacon.IsActive ? MsrUiTheme.AccentOrange : MsrUiTheme.TextMuted);

            SetText(_standbyPromptText,
                isDocked
                    ? "DOCKED IN CHARGER — Pick up Tablet to aim at Racks, Blades or Workbenches"
                    : "AIM AT ANY 12U RACK, SERVER, 4U BLADE OR WORKBENCH",
                isDocked ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan);

            if (MsrLocateBeacon.IsActive)
            {
                MsrRack12U beaconRack = FindRackByRefId(MsrLocateBeacon.TargetRackRefId);
                string distTxt = beaconRack != null
                    ? $"{Vector3.Distance(observerWorldPos, beaconRack.Position):F1} m"
                    : "LOCATING";
                bool blink = MsrLocateBeacon.IsBlinkPhaseOn;
                _locateCardBg.color = blink ? MsrUiTheme.StatusWarnBg : MsrUiTheme.BgPanel;
                SetText(_locateTitleText, $"LOCATING: {MsrLocateBeacon.TargetLabel}", MsrUiTheme.StatusWarn);
                SetText(_locateDistText, distTxt, MsrUiTheme.AccentOrange);
            }
            else
            {
                _locateCardBg.color = MsrUiTheme.BgPanel;
                SetText(_locateTitleText, "UID LOCATE BEACON: INACTIVE (Trigger in Console)", MsrUiTheme.TextMuted);
                SetText(_locateDistText, "--", MsrUiTheme.TextMuted);
            }

            MsrLaptopBridge.DiscoverWirelessNetworks(observerWorldPos, MsrLaptopBridge.WirelessRangeMeters, includeHidden: false, _wifiScratch);
            List<MsrWirelessEndpoint> eps = _wifiScratch;
            int shown = 0;
            for (int i = 0; i < MaxWifiRows; i++)
            {
                if (i < eps.Count && eps[i] != null)
                {
                    MsrWirelessEndpoint ep = eps[i];
                    shown++;
                    string secTag = ep.HasPin ? "L1 PIN" : "OPEN";
                    Color secCol = ep.HasPin ? MsrUiTheme.AccentCyan : MsrUiTheme.StatusWarn;
                    SetCompactRow(ref _wifiRows[i], true, secCol, ep.NetworkId,
                        $"{ep.RackCount} Rack{(ep.RackCount == 1 ? "" : "s")} · {ep.DistanceMeters:F1} m",
                        secTag, secCol);
                }
                else
                {
                    SetCompactRow(ref _wifiRows[i], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
                }
            }
            SetText(_wifiHeaderText,
                shown > 0
                    ? $"NEARBY WIRELESS FIREWALLS ({eps.Count} within {MsrLaptopBridge.WirelessRangeMeters:F0} m)"
                    : $"NEARBY WIRELESS FIREWALLS (None broadcasting <= {MsrLaptopBridge.WirelessRangeMeters:F0} m)",
                MsrUiTheme.TextSecondary);

            SetText(_footerLeft, "[STANDBY] Handheld Aisle Scanner", MsrUiTheme.TextSecondary);
            SetText(_footerRight, "No target aimed", MsrUiTheme.TextMuted);
        }

        // =====================================================================
        // TARGET 1: COMPUTE HOST (1U / 2U / INDIVIDUAL SEATED 4U BLADE B1..B8)
        // =====================================================================
        private void RenderComputeHost(in MsrTabletDiagTarget target, int pageIndex)
        {
            bool isBlade = target.BladeRef != null;
            MsrRack12U rack = target.RackRef;
            long hostRefId = isBlade ? target.BladeRef.ReferenceId : target.UnitRef.ReferenceId;
            string typeTag = isBlade
                ? $"BLADE {target.BladeRef.BladeTypeCode}"
                : (target.UnitRef.SpanUnits <= 1 ? "1U COMPUTE" : "2U COMPUTE");
            string rawName = isBlade ? target.BladeRef.HostDisplayName : target.UnitRef.DisplayName;
            string groupRaw = isBlade ? target.BladeRef.GroupName : target.UnitRef.GroupName;
            string cleanGrp = MsrServerGroups.SanitizeGroupName(groupRaw);

            ResolveRackAndUnitStatus(rack, hostRefId, out bool online, out bool halted,
                out string statusTxt, out Color statusBg, out Color statusCol, out float perfScale);
            if (!isBlade && target.UnitRef is IMsrComputeHost && target.UnitRef.IsBeingDestroyed)
                statusTxt = "REMOVED";

            bool located = MsrLocateBeacon.IsTargetUnit(hostRefId) || (rack != null && MsrLocateBeacon.IsTargetRack(rack.ReferenceId));
            Color stripeCol = located && MsrLocateBeacon.IsBlinkPhaseOn ? MsrUiTheme.AccentOrange : MsrUiTheme.UnitComputeAccent;
            SetChrome(typeTag, MsrUiTheme.AccentCyanDark, MsrUiTheme.UnitComputeAccent,
                rawName, located ? "LOCATE" : statusTxt, statusBg, statusCol, stripeCol);

            // Location & Cluster sub-header
            long scopeId = rack != null ? MsrHypervisorEngine.GetNetworkScopeId(rack) : 0L;
            string rackName = rack != null ? rack.DisplayName : "Unmounted";
            string slotTag;
            if (isBlade && target.ParentEnclosure != null)
            {
                int encU = ResolveUnitBottomU(target.ParentEnclosure);
                slotTag = $"{rackName} · U{encU + 1:D2}–U{encU + 4:D2} · B{target.BladeBayIndex + 1}";
            }
            else
            {
                int u0 = ResolveUnitBottomU(target.UnitRef);
                slotTag = target.UnitRef.SpanUnits >= 2
                    ? $"{rackName} · U{u0 + 1:D2}–U{u0 + target.UnitRef.SpanUnits:D2}"
                    : $"{rackName} · U{u0 + 1:D2}";
            }

            string clusterTag;
            if (string.IsNullOrEmpty(cleanGrp))
            {
                clusterTag = "Unassigned";
            }
            else
            {
                bool haOn = MsrHypervisorEngine.GetClusterHaPolicy(scopeId, cleanGrp) == MsrClusterHaPolicy.AutoQuorum;
                bool drsOn = MsrHypervisorEngine.GetClusterDrsMode(scopeId, cleanGrp) == MsrClusterDrsMode.AutoLatencyAware;
                clusterTag = $"[{cleanGrp}{(haOn ? " HA" : "")}{(drsOn ? " DRS" : "")}]";
            }
            ApplyHoldSubHeader(in target, $"{slotTag}  |  {clusterTag}");

            MsrUnitCapacity cap = isBlade
                ? MsrHardwareSpecs.ComputeBladeCapacity(target.BladeRef)
                : MsrHardwareSpecs.ComputeUnitCapacity(target.UnitRef);
            int ovc = string.IsNullOrEmpty(cleanGrp) ? 2 : MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, cleanGrp);
            MsrHostVmStats vmStats = MsrConsoleFormatters.GetHostVmStats(hostRefId);

            if (pageIndex == 0)
            {
                // Bar 1: CPU + Delay + vCPU
                float poolCpuGhz = (cap.CpuMhz * (online && !halted ? perfScale : 1f)) / 1000f;
                float liveCpuGhz = (online && !halted ? vmStats.LiveCpuMhz : 0f) / 1000f;
                int maxVcpu = cap.CpuCores * ovc;
                float cpuFrac = poolCpuGhz > 0.01f ? liveCpuGhz / poolCpuGhz : 0f;
                string cpuMid = cap.CpuCores > 0
                    ? $"{liveCpuGhz:F1}/{poolCpuGhz:F1} GHz ({cpuFrac * 100f:F0}%)"
                    : "No CPU Socket Populated";
                Color cpuCol = GetDelayColor(vmStats.HostCpuDelayMs, cap.CpuCores > 0);
                string cpuRight = cap.CpuCores > 0
                    ? $"{vmStats.HostCpuDelayMs:F0}ms · {vmStats.AllocVcpu}/{maxVcpu}v"
                    : "NO CPU";
                SetVitalRow(ref _vitalRows[0], "CPU", cpuMid, cpuRight, cpuFrac, cpuCol);

                // Bar 2: ECC RAM (1:1)
                float ramFrac = cap.RamGb > 0 ? (float)vmStats.AllocRamGb / cap.RamGb : 0f;
                string ramMid = cap.RamGb > 0
                    ? $"{vmStats.AllocRamGb}/{cap.RamGb} GB ({ramFrac * 100f:F0}%)"
                    : "No ECC RAM Populated";
                Color ramCol = ramFrac >= 0.92f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan;
                SetVitalRow(ref _vitalRows[1], "ECC RAM", ramMid, $"Live {vmStats.LiveRamGb:F0} GB", ramFrac, cap.RamGb > 0 ? ramCol : MsrUiTheme.StatusErr);

                // Bar 3: GPU (or Host Load fallback)
                if (cap.GpuCores > 0)
                {
                    float poolGpuGhz = (cap.GpuMhz * (online && !halted ? perfScale : 1f)) / 1000f;
                    float liveGpuGhz = (online && !halted ? vmStats.LiveGpuMhz : 0f) / 1000f;
                    float gpuFrac = poolGpuGhz > 0.01f ? liveGpuGhz / poolGpuGhz : 0f;
                    Color gpuCol = GetDelayColor(vmStats.HostGpuDelayMs, true);
                    SetVitalRow(ref _vitalRows[2], "GPU",
                        $"{liveGpuGhz:F1}/{poolGpuGhz:F1} GHz · {vmStats.AllocGpuVramGb}/{cap.GpuVramGb}G",
                        $"{vmStats.HostGpuDelayMs:F0}ms", gpuFrac, gpuCol);
                }
                else
                {
                    SetVitalRow(ref _vitalRows[2], "GPU", "No GPU Installed — CPU / RAM Compute Node",
                        $"Host Load {vmStats.UnitLoad * 100f:F0}%", vmStats.UnitLoad, MsrUiTheme.TextMuted);
                }

                // Bar 4: Power & Rack Thermal
                float uLoad = (online && !halted) ? vmStats.UnitLoad : 0f;
                float estWatts = (rack != null && !rack.IsEffectivelyPowered)
                    ? 0f
                    : Mathf.Lerp(cap.IdleWatts, cap.PeakLoadWatts, Mathf.Clamp01(uLoad));
                float rackTemp = rack != null ? rack.Thermal.ChassisTempC : 20f;
                float rackKpa = rack != null ? rack.Thermal.AmbientPressureKpa : 0f;
                float pwrFrac = cap.PeakLoadWatts > 1f ? estWatts / cap.PeakLoadWatts : 0f;
                Color thmCol = halted ? MsrUiTheme.StatusErr
                             : perfScale < 0.99f ? MsrUiTheme.StatusWarn
                             : MsrUiTheme.StatusOk;
                string thmRight = perfScale < 0.99f && online && !halted
                    ? $"{rackTemp:F1}C · Perf {perfScale * 100f:F0}%"
                    : $"{rackTemp:F1}C · {rackKpa:F0} kPa";
                SetVitalRow(ref _vitalRows[3], "POWER",
                    $"{estWatts:F0}/{cap.PeakLoadWatts:F0} W ({(rack != null ? MsrHardwareSpecs.FormatPower(rack.Thermal.CurrentWatts) : "--")} Rack)",
                    thmRight, pwrFrac, thmCol);

                // Root-cause summary box
                int rdWorkerCount = 0;
                for (int ri = 0; ri < MsrHypervisorContext.ActiveRdVms.Count; ri++)
                {
                    var rdE = MsrHypervisorContext.ActiveRdVms[ri];
                    if (rdE?.Vm != null && rdE.Vm.HostComputeRefId == hostRefId)
                        rdWorkerCount++;
                }
                int custVmCnt = Math.Max(0, vmStats.VmCount - rdWorkerCount);
                string wlSummary = rdWorkerCount > 0
                    ? $"Hosted: {custVmCnt} Customer VM{(custVmCnt == 1 ? "" : "s")} + {rdWorkerCount} R&D Lab VM{(rdWorkerCount == 1 ? "" : "s")}"
                    : $"Hosted: {custVmCnt} Customer VM{(custVmCnt == 1 ? "" : "s")} · OVC {ovc}:1";

                DiagnoseComputeHostFault(rack, hostRefId, cleanGrp, in cap, in vmStats, online, halted, perfScale,
                    out string diagMsg, out Color diagCol, out Color boxBg);
                SetFaultBox(boxBg, wlSummary, MsrUiTheme.TextPrimary, diagMsg, diagCol);
            }
            else if (pageIndex == 1)
            {
                List<MsrVmInstance> vms = vmStats.HostedVms;
                int vmTotal = vms != null ? vms.Count : 0;
                SetText(_workloadsHeaderLeft, $"HOSTED WORKLOADS ({vmTotal})", MsrUiTheme.AccentOrange);
                SetText(_workloadsHeaderRight,
                    cap.CpuCores > 0 ? $"Pool {cap.CpuMhz / 1000f:F1} GHz · {ovc}:1" : "No CPU",
                    MsrUiTheme.TextSecondary);

                bool hasOverflow = vmTotal > MaxListRows;
                int directRows = hasOverflow ? (MaxListRows - 1) : Math.Min(vmTotal, MaxListRows);
                for (int r = 0; r < MaxListRows; r++)
                {
                    if (r < directRows)
                    {
                        MsrVmInstance vm = vms[r];
                        MsrHypervisorEngine.MsrRdVmEntry rdEntry = null;
                        for (int ri = 0; ri < MsrHypervisorContext.ActiveRdVms.Count; ri++)
                        {
                            var cand = MsrHypervisorContext.ActiveRdVms[ri];
                            if (cand != null && ReferenceEquals(cand.Vm, vm))
                            {
                                rdEntry = cand;
                                break;
                            }
                        }
                        if (rdEntry != null)
                        {
                            string roleTag = rdEntry.IsTransferWorker ? "Transfer" : (rdEntry.IsSweepWorker ? "Sweep" : "Core");
                            string rdFlags = (vm.IsCpuClockCapped || vm.IsGpuClockCapped) ? " [CAP]" : string.Empty;
                            SetCompactRow(ref _workloadRows[r], true, MsrUiTheme.AccentCyan,
                                $"[R&D] {vm.Name}",
                                $"{rdEntry.ProjectTitle} ({roleTag})",
                                $"{vm.LiveCpuMhz / 1000f:F1}G · {vm.EffectiveDelayMs:F0}ms{rdFlags}",
                                MsrUiTheme.AccentCyan);
                        }
                        else
                        {
                            MsrActiveContract ownerCon = FindOwnerContractForVm(vm);
                            string arch = ownerCon != null ? MsrComputePhysics.GetArchetypeShortTag(ownerCon.Archetype) : "VM";
                            string ownerStr = ownerCon != null ? ownerCon.Title : "Contract Workload";
                            string flags = vm.IsMaintenanceParked ? "DRAIN"
                                         : (vm.IsCpuClockCapped || vm.IsGpuClockCapped) ? "CAP"
                                         : (vm.IsHostPinned ? "PIN" : "");
                            Color rowCol = (vm.Status == MsrVmStatus.Offline || vm.EffectiveDelayMs > 28f) ? MsrUiTheme.StatusErr
                                         : (vm.Status == MsrVmStatus.Degraded || vm.EffectiveDelayMs > 15f || vm.IsCpuClockCapped) ? MsrUiTheme.StatusWarn
                                         : MsrUiTheme.StatusOk;
                            string rightStr = string.IsNullOrEmpty(flags)
                                ? $"{vm.LiveCpuMhz / 1000f:F1}G · {vm.EffectiveDelayMs:F0}ms"
                                : $"{vm.LiveCpuMhz / 1000f:F1}G · {vm.EffectiveDelayMs:F0}ms [{flags}]";
                            SetCompactRow(ref _workloadRows[r], true, rowCol,
                                $"[{arch}] {vm.Name}", ownerStr, rightStr, rowCol);
                        }
                    }
                    else if (hasOverflow && r == MaxListRows - 1)
                    {
                        int extra = vmTotal - directRows;
                        int deg = 0;
                        for (int k = directRows; k < vmTotal; k++)
                            if (vms[k].Status != MsrVmStatus.Running) deg++;
                        Color sumCol = deg > 0 ? MsrUiTheme.StatusWarn : MsrUiTheme.TextSecondary;
                        SetCompactRow(ref _workloadRows[r], true, sumCol,
                            $"+ {extra} more VM(s)",
                            deg > 0 ? $"{deg} degraded / offline in overflow" : "All overflow VMs healthy",
                            $"Total {vmTotal} VMs", sumCol);
                    }
                    else
                    {
                        if (vmTotal == 0 && r == 0)
                        {
                            string emptyNote = string.IsNullOrEmpty(cleanGrp)
                                ? "Assign to an MSR-VE Cluster in Console to host workloads"
                                : (MsrHypervisorEngine.GetHostMaintenanceState(hostRefId) != MsrHostMaintenanceState.Active
                                    ? "Maintenance Mode — Host drained of VMs"
                                    : "Idle Host — Free headroom for incoming contracts / DRS");
                            SetCompactRow(ref _workloadRows[r], true, MsrUiTheme.TextMuted,
                                "No Active VMs", emptyNote, "0 / " + (cap.CpuCores * ovc) + " vCPU", MsrUiTheme.TextMuted);
                        }
                        else
                        {
                            SetCompactRow(ref _workloadRows[r], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
                        }
                    }
                }
            }
            else
            {
                RenderComputeHardwarePage(
                    title: isBlade ? $"BLADE {target.BladeRef.BladeTypeCode} SOCKETS ({target.BladeRef.ComponentSlotCount})" : $"SERVER SOCKETS ({GetComputeTotalSockets(target.UnitRef)})",
                    rightSummary: $"{cap.CpuCores}C · {cap.RamGb}G RAM · {cap.GpuCores}G",
                    hashes: isBlade ? target.BladeRef.GetReadOnlyNormalizedHashes() : null,
                    computeUnit: isBlade ? null : target.UnitRef as MsrComputeServer,
                    cpuSlots: isBlade ? target.BladeRef.CpuSlotCount : ((target.UnitRef as MsrComputeServer)?.CpuSlotCount ?? 2),
                    ramSlots: isBlade ? target.BladeRef.RamSlotCount : ((target.UnitRef as MsrComputeServer)?.RamSlotCount ?? 8),
                    gpuSlots: isBlade ? target.BladeRef.GpuSlotCount : ((target.UnitRef as MsrComputeServer)?.GpuSlotCount ?? 4));
            }
        }

        // =====================================================================
        // TARGET 2: 4U TWIN-NODE BLADE ENCLOSURE (MIDPLANE AGGREGATE)
        // =====================================================================
        private void RenderBladeEnclosure(in MsrTabletDiagTarget target, int pageIndex)
        {
            MsrBladeChassis4U enc = target.UnitRef as MsrBladeChassis4U;
            MsrRack12U rack = target.RackRef;
            ResolveRackAndUnitStatus(rack, enc.ReferenceId, out bool online, out bool halted,
                out string statusTxt, out Color statusBg, out Color statusCol, out float perfScale);
            bool located = MsrLocateBeacon.IsTargetUnit(enc.ReferenceId) || (rack != null && MsrLocateBeacon.IsTargetRack(rack.ReferenceId));
            Color stripeCol = located && MsrLocateBeacon.IsBlinkPhaseOn ? MsrUiTheme.AccentOrange : MsrUiTheme.UnitComputeAccent;
            SetChrome("4U CHASSIS", MsrUiTheme.AccentCyanDark, MsrUiTheme.UnitComputeAccent,
                enc.DisplayName, located ? "LOCATE" : statusTxt, statusBg, statusCol, stripeCol);

            int u0 = ResolveUnitBottomU(enc);
            string rackName = rack != null ? rack.DisplayName : "Unmounted";
            int seated = enc.SeatedHostCount;
            ApplyHoldSubHeader(in target, $"{rackName} · U{u0 + 1:D2}–U{u0 + 4:D2}  |  Seated {seated}/8 Blades · 4 LAN Ports");

            MsrUnitCapacity cap = MsrHardwareSpecs.ComputeUnitCapacity(enc);
            float sumLiveCpu = 0f, sumLiveGpu = 0f, sumLiveRam = 0f, worstDelay = 0f;
            int totalVms = 0, allocVcpu = 0, maxVcpu = 0, allocRam = 0, maintCount = 0;
            long scopeId = rack != null ? MsrHypervisorEngine.GetNetworkScopeId(rack) : 0L;

            for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
            {
                MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                if (blade == null || blade.IsBeingDestroyed) continue;
                MsrUnitCapacity bc = MsrHardwareSpecs.ComputeBladeCapacity(blade);
                string bg = MsrServerGroups.SanitizeGroupName(blade.GroupName);
                int bOvc = string.IsNullOrEmpty(bg) ? 2 : MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, bg);
                maxVcpu += bc.CpuCores * bOvc;

                MsrHostVmStats st = MsrConsoleFormatters.GetHostVmStats(blade.ReferenceId);
                totalVms += st.VmCount;
                allocVcpu += st.AllocVcpu;
                allocRam += st.AllocRamGb;
                sumLiveCpu += st.LiveCpuMhz;
                sumLiveGpu += st.LiveGpuMhz;
                sumLiveRam += st.LiveRamGb;
                if (st.HostCpuDelayMs > worstDelay) worstDelay = st.HostCpuDelayMs;
                if (st.HostGpuDelayMs > worstDelay) worstDelay = st.HostGpuDelayMs;
                if (MsrHypervisorEngine.GetHostMaintenanceState(blade.ReferenceId) != MsrHostMaintenanceState.Active)
                    maintCount++;
            }

            if (pageIndex == 0)
            {
                float bayFrac = (float)seated / MsrBladeChassis4U.BayCount;
                SetVitalRow(ref _vitalRows[0], "BAYS",
                    $"{seated} / {MsrBladeChassis4U.BayCount} Twin-Node Blades Seated",
                    $"Aim B1–B8 to inspect", bayFrac, seated > 0 ? MsrUiTheme.StatusOk : MsrUiTheme.StatusWarn);

                float poolCpuGhz = (cap.CpuMhz * (online && !halted ? perfScale : 1f)) / 1000f;
                float liveCpuGhz = (online && !halted ? sumLiveCpu : 0f) / 1000f;
                float cpuFrac = poolCpuGhz > 0.01f ? liveCpuGhz / poolCpuGhz : 0f;
                SetVitalRow(ref _vitalRows[1], "AGG CPU",
                    cap.CpuCores > 0 ? $"{liveCpuGhz:F1}/{poolCpuGhz:F1} GHz ({allocVcpu}/{maxVcpu} vCPU)" : "No CPUs in seated blades",
                    $"Peak {worstDelay:F0}ms", cpuFrac, GetDelayColor(worstDelay, cap.CpuCores > 0));

                float ramFrac = cap.RamGb > 0 ? (float)allocRam / cap.RamGb : 0f;
                SetVitalRow(ref _vitalRows[2], "AGG RAM",
                    cap.RamGb > 0 ? $"{allocRam}/{cap.RamGb} GB ECC ({ramFrac * 100f:F0}%)" : "0 GB ECC",
                    $"Live {sumLiveRam:F0} GB", ramFrac, MsrUiTheme.AccentCyan);

                float uLoad = (online && !halted) ? MsrHypervisorEngine.GetUnitLoad(enc.ReferenceId) : 0f;
                float estWatts = (online && !halted) ? Mathf.Lerp(cap.IdleWatts, cap.PeakLoadWatts, Mathf.Clamp01(uLoad)) : (online ? cap.IdleWatts : 0f);
                float pwrFrac = cap.PeakLoadWatts > 1f ? estWatts / cap.PeakLoadWatts : 0f;
                SetVitalRow(ref _vitalRows[3], "MIDPLANE",
                    $"{estWatts:F0}/{cap.PeakLoadWatts:F0} W · 4x LAN Uplink Ports",
                    rack != null ? $"{rack.Thermal.ChassisTempC:F1}C · {totalVms} VMs" : $"{totalVms} VMs",
                    pwrFrac, halted ? MsrUiTheme.StatusErr : MsrUiTheme.AccentOrange);

                // Quick B1..B8 summary in FaultBox
                string line1 = $"Enclosure Totals: {totalVms} VMs · {cap.CpuCores} pCPU · {cap.RamGb}G RAM · {cap.GpuCores} pGPU";
                string line2 = halted
                    ? $"RACK HALTED ({statusTxt}) — All seated blades offline"
                    : maintCount > 0
                        ? $"Notice: {maintCount} blade(s) in Maintenance / Draining (Amber LED)"
                        : (worstDelay > 22f
                            ? $"Warning: Peak bay scheduling delay {worstDelay:F0} ms — Scroll to Page 2 to spot hot bay"
                            : "Midplane healthy — Scroll Page 2 for B1..B8 per-bay status, or aim directly at any bay");
                Color line2Col = halted ? MsrUiTheme.StatusErr : (worstDelay > 22f || maintCount > 0 ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk);
                SetFaultBox(halted ? MsrUiTheme.StatusErrBg : MsrUiTheme.BgPanel, line1, MsrUiTheme.TextPrimary, line2, line2Col);
            }
            else if (pageIndex == 1)
            {
                SetText(_workloadsHeaderLeft, $"BLADE BAYS B1–B8 ({seated}/8 SEATED)", MsrUiTheme.AccentOrange);
                SetText(_workloadsHeaderRight, $"{totalVms} Active VMs", MsrUiTheme.TextSecondary);

                for (int b = 0; b < MaxListRows; b++)
                {
                    MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                    if (blade == null || blade.IsBeingDestroyed)
                    {
                        SetCompactRow(ref _workloadRows[b], true, MsrUiTheme.TextMuted,
                            $"Bay B{b + 1}: — Empty —", "Insert S1 / H2 / G1 Compute Blade", "--", MsrUiTheme.TextMuted);
                        continue;
                    }

                    string bg = MsrServerGroups.SanitizeGroupName(blade.GroupName);
                    MsrHostVmStats st = MsrConsoleFormatters.GetHostVmStats(blade.ReferenceId);
                    MsrHostMaintenanceState mState = MsrHypervisorEngine.GetHostMaintenanceState(blade.ReferenceId);
                    float maxD = Mathf.Max(st.HostCpuDelayMs, st.HostGpuDelayMs);
                    Color bCol = mState != MsrHostMaintenanceState.Active ? MsrUiTheme.StatusWarn
                               : halted ? MsrUiTheme.StatusErr
                               : maxD > 22f ? MsrUiTheme.StatusErr
                               : maxD > 12f ? MsrUiTheme.StatusWarn
                               : MsrUiTheme.StatusOk;
                    string right = mState != MsrHostMaintenanceState.Active
                        ? (mState == MsrHostMaintenanceState.InMaintenance ? "MAINT" : "DRAINING")
                        : $"{st.VmCount} VM · {maxD:F0}ms";
                    SetCompactRow(ref _workloadRows[b], true, bCol,
                        $"B{b + 1} [{blade.BladeTypeCode}] {blade.HostDisplayName}",
                        string.IsNullOrEmpty(bg) ? "Unassigned" : bg,
                        right, bCol);
                }
            }
            else
            {
                SetText(_hardwareHeaderLeft, $"4U ENCLOSURE HARDWARE ({seated}/8 BAYS)", MsrUiTheme.AccentCyan);
                SetText(_hardwareHeaderRight, $"{cap.CpuCores}C · {cap.RamGb}G · {cap.GpuCores}G", MsrUiTheme.TextSecondary);

                for (int b = 0; b < MaxListRows; b++)
                {
                    MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                    if (blade == null || blade.IsBeingDestroyed)
                    {
                        SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.TextMuted, $"BAY B{b + 1}", "— Empty Blade Bay —", "Empty");
                        continue;
                    }
                    MsrUnitCapacity bc = MsrHardwareSpecs.ComputeBladeCapacity(blade);
                    Color col = blade.BladeKind == BladeModelKind.Heavy ? MsrUiTheme.Tier3Color
                              : blade.BladeKind == BladeModelKind.Gpu ? MsrUiTheme.AccentCyan
                              : MsrUiTheme.StatusOk;
                    string gpuTag = bc.GpuCores > 0 ? $" · {bc.GpuCores}G" : string.Empty;
                    SetHardwareRow(ref _hardwareRows[b], true, col, $"B{b + 1} [{blade.BladeTypeCode}]",
                        $"{bc.CpuCores} pCPU @ {bc.AvgCpuClockGhz:F1}GHz · {bc.RamGb}G ECC{gpuTag}",
                        MsrHardwareSpecs.FormatPower(bc.PeakLoadWatts));
                }
            }
        }

        // =====================================================================
        // TARGET 3: 2U ALL-FLASH STORAGE SERVER
        // =====================================================================
        private void RenderStorageServer(in MsrTabletDiagTarget target, int pageIndex)
        {
            MsrStorageServer stor = target.UnitRef as MsrStorageServer;
            MsrRack12U rack = target.RackRef;
            ResolveRackAndUnitStatus(rack, stor.ReferenceId, out bool online, out bool halted,
                out string statusTxt, out Color statusBg, out Color statusCol, out _);
            bool located = MsrLocateBeacon.IsTargetUnit(stor.ReferenceId) || (rack != null && MsrLocateBeacon.IsTargetRack(rack.ReferenceId));
            Color stripeCol = located && MsrLocateBeacon.IsBlinkPhaseOn ? MsrUiTheme.AccentOrange : MsrUiTheme.UnitStorageAccent;
            SetChrome("2U SAN", MsrUiTheme.StatusWarnBg, MsrUiTheme.UnitStorageAccent,
                stor.DisplayName, located ? "LOCATE" : statusTxt, statusBg, statusCol, stripeCol);

            int u0 = ResolveUnitBottomU(stor);
            string rackName = rack != null ? rack.DisplayName : "Unmounted";
            string cleanGrp = MsrServerGroups.SanitizeGroupName(stor.GroupName);
            long scopeId = rack != null ? MsrHypervisorEngine.GetNetworkScopeId(rack) : 0L;
            ApplyHoldSubHeader(in target, $"{rackName} · U{u0 + 1:D2}–U{u0 + 2:D2}  |  Cluster: {(string.IsNullOrEmpty(cleanGrp) ? "Unassigned" : cleanGrp)}");

            MsrUnitCapacity unitCap = MsrHardwareSpecs.ComputeUnitCapacity(stor);
            MsrStorageArrayState arr = MsrHypervisorEngine.GetStorageArrayState(stor.ReferenceId);
            string raidShort = arr != null ? MsrStorageArrayMath.FormatRaidModeShort(arr.Mode) : "Stripe";
            string arrHealthShort = arr != null ? MsrStorageArrayMath.FormatArrayHealthShort(arr.Health) : "OPTIMAL";
            int popSsds = 0;
            int healthySsds = 0;
            int warnSsds = 0;
            int failedSsds = 0;
            int worstPct = 100;
            if (stor.Slots != null)
            {
                int cnt = Math.Min(stor.Slots.Count, MsrStorageServer.DriveBayCount);
                for (int i = 0; i < cnt; i++)
                {
                    if (stor.Slots[i]?.Get() is MsrComponentItem d && d.Kind == MsrComponentKind.Drive)
                    {
                        popSsds++;
                        int pct = d.SmartHealthPct;
                        if (pct < worstPct) worstPct = pct;
                        if (d.IsDriveFailed) failedSsds++;
                        else if (d.IsDriveSmartWarn) warnSsds++;
                        else healthySsds++;
                    }
                }
            }

            // ZPool-scoped SAN utilization for this server's own zpool (excluding Maintenance shelves)
            string storPoolKey = arr != null ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName) : string.Empty;
            string storPoolDisp = string.IsNullOrEmpty(storPoolKey) ? MsrStorageArrayMath.DefaultPoolLabel : storPoolKey;
            CollectClusterStorageSummary(rack, cleanGrp, scopeId,
                out float clusterOnlineTb, out float clusterOnlineIo, out float clusterUsedTb, out float clusterLiveTb,
                out float clusterLiveIo, out float thinRatio, out bool sanFull, out bool sanHigh,
                filterPoolName: storPoolKey);
            float arrDelay = arr != null ? (arr.ArraySanIoDelayMs + arr.SanReplicationDelayMs) : 0f;
            float sanDelay = arrDelay > 0.05f
                ? arrDelay
                : (string.IsNullOrEmpty(cleanGrp) ? 0f : MsrHypervisorEngine.GetGroupSanIoDelayMs(scopeId, cleanGrp));

            if (pageIndex == 0)
            {
                float tbFrac = clusterOnlineTb > 0.01f ? clusterLiveTb / clusterOnlineTb : 0f;
                Color tbCol = sanFull ? MsrUiTheme.StatusErr : (sanHigh ? MsrUiTheme.StatusWarn : MsrUiTheme.UnitStorageAccent);
                string tbMid = clusterOnlineTb > 0.01f
                    ? $"{clusterLiveTb:F1}/{clusterOnlineTb:F1} TB Phys ({tbFrac * 100f:F0}%)"
                    : $"Local {unitCap.StorageTb:F0} TB (Assign to Cluster)";
                SetVitalRow(ref _vitalRows[0], "ZFS POOL", tbMid, $"Thin {MsrHypervisorEngine.FormatSanThinRatioShort(thinRatio)}", tbFrac, tbCol);

                float refIo = clusterOnlineIo > 0.01f ? clusterOnlineIo : unitCap.StorageThroughputGbps;
                float ioFrac = refIo > 0.01f ? clusterLiveIo / refIo : 0f;
                Color ioCol = sanDelay > 18f ? MsrUiTheme.StatusErr : (sanDelay > 8f ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk);
                SetVitalRow(ref _vitalRows[1], "DISK I/O",
                    $"{clusterLiveIo:F1}/{refIo:F1} GB/s ({unitCap.StorageThroughputGbps:F1} GB/s local)",
                    $"Wait +{sanDelay:F1}ms", ioFrac, ioCol);

                int activeSsds = Math.Max(0, popSsds - failedSsds);
                string ssdMid = (failedSsds > 0 && warnSsds > 0)
                    ? $"{healthySsds}/8 OK · {failedSsds}F {warnSsds}W"
                    : failedSsds > 0
                        ? $"{healthySsds}/8 OK · {failedSsds} FAIL"
                        : (warnSsds > 0
                            ? $"{healthySsds}/8 OK · {warnSsds} WARN ({worstPct}%)"
                            : $"{popSsds} / {MsrStorageServer.DriveBayCount} Front Hot-Swap Bays");
                Color ssdCol = failedSsds > 0 ? MsrUiTheme.StatusErr
                             : warnSsds > 0 ? MsrUiTheme.StatusWarn
                             : (popSsds > 0 ? MsrUiTheme.AccentCyan : MsrUiTheme.StatusWarn);
                SetVitalRow(ref _vitalRows[2], "SSD BAYS",
                    $"{raidShort} {arrHealthShort} · {ssdMid}",
                    $"{unitCap.StorageTb:F0} TB Usable", (float)activeSsds / MsrStorageServer.DriveBayCount,
                    (arr != null && arr.Health == MsrArrayHealth.Offline) ? MsrUiTheme.StatusErr
                    : (arr != null && arr.Health == MsrArrayHealth.Rebuilding) ? MsrUiTheme.AccentCyan
                    : (arr != null && arr.Health == MsrArrayHealth.Degraded) ? MsrUiTheme.StatusWarn
                    : ssdCol);

                int pwrFeedIdx = 0;
                if (rack != null)
                {
                    var buckets = MsrHypervisorNetworkTopology.LastBuckets;
                    for (int bi = 0; bi < buckets.Count; bi++)
                    {
                        if (buckets[bi].RackPowerFeedIndexByRackId.TryGetValue(rack.ReferenceId, out int fi))
                        {
                            pwrFeedIdx = fi;
                            break;
                        }
                    }
                }
                string pwrDomainStr = MsrStorageFaultDomain.FormatPowerFeedShort(pwrFeedIdx);

                float uLoad = (online && !halted) ? MsrHypervisorEngine.GetUnitLoad(stor.ReferenceId) : 0f;
                float estWatts = (online && !halted) ? Mathf.Lerp(unitCap.IdleWatts, unitCap.PeakLoadWatts, Mathf.Clamp01(uLoad)) : (online ? unitCap.IdleWatts : 0f);
                SetVitalRow(ref _vitalRows[3], "POWER",
                    $"{estWatts:F0}/{unitCap.PeakLoadWatts:F0} W · {pwrDomainStr}",
                    rack != null ? $"{rack.Thermal.ChassisTempC:F1}C · {rack.Thermal.AmbientPressureKpa:F0} kPa" : "--",
                    unitCap.PeakLoadWatts > 1f ? estWatts / unitCap.PeakLoadWatts : 0f,
                    halted ? MsrUiTheme.StatusErr : MsrUiTheme.StatusOk);

                MsrStoragePoolRedundancyMode poolRedMode = !string.IsNullOrEmpty(cleanGrp)
                    ? MsrHypervisorEngine.GetStoragePoolRedundancyMode(scopeId, cleanGrp, storPoolKey)
                    : MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                MsrZpoolReplicationState poolReplState = !string.IsNullOrEmpty(cleanGrp)
                    ? MsrHypervisorEngine.FindReplicationState(scopeId, cleanGrp, storPoolKey)
                    : null;
                bool isReplTarget = !string.IsNullOrEmpty(cleanGrp) && MsrHypervisorEngine.IsPoolReplicaTarget(scopeId, cleanGrp, storPoolKey);
                string redTag = poolRedMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs
                    ? $" · {MsrStorageHaMirrorMath.FormatRedundancyModeShort(poolRedMode)}"
                    : isReplTarget
                        ? " · BACKUP TARGET"
                        : (poolReplState != null
                            ? (poolReplState.IsPausedStale
                                ? " · REPLICA STALE"
                                : $" · REPL->{MsrStorageArrayMath.FormatPoolDisplayName(poolReplState.ReplicaPoolName)}")
                            : string.Empty);

                bool vdevOffline = arr != null && arr.Health == MsrArrayHealth.Offline;
                bool vdevFormatting = arr != null && arr.IsVdevFormatInit;
                bool vdevResilvering = arr != null && !vdevFormatting && (arr.Health == MsrArrayHealth.Rebuilding || arr.RebuildingBayIndex >= 0);
                bool vdevDegraded = arr != null && arr.Health == MsrArrayHealth.Degraded;
                bool replStale = poolReplState != null && poolReplState.IsPausedStale;
                string line1 = string.IsNullOrEmpty(cleanGrp)
                    ? $"Storage Server unassigned ({pwrDomainStr}) — Assign to an MSR-VE Cluster in Console"
                    : $"ZPool '{storPoolDisp}' ({cleanGrp}){redTag}: {clusterUsedTb:F1} TB / Max {clusterOnlineTb * thinRatio:F1} TB";
                string line2 = halted
                    ? $"FAULT: Rack Halted ({statusTxt}) — Storage pool offline"
                    : popSsds == 0
                        ? "No SSDs installed — Slide Enterprise SSDs into the 8 front bays"
                        : vdevOffline
                            ? $"CRITICAL: {raidShort} VDEV FAULTED — Exceeded fault tolerance! Replace SSDs & Resync"
                            : sanFull
                                ? "CRITICAL: ZPOOL FULL (100% Physical) — Growth & compaction stalled! Add SSDs"
                                : failedSsds > 0
                                    ? $"CRITICAL: {failedSsds} SSD{(failedSsds == 1 ? "" : "s")} FAILED (0% SMART) — Hot-swap & recycle!"
                                    : vdevFormatting
                                        ? $"INITIALIZING {raidShort} ({arr.RebuildProgress01 * 100f:F0}%) — Formatting VDEV (offline until 100%)"
                                        : vdevResilvering
                                            ? $"RESILVERING {raidShort} ({arr.RebuildProgress01 * 100f:F0}%) — Do not pull healthy member SSDs"
                                            : vdevDegraded
                                                ? $"WARNING: {raidShort} VDEV DEGRADED ({arr.ActiveLogicalFaults} fault) — Insert SSD or assign Hot Spare"
                                                : replStale
                                                    ? $"WARNING: ZFS REPLICA STALE ({poolReplState.SecondsSinceLastSnapshot:F0}s) — Check backup pool capacity/power"
                                                    : warnSsds > 0
                                                        ? $"WARNING: {warnSsds} SSD{(warnSsds == 1 ? "" : "s")} SMART WARN (worst {worstPct}%) — Replace soon"
                                                        : sanHigh
                                                            ? "WARNING: COW >80% SLACK — Add 2U VDEV to zpool"
                                                            : (sanDelay > 12f
                                                                ? $"ZFS I/O CONTENTION (+{sanDelay:F1} ms) — Add VDEVs or upgrade SSDs"
                                                                : $"Nominal OpenZFS 2U VDEV · Fault Domain {pwrDomainStr}");
                Color line2Col = (halted || vdevOffline || sanFull || popSsds == 0 || failedSsds > 0) ? MsrUiTheme.StatusErr
                               : (vdevFormatting || vdevResilvering) ? MsrUiTheme.AccentCyan
                               : (vdevDegraded || replStale || sanHigh || warnSsds > 0 || sanDelay > 12f) ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk;
                SetFaultBox((halted || vdevOffline || sanFull || failedSsds > 0) ? MsrUiTheme.StatusErrBg : MsrUiTheme.BgPanel, line1, MsrUiTheme.TextPrimary, line2, line2Col);
            }
            else if (pageIndex == 1)
            {
                CollectContractsForGroup(rack, cleanGrp, _contractScratch);
                MsrGroupRdTelemetry rdTel = default;
                bool hasRd = !string.IsNullOrEmpty(cleanGrp) && MsrResearchEngine.TryGetGroupTelemetry(scopeId, cleanGrp, out rdTel);
                float rdTb = !string.IsNullOrEmpty(cleanGrp) ? MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, cleanGrp) : 0f;

                // Determine R&D share in this specific zpool
                float rdPoolShare = 0f;
                string rdScopedKey = !string.IsNullOrEmpty(cleanGrp) ? MsrHypervisorContext.MakeScopedGroupKey(scopeId, cleanGrp) : null;
                if (!string.IsNullOrEmpty(rdScopedKey) &&
                    MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(rdScopedKey, out var rdExts) &&
                    rdExts != null && rdExts.Count > 0)
                {
                    for (int ei = 0; ei < rdExts.Count; ei++)
                    {
                        MsrStorageArrayState eArr = MsrHypervisorEngine.GetStorageArrayState(rdExts[ei].StorageRefId);
                        string ePool = eArr != null ? MsrStorageArrayMath.SanitizePoolName(eArr.PoolName) : string.Empty;
                        if (string.Equals(ePool, storPoolKey, StringComparison.OrdinalIgnoreCase))
                            rdPoolShare += rdExts[ei].ShareWeight;
                    }
                }
                else if (hasRd && (rdTel.RdEnabled || rdTb > 0.01f))
                {
                    string rdPref = MsrStorageArrayMath.SanitizePoolName(MsrHypervisorEngine.GetGroupRdStoragePool(scopeId, cleanGrp));
                    if (string.Equals(rdPref, storPoolKey, StringComparison.OrdinalIgnoreCase))
                        rdPoolShare = 1f;
                }
                bool rdInPool = rdPoolShare > 0.001f && (rdTb > 0.01f || (hasRd && rdTel.RdEnabled));

                int poolConCount = 0;
                int row = 0;
                for (int i = 0; i < _contractScratch.Count; i++)
                {
                    MsrActiveContract c = _contractScratch[i];
                    float poolShare = 0f;
                    if (c.VolumeExtents != null && c.VolumeExtents.Count > 0)
                    {
                        for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                        {
                            MsrStorageArrayState eArr = MsrHypervisorEngine.GetStorageArrayState(c.VolumeExtents[ei].StorageRefId);
                            string ePool = eArr != null
                                ? MsrStorageArrayMath.SanitizePoolName(eArr.PoolName)
                                : MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool);
                            if (string.Equals(ePool, storPoolKey, StringComparison.OrdinalIgnoreCase))
                                poolShare += c.VolumeExtents[ei].ShareWeight;
                        }
                    }
                    else
                    {
                        string cPref = MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool);
                        if (string.Equals(cPref, storPoolKey, StringComparison.OrdinalIgnoreCase))
                            poolShare = 1f;
                    }
                    if (poolShare <= 0.001f) continue;

                    poolConCount++;
                    if (row < MaxListRows)
                    {
                        Color col = c.IsSlaPayoutSuspended ? MsrUiTheme.StatusErr : MsrUiTheme.StatusOk;
                        float shareClamp = Mathf.Clamp01(poolShare);
                        SetCompactRow(ref _workloadRows[row], true, col,
                            c.Title, $"VLAN {c.VlanId} · {c.Vms.Count} VM{(c.Vms.Count == 1 ? "" : "s")}",
                            $"{c.TotalLiveStorageTb * shareClamp:F1} TB · {c.TotalLiveStorageIoGbps * shareClamp:F1} GB/s", col);
                        row++;
                    }
                }
                if (rdInPool && row < MaxListRows)
                {
                    SetCompactRow(ref _workloadRows[row], true, MsrUiTheme.AccentCyan,
                        "[R&D] Research Scratch",
                        $"ZPool '{storPoolDisp}' ({cleanGrp})",
                        $"{rdTb * Mathf.Clamp01(rdPoolShare):F1} TB", MsrUiTheme.AccentCyan);
                    row++;
                }

                int totalVols = poolConCount + (rdInPool ? 1 : 0);
                SetText(_workloadsHeaderLeft, $"ZPOOL '{storPoolDisp}' VOLUMES ({totalVols})", MsrUiTheme.UnitStorageAccent);
                SetText(_workloadsHeaderRight, $"Live {clusterLiveTb:F1} TB · {clusterLiveIo:F1} GB/s", MsrUiTheme.TextSecondary);

                if (row == 0)
                {
                    SetCompactRow(ref _workloadRows[0], true, MsrUiTheme.TextMuted,
                        "No SAN Volumes Stored",
                        string.IsNullOrEmpty(cleanGrp) ? "Unassigned Storage Server" : $"ZPool '{storPoolDisp}' has 0 ZVOLs",
                        $"{unitCap.StorageTb:F0} TB Free", MsrUiTheme.TextMuted);
                    row = 1;
                }
                for (; row < MaxListRows; row++)
                    SetCompactRow(ref _workloadRows[row], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
            }
            else
            {
                string bayHdr = (failedSsds > 0 && warnSsds > 0)
                    ? $"NVMe BAYS ({healthySsds}/8 OK · {failedSsds}F {warnSsds}W)"
                    : failedSsds > 0
                        ? $"NVMe BAYS ({healthySsds}/8 OK · {failedSsds} FAIL)"
                        : (warnSsds > 0
                            ? $"NVMe BAYS ({healthySsds}/8 OK · {warnSsds} WARN)"
                            : $"HOT-SWAP NVMe BAYS ({popSsds}/8 POPULATED)");
                SetText(_hardwareHeaderLeft, bayHdr, failedSsds > 0 ? MsrUiTheme.StatusErr : (warnSsds > 0 ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan));
                SetText(_hardwareHeaderRight, $"{unitCap.StorageTb:F0} TB · {unitCap.StorageThroughputGbps:F1} GB/s", MsrUiTheme.TextSecondary);

                for (int b = 0; b < MaxListRows; b++)
                {
                    DynamicThing item = (stor.Slots != null && b < stor.Slots.Count) ? stor.Slots[b]?.Get() : null;
                    if (item is MsrComponentItem drive && drive.Kind == MsrComponentKind.Drive)
                    {
                        MsrDriveSpec ds = MsrHardwareSpecs.GetDrive(drive.Tier);
                        int pct = drive.SmartHealthPct;
                        MsrBayRole bRole = arr != null ? arr.BayRoles[b] : (drive.IsDriveFailed ? MsrBayRole.Failed : MsrBayRole.Data);
                        string roleTag = MsrStorageArrayMath.FormatBayRoleShort(bRole);
                        if (bRole == MsrBayRole.EvictedFailed)
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.StatusErr,
                                $"B{b + 1} EVICT", $"[T{drive.Tier}] Evicted 0% — Recycle",
                                "0 TB · 0.0 GB/s");
                        }
                        else if (drive.IsDriveFailed)
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.StatusErr,
                                $"B{b + 1} FAIL", $"[T{drive.Tier}] FAILED 0% — Recycle",
                                "0 TB · 0.0 GB/s");
                        }
                        else if (bRole == MsrBayRole.Rebuilding)
                        {
                            float rp = arr != null ? arr.RebuildProgress01 * 100f : 0f;
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.AccentCyan,
                                $"B{b + 1} REBLD", $"[T{drive.Tier}] Rebuilding {rp:F0}%",
                                $"{ds.CapacityTb:F0} TB · {pct}%");
                        }
                        else if (bRole == MsrBayRole.HotSpare)
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.TextSecondary,
                                $"B{b + 1} SPARE", $"[T{drive.Tier}] Hot Spare (Standby)",
                                $"{ds.CapacityTb:F0} TB · {pct}%");
                        }
                        else if (drive.IsDriveSmartWarn)
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.StatusWarn,
                                $"B{b + 1} {roleTag}", $"[T{drive.Tier}] SMART {pct}% WARN",
                                $"{ds.CapacityTb:F0} TB · {pct}%");
                        }
                        else
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.GetTierColor(drive.Tier),
                                $"B{b + 1} {roleTag}", $"[T{drive.Tier}] Enterprise SSD",
                                $"{ds.CapacityTb:F0} TB · {pct}%");
                        }
                    }
                    else
                    {
                        SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.TextMuted,
                            $"SSD {b + 1}", "— Empty Drive Bay —", "Empty");
                    }
                }
            }
        }

        // =====================================================================
        // TARGET 4: NETWORK CHASSIS & ENTERPRISE NETWORK APPLIANCES
        // =====================================================================
        private void RenderNetworkChassis(in MsrTabletDiagTarget target, int pageIndex)
        {
            MsrRackUnit net = target.UnitRef;
            if (net == null) return;
            MsrRack12U rack = target.RackRef;
            ResolveRackAndUnitStatus(rack, net.ReferenceId, out bool online, out bool halted,
                out string statusTxt, out Color statusBg, out Color statusCol, out _);
            bool located = MsrLocateBeacon.IsTargetUnit(net.ReferenceId) || (rack != null && MsrLocateBeacon.IsTargetRack(rack.ReferenceId));
            Color stripeCol = located && MsrLocateBeacon.IsBlinkPhaseOn ? MsrUiTheme.AccentOrange : MsrUiTheme.UnitNetworkAccent;
            string typeTag = net is MsrAccessSwitch ? "1U ACC"
                           : net is MsrCoreSwitch ? "2U CORE"
                           : net is MsrWanRouter ? "1U WAN"
                           : net is MsrFirewallAppliance ? "1U FW"
                           : "1U NET";
            SetChrome(typeTag, MsrUiTheme.StatusOkBg, MsrUiTheme.UnitNetworkAccent,
                net.DisplayName, located ? "LOCATE" : statusTxt, statusBg, statusCol, stripeCol);

            int u0 = ResolveUnitBottomU(net);
            string rackName = rack != null ? rack.DisplayName : "Unmounted";
            CollectCableNetworkSummary(rack,
                out int managedSrv, out int lanMaxSrv, out float lanGbps,
                out float wanGbps, out int bestWanTier, out int bestWanLat,
                out MsrSecurityLevel secLevel, out IMsrFirewallEndpoint primaryFw, out bool bridgedBroken,
                out float liveLanGbps, out float liveWanGbps, out int activeXfers, out bool primaryFwOnline);
            string fwName = primaryFw != null ? MsrFirewallModuleItem.SanitizeNetworkId(primaryFw.MgmtNetworkId) : "Shared Net";
            ApplyHoldSubHeader(in target, $"{rackName} · U{u0 + 1:D2}  |  {fwName} · {MsrHardwareSpecs.FormatSecurityLevelShort(secLevel)}");

            MsrUnitCapacity unitCap = MsrHardwareSpecs.ComputeUnitCapacity(net);
            CollectTunnelsForNetwork(_tunnelScratch);

            if (pageIndex == 0)
            {
                bool lanOver = managedSrv > 0 && (lanMaxSrv == 0 || managedSrv > lanMaxSrv);
                float lanFrac = lanMaxSrv > 0 ? (float)managedSrv / lanMaxSrv : (managedSrv > 0 ? 1f : 0f);
                string lanRight = net is MsrCoreSwitch
                    ? $"+{unitCap.CoreTrunkPorts} Trunks · {unitCap.CoreBackplaneGbps:F0}G"
                    : lanOver ? "OVER CAPACITY" : $"+{unitCap.LanMaxServers} Srv Local";
                SetVitalRow(ref _vitalRows[0], net is MsrCoreSwitch ? "CORE" : "LAN",
                    $"{managedSrv}/{lanMaxSrv} Servers · Live {liveLanGbps:F1}/{lanGbps:F0} Gbps",
                    lanRight,
                    lanFrac, lanOver ? MsrUiTheme.StatusErr : MsrUiTheme.UnitNetworkAccent);

                float wanFrac = wanGbps > 0.01f ? liveWanGbps / wanGbps : 0f;
                string wanMid = wanGbps > 0.01f
                    ? $"{liveWanGbps:F1}/{wanGbps:F1} Gbps External Uplink"
                    : "No Online WAN Uplink on Network";
                string wanRight = bestWanTier > 0 ? $"T{bestWanTier} ({bestWanLat}ms)" : "NO WAN";
                SetVitalRow(ref _vitalRows[1], "WAN", wanMid, wanRight, wanFrac,
                    wanGbps > 0.01f ? (wanFrac > 0.90f ? MsrUiTheme.StatusWarn : MsrUiTheme.AccentCyan) : MsrUiTheme.StatusWarn);

                if (net is MsrFirewallAppliance fwAppSelf && fwAppSelf.IsDedicated)
                {
                    bool dedL2 = fwAppSelf.HasPin && !fwAppSelf.WirelessEnabled;
                    Color dedCol = !fwAppSelf.HasAnyInstalledFirewallModule ? MsrUiTheme.StatusErr
                                 : dedL2 ? MsrUiTheme.StatusOk : MsrUiTheme.AccentCyan;
                    string dedState = fwAppSelf.BoundContractId > 0 ? $"Bound #{fwAppSelf.BoundContractId}" : "Dedicated Idle";
                    SetVitalRow(ref _vitalRows[2], "ENCLAVE",
                        $"{dedState} · {unitCap.FirewallInspectedGbps:F0}G DPI · PIN {(fwAppSelf.HasPin ? "ON" : "OFF")}",
                        dedL2 ? "L2 HARD" : (fwAppSelf.HasPin ? "L1 PIN" : "OPEN"),
                        fwAppSelf.HasAnyInstalledFirewallModule ? (dedL2 ? 1f : 0.65f) : 0.1f, dedCol);
                }
                else
                {
                    Color secCol = secLevel == MsrSecurityLevel.HardenedBlackBox ? MsrUiTheme.StatusOk
                                 : bridgedBroken ? MsrUiTheme.StatusErr
                                 : primaryFw != null ? MsrUiTheme.AccentCyan : MsrUiTheme.StatusWarn;
                    string secMid = primaryFw != null
                        ? $"{MsrHardwareSpecs.FormatSecurityLevelShort(secLevel)} · ID '{fwName}' · PIN {(primaryFw.HasPin ? "ON" : "OFF")}"
                        : "L0 Unprotected — No Firewall on Network";
                    SetVitalRow(ref _vitalRows[2], "SECURITY", secMid,
                        $"{_tunnelScratch.Count} Tunnel{(_tunnelScratch.Count == 1 ? "" : "s")}",
                        primaryFw != null ? (secLevel == MsrSecurityLevel.HardenedBlackBox ? 1f : 0.65f) : 0.1f, secCol);
                }

                float uLoad = (online && !halted) ? MsrHypervisorEngine.GetUnitLoad(net.ReferenceId) : 0f;
                float estWatts = (online && !halted) ? Mathf.Lerp(unitCap.IdleWatts, unitCap.PeakLoadWatts, Mathf.Clamp01(uLoad)) : (online ? unitCap.IdleWatts : 0f);
                SetVitalRow(ref _vitalRows[3], "POWER",
                    $"{estWatts:F0}/{unitCap.PeakLoadWatts:F0} W",
                    rack != null ? $"{rack.Thermal.ChassisTempC:F1}C · {rack.Thermal.AmbientPressureKpa:F0} kPa" : "--",
                    unitCap.PeakLoadWatts > 1f ? estWatts / unitCap.PeakLoadWatts : 0f,
                    halted ? MsrUiTheme.StatusErr : MsrUiTheme.StatusOk);

                string line1 = $"Site Net: {_netRacksScratch.Count} Rack(s) · {_netFwScratch.Count} Shared FW · {activeXfers} Active WAN Transfer(s)";
                string line2 = halted
                    ? $"FAULT: Rack Halted ({statusTxt})"
                    : lanOver
                        ? $"FAULT: LAN OVER-SUBSCRIBED ({managedSrv}/{lanMaxSrv} servers) — Add Access Switches!"
                        : bridgedBroken
                            ? "WARNING: AIR-GAP BROKEN — Mixed Wireless / Unsecured Firewall on bridged cable!"
                            : (wanGbps <= 0.01f
                                ? "Notice: No WAN Uplink — Install a WAN Module to accept external contracts"
                                : "Nominal Spine / Edge Network Fabric");
                Color line2Col = (halted || lanOver || bridgedBroken) ? MsrUiTheme.StatusErr
                               : (wanGbps <= 0.01f ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk);
                SetFaultBox((halted || lanOver) ? MsrUiTheme.StatusErrBg : MsrUiTheme.BgPanel, line1, MsrUiTheme.TextPrimary, line2, line2Col);
            }
            else if (pageIndex == 1)
            {
                CollectContractsOnNetwork(rack, _contractScratch);
                SetText(_workloadsHeaderLeft, $"ACTIVE TRANSFERS & TUNNELS ({activeXfers} Xfer · {_tunnelScratch.Count} Tunnel)", MsrUiTheme.UnitNetworkAccent);
                SetText(_workloadsHeaderRight, $"WAN {liveWanGbps:F1}/{wanGbps:F0}G", MsrUiTheme.TextSecondary);

                int row = 0;
                for (int i = 0; i < _contractScratch.Count && row < 4; i++)
                {
                    MsrActiveContract c = _contractScratch[i];
                    if (c.Phase != MsrContractPhase.Downloading && c.Phase != MsrContractPhase.Uploading &&
                        c.Phase != MsrContractPhase.Migrating && (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                        continue;
                    string tag = c.Phase == MsrContractPhase.Downloading ? "DL"
                               : c.Phase == MsrContractPhase.Uploading ? "UP"
                               : c.Phase == MsrContractPhase.Migrating ? "MIG" : "EXIT";
                    float frac = c.Phase == MsrContractPhase.Migrating ? c.MigrationFraction : c.TransferFraction;
                    float rate = c.Phase == MsrContractPhase.Migrating ? c.LastMigrationRateGBps : c.LastTransferRateGBps;
                    SetCompactRow(ref _workloadRows[row], true, MsrUiTheme.AccentCyan,
                        $"[{tag}] {c.Title}",
                        c.Phase == MsrContractPhase.Migrating ? $"-> {c.MigratingToGroup}" : $"Cluster {c.GroupName}",
                        $"{frac * 100f:F0}% · {rate:F2} GB/s", MsrUiTheme.AccentCyan);
                    row++;
                }

                for (int t = 0; t < _tunnelScratch.Count && row < MaxListRows; t++)
                {
                    MsrSiteTunnelRecord rec = _tunnelScratch[t];
                    IMsrFirewallEndpoint localFw = null;
                    IMsrFirewallEndpoint peerFw = null;
                    long matchedLocalId = 0L;
                    long matchedPeerId = 0L;
                    for (int f = 0; f < _netFwScratch.Count; f++)
                    {
                        if (rec.Involves(_netFwScratch[f].FirewallRefId))
                        {
                            localFw = _netFwScratch[f];
                            matchedLocalId = localFw.FirewallRefId;
                            matchedPeerId = rec.GetPeerRefId(matchedLocalId);
                            peerFw = MsrSiteTunnelService.FindActiveEndpoint(matchedPeerId);
                            break;
                        }
                    }
                    MsrTunnelStatus tStat = MsrTunnelStatus.PausedFirewallOrWanDown;
                    string tReason = "Remote Firewall offline";
                    IMsrFirewallEndpoint activeLocal = primaryFw ?? localFw;
                    if (activeLocal != null && peerFw != null)
                    {
                        MsrRack12U peerRack = peerFw.GetParentRack();
                        if (peerRack != null && !peerRack.IsBeingDestroyed)
                        {
                            CollectPeerSecurityAndWan(peerRack, peerFw,
                                out IMsrFirewallEndpoint peerActive, out bool peerOnline, out MsrSecurityLevel peerSec, out bool peerBridged, out float peerWan);
                            MsrSiteTunnelService.EvaluateTunnel(
                                rec,
                                activeLocal, primaryFwOnline, secLevel, bridgedBroken, wanGbps,
                                peerActive ?? peerFw, peerOnline, peerSec, peerBridged, peerWan,
                                out tStat, out tReason, matchedLocalId, matchedPeerId);
                        }
                    }
                    bool up = MsrSiteTunnelService.IsTunnelUp(tStat);
                    Color tCol = up ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr;
                    string peerLabel = peerFw != null ? MsrFirewallModuleItem.SanitizeNetworkId(peerFw.MgmtNetworkId) : "Offline Peer";
                    SetCompactRow(ref _workloadRows[row], true, tCol,
                        $"[TUN] -> {peerLabel}",
                        up ? (tStat == MsrTunnelStatus.UpHardenedL2 ? "L2 Hardened Tunnel" : "L1 Encrypted Tunnel") : tReason,
                        up ? "UP" : "DOWN", tCol);
                    row++;
                }

                if (row == 0)
                {
                    SetCompactRow(ref _workloadRows[0], true, MsrUiTheme.TextMuted,
                        "No Active Transfers or Tunnels",
                        "WAN links idle; configure Multi-Site Tunnels in MSR-VE -> Network & SDN",
                        $"Cap {wanGbps:F0} Gbps", MsrUiTheme.TextMuted);
                    row = 1;
                }
                for (; row < MaxListRows; row++)
                    SetCompactRow(ref _workloadRows[row], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
            }
            else
            {
                int bayCount = net is MsrNetworkApplianceBase appBays ? appBays.BayCount : MsrNetworkChassis.ModuleBayCount;
                int popMods = 0;
                for (int b = 0; b < bayCount; b++)
                    if (net.Slots != null && b < net.Slots.Count && net.Slots[b]?.Get() != null) popMods++;
                string bayTitle = net is MsrAccessSwitch ? $"ACCESS SWITCH BAYS ({popMods}/{bayCount})"
                                : net is MsrCoreSwitch ? $"CORE SPINE BAYS ({popMods}/{bayCount})"
                                : net is MsrWanRouter ? $"WAN EDGE BAYS ({popMods}/{bayCount})"
                                : net is MsrFirewallAppliance ? $"FIREWALL MODULE BAYS ({popMods}/{bayCount})"
                                : $"UNIVERSAL MODULE BAYS ({popMods}/{bayCount})";
                string bayRight = net is MsrCoreSwitch ? $"+{unitCap.CoreTrunkPorts} Trunks · {unitCap.CoreBackplaneGbps:F0}G"
                                : net is MsrFirewallAppliance ? $"{unitCap.FirewallInspectedGbps:F0}G DPI · {unitCap.FirewallMaxVlans}V/{unitCap.FirewallMaxTunnels}T"
                                : $"+{unitCap.LanMaxServers} Srv · +{unitCap.WanBandwidthGbps:F0}G WAN";
                string emptyHint = net is MsrAccessSwitch ? "LAN Switch (T1–T4)"
                                 : net is MsrCoreSwitch ? "LAN Switch (Core)"
                                 : net is MsrWanRouter ? "WAN Uplink (T1–T4)"
                                 : net is MsrFirewallAppliance ? "Firewall Mod (T1–T4)"
                                 : "LAN / WAN / FW";
                SetText(_hardwareHeaderLeft, bayTitle, MsrUiTheme.AccentCyan);
                SetText(_hardwareHeaderRight, bayRight, MsrUiTheme.TextSecondary);

                for (int b = 0; b < MaxListRows; b++)
                {
                    if (b < bayCount)
                    {
                        DynamicThing item = (net.Slots != null && b < net.Slots.Count) ? net.Slots[b]?.Get() : null;
                        if (item is MsrComponentItem fcomp && fcomp.Kind == MsrComponentKind.FirewallModule)
                        {
                            MsrFirewallSpec fs = MsrHardwareSpecs.GetFirewall(fcomp.Tier);
                            IMsrFirewallEndpoint ep = (net as IMsrFirewallEndpoint) ?? (item as IMsrFirewallEndpoint);
                            string state = ep != null
                                ? $"{fs.InspectedGbps:F0}G · PIN {(ep.HasPin ? "ON" : "OFF")} · WiFi {(ep.WirelessEnabled ? "ON" : "OFF")}"
                                : $"{fs.InspectedGbps:F0}G DPI · {fs.MaxVlans}V/{fs.MaxTunnels}T";
                            string fwIdTag = ep != null ? MsrFirewallModuleItem.SanitizeNetworkId(ep.MgmtNetworkId) : "Firewall";
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.StatusErr,
                                $"MOD {b + 1}", $"[T{fcomp.Tier} FW] {fwIdTag}", state);
                        }
                        else if (item is MsrComponentItem comp && comp.Kind == MsrComponentKind.LanModule)
                        {
                            MsrLanSpec ls = MsrHardwareSpecs.GetLan(comp.Tier);
                            string lanDesc = net is MsrCoreSwitch
                                ? $"+{ls.CoreTrunkPorts} Trunks · {ls.CoreBackplaneGbps:F0}G"
                                : net is MsrAccessSwitch
                                    ? $"+{ls.AccessServerPorts} Ports · {ls.AccessUplinkGbps:F0}G Up"
                                    : $"+{ls.MaxServers} Srv · {ls.FabricGbps:F0} Gbps";
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.GetTierColor(comp.Tier),
                                $"MOD {b + 1}", net is MsrCoreSwitch ? $"[T{comp.Tier} CORE] Spine Module" : $"[T{comp.Tier} LAN] Switch Module", lanDesc);
                        }
                        else if (item is MsrComponentItem wcomp && wcomp.Kind == MsrComponentKind.WanModule)
                        {
                            MsrWanSpec ws = MsrHardwareSpecs.GetWan(wcomp.Tier);
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.GetTierColor(wcomp.Tier),
                                $"MOD {b + 1}", $"[T{wcomp.Tier} WAN] Uplink Module", $"+{ws.BandwidthGbps:F0}G · {ws.LatencyMs}ms");
                        }
                        else
                        {
                            SetHardwareRow(ref _hardwareRows[b], true, MsrUiTheme.TextMuted,
                                $"MOD {b + 1}", "— Empty Bay —", emptyHint);
                        }
                    }
                    else
                    {
                        SetHardwareRow(ref _hardwareRows[b], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty);
                    }
                }
            }
        }

        // =====================================================================
        // TARGET 5: 12U FULL SERVER RACK (CABINET THERMAL, ATMOS & SLOT ROLLUP)
        // =====================================================================
        private void RenderRack12U(in MsrTabletDiagTarget target, int pageIndex)
        {
            MsrRack12U rack = target.RackRef;
            ResolveRackAndUnitStatus(rack, 0L, out bool online, out bool halted,
                out string statusTxt, out Color statusBg, out Color statusCol, out float perfScale);
            bool located = MsrLocateBeacon.IsTargetRack(rack.ReferenceId);
            Color stripeCol = located
                ? (MsrLocateBeacon.IsBlinkPhaseOn ? MsrUiTheme.StatusWarn : MsrUiTheme.BorderStrong)
                : MsrUiTheme.AccentOrange;
            SetChrome("12U RACK", MsrUiTheme.AccentOrange, MsrUiTheme.TextDark,
                rack.DisplayName, located ? "LOCATE" : statusTxt, statusBg, statusCol, stripeCol);

            MsrRackCapacity cap = MsrHardwareSpecs.ComputeRackCapacity(rack);
            CollectUnitsOnRack(rack, _unitScratch);
            int usedU = 0;
            for (int i = 0; i < _unitScratch.Count; i++)
                usedU += Mathf.Clamp(_unitScratch[i].SpanUnits, 1, 4);

            string cableStatus = rack.DataCableNetwork != null ? $"Net #{rack.DataCableNetwork.ReferenceId}" : "Standalone (No Data Cable)";
            ApplyHoldSubHeader(in target, $"{usedU}/12 U Used · {_unitScratch.Count} Units  |  {cableStatus}");

            if (pageIndex == 0)
            {
                SetVitalRow(ref _vitalRows[0], "SPACE",
                    $"{usedU} / 12 U Populated ({12 - usedU} U Free)",
                    $"{cap.ComputeServerCount} Comp · {cap.StorageServerCount} SAN · {cap.NetworkChassisCount} Net",
                    (float)usedU / Models.RackSpecs.TotalUnits, MsrUiTheme.AccentCyan);

                float pwrFrac = cap.PeakLoadWatts > 1f ? rack.Thermal.CurrentWatts / cap.PeakLoadWatts : 0f;
                SetVitalRow(ref _vitalRows[1], "POWER",
                    $"{MsrHardwareSpecs.FormatPower(rack.Thermal.CurrentWatts)} / {MsrHardwareSpecs.FormatPower(cap.PeakLoadWatts)} Peak",
                    $"Idle {MsrHardwareSpecs.FormatPower(cap.IdleWatts)}",
                    online ? pwrFrac : 0f, online ? MsrUiTheme.AccentOrange : MsrUiTheme.TextMuted);

                float tempFrac = Mathf.Clamp01((rack.Thermal.ChassisTempC - 10f) / (MsrRackThermalState.ShutdownTempC - 10f));
                Color thmCol = halted ? MsrUiTheme.StatusErr
                             : rack.Thermal.Status == MsrThermalStatus.Throttling ? MsrUiTheme.StatusWarn
                             : rack.Thermal.Status == MsrThermalStatus.Warm ? MsrUiTheme.StatusWarn
                             : MsrUiTheme.StatusOk;
                SetVitalRow(ref _vitalRows[2], "THERMAL",
                    $"Chassis {rack.Thermal.ChassisTempC:F1}C  (Ambient {rack.Thermal.AmbientTempC:F1}C)",
                    perfScale < 0.99f ? $"THROT {perfScale * 100f:F0}%" : $"Load {rack.Thermal.LoadFactor * 100f:F0}%",
                    tempFrac, thmCol);

                float kpa = rack.Thermal.AmbientPressureKpa;
                float convPct = rack.Thermal.ConvectionEfficiency * 100f;
                Color atmCol = (!rack.Thermal.IsInSealedRoom || rack.Thermal.IsLowPressureShutdown) ? MsrUiTheme.StatusErr
                             : kpa < MsrRackThermalState.LowPressureWarnKpa ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk;
                float worstSla = MsrHypervisorEngine.GetRackWorstSlaHealth(rack.ReferenceId);
                SetVitalRow(ref _vitalRows[3], "ATMOS",
                    rack.Thermal.IsInSealedRoom
                        ? $"{kpa:F1} kPa Sealed · Convection {convPct:F0}%"
                        : "NOT IN SEALED ROOM — Convection blocked!",
                    worstSla < 99.9f ? $"Min SLA {worstSla:F0}%" : "Nominal SLA",
                    rack.Thermal.ConvectionEfficiency, atmCol);

                string line1 = $"Compute {cap.CpuCores} pCPU · {cap.RamGb}G RAM · {cap.GpuCores} pGPU  |  SAN {cap.StorageTb:F0} TB ({cap.StorageThroughputGbps:F1} GB/s)";
                string line2 = !rack.IsStructureCompleted ? "Incomplete Rack Frame — Weld Iron Sheets with Angle Grinder"
                             : !rack.OnOff ? "Power Switch OFF — Flip Breaker on Rack Top Bezel"
                             : !rack.IsEffectivelyPowered ? "NO ELECTRICAL POWER — Connect Power Cable Grid"
                             : !rack.Thermal.IsInSealedRoom ? "FAULT: NO SEALED ROOM — Enclose rack in airtight room >= 20 kPa"
                             : rack.Thermal.IsLowPressureShutdown ? $"FAULT: LOW AIR ({kpa:F1} kPa < 20 kPa safety interlock)"
                             : rack.Thermal.IsThermalShutdown ? $"FAULT: OVERHEAT SHUTDOWN (>{MsrRackThermalState.ShutdownTempC:F0}C — cool <60C)"
                             : rack.Thermal.Status == MsrThermalStatus.Throttling ? $"THROTTLING: Clocks scaled to {perfScale * 100f:F0}% (>{MsrRackThermalState.ThrottleTempC:F0}C)"
                             : cap.FailedDriveCount > 0 ? $"SSD FAULT: {cap.FailedDriveCount} SSD FAILED (0% SMART) — Hot-swap!"
                             : cap.WarnDriveCount > 0 ? $"SMART WARN: {cap.WarnDriveCount} SSD <15% — Replace soon"
                             : "Cabinet Nominal — Cooling & Power Stable";
                Color line2Col = (!online || halted || cap.FailedDriveCount > 0) ? MsrUiTheme.StatusErr
                               : (rack.Thermal.Status == MsrThermalStatus.Throttling || cap.WarnDriveCount > 0) ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk;
                SetFaultBox((online && halted) ? MsrUiTheme.StatusErrBg : MsrUiTheme.BgPanel, line1, MsrUiTheme.TextPrimary, line2, line2Col);
            }
            else if (pageIndex == 1)
            {
                // Sort units top-to-bottom (highest BottomU first, zero alloc insertion sort)
                SortUnitsTopToBottom(_unitScratch);
                SetText(_workloadsHeaderLeft, $"MOUNTED UNITS (U12 -> U01 · {_unitScratch.Count})", MsrUiTheme.AccentOrange);
                SetText(_workloadsHeaderRight, $"Min SLA {MsrHypervisorEngine.GetRackWorstSlaHealth(rack.ReferenceId):F0}%", MsrUiTheme.TextSecondary);

                for (int r = 0; r < MaxListRows; r++)
                {
                    if (r < _unitScratch.Count)
                    {
                        MsrRackUnit u = _unitScratch[r];
                        int bu = ResolveUnitBottomU(u);
                        string uTag = u.SpanUnits >= 2 ? $"U{bu + 1:D2}–U{bu + u.SpanUnits:D2}" : $"U{bu + 1:D2}";
                        DescribeUnitRow(u, online, halted, out Color dotCol, out string mid, out string right);
                        SetCompactRow(ref _workloadRows[r], true, dotCol, $"{uTag} {u.DisplayName}", mid, right, dotCol);
                    }
                    else
                    {
                        if (_unitScratch.Count == 0 && r == 0)
                            SetCompactRow(ref _workloadRows[0], true, MsrUiTheme.TextMuted,
                                "Empty 12U Rack", "Mount 1U/2U/4U Servers or Appliances", "12 U Free", MsrUiTheme.TextMuted);
                        else
                            SetCompactRow(ref _workloadRows[r], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
                    }
                }
            }
            else
            {
                SetText(_hardwareHeaderLeft, $"CABINET INVENTORY ({usedU}/12 U)", MsrUiTheme.AccentCyan);
                SetText(_hardwareHeaderRight, MsrHardwareSpecs.FormatPower(cap.PeakLoadWatts) + " Peak", MsrUiTheme.TextSecondary);

                int cpus = 0, rams = 0, gpus = 0, ssds = 0, lans = 0, wans = 0, fws = 0, blanks = 0;
                for (int i = 0; i < _unitScratch.Count; i++)
                {
                    MsrRackUnit u = _unitScratch[i];
                    if (u is MsrBlankingPlate) blanks++;
                    else if (u is MsrBladeChassis4U enc)
                    {
                        for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
                        {
                            MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                            if (blade == null || blade.IsBeingDestroyed || blade.InstalledComponentHashes == null) continue;
                            CountComponentsFromHashes(blade.InstalledComponentHashes, ref cpus, ref rams, ref gpus);
                        }
                    }
                    else if (u.Slots != null)
                    {
                        for (int s = 0; s < u.Slots.Count; s++)
                        {
                            if (!(u.Slots[s]?.Get() is MsrComponentItem ci)) continue;
                            switch (ci.Kind)
                            {
                                case MsrComponentKind.Cpu: cpus++; break;
                                case MsrComponentKind.Ram: rams++; break;
                                case MsrComponentKind.Gpu: gpus++; break;
                                case MsrComponentKind.Drive: ssds++; break;
                                case MsrComponentKind.LanModule: lans++; break;
                                case MsrComponentKind.WanModule: wans++; break;
                                case MsrComponentKind.FirewallModule: fws++; break;
                            }
                        }
                    }
                }

                SetHardwareRow(ref _hardwareRows[0], true, MsrUiTheme.UnitComputeAccent, "COMPUTE",
                    $"{cap.ComputeServerCount} Compute Unit(s) · {cpus} CPU · {rams} DIMM · {gpus} GPU",
                    $"{cap.CpuCores}C · {cap.RamGb}G");
                int okRackSsds = Math.Max(0, ssds - cap.FailedDriveCount - cap.WarnDriveCount);
                string storDiag = (cap.FailedDriveCount > 0 && cap.WarnDriveCount > 0)
                    ? $"{cap.StorageServerCount} Storage · {okRackSsds}/{ssds} OK ({cap.FailedDriveCount}F {cap.WarnDriveCount}W)"
                    : cap.FailedDriveCount > 0
                        ? $"{cap.StorageServerCount} Storage · {okRackSsds}/{ssds} OK ({cap.FailedDriveCount} FAIL)"
                        : (cap.WarnDriveCount > 0
                            ? $"{cap.StorageServerCount} Storage · {okRackSsds}/{ssds} OK ({cap.WarnDriveCount} WARN)"
                            : $"{cap.StorageServerCount} Storage Chassis · {ssds} Hot-Swap Enterprise SSD(s)");
                Color storCol = cap.FailedDriveCount > 0 ? MsrUiTheme.StatusErr
                              : cap.WarnDriveCount > 0 ? MsrUiTheme.StatusWarn
                              : MsrUiTheme.UnitStorageAccent;
                SetHardwareRow(ref _hardwareRows[1], true, storCol, "STORAGE",
                    storDiag,
                    $"{cap.StorageTb:F0} TB · {cap.StorageThroughputGbps:F1}G/s");
                SetHardwareRow(ref _hardwareRows[2], true, MsrUiTheme.UnitNetworkAccent, "NETWORK",
                    $"{cap.NetworkChassisCount} Chassis · {lans} LAN · {wans} WAN · {fws} FW",
                    $"+{cap.LanMaxServers} Srv · +{cap.WanBandwidthGbps:F0}G");
                SetHardwareRow(ref _hardwareRows[3], true, MsrUiTheme.AccentOrange, "POWER",
                    $"Base + Servers Idle {MsrHardwareSpecs.FormatPower(cap.IdleWatts)}",
                    $"Peak {MsrHardwareSpecs.FormatPower(cap.PeakLoadWatts)}");
                SetHardwareRow(ref _hardwareRows[4], true, MsrUiTheme.StatusOff, "CHASSIS",
                    $"Thermal: {rack.Thermal.Status} · Blanking Plates: {blanks}",
                    $"{12 - usedU} U Free");
                for (int r = 5; r < MaxListRows; r++)
                    SetHardwareRow(ref _hardwareRows[r], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty);
            }
        }

        // =====================================================================
        // TARGET 6: WORKBENCH OPEN-LID SERVER / BLADE OR PACKED PORTABLE KIT
        // =====================================================================
        private void RenderBenchOrPortable(in MsrTabletDiagTarget target, int pageIndex)
        {
            MsrPortableComputeServer port = target.PortableRef;
            MsrComputeServer comp = target.UnitRef as MsrComputeServer;
            bool isBladeItem = port is MsrComputeBladeItem;
            bool isBladeAsm = comp is MsrBladeAssemblyUnit;

            string typeTag = (isBladeItem || isBladeAsm) ? "BLADE KIT"
                           : ((port is MsrPortableComputeServer1U || (comp != null && comp.SpanUnits <= 1)) ? "1U KIT"
                           : (comp != null ? "BENCH 2U" : "2U KIT"));
            string title = port != null ? port.DisplayName : comp.DisplayName;
            string grpRaw = port != null ? port.GroupName : comp.GroupName;
            string cleanGrp = MsrServerGroups.SanitizeGroupName(grpRaw);

            MsrUnitCapacity cap = port != null
                ? ComputePortableCapacity(port)
                : MsrHardwareSpecs.ComputeUnitCapacity(comp);
            bool ready = cap.CpuCores > 0 && cap.RamGb > 0;

            SetChrome(typeTag, MsrUiTheme.AccentCyanDark, MsrUiTheme.AccentCyan,
                title, ready ? "READY" : "INCOMPLETE",
                ready ? MsrUiTheme.StatusOkBg : MsrUiTheme.StatusWarnBg,
                ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusWarn,
                ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusWarn);

            string loc = port != null ? "Portable Item (Packaged)" : "Mounted on Workbench (Lid Open)";
            ApplyHoldSubHeader(in target, $"{loc}  |  Saved Cluster: {(string.IsNullOrEmpty(cleanGrp) ? "Unassigned" : cleanGrp)}");

            int cpuSlots = port != null ? port.CpuSlotCount : comp.CpuSlotCount;
            int ramSlots = port != null ? port.RamSlotCount : comp.RamSlotCount;
            int gpuSlots = port != null ? port.GpuSlotCount : comp.GpuSlotCount;
            int[] hashes = port != null ? port.GetReadOnlyNormalizedHashes() : null;

            if (pageIndex == 0)
            {
                SetVitalRow(ref _vitalRows[0], "CPU",
                    cap.CpuCores > 0 ? $"{cap.CpuCores} pCPU @ {cap.AvgCpuClockGhz:F2} GHz ({cap.CpuMhz / 1000f:F1} GHz)" : $"0 / {cpuSlots} CPUs Installed",
                    $"Avg {cap.AvgCpuClockGhz:F2} GHz", cap.CpuCores > 0 ? 1f : 0f, cap.CpuCores > 0 ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr);
                SetVitalRow(ref _vitalRows[1], "ECC RAM",
                    cap.RamGb > 0 ? $"{cap.RamGb} GB ECC Ready" : $"0 / {ramSlots} DIMMs Installed",
                    $"{ramSlots} Slots", cap.RamGb > 0 ? 1f : 0f, cap.RamGb > 0 ? MsrUiTheme.AccentCyan : MsrUiTheme.StatusErr);
                SetVitalRow(ref _vitalRows[2], "GPU",
                    cap.GpuCores > 0 ? $"{cap.GpuCores} pGPU @ {cap.AvgGpuClockGhz:F2} GHz · {cap.GpuVramGb}G VRAM" : (gpuSlots > 0 ? $"0 / {gpuSlots} PCIe GPU Bays" : "No GPU Bay on Model"),
                    gpuSlots > 0 ? $"{gpuSlots} Bay" : "CPU/RAM", cap.GpuCores > 0 ? 1f : 0f, cap.GpuCores > 0 ? MsrUiTheme.AccentOrange : MsrUiTheme.TextMuted);
                SetVitalRow(ref _vitalRows[3], "EST PWR",
                    $"Idle {MsrHardwareSpecs.FormatPower(cap.IdleWatts)} -> Peak {MsrHardwareSpecs.FormatPower(cap.PeakLoadWatts)}",
                    ready ? "Pre-Flight OK" : "Missing Parts", ready ? 0.8f : 0.2f, ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusWarn);

                string l1 = $"Saved Cluster: {(string.IsNullOrEmpty(cleanGrp) ? "Unassigned (Assign after racking)" : cleanGrp)}";
                string l2 = ready
                    ? (port != null ? "Ready to snap into a Rack / 4U Blade Enclosure!" : "Close & pack with Screwdriver to install in Rack")
                    : (cap.CpuCores == 0 && cap.RamGb == 0
                        ? "FAULT: Missing CPU and ECC RAM — VMs will not boot!"
                        : (cap.CpuCores == 0 ? "FAULT: Missing Server CPU!" : "FAULT: Missing ECC RAM Module!"));
                SetFaultBox(ready ? MsrUiTheme.BgPanel : MsrUiTheme.StatusErrBg, l1, MsrUiTheme.TextPrimary, l2, ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr);
            }
            else if (pageIndex == 1)
            {
                SetText(_workloadsHeaderLeft, "PRE-RACK WORKLOAD COMPATIBILITY", MsrUiTheme.AccentCyan);
                SetText(_workloadsHeaderRight, ready ? "Ready to Host" : "Incomplete", ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr);

                SetCompactRow(ref _workloadRows[0], true, cap.CpuCores > 0 ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr,
                    "Boot Check", ready ? "Has CPU & ECC RAM (Boots immediately on Rack)" : "Cannot host VMs without CPU + RAM",
                    ready ? "PASS" : "FAIL", ready ? MsrUiTheme.StatusOk : MsrUiTheme.StatusErr);

                Color tCol = cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(4) - 0.05f ? MsrUiTheme.Tier4Color
                           : cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(3) - 0.05f ? MsrUiTheme.Tier3Color
                           : cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(2) - 0.05f ? MsrUiTheme.Tier2Color
                           : MsrUiTheme.TextSecondary;
                string tierCeiling = cap.CpuCores > 0
                    ? (cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(4) - 0.05f ? "Full T4 Speed"
                       : cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(3) - 0.05f ? "Full T3 Speed"
                       : cap.AvgCpuClockGhz >= MsrComputePhysics.GetRefCpuClockGhz(2) - 0.05f ? "Full T2 Speed" : "Best T1 Speed")
                    : "None";
                SetCompactRow(ref _workloadRows[1], true, tCol,
                    "CPU Clock Grade", $"Avg Clock {cap.AvgCpuClockGhz:F2} GHz", tierCeiling, tCol);

                SetCompactRow(ref _workloadRows[2], true, cap.GpuCores > 0 ? MsrUiTheme.AccentOrange : MsrUiTheme.TextMuted,
                    "GPU Acceleration", cap.GpuCores > 0 ? $"{cap.GpuCores} pGPU · {cap.GpuVramGb} GB VRAM" : "No GPU installed",
                    cap.GpuCores > 0 ? "AI / CAD / VR" : "CPU/SAN Only", cap.GpuCores > 0 ? MsrUiTheme.AccentOrange : MsrUiTheme.TextMuted);

                for (int r = 3; r < MaxListRows; r++)
                    SetCompactRow(ref _workloadRows[r], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty, MsrUiTheme.TextMuted);
            }
            else
            {
                RenderComputeHardwarePage(
                    title: $"COMPONENT SOCKETS ({cpuSlots + ramSlots + gpuSlots})",
                    rightSummary: $"{cap.CpuCores}C · {cap.RamGb}G · {cap.GpuCores}G",
                    hashes: hashes,
                    computeUnit: comp,
                    cpuSlots: cpuSlots,
                    ramSlots: ramSlots,
                    gpuSlots: gpuSlots);
            }
        }

        // =====================================================================
        // PAGE 3 SHARED COMPUTE MANIFEST (FITS S1/H2/G1/1U/2U ON 1 SCREEN)
        // =====================================================================
        private void RenderComputeHardwarePage(
            string title,
            string rightSummary,
            int[] hashes,
            MsrComputeServer computeUnit,
            int cpuSlots,
            int ramSlots,
            int gpuSlots)
        {
            SetText(_hardwareHeaderLeft, title, MsrUiTheme.AccentCyan);
            SetText(_hardwareHeaderRight, rightSummary, MsrUiTheme.TextSecondary);

            Array.Clear(_tierCountA, 0, 5); // RAM tiers
            Array.Clear(_tierCountB, 0, 5); // GPU tiers
            int row = 0;

            // CPUs (1..2 sockets) individually
            for (int c = 0; c < cpuSlots && row < MaxListRows; c++)
            {
                int tier = ReadSocketTier(hashes, computeUnit, c, out _);
                if (tier > 0)
                {
                    MsrCpuSpec cs = MsrHardwareSpecs.GetCpu(tier);
                    SetHardwareRow(ref _hardwareRows[row], true, MsrUiTheme.GetTierColor(tier),
                        $"CPU {c + 1}", $"[T{tier}] {cs.Cores} pCPU @ {cs.ClockGhz:F1} GHz",
                        $"{cs.TotalMhz / 1000f:F1} GHz · {cs.LoadWatts:F0}W");
                }
                else
                {
                    SetHardwareRow(ref _hardwareRows[row], true, MsrUiTheme.TextMuted,
                        $"CPU {c + 1}", "— Empty CPU Socket —", "Empty");
                }
                row++;
            }

            // Aggregate RAM DIMMs by tier (so 8 or 16 DIMMs never overflow 8 lines)
            int popRam = 0;
            int totalRamGb = 0;
            for (int r = 0; r < ramSlots; r++)
            {
                int tier = ReadSocketTier(hashes, computeUnit, cpuSlots + r, out _);
                if (tier > 0)
                {
                    popRam++;
                    _tierCountA[Mathf.Clamp(tier, 1, 4)]++;
                    totalRamGb += MsrHardwareSpecs.GetRam(tier).CapacityGb;
                }
            }
            if (row < MaxListRows)
            {
                int bestRamTier = HighestTierIn(_tierCountA);
                string ramDetail = popRam == 0
                    ? "— All ECC RAM Slots Empty —"
                    : FormatTierBreakdown("RAM", _tierCountA, isRam: true);
                SetHardwareRow(ref _hardwareRows[row], true,
                    popRam > 0 ? MsrUiTheme.GetTierColor(bestRamTier) : MsrUiTheme.TextMuted,
                    $"RAM {popRam}/{ramSlots}", ramDetail, $"{totalRamGb} GB ECC");
                row++;
            }

            // GPUs: show individually if <= 2 bays or if rows permit, else summary
            int gpuStart = cpuSlots + ramSlots;
            if (gpuSlots == 0)
            {
                if (row < MaxListRows)
                {
                    SetHardwareRow(ref _hardwareRows[row], true, MsrUiTheme.TextMuted,
                        "GPU", "Model has no PCIe GPU bays", "CPU/RAM");
                    row++;
                }
            }
            else if (row + gpuSlots <= MaxListRows)
            {
                for (int g = 0; g < gpuSlots; g++)
                {
                    int tier = ReadSocketTier(hashes, computeUnit, gpuStart + g, out _);
                    if (tier > 0)
                    {
                        MsrGpuSpec gs = MsrHardwareSpecs.GetGpu(tier);
                        SetHardwareRow(ref _hardwareRows[row], true, MsrUiTheme.GetTierColor(tier),
                            $"GPU {g + 1}", $"[T{tier}] {gs.Cores} pGPU @ {gs.ClockGhz:F1} GHz",
                            $"{gs.VramGb}G · {gs.LoadWatts:F0}W");
                    }
                    else
                    {
                        SetHardwareRow(ref _hardwareRows[row], true, MsrUiTheme.TextMuted,
                            $"GPU {g + 1}", "— Empty PCIe GPU Bay —", "Empty");
                    }
                    row++;
                }
            }
            else
            {
                int popGpu = 0, gpuVram = 0, gpuCores = 0;
                for (int g = 0; g < gpuSlots; g++)
                {
                    int tier = ReadSocketTier(hashes, computeUnit, gpuStart + g, out _);
                    if (tier > 0)
                    {
                        popGpu++;
                        _tierCountB[Mathf.Clamp(tier, 1, 4)]++;
                        MsrGpuSpec gs = MsrHardwareSpecs.GetGpu(tier);
                        gpuVram += gs.VramGb;
                        gpuCores += gs.Cores;
                    }
                }
                int bestGpuTier = HighestTierIn(_tierCountB);
                SetHardwareRow(ref _hardwareRows[row], true,
                    popGpu > 0 ? MsrUiTheme.GetTierColor(bestGpuTier) : MsrUiTheme.TextMuted,
                    $"GPU {popGpu}/{gpuSlots}",
                    popGpu > 0 ? FormatTierBreakdown("GPU", _tierCountB, isRam: false) : "— All GPU Bays Empty —",
                    popGpu > 0 ? $"{gpuCores}G · {gpuVram}G" : "Empty");
                row++;
            }

            for (; row < MaxListRows; row++)
                SetHardwareRow(ref _hardwareRows[row], false, MsrUiTheme.TextMuted, string.Empty, string.Empty, string.Empty);
        }

        // =====================================================================
        // DIAGNOSTICS, NETWORK AGGREGATION & WIDGET SETTERS
        // =====================================================================
        private static void DiagnoseComputeHostFault(
            MsrRack12U rack, long hostRefId, string cleanGrp, in MsrUnitCapacity cap, in MsrHostVmStats vmStats,
            bool online, bool halted, float perfScale, out string diagMsg, out Color diagCol, out Color boxBg)
        {
            MsrHostMaintenanceState mState = MsrHypervisorEngine.GetHostMaintenanceState(hostRefId);
            if (mState == MsrHostMaintenanceState.InMaintenance)
            {
                diagMsg = "MAINTENANCE MODE — VMs drained; safe to pull with Screwdriver";
                diagCol = MsrUiTheme.StatusWarn;
                boxBg = MsrUiTheme.BgPanel;
                return;
            }
            if (mState == MsrHostMaintenanceState.Draining)
            {
                diagMsg = "DRAINING FOR MAINTENANCE — Live migrating VMs off this host...";
                diagCol = MsrUiTheme.StatusWarn;
                boxBg = MsrUiTheme.BgPanel;
                return;
            }
            if (rack != null && !online)
            {
                diagMsg = !rack.OnOff ? "RACK POWER SWITCH OFF" : "NO ELECTRICAL POWER ON RACK";
                diagCol = MsrUiTheme.StatusErr;
                boxBg = MsrUiTheme.StatusErrBg;
                return;
            }
            if (halted && rack != null)
            {
                diagMsg = !rack.Thermal.IsInSealedRoom ? "FAULT: NO SEALED ROOM — Host halted"
                        : rack.Thermal.IsLowPressureShutdown ? $"FAULT: LOW AIR ({rack.Thermal.AmbientPressureKpa:F0} kPa)"
                        : $"FAULT: THERMAL SHUTDOWN ({rack.Thermal.ChassisTempC:F1}C)";
                diagCol = MsrUiTheme.StatusErr;
                boxBg = MsrUiTheme.StatusErrBg;
                return;
            }
            if (cap.CpuCores == 0 || cap.RamGb == 0)
            {
                diagMsg = cap.CpuCores == 0 ? "MISSING CPU — Install Server CPU before hosting" : "MISSING ECC RAM — Install RAM Modules";
                diagCol = MsrUiTheme.StatusErr;
                boxBg = MsrUiTheme.StatusErrBg;
                return;
            }
            if (perfScale < 0.98f && rack != null)
            {
                diagMsg = $"RACK THROTTLING: {rack.Thermal.ChassisTempC:F1}C (clocks capped to {perfScale * 100f:F0}%)";
                diagCol = MsrUiTheme.StatusWarn;
                boxBg = MsrUiTheme.StatusErrBg;
                return;
            }

            // Inspect hosted VMs for Noisy Host (>18ms on LatencyCritical) or Clock Cap
            if (vmStats.HostedVms != null)
            {
                for (int i = 0; i < vmStats.HostedVms.Count; i++)
                {
                    MsrVmInstance vm = vmStats.HostedVms[i];
                    MsrActiveContract con = FindOwnerContractForVm(vm);
                    if (con != null && con.Archetype == MsrWorkloadArchetype.LatencyCritical && vm.EffectiveDelayMs > 18f)
                    {
                        diagMsg = $"NOISY HOST: [LAT] {vm.Name} at {vm.EffectiveDelayMs:F0} ms sched delay";
                        diagCol = MsrUiTheme.StatusErr;
                        boxBg = MsrUiTheme.StatusErrBg;
                        return;
                    }
                    if (vm.IsCpuClockCapped || vm.IsGpuClockCapped)
                    {
                        int targetTier = con != null
                            ? con.Tier
                            : (vm.VmId < 0 ? MsrResearchWorkerScheduler.ResolveExpectedLabSiliconTierForRdVm(vm.VmId) : 1);
                        bool gpuOnly = vm.IsGpuClockCapped && !vm.IsCpuClockCapped;
                        float hostGhz = gpuOnly ? cap.AvgGpuClockGhz : cap.AvgCpuClockGhz;
                        float need = gpuOnly
                            ? MsrComputePhysics.GetRefGpuClockGhz(targetTier)
                            : MsrComputePhysics.GetRefCpuClockGhz(targetTier);
                        diagMsg = $"CLOCK CAP: {hostGhz:F2} GHz host < {need:F2} GHz T{targetTier} {(gpuOnly ? "GPU" : "CPU")} ref";
                        diagCol = MsrUiTheme.StatusWarn;
                        boxBg = MsrUiTheme.BgPanel;
                        return;
                    }
                }
            }

            if (vmStats.HostCpuDelayMs > 22f || vmStats.HostGpuDelayMs > 22f)
            {
                diagMsg = $"CONTENTION: Host scheduling delay at {Mathf.Max(vmStats.HostCpuDelayMs, vmStats.HostGpuDelayMs):F0} ms";
                diagCol = MsrUiTheme.StatusWarn;
                boxBg = MsrUiTheme.BgPanel;
                return;
            }

            diagMsg = string.IsNullOrEmpty(cleanGrp)
                ? "Ready — Unassigned (Assign to MSR-VE Cluster to host VMs)"
                : "Nominal — 0 scheduling bottlenecks";
            diagCol = string.IsNullOrEmpty(cleanGrp) ? MsrUiTheme.AccentCyan : MsrUiTheme.StatusOk;
            boxBg = MsrUiTheme.BgPanel;
        }

        private static MsrActiveContract FindOwnerContractForVm(MsrVmInstance vm)
        {
            if (vm == null) return null;
            List<MsrActiveContract> all = MsrHypervisorEngine.ActiveContracts;
            for (int c = 0; c < all.Count; c++)
            {
                List<MsrVmInstance> list = all[c].Vms;
                for (int i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list[i], vm))
                        return all[c];
                }
            }
            return null;
        }

        private void CollectClusterStorageSummary(
            MsrRack12U targetRack, string cleanGrp, long scopeId,
            out float onlineTb, out float onlineIoGbps, out float usedTb, out float liveTb,
            out float liveIo, out float thinRatio, out bool sanFull, out bool sanHigh,
            string filterPoolName = null)
        {
            onlineTb = 0f;
            onlineIoGbps = 0f;
            usedTb = 0f;
            liveTb = 0f;
            liveIo = 0f;
            thinRatio = string.IsNullOrEmpty(cleanGrp) ? 1f : MsrHypervisorEngine.GetGroupSanThinRatio(scopeId, cleanGrp);
            bool poolScoped = filterPoolName != null;
            string cleanPool = poolScoped ? MsrStorageArrayMath.SanitizePoolName(filterPoolName) : null;
            sanFull = !poolScoped && !string.IsNullOrEmpty(cleanGrp) &&
                      MsrHypervisorContext.GroupSanFullActive.Contains(MsrHypervisorEngine.MakeScopedGroupKey(scopeId, cleanGrp));
            sanHigh = false;
            if (string.IsNullOrEmpty(cleanGrp)) return;

            CollectRacksOnSameNetwork(targetRack, _netRacksScratch);
            float poolSumTb = 0f, poolMax1 = 0f, poolMax2 = 0f;
            int poolActiveCnt = 0;
            MsrVeClusterConfig clusterCfg = !poolScoped ? MsrHypervisorContext.FindClusterConfig(scopeId, cleanGrp) : null;
            bool clusterHasHa = false;
            if (clusterCfg != null)
            {
                clusterHasHa = clusterCfg.DefaultPoolRedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                for (int sp = 0; !clusterHasHa && sp < clusterCfg.StoragePools.Count; sp++)
                    if (clusterCfg.StoragePools[sp] != null && clusterCfg.StoragePools[sp].RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                        clusterHasHa = true;
            }
            if (!poolScoped && clusterHasHa) _poolKeysScratch.Clear();

            for (int r = 0; r < _netRacksScratch.Count; r++)
            {
                MsrRack12U rk = _netRacksScratch[r];
                bool rkActive = rk.IsEffectivelyOnline;
                var structs = rk.RailBoard?.Structures;
                if (!rkActive || structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrStorageServer st && !st.IsBeingDestroyed &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(st.GroupName), cleanGrp, StringComparison.OrdinalIgnoreCase))
                    {
                        if (MsrHypervisorEngine.GetHostMaintenanceState(st.ReferenceId) != MsrHostMaintenanceState.Active)
                            continue;

                        MsrStorageArrayState stArr = MsrHypervisorEngine.GetStorageArrayState(st.ReferenceId);
                        string stPool = stArr != null ? MsrStorageArrayMath.SanitizePoolName(stArr.PoolName) : string.Empty;
                        if (poolScoped)
                        {
                            if (!string.Equals(stPool, cleanPool, StringComparison.OrdinalIgnoreCase))
                                continue;
                        }
                        else if (clusterHasHa)
                        {
                            bool exists = false;
                            for (int k = 0; k < _poolKeysScratch.Count; k++)
                                if (string.Equals(_poolKeysScratch[k], stPool, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                            if (!exists) _poolKeysScratch.Add(stPool);
                        }

                        MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(st);
                        onlineIoGbps += uc.StorageThroughputGbps;
                        if (poolScoped)
                        {
                            if (uc.StorageTb > 0.001f && (stArr == null || (stArr.Health != MsrArrayHealth.Offline && !stArr.IsVdevFormatInit)))
                            {
                                poolActiveCnt++;
                                poolSumTb += uc.StorageTb;
                                if (uc.StorageTb >= poolMax1) { poolMax2 = poolMax1; poolMax1 = uc.StorageTb; }
                                else if (uc.StorageTb > poolMax2) poolMax2 = uc.StorageTb;
                            }
                            if (stArr != null)
                            {
                                usedTb += stArr.AllocatedTb;
                                liveTb += stArr.LiveUsedTb;
                                liveIo += stArr.LiveIoGbps;
                                if (stArr.IsSanFull)
                                    sanFull = true;
                            }
                        }
                        else if (!clusterHasHa)
                        {
                            onlineTb += uc.StorageTb;
                        }
                    }
                }
            }

            if (poolScoped)
            {
                MsrStoragePoolRedundancyMode poolRed = MsrHypervisorEngine.GetStoragePoolRedundancyMode(scopeId, cleanGrp, cleanPool);
                onlineTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(poolSumTb, poolMax1, poolMax2, poolActiveCnt, poolRed);
                if (poolRed != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                {
                    int rf = MsrStorageHaMirrorMath.GetReplicationFactor(poolRed);
                    usedTb /= rf;
                    liveTb /= rf;
                }
            }
            else if (clusterHasHa)
            {
                for (int pkIdx = 0; pkIdx < _poolKeysScratch.Count; pkIdx++)
                {
                    string pk = _poolKeysScratch[pkIdx];
                    MsrStoragePoolRedundancyMode pRed = clusterCfg.GetStoragePoolRedundancyMode(pk);
                    float sum = 0f, m1 = 0f, m2 = 0f;
                    int cnt = 0;
                    for (int r = 0; r < _netRacksScratch.Count; r++)
                    {
                        MsrRack12U rk = _netRacksScratch[r];
                        var structs = rk.IsEffectivelyOnline ? rk.RailBoard?.Structures : null;
                        if (structs == null) continue;
                        for (int i = 0; i < structs.Count; i++)
                        {
                            if (!(structs[i] is MsrStorageServer st) || st.IsBeingDestroyed) continue;
                            if (!string.Equals(MsrServerGroups.SanitizeGroupName(st.GroupName), cleanGrp, StringComparison.OrdinalIgnoreCase)) continue;
                            if (MsrHypervisorEngine.GetHostMaintenanceState(st.ReferenceId) != MsrHostMaintenanceState.Active) continue;
                            MsrStorageArrayState stArr = MsrHypervisorEngine.GetStorageArrayState(st.ReferenceId);
                            string stPool = stArr != null ? MsrStorageArrayMath.SanitizePoolName(stArr.PoolName) : string.Empty;
                            if (!string.Equals(stPool, pk, StringComparison.OrdinalIgnoreCase)) continue;
                            MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(st);
                            if (uc.StorageTb <= 0.001f) continue;
                            if (stArr != null && (stArr.Health == MsrArrayHealth.Offline || stArr.IsVdevFormatInit)) continue;
                            cnt++;
                            sum += uc.StorageTb;
                            if (uc.StorageTb >= m1) { m2 = m1; m1 = uc.StorageTb; }
                            else if (uc.StorageTb > m2) m2 = uc.StorageTb;
                        }
                    }
                    onlineTb += MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sum, m1, m2, cnt, pRed);
                }
            }

            if (!poolScoped)
            {
                float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, cleanGrp);
                usedTb += rdTb;
                liveTb += rdTb;
                if (MsrResearchEngine.TryGetGroupTelemetry(scopeId, cleanGrp, out MsrGroupRdTelemetry rdTel) && rdTel.RdEnabled && rdTel.FreeStorageIoGbps > 0.01f)
                    liveIo += rdTel.FreeStorageIoGbps * 0.25f;

                CollectContractsForGroup(targetRack, cleanGrp, _contractScratch);
                for (int i = 0; i < _contractScratch.Count; i++)
                {
                    MsrActiveContract c = _contractScratch[i];
                    usedTb += c.TotalStorageTb;
                    liveTb += c.TotalLiveStorageTb;
                    liveIo += c.TotalLiveStorageIoGbps;
                }
            }

            if (!sanFull && onlineTb > 0.01f && liveTb >= onlineTb * MsrStorageArrayMath.ZfsCowOptimalCeilingFrac)
                sanHigh = true;
        }

        private void CollectCableNetworkSummary(
            MsrRack12U targetRack,
            out int managedSrv, out int lanMaxSrv, out float lanGbps,
            out float wanGbps, out int bestWanTier, out int bestWanLat,
            out MsrSecurityLevel secLevel, out IMsrFirewallEndpoint primaryFw, out bool bridgedBroken,
            out float liveLanGbps, out float liveWanGbps, out int activeXfers, out bool primaryFwOnline)
        {
            managedSrv = 0; lanMaxSrv = 0; lanGbps = 0f;
            wanGbps = 0f; bestWanTier = 0; bestWanLat = 0;
            primaryFw = null; bridgedBroken = false;
            liveLanGbps = 0f; liveWanGbps = 0f; activeXfers = 0;
            int onlineFwCount = 0, hardenedFwCount = 0;
            primaryFwOnline = false;
            bool hasEnterpriseAppliances = false;
            int legacyBladePorts = 0;

            _netFwScratch.Clear();
            CollectRacksOnSameNetwork(targetRack, _netRacksScratch);
            for (int r = 0; r < _netRacksScratch.Count; r++)
            {
                MsrRack12U rk = _netRacksScratch[r];
                bool rkActive = rk.IsEffectivelyOnline;
                var structs = rk.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                    if (u is IMsrComputeHost || u is IMsrStorageHost) managedSrv++;
                    else if (u is IMsrComputeHostContainer cont) legacyBladePorts += Math.Max(0, cont.LanPortDemand);
                    else if (u is MsrNetworkApplianceBase app)
                    {
                        hasEnterpriseAppliances = true;
                        if (rkActive)
                        {
                            MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(app);
                            lanMaxSrv += uc.LanMaxServers;
                            lanGbps += uc.LanFabricGbps;
                            wanGbps += uc.WanBandwidthGbps;
                            if (uc.BestWanTier > bestWanTier)
                            {
                                bestWanTier = uc.BestWanTier;
                                bestWanLat = uc.BestWanLatencyMs;
                            }
                        }
                        if (app is MsrFirewallAppliance fwApp && !fwApp.IsDedicated && fwApp.HasAnyInstalledFirewallModule)
                        {
                            _netFwScratch.Add(fwApp);
                            bool fwOn = rkActive;
                            if (fwOn)
                            {
                                onlineFwCount++;
                                if (fwApp.HasPin && !fwApp.WirelessEnabled) hardenedFwCount++;
                            }
                            bool prefer = primaryFw == null ||
                                          (fwOn && !primaryFwOnline) ||
                                          (fwOn == primaryFwOnline && !(primaryFw is MsrFirewallAppliance)) ||
                                          (fwOn == primaryFwOnline && primaryFw is MsrFirewallAppliance && fwApp.ReferenceId < primaryFw.FirewallRefId);
                            if (prefer)
                            {
                                primaryFw = fwApp;
                                primaryFwOnline = fwOn;
                            }
                        }
                    }
                    else if (u is MsrNetworkChassis nc)
                    {
                        if (rkActive)
                        {
                            MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(nc);
                            lanMaxSrv += uc.LanMaxServers;
                            lanGbps += uc.LanFabricGbps;
                            wanGbps += uc.WanBandwidthGbps;
                            if (uc.BestWanTier > bestWanTier)
                            {
                                bestWanTier = uc.BestWanTier;
                                bestWanLat = uc.BestWanLatencyMs;
                            }
                        }
                        if (nc.Slots != null)
                        {
                            for (int s = 0; s < nc.Slots.Count; s++)
                            {
                                if (nc.Slots[s]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                {
                                    _netFwScratch.Add(fw);
                                    if (rkActive)
                                    {
                                        onlineFwCount++;
                                        if (fw.HasPin && !fw.WirelessEnabled) hardenedFwCount++;
                                    }
                                    bool prefer = primaryFw == null ||
                                                  (rkActive && !primaryFwOnline) ||
                                                  (rkActive == primaryFwOnline && !(primaryFw is MsrFirewallAppliance) && fw.ReferenceId < primaryFw.FirewallRefId);
                                    if (prefer)
                                    {
                                        primaryFw = fw;
                                        primaryFwOnline = rkActive;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (!hasEnterpriseAppliances && legacyBladePorts > 0)
                managedSrv += legacyBladePorts;

            secLevel = MsrHardwareSpecs.EvaluateNetworkSecurityLevel(
                primaryFw, primaryFwOnline, onlineFwCount, hardenedFwCount, out bridgedBroken);

            CollectContractsOnNetwork(targetRack, _contractScratch);
            for (int i = 0; i < _contractScratch.Count; i++)
            {
                MsrActiveContract c = _contractScratch[i];
                liveLanGbps += c.TotalLiveLanGbps;
                liveWanGbps += c.TotalLiveWanGbps;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                {
                    activeXfers++;
                    float xf = Math.Max(0f, c.LastTransferRateGBps) * 8f;
                    liveWanGbps += xf;
                    liveLanGbps += xf;
                }
                else if (c.Phase == MsrContractPhase.Migrating)
                {
                    activeXfers++;
                    liveLanGbps += Math.Max(0f, c.LastMigrationRateGBps) * 8f;
                }
            }
        }

        private void CollectTunnelsForNetwork(List<MsrSiteTunnelRecord> outTunnels)
        {
            outTunnels.Clear();
            List<MsrSiteTunnelRecord> all = MsrHypervisorContext.SiteTunnels;
            for (int i = 0; i < all.Count; i++)
            {
                MsrSiteTunnelRecord rec = all[i];
                for (int f = 0; f < _netFwScratch.Count; f++)
                {
                    if (rec.Involves(_netFwScratch[f].FirewallRefId))
                    {
                        outTunnels.Add(rec);
                        break;
                    }
                }
            }
        }

        private static void CollectPeerSecurityAndWan(
            MsrRack12U peerRack, IMsrFirewallEndpoint peerFw,
            out IMsrFirewallEndpoint peerActiveFw, out bool peerOnline, out MsrSecurityLevel peerSec, out bool peerBridged, out float peerWanGbps)
        {
            peerActiveFw = null;
            peerOnline = false;
            peerWanGbps = 0f;
            int onlineFw = 0, hardenedFw = 0;
            CableNetwork net = peerRack != null ? peerRack.DataCableNetwork : null;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                bool same = net != null ? r.DataCableNetwork == net : r == peerRack;
                if (!same) continue;
                bool rkActive = r.IsEffectivelyOnline;
                var structs = r.RailBoard?.Structures;
                if (!rkActive || structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrNetworkApplianceBase app && !app.IsBeingDestroyed)
                    {
                        if (app is MsrWanRouter)
                            peerWanGbps += MsrHardwareSpecs.ComputeUnitCapacity(app).WanBandwidthGbps;
                        else if (app is MsrFirewallAppliance fwApp && !fwApp.IsDedicated && fwApp.HasAnyInstalledFirewallModule)
                        {
                            onlineFw++;
                            if (fwApp.HasPin && !fwApp.WirelessEnabled) hardenedFw++;
                            peerOnline = true;
                            if (peerActiveFw == null || !(peerActiveFw is MsrFirewallAppliance) || fwApp.ReferenceId < peerActiveFw.FirewallRefId)
                                peerActiveFw = fwApp;
                        }
                    }
                    else if (structs[i] is MsrNetworkChassis nc && !nc.IsBeingDestroyed)
                    {
                        peerWanGbps += MsrHardwareSpecs.ComputeUnitCapacity(nc).WanBandwidthGbps;
                        if (nc.Slots != null)
                        {
                            for (int s = 0; s < nc.Slots.Count; s++)
                            {
                                if (nc.Slots[s]?.Get() is MsrFirewallModuleItem fw && !fw.IsBeingDestroyed)
                                {
                                    onlineFw++;
                                    if (fw.HasPin && !fw.WirelessEnabled) hardenedFw++;
                                    peerOnline = true;
                                    if (peerActiveFw == null || (!(peerActiveFw is MsrFirewallAppliance) && fw.ReferenceId < peerActiveFw.FirewallRefId))
                                        peerActiveFw = fw;
                                }
                            }
                        }
                    }
                }
            }
            peerSec = MsrHardwareSpecs.EvaluateNetworkSecurityLevel(peerActiveFw ?? peerFw, peerOnline, onlineFw, hardenedFw, out peerBridged);
        }

        private static void CollectRacksOnSameNetwork(MsrRack12U rack, List<MsrRack12U> outRacks)
        {
            outRacks.Clear();
            if (rack == null) return;
            CableNetwork net = rack.DataCableNetwork;
            if (net == null)
            {
                outRacks.Add(rack);
                return;
            }
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && !r.IsCursor && r.DataCableNetwork == net)
                    outRacks.Add(r);
            }
        }

        private static void CollectContractsForGroup(MsrRack12U rack, string cleanGrp, List<MsrActiveContract> outList)
        {
            outList.Clear();
            if (string.IsNullOrEmpty(cleanGrp)) return;
            List<MsrActiveContract> all = MsrHypervisorEngine.ActiveContracts;
            CableNetwork net = rack != null ? rack.DataCableNetwork : null;
            for (int i = 0; i < all.Count; i++)
            {
                MsrActiveContract c = all[i];
                if (!string.Equals(c.GroupName, cleanGrp, StringComparison.OrdinalIgnoreCase)) continue;
                if (ContractMatchesNetwork(c, rack, net))
                    outList.Add(c);
            }
        }

        private static void CollectContractsOnNetwork(MsrRack12U rack, List<MsrActiveContract> outList)
        {
            outList.Clear();
            if (rack == null) return;
            CableNetwork net = rack.DataCableNetwork;
            List<MsrActiveContract> all = MsrHypervisorEngine.ActiveContracts;
            for (int i = 0; i < all.Count; i++)
            {
                if (ContractMatchesNetwork(all[i], rack, net))
                    outList.Add(all[i]);
            }
        }

        private static bool ContractMatchesNetwork(MsrActiveContract c, MsrRack12U targetRack, CableNetwork targetNet)
        {
            if (c == null || targetRack == null) return false;
            if (c.AnchorRackRefId == targetRack.ReferenceId || c.AnchorRackRefId == 0L) return true;
            if (targetNet == null) return false;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && r.ReferenceId == c.AnchorRackRefId)
                    return r.DataCableNetwork == targetNet;
            }
            return false;
        }

        private static void CollectUnitsOnRack(MsrRack12U rack, List<MsrRackUnit> outUnits)
        {
            outUnits.Clear();
            var structs = rack != null ? rack.RailBoard?.Structures : null;
            if (structs == null) return;
            for (int i = 0; i < structs.Count; i++)
            {
                if (structs[i] is MsrRackUnit u && !u.IsBeingDestroyed)
                    outUnits.Add(u);
            }
        }

        private static void SortUnitsTopToBottom(List<MsrRackUnit> units)
        {
            for (int i = 1; i < units.Count; i++)
            {
                MsrRackUnit key = units[i];
                int keyU = ResolveUnitBottomU(key);
                int j = i - 1;
                while (j >= 0 && ResolveUnitBottomU(units[j]) < keyU)
                {
                    units[j + 1] = units[j];
                    j--;
                }
                units[j + 1] = key;
            }
        }

        private void DescribeUnitRow(MsrRackUnit u, bool rackOnline, bool rackHalted,
            out Color col, out string mid, out string right)
        {
            if (u is MsrBlankingPlate)
            {
                col = MsrUiTheme.StatusOff;
                mid = "1U Blanking Airflow Plate";
                right = "BLANK";
                return;
            }
            if (u is MsrBladeChassis4U enc)
            {
                int vms = 0;
                for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
                {
                    MsrComputeBladeItem blade = enc.GetBladeInBay(b);
                    if (blade != null && !blade.IsBeingDestroyed)
                        vms += MsrHypervisorEngine.GetHostedVms(blade.ReferenceId).Count;
                }
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.UnitComputeAccent;
                mid = $"4U Enclosure · {enc.SeatedHostCount}/8 Blades";
                right = $"{vms} VMs";
                return;
            }
            if (u is MsrComputeServer cs)
            {
                string grp = MsrServerGroups.SanitizeGroupName(cs.GroupName);
                MsrHostVmStats st = MsrConsoleFormatters.GetHostVmStats(cs.ReferenceId);
                MsrHostMaintenanceState ms = MsrHypervisorEngine.GetHostMaintenanceState(cs.ReferenceId);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr
                    : ms != MsrHostMaintenanceState.Active ? MsrUiTheme.StatusWarn
                    : st.HostCpuDelayMs > 22f ? MsrUiTheme.StatusWarn : MsrUiTheme.StatusOk;
                mid = string.IsNullOrEmpty(grp) ? "Unassigned Compute" : $"[{grp}]";
                right = ms != MsrHostMaintenanceState.Active ? "MAINT" : $"{st.VmCount} VM · {st.HostCpuDelayMs:F0}ms";
                return;
            }
            if (u is MsrStorageServer ss)
            {
                string grp = MsrServerGroups.SanitizeGroupName(ss.GroupName);
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(ss);
                col = !rackOnline || rackHalted || uc.FailedDriveCount > 0 ? MsrUiTheme.StatusErr
                    : uc.WarnDriveCount > 0 ? MsrUiTheme.StatusWarn
                    : MsrUiTheme.UnitStorageAccent;
                mid = string.IsNullOrEmpty(grp) ? "Unassigned SAN" : $"[{grp}] All-Flash SAN";
                right = uc.FailedDriveCount > 0
                    ? $"{uc.StorageTb:F0} TB · {uc.FailedDriveCount}F"
                    : (uc.WarnDriveCount > 0
                        ? $"{uc.StorageTb:F0} TB · {uc.WarnDriveCount}W"
                        : $"{uc.StorageTb:F0} TB");
                return;
            }
            if (u is MsrAccessSwitch acc)
            {
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(acc);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.UnitNetworkAccent;
                mid = $"Access Switch · +{uc.LanMaxServers} Ports · {uc.LanFabricGbps:F0}G Up";
                right = "ACCESS";
                return;
            }
            if (u is MsrCoreSwitch core)
            {
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(core);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.UnitNetworkAccent;
                mid = $"Core Spine · {uc.CoreTrunkPorts} Trunks · {uc.CoreBackplaneGbps:F0}G";
                right = "CORE";
                return;
            }
            if (u is MsrWanRouter wanRtr)
            {
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(wanRtr);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.AccentCyan;
                mid = uc.WanBandwidthGbps > 0.01f ? $"WAN Router · +{uc.WanBandwidthGbps:F0}G ({uc.BestWanLatencyMs}ms)" : "WAN Router (Empty)";
                right = "WAN";
                return;
            }
            if (u is MsrFirewallAppliance fwApp)
            {
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(fwApp);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.StatusWarn;
                string mode = fwApp.IsDedicated ? (fwApp.BoundContractId > 0 ? $"DED #{fwApp.BoundContractId}" : "DED IDLE") : "SHARED";
                mid = $"Firewall · {uc.FirewallInspectedGbps:F0}G DPI · {mode}";
                right = fwApp.HasPin ? "PIN" : "FW";
                return;
            }
            if (u is MsrNetworkChassis nc)
            {
                MsrUnitCapacity uc = MsrHardwareSpecs.ComputeUnitCapacity(nc);
                col = !rackOnline || rackHalted ? MsrUiTheme.StatusErr : MsrUiTheme.UnitNetworkAccent;
                mid = $"LAN +{uc.LanMaxServers} · WAN +{uc.WanBandwidthGbps:F0}G";
                right = uc.FirewallCount > 0 ? $"{uc.FirewallCount} FW" : "FABRIC";
                return;
            }
            col = MsrUiTheme.TextSecondary;
            mid = "Rack Unit";
            right = "--";
        }

        private static MsrUnitCapacity ComputePortableCapacity(MsrPortableComputeServer portable)
        {
            if (portable is MsrComputeBladeItem blade)
                return MsrHardwareSpecs.ComputeBladeCapacity(blade);

            var cap = new MsrUnitCapacity
            {
                IdleWatts = portable is MsrPortableComputeServer1U ? MsrHardwareSpecs.Compute1UChassisIdleWatts : MsrHardwareSpecs.ComputeChassisIdleWatts,
                PeakLoadWatts = portable is MsrPortableComputeServer1U ? MsrHardwareSpecs.Compute1UChassisIdleWatts : MsrHardwareSpecs.ComputeChassisIdleWatts
            };
            int[] hashes = portable.GetReadOnlyNormalizedHashes();
            if (hashes == null) return cap;
            for (int i = 0; i < hashes.Length; i++)
            {
                int h = hashes[i];
                if (h == 0) continue;
                Thing p = Prefab.Find(h);
                if (!(p is MsrComponentItem comp)) continue;
                if (comp.Kind == MsrComponentKind.Cpu)
                {
                    MsrCpuSpec s = MsrHardwareSpecs.GetCpu(comp.Tier);
                    cap.CpuCores += s.Cores;
                    cap.CpuMhz += s.TotalMhz;
                    if (s.ClockGhz > cap.MaxCpuClockGhz) cap.MaxCpuClockGhz = s.ClockGhz;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.CpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
                else if (comp.Kind == MsrComponentKind.Ram)
                {
                    MsrRamSpec s = MsrHardwareSpecs.GetRam(comp.Tier);
                    cap.RamGb += s.CapacityGb;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.RamDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
                else if (comp.Kind == MsrComponentKind.Gpu)
                {
                    MsrGpuSpec s = MsrHardwareSpecs.GetGpu(comp.Tier);
                    cap.GpuCores += s.Cores;
                    cap.GpuMhz += s.TotalMhz;
                    if (s.ClockGhz > cap.MaxGpuClockGhz) cap.MaxGpuClockGhz = s.ClockGhz;
                    cap.GpuVramGb += s.VramGb;
                    cap.IdleWatts += s.IdleWatts;
                    cap.PeakLoadWatts += s.LoadWatts;
                    cap.GpuDeltaWatts += s.LoadWatts - s.IdleWatts;
                }
            }
            return cap;
        }

        private static int ReadSocketTier(int[] hashes, MsrComputeServer computeUnit, int slotIndex, out MsrComponentKind kind)
        {
            kind = MsrComponentKind.None;
            if (computeUnit != null && computeUnit.Slots != null && slotIndex >= 0 && slotIndex < computeUnit.Slots.Count)
            {
                if (computeUnit.Slots[slotIndex]?.Get() is MsrComponentItem item)
                {
                    kind = item.Kind;
                    return Mathf.Clamp(item.Tier, 1, 4);
                }
                return 0;
            }
            if (hashes != null && slotIndex >= 0 && slotIndex < hashes.Length && hashes[slotIndex] != 0)
            {
                if (Prefab.Find(hashes[slotIndex]) is MsrComponentItem prefComp)
                {
                    kind = prefComp.Kind;
                    return Mathf.Clamp(prefComp.Tier, 1, 4);
                }
            }
            return 0;
        }

        private static int GetComputeTotalSockets(MsrRackUnit unit)
        {
            return unit is MsrComputeServer cs ? cs.ComponentSlotCount : 14;
        }

        private static void CountComponentsFromHashes(int[] hashes, ref int cpus, ref int rams, ref int gpus)
        {
            if (hashes == null) return;
            for (int i = 0; i < hashes.Length; i++)
            {
                if (hashes[i] == 0) continue;
                if (Prefab.Find(hashes[i]) is MsrComponentItem comp)
                {
                    if (comp.Kind == MsrComponentKind.Cpu) cpus++;
                    else if (comp.Kind == MsrComponentKind.Ram) rams++;
                    else if (comp.Kind == MsrComponentKind.Gpu) gpus++;
                }
            }
        }

        private static int HighestTierIn(int[] tierCounts)
        {
            for (int t = 4; t >= 1; t--)
                if (tierCounts[t] > 0) return t;
            return 1;
        }

        private static string FormatTierBreakdown(string label, int[] tierCounts, bool isRam)
        {
            string res = string.Empty;
            for (int t = 4; t >= 1; t--)
            {
                int cnt = tierCounts[t];
                if (cnt <= 0) continue;
                string seg = isRam
                    ? $"{cnt}x [T{t} {MsrHardwareSpecs.GetRam(t).CapacityGb}G]"
                    : $"{cnt}x [T{t} {MsrHardwareSpecs.GetGpu(t).Cores}G]";
                res = string.IsNullOrEmpty(res) ? seg : $"{res} + {seg}";
            }
            return string.IsNullOrEmpty(res) ? $"{label} Empty" : res;
        }

        private static int ResolveUnitBottomU(MsrRackUnit unit)
        {
            if (unit == null) return 0;
            if (unit.BoardCells != null && unit.BoardCells.Length > 0)
            {
                int minGridY = int.MaxValue;
                for (int i = 0; i < unit.BoardCells.Length; i++)
                {
                    var cell = unit.BoardCells[i];
                    if (cell != null && cell.Position.y < minGridY)
                        minGridY = cell.Position.y;
                }
                if (minGridY < int.MaxValue)
                    return Mathf.Clamp(Mathf.RoundToInt(minGridY / 10f), 0, Models.RackSpecs.TotalUnits - 1);
            }
            return Mathf.Clamp(Mathf.RoundToInt(unit.ThingTransformLocalPosition.y / Models.RackSpecs.UnitPitch),
                0, Models.RackSpecs.TotalUnits - 1);
        }

        private static void ResolveRackAndUnitStatus(
            MsrRack12U rack, long unitRefId,
            out bool online, out bool halted,
            out string statusTxt, out Color statusBg, out Color statusCol, out float perfScale)
        {
            if (rack == null)
            {
                online = false; halted = false; perfScale = 0f;
                statusTxt = "UNMOUNTED"; statusBg = MsrUiTheme.StatusOffBg; statusCol = MsrUiTheme.TextSecondary;
                return;
            }
            online = rack.IsEffectivelyPowered;
            halted = !online || rack.Thermal.IsHalted;
            perfScale = online && !rack.Thermal.IsHalted ? Mathf.Clamp01(rack.Thermal.PerformanceScale) : 0f;

            MsrHostMaintenanceState mState = unitRefId != 0L ? MsrHypervisorEngine.GetHostMaintenanceState(unitRefId) : MsrHostMaintenanceState.Active;
            if (mState == MsrHostMaintenanceState.InMaintenance)
            {
                statusTxt = "MAINT"; statusBg = MsrUiTheme.StatusWarnBg; statusCol = MsrUiTheme.StatusWarn; return;
            }
            if (mState == MsrHostMaintenanceState.Draining)
            {
                statusTxt = "DRAIN"; statusBg = MsrUiTheme.StatusWarnBg; statusCol = MsrUiTheme.StatusWarn; return;
            }
            if (!rack.IsStructureCompleted)
            {
                statusTxt = "FRAME"; statusBg = MsrUiTheme.StatusWarnBg; statusCol = MsrUiTheme.StatusWarn; return;
            }
            if (!rack.OnOff)
            {
                statusTxt = "STANDBY"; statusBg = MsrUiTheme.StatusOffBg; statusCol = MsrUiTheme.StatusOff; return;
            }
            if (!rack.IsEffectivelyPowered)
            {
                statusTxt = "NO PWR"; statusBg = MsrUiTheme.StatusErrBg; statusCol = MsrUiTheme.StatusErr; return;
            }
            if (!rack.Thermal.IsInSealedRoom)
            {
                statusTxt = "NO ROOM"; statusBg = MsrUiTheme.StatusErrBg; statusCol = MsrUiTheme.StatusErr; return;
            }
            if (rack.Thermal.IsLowPressureShutdown)
            {
                statusTxt = "LOW AIR"; statusBg = MsrUiTheme.StatusErrBg; statusCol = MsrUiTheme.StatusErr; return;
            }
            if (rack.Thermal.IsThermalShutdown)
            {
                statusTxt = "OVERHEAT"; statusBg = MsrUiTheme.StatusErrBg; statusCol = MsrUiTheme.StatusErr; return;
            }
            if (rack.Thermal.Status == MsrThermalStatus.Throttling)
            {
                statusTxt = "THROTTLE"; statusBg = MsrUiTheme.StatusWarnBg; statusCol = MsrUiTheme.StatusWarn; return;
            }
            statusTxt = "ONLINE"; statusBg = MsrUiTheme.StatusOkBg; statusCol = MsrUiTheme.StatusOk;
        }

        private static MsrRack12U FindRackByRefId(long refId)
        {
            if (refId == 0L) return null;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r != null && !r.IsBeingDestroyed && r.ReferenceId == refId)
                    return r;
            }
            return null;
        }

        private static Color GetDelayColor(float delayMs, bool hasHw)
        {
            if (!hasHw) return MsrUiTheme.StatusErr;
            if (delayMs > 22f) return MsrUiTheme.StatusErr;
            if (delayMs > 12f) return MsrUiTheme.StatusWarn;
            return MsrUiTheme.StatusOk;
        }

        private void ApplyHoldSubHeader(in MsrTabletDiagTarget target, string leftText)
        {
            SetText(_subHeaderLeft, leftText, MsrUiTheme.TextSecondary);
            if (target.IsHeldTarget)
                SetText(_subHeaderRight, $"[HOLD {target.HoldRemainingSec:F1}s]", MsrUiTheme.StatusWarn);
            else
                SetText(_subHeaderRight, "LIVE AIM", MsrUiTheme.StatusOk);
        }

        private void SetChrome(
            string typeTag, Color typeBg, Color typeFg,
            string title, string statusTag, Color statusBg, Color statusFg, Color stripeCol)
        {
            _topStripe.color = stripeCol;
            _typeBadgeBg.color = typeBg;
            SetText(_typeBadgeText, typeTag, typeFg);
            SetText(_titleText, title, MsrUiTheme.TextPrimary);
            _statusBadgeBg.color = statusBg;
            SetText(_statusBadgeText, statusTag, statusFg);
        }

        private void SetFaultBox(Color bg, string line1, Color l1Col, string line2, Color l2Col)
        {
            _faultBoxBg.color = bg;
            SetText(_faultLine1, line1, l1Col);
            SetText(_faultLine2, line2, l2Col);
        }

        private static void SetVitalRow(ref VitalRowWidgets w, string left, string mid, string right, float frac, Color fillColor)
        {
            SetText(w.LeftLabel, left, MsrUiTheme.TextSecondary);
            SetText(w.MidLabel, mid, MsrUiTheme.TextPrimary);
            SetText(w.RightLabel, right, fillColor);
            MsrUiBuilder.SetProgressBarFill(w.BarFill, frac, fillColor);
        }

        private static void SetCompactRow(
            ref CompactRowWidgets w, bool visible, Color dotCol,
            string left, string mid, string right, Color rightCol)
        {
            SetActive(w.Root, visible);
            if (!visible) return;
            w.Dot.color = dotCol;
            SetText(w.LeftLabel, left, MsrUiTheme.TextPrimary);
            SetText(w.MidLabel, mid, MsrUiTheme.TextSecondary);
            SetText(w.RightLabel, right, rightCol);
        }

        private static void SetHardwareRow(
            ref HardwareRowWidgets w, bool visible, Color tierCol,
            string bay, string spec, string extra)
        {
            SetActive(w.Root, visible);
            if (!visible) return;
            w.TierDot.color = tierCol;
            SetText(w.BayLabel, bay, MsrUiTheme.TextSecondary);
            SetText(w.SpecLabel, spec, MsrUiTheme.TextPrimary);
            SetText(w.ExtraLabel, extra, tierCol);
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
                go.SetActive(active);
        }

        private static void SetText(TextMeshProUGUI tmp, string text, Color color)
        {
            if (tmp == null) return;
            string next = text ?? string.Empty;
            if (!string.Equals(tmp.text, next, StringComparison.Ordinal))
                tmp.text = next;
            if (tmp.color != color)
                tmp.color = color;
        }
    }
}
