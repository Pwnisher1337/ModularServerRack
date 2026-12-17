using ModularServerRack.Models;
using ModularServerRack.Simulation;

namespace ModularServerRack.UI
{
    internal enum MsrProgressionStage
    {
        ClosetSetup = 1,
        PressurizedServerRoom = 2,
        EnterpriseDatacenter = 3,
        FrontierMegaproject = 4
    }

    /// <summary>
    /// Pure, allocation-free evaluator deriving the player's current datacenter lifecycle stage
    /// from world and network snapshot state without hiding or locking active capabilities.
    /// </summary>
    internal static class MsrProgressionTracker
    {
        public static int GetHighestUnlockedTier()
        {
            int t1 = MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Silicon);
            int t2 = MsrResearchEngine.GetHighestUnlockedTier(MsrResearchBranch.Chassis);
            int t3 = MsrResearchEngine.GetHighestUnlockedStorageTier();
            int t4 = MsrResearchEngine.GetHighestUnlockedNetworkTier();
            int best = t1 > t2 ? t1 : t2;
            if (t3 > best) best = t3;
            return t4 > best ? t4 : best;
        }

        public static MsrProgressionStage EvaluateStage(MsrNetworkSnapshot snap)
        {
            if (GetHighestUnlockedTier() >= 4 || (snap != null && snap.OnlineRacks >= 10) || HasHeavyBladeH2(snap))
                return MsrProgressionStage.FrontierMegaproject;

            if (MsrResearchEngine.CountUnlockedNodes() > 0 ||
                MsrHypervisorEngine.GetHighestRank() >= 2 ||
                CountOnlineComputeHosts(snap) >= 3)
            {
                return MsrProgressionStage.EnterpriseDatacenter;
            }

            if (MsrHypervisorEngine.ActiveContracts.Count > 0 ||
                MsrHypervisorEngine.RecentHistory.Count > 0 ||
                HasCompletedAnyContract() ||
                (snap != null && (snap.TotalRacks > 1 || snap.HasFirewall)) ||
                MsrResearchEngine.GetActiveNode() != null ||
                MsrResearchEngine.CountVerifyingNodes() > 0)
            {
                return MsrProgressionStage.PressurizedServerRoom;
            }

            return MsrProgressionStage.ClosetSetup;
        }

        private static bool HasCompletedAnyContract()
        {
            MsrPathReputation[] reps = MsrHypervisorEngine.Reputations;
            for (int i = 0; i < reps.Length; i++)
            {
                if (reps[i].CompletedContracts > 0)
                    return true;
            }
            return false;
        }

        private static int CountOnlineComputeHosts(MsrNetworkSnapshot snap)
        {
            if (snap == null) return 0;
            int count = 0;
            for (int g = 0; g < snap.Groups.Count; g++)
                count += snap.Groups[g].OnlineComputeCount;
            count += snap.UnassignedGroup.OnlineComputeCount;
            return count;
        }

        private static bool HasHeavyBladeH2(MsrNetworkSnapshot snap)
        {
            if (snap == null) return false;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rack = snap.Racks[r];
                for (int u = 0; u < rack.Units.Count; u++)
                {
                    MsrUnitSnapshot unit = rack.Units[u];
                    if (unit.Kind != MsrUnitKind.BladeChassis4U || unit.Blades == null) continue;
                    for (int b = 0; b < unit.Blades.Length; b++)
                    {
                        MsrUnitSnapshot blade = unit.Blades[b];
                        if (blade != null && blade.BladeKind == BladeModelKind.Heavy)
                            return true;
                    }
                }
            }
            return false;
        }
    }
}
