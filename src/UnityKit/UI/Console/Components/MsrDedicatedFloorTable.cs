using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared live Dedicated Group Lease Floor compliance checklist rendered in both the
    /// Contracts Active Inspector and the Groups Policy &amp; Operations view.
    /// </summary>
    internal static class MsrDedicatedFloorTable
    {
        private static readonly List<MsrChecklistRow> RowsBuffer = new List<MsrChecklistRow>(8);

        public static void Draw(MsrConsoleContext ctx, MsrActiveContract contract, string tableIdSuffix = null)
        {
            if (ctx == null || ctx.Snapshot == null || contract == null || !contract.IsDedicatedGroup)
                return;

            MsrNetworkSnapshot snap = ctx.Snapshot;
            MsrGroupSnapshot grp = ctx.FindGroup(contract.GroupName);
            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            int curOvc = MsrHypervisorEngine.GetGroupOvercommitRatio(scopeId, contract.GroupName);

            MsrImGuiWidgets.BadgedSectionHeader(
                "DEDICATED GROUP LEASE FLOOR",
                "Minimum online hardware required at all times",
                contract.IsDedicatedFloorBreached ? "BREACHED" : "COMPLIANT",
                contract.IsDedicatedFloorBreached ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusOk,
                "Dedicated Private Cloud leases enforce a live hardware floor. Pulling servers or losing cooling triggers SLA decay.",
                MsrImGuiStyle.GetTierVec(4));
            ImGui.Spacing();

            RowsBuffer.Clear();
            int hosts = grp != null ? grp.OnlineComputeCount : 0;
            int pCpu = grp != null ? grp.OnlineCpuCores : 0;
            int ram = grp != null ? grp.OnlineRamGb : 0;
            float gpuTf = grp != null ? grp.OnlineGpuTflops : 0f;
            int gpuVram = grp != null ? grp.OnlineGpuVramGb : 0;
            float sanTb = grp != null ? grp.OnlineStorageTb : 0f;
            float sanIo = grp != null ? grp.OnlineStorageThroughputGbps : 0f;

            void AddRow(string spec, string req, string act, bool ok)
            {
                RowsBuffer.Add(MsrChecklistRow.Create(ok, ok ? "OK" : "SHORT", spec, req, act, MsrImGuiStyle.StatusErr));
            }

            if (contract.MinGroupComputeHosts > 0)
                AddRow("Compute Hosts", $"{contract.MinGroupComputeHosts} servers", $"{hosts} online", hosts >= contract.MinGroupComputeHosts);
            if (contract.MinGroupCpuCores > 0)
                AddRow("Physical CPU", $"{contract.MinGroupCpuCores} pCPU", $"{pCpu} pCPU", pCpu >= contract.MinGroupCpuCores);
            if (contract.MinGroupRamGb > 0)
                AddRow("ECC Memory", MsrHardwareSpecs.FormatCapacityGb(contract.MinGroupRamGb), MsrHardwareSpecs.FormatCapacityGb(ram), ram >= contract.MinGroupRamGb);
            if (contract.MinGroupGpuTflops > 0.01f)
                AddRow("GPU Compute", $"{contract.MinGroupGpuTflops:F0} TF", $"{gpuTf:F0} TF", gpuTf >= contract.MinGroupGpuTflops - 0.05f);
            if (contract.MinGroupGpuVramGb > 0)
                AddRow("GPU VRAM", $"{contract.MinGroupGpuVramGb} GB", $"{gpuVram} GB", gpuVram >= contract.MinGroupGpuVramGb);
            if (contract.MinGroupStorageTb > 0.01f)
                AddRow("SAN Capacity", MsrHardwareSpecs.FormatStorageTb(contract.MinGroupStorageTb), MsrHardwareSpecs.FormatStorageTb(sanTb), sanTb >= contract.MinGroupStorageTb - 0.05f);
            if (contract.MinGroupStorageIoGbps > 0.01f)
                AddRow("SAN Throughput", $"{contract.MinGroupStorageIoGbps:F1} GB/s", $"{sanIo:F1} GB/s", sanIo >= contract.MinGroupStorageIoGbps - 0.05f);
            if (contract.MaxGroupOvercommitRatio > 0)
                AddRow("Max vCPU Cap", $"<= {contract.MaxGroupOvercommitRatio}:1", $"{curOvc}:1", curOvc <= contract.MaxGroupOvercommitRatio);

            string id = string.IsNullOrEmpty(tableIdSuffix)
                ? $"##DedFloorTbl_{contract.ContractId}"
                : $"##DedFloorTbl_{contract.ContractId}_{tableIdSuffix}";
            MsrImGuiWidgets.StatusChecklistTable(
                id,
                RowsBuffer,
                requirementHeader: "Floor Spec",
                neededHeader: "Contract Floor",
                actualHeader: "Group Online",
                widestBadgeHint: "SHORT");
        }
    }
}
