using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Native Stationeers Tablet Cartridge (Slot.Class.Cartridge) providing zero-GC first-person
    /// aim-to-inspect diagnostics across 12U Racks, 1U/2U Compute Servers, individual 4U Blades (B1..B8),
    /// 2U Storage Servers, 1U Network Chassis, and Workbench/Portable servers with 4.5s target hold
    /// and 3-page mouse-wheel navigation.
    /// </summary>
    public sealed class MsrDiagnosticCartridge : Cartridge
    {
        private const float RefreshIntervalSec = 0.25f; // 4 Hz live telemetry cadence
        private const float StickyHoldSec = 4.5f;
        private const float ScrollDebounceSec = 0.14f;
        private const float DockNearbyRackRangeSq = 9.0f; // 3.0 m radius when docked

        private MsrTabletDiagScreenView _view;
        private int _pageIndex;
        private float _nextRefreshTime;
        private float _lastScrollTime;
        private MsrTabletDiagTarget _lastValidTarget;
        private MsrTabletTargetKind _lastActiveKind;
        private float _holdExpireTime;
        private long _lastRenderedRefId;
        private int _lastRenderedBay = -2;
        private MsrTabletTargetKind _lastRenderedKind;
        private int _lastRenderedPage = -1;
        private bool _lastRenderedHeld;
        private int _lastAppliedLayer = -1;

        public override void Awake()
        {
            base.Awake();
            EnsureScreenRectTransform();
            if (RectTransform != null && RectTransform.gameObject.activeSelf)
                RectTransform.gameObject.SetActive(false);
        }

        public override void OnInsertedInTablet()
        {
            base.OnInsertedInTablet();
            SyncScreenVisibilityAndLayer();
            RefreshScreen(force: true);
        }

        public override void OnRemovedFromTablet(Tablet oldParent)
        {
            base.OnRemovedFromTablet(oldParent);
            if (RectTransform != null && RectTransform.gameObject.activeSelf)
                RectTransform.gameObject.SetActive(false);
            _lastAppliedLayer = -1;
            _lastValidTarget = default;
            _lastActiveKind = MsrTabletTargetKind.None;
            _holdExpireTime = 0f;
            _pageIndex = 0;
        }

        public override void OnTabletScrollUp()
        {
            float now = Time.unscaledTime;
            if (now - _lastScrollTime < ScrollDebounceSec) return;
            _lastScrollTime = now;
            _pageIndex = (_pageIndex + 2) % 3;
            RefreshScreen(force: true);
        }

        public override void OnTabletScrollDown()
        {
            float now = Time.unscaledTime;
            if (now - _lastScrollTime < ScrollDebounceSec) return;
            _lastScrollTime = now;
            _pageIndex = (_pageIndex + 1) % 3;
            RefreshScreen(force: true);
        }

        public override void UpdateEachFrame()
        {
            // Enforce active-slot & mounted visibility even if Tablet is turned off,
            // out of update range, or AdvancedTablet switched mode away from this cartridge.
            if (!WorldManager.IsGamePaused && !GameManager.IsBatchMode && RectTransform != null)
            {
                bool activeSlot = IsActiveScreenMounted();
                if (RectTransform.gameObject.activeSelf != activeSlot)
                    RectTransform.gameObject.SetActive(activeSlot);
            }
            base.UpdateEachFrame();
        }

        public override void OnScreenUpdate()
        {
            base.OnScreenUpdate();
            if (GameManager.IsBatchMode) return;
            if (!SyncScreenVisibilityAndLayer()) return;

            EnsureViewBuilt();
            if (_view == null) return;

            RectTransform screenRt = Tablet.Screen.GetComponent<RectTransform>();
            if (screenRt != null)
                _view.AutoFitToScreen(screenRt);

            RefreshScreen(force: false);
        }

        private void RefreshScreen(bool force)
        {
            if (GameManager.IsBatchMode || !IsActiveScreenMounted()) return;
            EnsureViewBuilt();
            if (_view == null) return;

            MsrTabletDiagTarget target = ResolveTarget(out bool isDocked);
            float now = Time.unscaledTime;

            bool targetSwitched = target.Kind != _lastRenderedKind ||
                                  target.TargetRefId != _lastRenderedRefId ||
                                  target.BladeBayIndex != _lastRenderedBay ||
                                  target.IsHeldTarget != _lastRenderedHeld ||
                                  _pageIndex != _lastRenderedPage;

            if (!force && !targetSwitched && now < _nextRefreshTime)
                return;

            _nextRefreshTime = now + RefreshIntervalSec;
            _lastRenderedKind = target.Kind;
            _lastRenderedRefId = target.TargetRefId;
            _lastRenderedBay = target.BladeBayIndex;
            _lastRenderedHeld = target.IsHeldTarget;
            _lastRenderedPage = _pageIndex;

            Vector3 observerPos = RootParentHuman != null
                ? RootParentHuman.Position
                : (Tablet != null ? Tablet.Position : Position);

            _view.Render(in target, _pageIndex, isDocked, observerPos);
        }

        private bool IsActiveScreenMounted()
        {
            return Tablet != null &&
                   Tablet.Cartridge == this &&
                   Tablet.Screen != null &&
                   RectTransform != null &&
                   RectTransform.parent == Tablet.Screen.transform;
        }

        private bool SyncScreenVisibilityAndLayer()
        {
            EnsureScreenRectTransform();
            bool isActive = IsActiveScreenMounted();
            if (RectTransform != null && RectTransform.gameObject.activeSelf != isActive)
                RectTransform.gameObject.SetActive(isActive);

            if (!isActive)
                return false;

            int screenLayer = Tablet.Screen.layer;
            if (screenLayer != _lastAppliedLayer)
            {
                _lastAppliedLayer = screenLayer;
                SetLayerRecursive(RectTransform.gameObject, screenLayer);
            }
            return true;
        }

        private void EnsureScreenRectTransform()
        {
            if (RectTransform != null) return;
            Transform existing = transform.Find("MsrDiagTabletScreen");
            if (existing != null)
            {
                RectTransform = existing as RectTransform ?? existing.gameObject.AddComponent<RectTransform>();
            }
            else
            {
                var go = new GameObject("MsrDiagTabletScreen", typeof(RectTransform));
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(transform, worldPositionStays: false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                go.SetActive(false);
                RectTransform = rt;
            }
        }

        private void EnsureViewBuilt()
        {
            if (_view != null || GameManager.IsBatchMode || RectTransform == null)
                return;

            _view = new MsrTabletDiagScreenView(RectTransform);
            if (Tablet != null && Tablet.Screen != null)
            {
                _lastAppliedLayer = Tablet.Screen.layer;
                SetLayerRecursive(RectTransform.gameObject, _lastAppliedLayer);
                RectTransform screenRt = Tablet.Screen.GetComponent<RectTransform>();
                if (screenRt != null)
                    _view.AutoFitToScreen(screenRt);
            }
        }

        private MsrTabletDiagTarget ResolveTarget(out bool isDocked)
        {
            float now = Time.unscaledTime;
            bool hasLocalCursor = RootParent != null && RootParent.HasAuthority && InPlayerHand();

            if (!hasLocalCursor)
            {
                isDocked = true;
                // When docked in a TabletDock near a rack (<= 3.0 m), display nearest rack live telemetry
                MsrRack12U nearRack = FindNearestRackToTablet();
                if (nearRack != null)
                {
                    return new MsrTabletDiagTarget
                    {
                        Kind = MsrTabletTargetKind.Rack12U,
                        RackRef = nearRack,
                        TargetRefId = nearRack.ReferenceId,
                        BladeBayIndex = -1
                    };
                }
                return new MsrTabletDiagTarget { Kind = MsrTabletTargetKind.None, BladeBayIndex = -1 };
            }

            isDocked = false;
            MsrTabletDiagTarget aimedTarget = TryResolveCursorTarget();
            if (aimedTarget.Kind != MsrTabletTargetKind.None)
            {
                if (_lastActiveKind != MsrTabletTargetKind.None && aimedTarget.Kind != _lastActiveKind)
                    _pageIndex = 0;

                _lastActiveKind = aimedTarget.Kind;
                _lastValidTarget = aimedTarget;
                _holdExpireTime = now + StickyHoldSec;
                return aimedTarget;
            }

            if (now < _holdExpireTime && _lastValidTarget.IsThingAlive())
            {
                MsrTabletDiagTarget held = _lastValidTarget;
                held.IsHeldTarget = true;
                held.HoldRemainingSec = Mathf.Max(0.1f, _holdExpireTime - now);
                return held;
            }

            if (_lastActiveKind != MsrTabletTargetKind.None)
            {
                _lastValidTarget = default;
                _lastActiveKind = MsrTabletTargetKind.None;
                _pageIndex = 0;
            }
            return new MsrTabletDiagTarget { Kind = MsrTabletTargetKind.None, BladeBayIndex = -1 };
        }

        private static MsrTabletDiagTarget TryResolveCursorTarget()
        {
            Thing cursorThing = CursorManager.CursorThing;
            if (cursorThing == null || cursorThing.IsBeingDestroyed)
                return new MsrTabletDiagTarget { Kind = MsrTabletTargetKind.None, BladeBayIndex = -1 };

            // 1. 4U Twin-Node Blade Enclosure (inspect specific seated Blade B1..B8 if aimed at its bay, else enclosure aggregate)
            if (cursorThing is MsrBladeChassis4U enc)
            {
                MsrRack12U rack = GetMountedRack(enc);
                int bay = enc.TryResolveAimedBay(CursorManager.CursorHit.point);
                MsrComputeBladeItem blade = bay >= 0 ? enc.GetBladeInBay(bay) : null;
                if (blade != null && !blade.IsBeingDestroyed)
                {
                    return new MsrTabletDiagTarget
                    {
                        Kind = MsrTabletTargetKind.ComputeHost,
                        RackRef = rack,
                        ParentEnclosure = enc,
                        BladeRef = blade,
                        BladeBayIndex = bay,
                        TargetRefId = blade.ReferenceId
                    };
                }
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.BladeEnclosure4U,
                    RackRef = rack,
                    UnitRef = enc,
                    BladeBayIndex = -1,
                    TargetRefId = enc.ReferenceId
                };
            }

            // 2. Open-lid Blade on Blade Assembly Workbench
            if (cursorThing is MsrBladeAssemblyUnit bladeAsm)
            {
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.BenchOrPortable,
                    UnitRef = bladeAsm,
                    BladeBayIndex = -1,
                    TargetRefId = bladeAsm.ReferenceId
                };
            }

            // 3. 1U / 2U Compute Server (Workbench open-lid vs Rack-mounted)
            if (cursorThing is MsrComputeServer comp)
            {
                if (comp.Board is WorkbenchMountBoard)
                {
                    return new MsrTabletDiagTarget
                    {
                        Kind = MsrTabletTargetKind.BenchOrPortable,
                        UnitRef = comp,
                        BladeBayIndex = -1,
                        TargetRefId = comp.ReferenceId
                    };
                }
                MsrRack12U rack = GetMountedRack(comp);
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.ComputeHost,
                    RackRef = rack,
                    UnitRef = comp,
                    BladeBayIndex = -1,
                    TargetRefId = comp.ReferenceId
                };
            }

            // 4. 2U Storage Server
            if (cursorThing is MsrStorageServer stor)
            {
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.StorageServer2U,
                    RackRef = GetMountedRack(stor),
                    UnitRef = stor,
                    BladeBayIndex = -1,
                    TargetRefId = stor.ReferenceId
                };
            }

            // 5. 1U Modular Network Chassis & Enterprise Network Appliances (Access / Core / WAN / Firewall)
            if (cursorThing is MsrNetworkChassis || cursorThing is MsrNetworkApplianceBase)
            {
                MsrRackUnit netUnit = (MsrRackUnit)cursorThing;
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.NetworkChassis1U,
                    RackRef = GetMountedRack(netUnit),
                    UnitRef = netUnit,
                    BladeBayIndex = -1,
                    TargetRefId = netUnit.ReferenceId
                };
            }

            // 6. 12U Full Server Rack
            if (cursorThing is MsrRack12U rack12)
            {
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.Rack12U,
                    RackRef = rack12,
                    BladeBayIndex = -1,
                    TargetRefId = rack12.ReferenceId
                };
            }

            // 7. Packed Portable 1U/2U Compute Server or loose Compute Blade item
            if (cursorThing is MsrPortableComputeServer portable)
            {
                return new MsrTabletDiagTarget
                {
                    Kind = MsrTabletTargetKind.BenchOrPortable,
                    PortableRef = portable,
                    BladeBayIndex = -1,
                    TargetRefId = portable.ReferenceId
                };
            }

            return new MsrTabletDiagTarget { Kind = MsrTabletTargetKind.None, BladeBayIndex = -1 };
        }

        private MsrRack12U FindNearestRackToTablet()
        {
            Vector3 refPos = Tablet != null ? Tablet.Position : Position;
            MsrRack12U best = null;
            float bestSq = DockNearbyRackRangeSq;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                float sq = (r.Position - refPos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    best = r;
                }
            }
            return best;
        }

        private static MsrRack12U GetMountedRack(MsrRackUnit unit)
        {
            if (unit != null && unit.TryGetMountedRack(out MsrRack12U rack))
                return rack;
            return null;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }
    }
}
