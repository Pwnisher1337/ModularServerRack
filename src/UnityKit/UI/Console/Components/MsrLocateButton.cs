using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared UID Locator Beacon controls: live top pulsing banner plus rack and unit locate buttons.
    /// </summary>
    internal static class MsrLocateButton
    {
        public static void DrawBanner()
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

        public static float MeasureRackButtonWidth(MsrRackSnapshot rack, bool compactStopLabel = false)
        {
            if (rack == null) return 0f;
            bool locating = MsrLocateBeacon.IsTargetRack(rack.ReferenceId) && MsrLocateBeacon.TargetUnitRefId == 0L;
            string lbl = locating ? (compactStopLabel ? "Stop" : "Stop Locate") : "Locate";
            return MsrImGuiWidgets.MeasureButtonWidth(lbl);
        }

        public static void DrawRackButton(string idSuffix, MsrRackSnapshot rack, float minWidth = 0f, bool compactStopLabel = false)
        {
            if (rack == null) return;
            bool locating = MsrLocateBeacon.IsTargetRack(rack.ReferenceId) && MsrLocateBeacon.TargetUnitRefId == 0L;
            string lbl = locating ? (compactStopLabel ? "Stop" : "Stop Locate") : "Locate";
            if (MsrImGuiWidgets.Button($"{lbl}##{idSuffix}", locating ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth))
            {
                if (locating) MsrLocateBeacon.Stop();
                else MsrLocateBeacon.StartLocateRack(rack.ReferenceId, rack.DisplayName);
            }
        }

        public static float MeasureUnitButtonWidth(MsrUnitSnapshot unit, bool compactStopLabel = false)
        {
            if (unit == null) return 0f;
            bool locating = MsrLocateBeacon.IsTargetUnit(unit.ReferenceId);
            string lbl = locating ? (compactStopLabel ? "Stop" : "Stop Locate") : "Locate";
            return MsrImGuiWidgets.MeasureButtonWidth(lbl);
        }

        public static void DrawUnitButton(
            string idSuffix,
            MsrRackSnapshot parentRack,
            MsrUnitSnapshot unit,
            float minWidth = 0f,
            bool compactStopLabel = false)
        {
            if (unit == null) return;
            bool locating = MsrLocateBeacon.IsTargetUnit(unit.ReferenceId);
            string lbl = locating ? (compactStopLabel ? "Stop" : "Stop Locate") : "Locate";
            if (MsrImGuiWidgets.Button($"{lbl}##{idSuffix}", locating ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, minWidth))
            {
                if (locating)
                {
                    MsrLocateBeacon.Stop();
                }
                else if (parentRack != null)
                {
                    string posStr = MsrConsoleFormatters.FormatUnitURange(unit);
                    MsrLocateBeacon.StartLocateUnit(parentRack.ReferenceId, unit.ReferenceId,
                        $"{unit.DisplayName} ({posStr} on {parentRack.DisplayName})");
                }
            }
        }
    }
}
