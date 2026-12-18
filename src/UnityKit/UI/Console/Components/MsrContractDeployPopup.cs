using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating modal popup (<see cref="IMsrPopupWindow"/>) hosting the 3-step Contract Onboarding
    /// &amp; Provisioning Workbench (<see cref="MsrDeploymentMatrixView"/>) — matching the pattern of
    /// <see cref="MsrHardwareAssignPopup"/> so Available Offers stays a clean, neutral Client RFP board.
    /// </summary>
    internal sealed class MsrContractDeployPopup : IMsrPopupWindow
    {
        private readonly MsrDeploymentMatrixView _matrix = new MsrDeploymentMatrixView();
        private bool _isOpen;
        private int _focusVersion;
        private int _offerId;
        private string _offerTitle = "Onboard Client";
        private Action<string> _onDeployed;
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrContractDeployPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _offerId = 0;
            _onDeployed = null;
        }

        public void Reset()
        {
            Close();
            _matrix.Reset();
            _feedback.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        /// <summary>
        /// Opens the onboarding modal starting cleanly BLANK (no pre-selected Cluster, VLAN, or host placement).
        /// </summary>
        public void Open(MsrContractOffer offer, Action<string> onDeployed = null)
        {
            if (offer == null) return;
            _offerId = offer.OfferId;
            _offerTitle = offer.Title ?? "Contract";
            _onDeployed = onDeployed;
            _feedback.Clear();
            _matrix.ClearChoice(offer.OfferId);
            _isOpen = true;
            _focusVersion++;
        }

        /// <summary>
        /// Preview / screenshot helper: opens the onboarding modal with a specific target cluster and Site VLAN pre-selected.
        /// </summary>
        internal void OpenSeeded(
            MsrContractOffer offer,
            long scopeId,
            string clusterName,
            int vlanId,
            Action<string> onDeployed = null,
            bool openNewVlan = false)
        {
            if (offer == null) return;
            _offerId = offer.OfferId;
            _offerTitle = offer.Title ?? "Contract";
            _onDeployed = onDeployed;
            _feedback.Clear();
            _matrix.SeedChoice(offer.OfferId, scopeId, clusterName, vlanId, openNewVlan);
            _isOpen = true;
            _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null) return;

            MsrContractOffer offer = FindOfferById(_offerId);
            if (offer == null)
            {
                Close();
                return;
            }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1140f, 740f, sw * 0.90f);
            float h = Mathf.Clamp(700f, 460f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(680f, 420f), new Vector2(sw * 0.95f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string title = offer.IsClearanceTrial
                ? $"Commission Route — {_offerTitle}###MsrContractDeployPopup"
                : $"Onboard Client — {_offerTitle}###MsrContractDeployPopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }

                if (expanded)
                {
                    MsrImGuiWidgets.BeginConsoleFrameHints();
                    _feedback.Draw();
                    if (_feedback.IsActive) ImGui.Spacing();

                    bool shouldClose = _matrix.DrawOnboardingWorkbench(
                        ctx,
                        offer,
                        ref _feedback,
                        out bool deployedNow);

                    if (deployedNow)
                    {
                        string msg = offer.IsClearanceTrial
                            ? $"Started Qualification Trial '{offer.Title}' — downloading initial workload!"
                            : $"Accepted '{offer.Title}' — downloading initial workload!";
                        Action<string> cb = _onDeployed;
                        Close();
                        cb?.Invoke(msg);
                    }
                    else if (shouldClose)
                    {
                        Close();
                    }
                }
            }
            finally
            {
                ImGui.End();
            }
        }

        private static MsrContractOffer FindOfferById(int offerId)
        {
            if (offerId == 0) return null;
            if (offerId < 0)
                return MsrTradingCatalog.TryGetClearanceOfferById(offerId, out MsrContractOffer clearance, out _) ? clearance : null;
            var offers = MsrHypervisorEngine.AvailableOffers;
            for (int i = 0; i < offers.Count; i++)
            {
                if (offers[i] != null && offers[i].OfferId == offerId)
                    return offers[i];
            }
            return null;
        }
    }
}
