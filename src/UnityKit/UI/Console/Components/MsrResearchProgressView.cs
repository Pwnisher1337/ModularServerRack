using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared Layer 2 R&amp;D telemetry visualizers (node status styling, 4-Phase Pipeline Stepper,
    /// active phase progress bar, and R&amp;D SAN accumulation bar) shared by Overview and Research tabs.
    /// </summary>
    internal static class MsrResearchProgressView
    {
        public static Vector4 GetBranchAccent(MsrResearchBranch branch)
        {
            switch (branch)
            {
                case MsrResearchBranch.Silicon:      return MsrImGuiStyle.UnitCompute;
                case MsrResearchBranch.Chassis:      return MsrImGuiStyle.AccentOrange;
                case MsrResearchBranch.SanAndFabric: return MsrImGuiStyle.UnitStorage;
                case MsrResearchBranch.Firmware:     return MsrImGuiStyle.AccentCyan;
                default:                             return MsrImGuiStyle.AccentOrange;
            }
        }

        public static string GetBranchTitle(MsrResearchBranch branch)
        {
            switch (branch)
            {
                case MsrResearchBranch.Silicon:      return "SILICON & COMPUTE";
                case MsrResearchBranch.Chassis:      return "CHASSIS & BLADES";
                case MsrResearchBranch.SanAndFabric: return "SAN & CARRIER FABRIC";
                case MsrResearchBranch.Firmware:     return "MSR-VE FIRMWARE";
                default:                             return "RESEARCH";
            }
        }

        public static void GetNodeStatus(
            MsrResearchNode node,
            out string badgeText,
            out string compactTag,
            out Vector4 accentColor,
            out bool isActive,
            out bool isVerifying,
            out bool isPausedInProgress,
            out bool canStart,
            out string lockReason)
        {
            isActive = node != null && MsrResearchEngine.IsNodeActive(node.Id);
            isVerifying = node != null && !node.Unlocked && node.Phase == MsrResearchPhase.Verifying;
            bool isCancelable = node != null && MsrResearchEngine.CanCancelNode(node.Id);
            isPausedInProgress = !isActive && isCancelable;
            lockReason = string.Empty;
            canStart = node != null && MsrResearchEngine.CanStartNode(node.Id, out lockReason);

            if (node == null)
            {
                badgeText = "NONE";
                compactTag = "NONE";
                accentColor = MsrImGuiStyle.StatusOff;
                return;
            }

            if (node.Unlocked)
            {
                badgeText = "UNLOCKED";
                compactTag = "UNLOCKED";
                accentColor = MsrImGuiStyle.StatusOk;
            }
            else if (isVerifying)
            {
                badgeText = "4. LAB VERIFYING";
                compactTag = $"LAB {node.VerifyFraction * 100f:F0}%";
                accentColor = MsrImGuiStyle.StatusOk;
            }
            else if (isActive && node.IsStorageStalled)
            {
                badgeText = "SAN FULL!";
                compactTag = "SAN FULL!";
                accentColor = MsrImGuiStyle.StatusErr;
            }
            else if (isActive)
            {
                badgeText = MsrResearchEngine.GetPhaseLabel(node.Phase);
                compactTag = $"{node.OverallFraction * 100f:F0}%";
                accentColor = MsrImGuiStyle.AccentOrange;
            }
            else if (isPausedInProgress)
            {
                badgeText = "PAUSED";
                compactTag = $"PAUSED {node.OverallFraction * 100f:F0}%";
                accentColor = MsrImGuiStyle.StatusWarn;
            }
            else if (canStart)
            {
                if (node.IsSoftwareNode)
                {
                    badgeText = $"T{node.TargetTier} SOFTWARE";
                    compactTag = $"T{node.TargetTier} SOFTWARE";
                    accentColor = MsrImGuiStyle.AccentCyan;
                }
                else
                {
                    badgeText = $"TIER {node.TargetTier} READY";
                    compactTag = $"T{node.TargetTier} READY";
                    accentColor = MsrImGuiStyle.GetTierVec(node.TargetTier);
                }
            }
            else
            {
                badgeText = "LOCKED";
                compactTag = "LOCKED";
                accentColor = MsrImGuiStyle.StatusOff;
            }
        }

        /// <summary>
        /// Draws the horizontal 4-Phase R&amp;D Pipeline Stepper for any Research Node.
        /// </summary>
        public static void DrawFourPhaseStepper(string id, MsrResearchNode node, float speedMult)
        {
            if (node == null) return;

            MsrPipelineStepState s1 = node.Unlocked || node.Phase > MsrResearchPhase.Downloading
                ? MsrPipelineStepState.Done
                : (node.Phase == MsrResearchPhase.Downloading ? MsrPipelineStepState.Active : MsrPipelineStepState.Pending);

            MsrPipelineStepState s2 = node.Unlocked || node.Phase > MsrResearchPhase.Computing
                ? MsrPipelineStepState.Done
                : (node.Phase == MsrResearchPhase.Computing
                    ? (node.IsStorageStalled ? MsrPipelineStepState.Error : MsrPipelineStepState.Active)
                    : MsrPipelineStepState.Pending);

            MsrPipelineStepState s3 = node.Unlocked || node.Phase > MsrResearchPhase.Uploading
                ? MsrPipelineStepState.Done
                : (node.Phase == MsrResearchPhase.Uploading ? MsrPipelineStepState.Active : MsrPipelineStepState.Pending);

            MsrPipelineStepState s4 = node.Unlocked
                ? MsrPipelineStepState.Done
                : (node.Phase == MsrResearchPhase.Verifying ? MsrPipelineStepState.Active : MsrPipelineStepState.Pending);

            float verifyScaled = speedMult > 0.01f ? node.EffectiveVerifySeconds / speedMult : node.EffectiveVerifySeconds;
            string sub1 = s1 == MsrPipelineStepState.Active
                ? $"{node.DownloadFraction * 100f:F0}% · {node.DownloadDatasetGb:F0} GB"
                : $"{node.DownloadDatasetGb:F0} GB WAN";
            string sub2 = s2 == MsrPipelineStepState.Error
                ? "SAN FULL!"
                : s2 == MsrPipelineStepState.Active
                    ? $"{node.ComputeFraction * 100f:F0}% · {MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)}"
                    : $"{MsrResearchEngine.FormatRp(node.RequiredRp)} · {MsrHardwareSpecs.FormatStorageTb(node.EffectiveStorageTb)}";
            string sub3 = s3 == MsrPipelineStepState.Active
                ? $"{node.UploadFraction * 100f:F0}% · {node.UploadTelemetryGb:F0} GB"
                : $"{node.UploadTelemetryGb:F0} GB Lab";
            string sub4 = s4 == MsrPipelineStepState.Active
                ? $"{node.VerifyFraction * 100f:F0}% · {MsrConsoleFormatters.FormatTimeShort(speedMult > 0.01f ? node.RemainingVerifySec / speedMult : node.RemainingVerifySec)}"
                : MsrConsoleFormatters.FormatTimeShort(verifyScaled);

            MsrImGuiWidgets.PipelineStepper(
                id,
                new MsrPipelineStep("1. Ingest", s1, sub1),
                new MsrPipelineStep("2. Lab", s2, sub2),
                new MsrPipelineStep("3. Upload", s3, sub3),
                new MsrPipelineStep("4. Verify", s4, sub4));
        }

        private static string FormatShortRp(double rp)
        {
            if (rp >= 1_000_000_000.0) return $"{rp / 1_000_000_000.0:0.##}B";
            if (rp >= 1_000_000.0)     return $"{rp / 1_000_000.0:0.#}M";
            if (rp >= 1_000.0)         return $"{rp / 1_000.0:0.#}k";
            return $"{rp:0}";
        }

        /// <summary>
        /// Draws the active phase progress meter for a Research Node (compact mode for Overview sidebar, detailed mode for Research tab).
        /// </summary>
        public static void DrawNodePhaseBar(MsrResearchNode node, float worldRpPerSec, float speedMult, bool compact = false)
        {
            if (node == null) return;

            if (node.Phase == MsrResearchPhase.Downloading)
            {
                string eta = MsrConsoleFormatters.FormatEta(node.DownloadDatasetGb - node.DownloadDoneGb, node.LastTransferRateGBps);
                string val = compact
                    ? $"{node.DownloadFraction * 100f:F0}% · ETA {eta}"
                    : $"{node.DownloadDoneGb:F1}/{node.DownloadDatasetGb:F0} GB ({node.DownloadFraction * 100f:F0}%) · ETA {eta}";
                MsrKit.Meter("1. Ingest", node.DownloadFraction, val, MsrTone.Info,
                    hint: $"Phase 1 Download: {node.DownloadDoneGb:F1} / {node.DownloadDatasetGb:F0} GB · {node.TransferBottleneck} · ETA {eta}");
            }
            else if (node.Phase == MsrResearchPhase.Computing)
            {
                string eta = MsrConsoleFormatters.FormatResearchEta(node.RemainingRp, worldRpPerSec);
                string val = node.IsStorageStalled
                    ? $"SAN FULL ({node.ComputeFraction * 100f:F0}%) — Add Storage!"
                    : compact
                        ? $"{node.ComputeFraction * 100f:F0}% · {worldRpPerSec:F0} RP/s · {eta}"
                        : $"{FormatShortRp(node.ProgressRp)}/{FormatShortRp(node.RequiredRp)} ({node.ComputeFraction * 100f:F0}%) · {eta}";
                MsrTone tone = node.IsStorageStalled ? MsrTone.Danger : MsrTone.Brand;
                MsrKit.Meter("2. Compute", node.ComputeFraction, val, tone,
                    hint: $"Phase 2 Compute: {MsrResearchEngine.FormatRp(node.ProgressRp)} / {MsrResearchEngine.FormatRp(node.RequiredRp)} ({node.ComputeFraction * 100f:F1}%) · {worldRpPerSec:F1} RP/s · ETA {eta}");
            }
            else if (node.Phase == MsrResearchPhase.Uploading)
            {
                string eta = MsrConsoleFormatters.FormatEta(node.UploadTelemetryGb - node.UploadDoneGb, node.LastTransferRateGBps);
                string val = compact
                    ? $"{node.UploadFraction * 100f:F0}% · ETA {eta}"
                    : $"{node.UploadDoneGb:F1}/{node.UploadTelemetryGb:F0} GB ({node.UploadFraction * 100f:F0}%) · ETA {eta}";
                MsrKit.Meter("3. Upload", node.UploadFraction, val, MsrTone.Ok,
                    hint: $"Phase 3 Lab Upload: {node.UploadDoneGb:F1} / {node.UploadTelemetryGb:F0} GB · {node.TransferBottleneck} · ETA {eta}");
            }
            else if (node.Phase == MsrResearchPhase.Verifying)
            {
                float remSec = speedMult > 0.01f ? node.RemainingVerifySec / speedMult : node.RemainingVerifySec;
                string val = $"{node.VerifyFraction * 100f:F0}% · {MsrConsoleFormatters.FormatTimeShort(remSec)} left";
                MsrKit.Meter("4. Verify", node.VerifyFraction, val, MsrTone.Ok,
                    hint: $"Phase 4 Orbital Blueprint Certification: {node.VerifyFraction * 100f:F0}% · ETA {MsrConsoleFormatters.FormatTimeShort(remSec)}");
            }
            else if (node.Unlocked)
            {
                MsrKit.Meter("Certified", 1f, "Available in Electronics Printers", MsrTone.Ok);
            }
        }

        /// <summary>
        /// Draws the live Accumulated R&amp;D SAN Dataset meter for a node holding or requiring SAN scratch space.
        /// </summary>
        public static void DrawSanAccumulationBar(MsrResearchNode node, float totalRdPoolTb)
        {
            if (node == null) return;
            float effTb = node.EffectiveStorageTb;
            float sanFrac = effTb > 0.01f ? node.AccumulatedStorageTb / effTb : 0f;
            MsrTone tone = node.IsStorageStalled ? MsrTone.Danger
                         : (totalRdPoolTb > 0.01f && node.AccumulatedStorageTb > totalRdPoolTb * 0.85f ? MsrTone.Warn : MsrTone.Brand);
            MsrKit.Meter(
                "SAN Dataset",
                sanFrac,
                $"{MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(effTb)} · Pool {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)}",
                tone,
                hint: $"Accumulated R&D SAN Dataset: {MsrHardwareSpecs.FormatStorageTb(node.AccumulatedStorageTb)} / {MsrHardwareSpecs.FormatStorageTb(effTb)} (World R&D SAN Pool: {MsrHardwareSpecs.FormatStorageTb(totalRdPoolTb)})");
        }
    }
}
