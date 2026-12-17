using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating modal popup (<see cref="IMsrPopupWindow"/>) hosting <see cref="MsrHardwareAssignView"/>
    /// so players can batch-assign servers safely from Hardware (Rack / 4U Enclosure) or any MSR-VE Cluster tab.
    /// </summary>
    internal sealed class MsrHardwareAssignPopup : IMsrPopupWindow
    {
        private readonly MsrHardwareAssignView _view = new MsrHardwareAssignView();
        private bool _isOpen;
        private int _focusVersion;
        private long _targetScopeId;
        private string _titleSuffix = "Assign Hardware to VE Pool";
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrHardwareAssignPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
            _view.ClearConfirmations();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            if (_view.TryHandleEscape()) return true;
            Close();
            return true;
        }

        public void OpenForCluster(MsrNetworkSnapshot snap, string clusterName, MsrAssignTypeFilter typeFilter = MsrAssignTypeFilter.All)
        {
            if (snap == null) return;
            _targetScopeId = snap.ScopeId;
            _titleSuffix = $"Assign Hardware -> '{clusterName}'";
            _view.ConfigureForCluster(snap, clusterName, typeFilter);
            _feedback.Clear();
            _isOpen = true;
            _focusVersion++;
        }

        public void OpenForRack(MsrNetworkSnapshot snap, MsrRackSnapshot rack)
        {
            if (snap == null || rack == null) return;
            _targetScopeId = snap.ScopeId;
            _titleSuffix = $"Assign Hardware — {rack.DisplayName}";
            _view.ConfigureForRack(snap, rack.ReferenceId);
            _feedback.Clear();
            _isOpen = true;
            _focusVersion++;
        }

        public void OpenForEnclosure(MsrNetworkSnapshot snap, MsrRackSnapshot rack, MsrUnitSnapshot enclosure)
        {
            if (snap == null || rack == null || enclosure == null) return;
            _targetScopeId = snap.ScopeId;
            _titleSuffix = $"Assign Blades — {enclosure.DisplayName} ({rack.DisplayName})";
            _view.ConfigureForRack(snap, rack.ReferenceId, enclosure.ReferenceId);
            _feedback.Clear();
            _isOpen = true;
            _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null) return;
            MsrNetworkSnapshot snap = ctx.GetSiteSnapshot(_targetScopeId, allowPaused: true) ?? ctx.Snapshot;
            if (snap == null) { _isOpen = false; return; }

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1080f, 680f, sw * 0.88f);
            float h = Mathf.Clamp(640f, 420f, sh * 0.84f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(620f, 380f), new Vector2(sw * 0.94f, sh * 0.90f));

            bool keepOpen = _isOpen;
            string title = $"{_titleSuffix}###MsrHardwareAssignPopup";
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

                    if (_view.Draw(ctx, snap, isPopup: true, ref _feedback))
                        Close();
                }
            }
            finally
            {
                ImGui.End();
            }
        }
    }
}
