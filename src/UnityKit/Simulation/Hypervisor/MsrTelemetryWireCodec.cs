using System;
using System.Globalization;
using System.Text;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Pure-C# wire &amp; save-file codec for CON|, CTEL|, VTEL|, and ATEL| lines shared directly between
    /// <see cref="MsrHypervisorPersistence"/> and <c>tools/SimBench</c> so persistence round-trips and
    /// legacy V7 backward compatibility are verified against the exact production serializer/parser.
    /// Zero UnityEngine scene dependencies.
    /// </summary>
    internal static class MsrTelemetryWireCodec
    {
        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%", "%25").Replace("|", "%7C").Replace("\r", "").Replace("\n", " ");
        }

        public static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("%7C", "|").Replace("%25", "%");
        }

        public static void AppendContractLine(StringBuilder sb, MsrActiveContract c)
        {
            if (sb == null || c == null) return;
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(inv,
                "CON|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12:R}|{13:R}|{14:R}|{15}|{16}|{17}|{18}|{19:R}|{20:R}|{21:R}|{22}|{23}|{24}|{25}|{26:R}|{27:R}|{28}|{29:R}|{30:R}|{31:R}|{32:R}|{33:R}|{34:R}|{35:R}|{36:R}|{37}|{38:R}|{39:R}|{40}|{41}|{42}|{43}|{44}|{45}|{46:R}|{47:R}|{48:R}|{49}|{50}|{51}|{52}|{53}|{54}|{55:R}|{56:R}|{57}|{58:R}|{59:R}|{60:R}|{61}|{62:R}|{63:R}|{64:R}|{65:R}|{66:R}|{67}|{68:R}|{69}|{70}|{71}|{72}|{73:R}|{74}|{75:R}|{76}|{77}|{78:R}|{79}|{80}|{81:R}|{82:R}|{83}|{84}|{85}|{86}|{87}|{88}|{89:R}|{90}|{91}|{92}|{93}|{94:R}|{95}|{96}",
                c.ContractId, Esc(c.ClientName), Esc(c.Title), Esc(c.VmPrefix), (int)c.Path, (int)c.Mode, c.Tier,
                Esc(c.GroupName), c.AnchorRackRefId, c.AutoApproveScaling ? 1 : 0,
                c.MinVms, c.MaxVms, c.MinExtraStorageTb, c.MaxExtraStorageTb, c.CurrentExtraStorageTb,
                c.VmCpuCores, c.VmRamGb, c.VmGpuCores, c.VmGpuVramGb,
                c.VmStorageTb, c.VmStorageIoGbps, c.VmWanGbps,
                c.MinWanTier, c.RequiresPinFirewall ? 1 : 0, c.RequiresBlackBoxL2 ? 1 : 0, c.StrictZeroThrottle ? 1 : 0,
                c.ExpansionVmDownloadGb, c.UploadResultGb,
                (int)c.Phase, c.AgeSeconds, c.CycleTimerSeconds, c.SlaHealth,
                c.TransferTotalGb, c.TransferDoneGb,
                c.BatchTotalUnits, c.BatchProgressUnits, c.BatchDeadlineRemainingSec,
                Esc(c.MigratingToGroup), c.MigrationTotalGb, c.MigrationDoneGb,
                c.BasePayoutPerCycle, c.CurrentPayoutPerCycle, c.ReputationReward,
                c.TotalEarnedCredits, c.CyclesPaid, c.NextVmSequence, c.NextScalingTimerSec,
                c.OffboardNoticeRemainingSec, c.OffboardNoticeTotalSec,
                (int)c.Size, c.MinGroupComputeHosts, c.MinGroupCpuCores, c.MinGroupRamGb,
                c.MinGroupGpuCores, c.MinGroupGpuVramGb, c.MinGroupStorageTb, c.MinGroupStorageIoGbps,
                c.MaxGroupOvercommitRatio, c.DynamicOrchestratorTimerSec, c.DynamicTargetLoadFrac, c.LiveExtraStorageTb,
                (int)c.DiurnalProfile, c.CycleUsageIntegral, c.ContractTermSeconds, c.CyclePayableSeconds,
                c.BatchInitialDeadlineSeconds, c.BatchLastCheckpointUnits, c.BatchForbidInterruptions ? 1 : 0,
                c.BatchCheckpointBurstRemainingSec, c.VlanId, c.MigratingToScopeId, c.MigratingToVlanId,
                c.TermDays, c.TermElapsedSeconds, (int)c.BillingCadence,
                c.LockedMarketRateMultiplier, (int)c.RenewalState, c.RenewalProposedTermDays,
                c.RenewalProposedMarketMult, c.RenewalsCompleted, c.EarlyBreakPenaltyApplied ? 1 : 0,
                c.StatementElapsedSec, c.StatementHealthySec, c.StatementAccruedCr,
                Esc(c.ClearanceRouteId),
                (int)c.Faction, Esc(c.StoryChapterId), c.StoryStage, Esc(c.StoryBrief),
                c.InitialDownloadGb, Esc(c.PreferredStoragePool), Esc(c.MigratingToPool),
                c.AwaitingReplicaFailover ? 1 : 0, c.IsReplicaLanRestore ? 1 : 0, c.TermCleanDeliverySec,
                c.DedicatedFirewallRefId, c.IsLegacyNetworkGrace ? 1 : 0));
        }

        public static bool TryParseContractLine(
            string[] p,
            bool isPreV4Save,
            bool isPreV6Save,
            out MsrActiveContract parsed)
        {
            parsed = null;
            if (p == null || p.Length < 48) return false;

            int conId = ParseInt(p[1]);
            var conPath = (MsrHostingPathKind)ClampInt(ParseInt(p[5]), 0, 7);
            var conMode = (MsrWorkloadMode)ClampInt(ParseInt(p[6]), 0, 1);
            int conTier = ClampInt(ParseInt(p[7], 1), 1, 4);
            float cycTimer = Math.Max(0f, ParseFloat(p[31]));
            float parsedSla = ClampFloat(ParseFloat(p[32], 100f), 0f, 100f);
            float rawUsageInt = p.Length >= 64 ? Math.Max(0f, ParseFloat(p[63])) : cycTimer;
            float initPaySec;
            float initUsageInt;
            if (p.Length >= 66)
            {
                initPaySec = ClampFloat(ParseFloat(p[65]), 0f, cycTimer + 2f);
                initUsageInt = rawUsageInt;
            }
            else if (parsedSla >= MsrHypervisorEngine.SlaPayoutMinHealth)
            {
                float sf = ClampFloat(parsedSla / 100f, MsrHypervisorEngine.SlaPayoutMinHealth / 100f, 1f);
                initPaySec = cycTimer * sf;
                initUsageInt = rawUsageInt * sf;
            }
            else
            {
                initPaySec = 0f;
                initUsageInt = 0f;
            }

            int vmGpuCores = isPreV4Save
                ? MsrHardwareSpecs.MigrateLegacyTflopsToGpuCores(ParseFloat(p[18]), conTier)
                : ParseInt(p[18]);
            int minGrpGpuCores = p.Length >= 55
                ? (isPreV4Save
                    ? MsrHardwareSpecs.MigrateLegacyTflopsToGpuCores(ParseFloat(p[54]), conTier)
                    : ParseInt(p[54]))
                : 0;
            float batchTotal = ParseFloat(p[35]);
            float batchProg = ParseFloat(p[36]);
            float batchRem = ParseFloat(p[37]);
            float ageSec = ParseFloat(p[30]);
            float initDeadline = p.Length >= 67 ? Math.Max(0f, ParseFloat(p[66])) : Math.Max(batchRem, ageSec + batchRem);
            float lastCkpt = p.Length >= 68
                ? Math.Max(0f, ParseFloat(p[67]))
                : (batchTotal > 0.01f ? (float)(Math.Floor(Math.Max(0f, batchProg / batchTotal) * 5f + 0.001f) * 0.20 * batchTotal) : 0f);
            bool forbidInt = p.Length >= 69 && ParseInt(p[68]) != 0;
            float burstRem = p.Length >= 70 ? Math.Max(0f, ParseFloat(p[69])) : 0f;

            var conSize = p.Length >= 51
                ? (MsrContractSize)ClampInt(ParseInt(p[50]), 0, 3)
                : MsrContractGenerator.InferSizeFromVmCount(Math.Max(1, ParseInt(p[11], 1)), Math.Max(1, ParseInt(p[12], 1)));
            int termDays = p.Length >= 74 ? ParseInt(p[73]) : 0;
            float termSec = p.Length >= 65 ? Math.Max(0f, ParseFloat(p[64])) : 0f;
            float termElap = p.Length >= 75 ? Math.Max(0f, ParseFloat(p[74])) : 0f;
            var cadence = p.Length >= 76
                ? (MsrBillingCadence)ClampInt(ParseInt(p[75]), 0, 2)
                : MsrCalendarAndMarketMath.ResolveBillingCadence(termDays);
            float lockedMkt = p.Length >= 77 ? ClampFloat(ParseFloat(p[76], 1.0f), 0.50f, MsrWorkloadDirector.MaxLoyaltyMarketMultiplier) : 1.0f;
            var renState = p.Length >= 78 ? (MsrRenewalState)ClampInt(ParseInt(p[77]), 0, 3) : MsrRenewalState.None;
            int renPropDays = p.Length >= 79 ? ParseInt(p[78]) : 0;
            float renPropMkt = p.Length >= 80 ? ClampFloat(ParseFloat(p[79], 1.0f), 0.50f, MsrWorkloadDirector.MaxLoyaltyMarketMultiplier) : 1.0f;
            int renewalsDone = p.Length >= 81 ? Math.Max(0, ParseInt(p[80])) : 0;
            bool earlyApplied = p.Length >= 82 && ParseInt(p[81]) != 0;
            float stmtElap = p.Length >= 83 ? Math.Max(0f, ParseFloat(p[82])) : 0f;
            float stmtHealthy = p.Length >= 84 ? Math.Max(0f, ParseFloat(p[83])) : 0f;
            long stmtAccrued = p.Length >= 85 ? Math.Max(0L, ParseLong(p[84])) : 0L;

            if ((isPreV6Save || termDays <= 0) && conMode == MsrWorkloadMode.SlaContinuous)
            {
                termDays = MsrCalendarAndMarketMath.InferLegacyActiveTermDays(conTier, conSize == MsrContractSize.DedicatedGroup);
                termSec = termDays * MsrCalendarAndMarketMath.ContractDaySeconds;
                termElap = Math.Min(ageSec, Math.Max(0f, termSec - MsrCalendarAndMarketMath.ContractDaySeconds * 2f));
                cadence = MsrCalendarAndMarketMath.ResolveBillingCadence(termDays);
                lockedMkt = 1.0f;
            }

            parsed = new MsrActiveContract
            {
                ContractId = conId,
                ClientName = Unesc(p[2]),
                Title = Unesc(p[3]),
                VmPrefix = Unesc(p[4]),
                Path = conPath,
                Mode = conMode,
                Tier = conTier,
                GroupName = Unesc(p[8]),
                AnchorRackRefId = ParseLong(p[9]),
                AutoApproveScaling = ParseInt(p[10]) != 0,
                MinVms = Math.Max(1, ParseInt(p[11], 1)),
                MaxVms = Math.Max(1, ParseInt(p[12], 1)),
                MinExtraStorageTb = ParseFloat(p[13]),
                MaxExtraStorageTb = ParseFloat(p[14]),
                CurrentExtraStorageTb = ParseFloat(p[15]),
                VmCpuCores = ParseInt(p[16], 4),
                VmRamGb = ParseInt(p[17], 8),
                VmGpuCores = vmGpuCores,
                VmGpuVramGb = ParseInt(p[19]),
                VmStorageTb = ParseFloat(p[20], 1f),
                VmStorageIoGbps = ParseFloat(p[21], 0.5f),
                VmWanGbps = ParseFloat(p[22]),
                MinWanTier = ParseInt(p[23]),
                RequiresPinFirewall = ParseInt(p[24]) != 0,
                RequiresBlackBoxL2 = ParseInt(p[25]) != 0,
                StrictZeroThrottle = ParseInt(p[26]) != 0,
                ExpansionVmDownloadGb = ParseFloat(p[27], 1.5f),
                UploadResultGb = ParseFloat(p[28]),
                Phase = (MsrContractPhase)ClampInt(ParseInt(p[29]), 0, 6),
                AgeSeconds = ageSec,
                CycleTimerSeconds = cycTimer,
                SlaHealth = parsedSla,
                TransferTotalGb = ParseFloat(p[33]),
                TransferDoneGb = ParseFloat(p[34]),
                BatchTotalUnits = batchTotal,
                BatchProgressUnits = batchProg,
                BatchDeadlineRemainingSec = batchRem,
                BatchInitialDeadlineSeconds = initDeadline,
                BatchLastCheckpointUnits = lastCkpt,
                BatchForbidInterruptions = forbidInt,
                BatchCheckpointBurstRemainingSec = burstRem,
                MigratingToGroup = Unesc(p[38]),
                MigrationTotalGb = ParseFloat(p[39]),
                MigrationDoneGb = ParseFloat(p[40]),
                BasePayoutPerCycle = ParseInt(p[41], 250),
                CurrentPayoutPerCycle = ParseInt(p[42], 250),
                ReputationReward = ParseInt(p[43], 25),
                TotalEarnedCredits = ParseLong(p[44]),
                CyclesPaid = ParseInt(p[45]),
                NextVmSequence = Math.Max(1, ParseInt(p[46], 1)),
                NextScalingTimerSec = ParseFloat(p[47], 90f),
                OffboardNoticeRemainingSec = p.Length >= 49 ? ParseFloat(p[48]) : 0f,
                OffboardNoticeTotalSec = p.Length >= 50 ? ParseFloat(p[49]) : 0f,
                Size = conSize,
                MinGroupComputeHosts = p.Length >= 52 ? ParseInt(p[51]) : 0,
                MinGroupCpuCores = p.Length >= 53 ? ParseInt(p[52]) : 0,
                MinGroupRamGb = p.Length >= 54 ? ParseInt(p[53]) : 0,
                MinGroupGpuCores = minGrpGpuCores,
                MinGroupGpuVramGb = p.Length >= 56 ? ParseInt(p[55]) : 0,
                MinGroupStorageTb = p.Length >= 57 ? ParseFloat(p[56]) : 0f,
                MinGroupStorageIoGbps = p.Length >= 58 ? ParseFloat(p[57]) : 0f,
                MaxGroupOvercommitRatio = p.Length >= 59 ? ParseInt(p[58]) : 0,
                DynamicOrchestratorTimerSec = p.Length >= 60 ? ParseFloat(p[59], 45f) : 45f,
                DynamicTargetLoadFrac = p.Length >= 61 ? ParseFloat(p[60], 0.55f) : 0.55f,
                LiveExtraStorageTb = p.Length >= 62 ? Math.Max(0f, ParseFloat(p[61])) : 0f,
                DiurnalProfile = p.Length >= 63
                    ? (MsrDiurnalProfile)ClampInt(ParseInt(p[62]), 0, 2)
                    : MsrLivingVmSim.InferDefaultDiurnalProfile(conPath, conMode, conId),
                CycleUsageIntegral = initUsageInt,
                ContractTermSeconds = termSec,
                CyclePayableSeconds = initPaySec,
                VlanId = p.Length >= 71 ? ClampVlanId(ParseInt(p[70], 1)) : 1,
                MigratingToScopeId = p.Length >= 72 ? ParseLong(p[71]) : 0L,
                MigratingToVlanId = p.Length >= 73 ? ClampVlanId(ParseInt(p[72], 1)) : 1,
                TermDays = termDays,
                TermElapsedSeconds = termElap,
                BillingCadence = cadence,
                LockedMarketRateMultiplier = lockedMkt,
                RenewalState = renState,
                RenewalProposedTermDays = renPropDays,
                RenewalProposedMarketMult = renPropMkt,
                RenewalsCompleted = renewalsDone,
                EarlyBreakPenaltyApplied = earlyApplied,
                StatementElapsedSec = stmtElap,
                StatementHealthySec = stmtHealthy,
                StatementAccruedCr = stmtAccrued,
                ClearanceRouteId = p.Length >= 86 ? Unesc(p[85]) : string.Empty,
                Faction = p.Length >= 87
                    ? (MsrFactionId)ClampInt(ParseInt(p[86]), 0, MsrFactionCatalog.FactionCount)
                    : MsrFactionCatalog.ResolveFaction(MsrFactionId.None, Unesc(p[2]), conPath),
                StoryChapterId = p.Length >= 88 ? Unesc(p[87]) : string.Empty,
                StoryStage = p.Length >= 89 ? Math.Max(0, ParseInt(p[88])) : 0,
                StoryBrief = p.Length >= 90 ? Unesc(p[89]) : string.Empty,
                InitialDownloadGb = p.Length >= 91 ? Math.Max(1f, ParseFloat(p[90], 4f)) : Math.Max(4f, ParseFloat(p[33], 4f)),
                PreferredStoragePool = p.Length >= 92 ? Unesc(p[91]) : string.Empty,
                MigratingToPool = p.Length >= 93 ? Unesc(p[92]) : string.Empty,
                AwaitingReplicaFailover = p.Length >= 94 && ParseInt(p[93]) != 0,
                IsReplicaLanRestore = p.Length >= 95 && ParseInt(p[94]) != 0,
                TermCleanDeliverySec = p.Length >= 96 ? Math.Max(0f, ParseFloat(p[95], termElap)) : termElap,
                DedicatedFirewallRefId = p.Length >= 97 ? ParseLong(p[96]) : 0L,
                // Pre-Phase-2 saves (p.Length < 98) automatically get soft Legacy Network Grace so existing contracts never crash!
                IsLegacyNetworkGrace = p.Length >= 98 ? (ParseInt(p[97]) != 0) : true
            };
            return true;
        }

        public static void AppendContractTelemetryLine(StringBuilder sb, MsrActiveContract c)
        {
            if (sb == null || c == null) return;
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(inv, "CTEL|{0}|{1:R}|{2}|{3:R}|{4}|{5}|{6}|{7}|{8:R}|{9:R}|{10:R}|{11:R}|{12:R}|{13:R}|{14:R}|{15}|{16:R}|{17:R}",
                c.ContractId, c.LastTransferRateGBps, Esc(c.TransferBottleneck),
                c.LastMigrationRateGBps, Esc(c.MigrationBottleneck), Esc(c.HealthNote),
                c.IsDedicatedFloorBreached ? 1 : 0,
                (int)c.SlaFaultSeverity, c.LiveUsageIndex, c.LiveRateCrHr, c.LiveExtraStorageIoGbps,
                c.WorstVmDelayMs, c.GroupSanIoDelayMs, c.LiveBatchSpeedRatio, c.ReplicaFailoverCutoverRemainingSec,
                (int)c.WorkloadPhase, c.TotalLiveReadGBps, c.TotalLiveWriteGBps));
        }

        public static bool TryApplyContractTelemetryLine(string[] p, MsrActiveContract cTel)
        {
            if (p == null || cTel == null || p.Length < 7) return false;
            cTel.LastTransferRateGBps = ParseFloat(p[2]);
            cTel.TransferBottleneck = Unesc(p[3]);
            cTel.LastMigrationRateGBps = ParseFloat(p[4]);
            cTel.MigrationBottleneck = Unesc(p[5]);
            cTel.HealthNote = Unesc(p[6]);
            if (p.Length >= 8)
                cTel.IsDedicatedFloorBreached = ParseInt(p[7]) != 0;
            if (p.Length >= 9)
                cTel.SlaFaultSeverity = (MsrSlaFaultSeverity)ClampInt(ParseInt(p[8]), 0, 2);
            if (p.Length >= 11)
            {
                cTel.LiveUsageIndex = ParseFloat(p[9], 1f);
                cTel.LiveRateCrHr = Math.Max(0f, ParseFloat(p[10]));
            }
            if (p.Length >= 12)
                cTel.LiveExtraStorageIoGbps = Math.Max(0f, ParseFloat(p[11]));
            if (p.Length >= 15)
            {
                cTel.WorstVmDelayMs = Math.Max(0f, ParseFloat(p[12]));
                cTel.GroupSanIoDelayMs = Math.Max(0f, ParseFloat(p[13]));
                cTel.LiveBatchSpeedRatio = Math.Max(0f, ParseFloat(p[14], 1f));
            }
            if (p.Length >= 16)
                cTel.ReplicaFailoverCutoverRemainingSec = Math.Max(0f, ParseFloat(p[15]));
            if (p.Length >= 17)
                cTel.WorkloadPhase = (MsrWorkloadPhase)ClampInt(ParseInt(p[16]), 0, MsrWorkloadDirector.PhaseCount - 1);
            if (p.Length >= 19)
            {
                cTel.TotalLiveReadGBps = Math.Max(0f, ParseFloat(p[17]));
                cTel.TotalLiveWriteGBps = Math.Max(0f, ParseFloat(p[18]));
            }
            return true;
        }

        public static void AppendVmTelemetryLine(StringBuilder sb, int contractId, int vmIndex, MsrVmInstance vm)
        {
            if (sb == null || vm == null) return;
            var inv = CultureInfo.InvariantCulture;
            int clkFlags = (vm.IsCpuClockCapped ? 1 : 0)
                         | (vm.IsGpuClockCapped ? 2 : 0)
                         | ((vm.CpuClockOverrunMs > 0.01f || vm.GpuClockOverrunMs > 0.01f) ? 4 : 0);
            sb.AppendLine(string.Format(inv, "VTEL|{0}|{1}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}|{8}|{9:R}|{10:R}|{11:R}|{12:R}|{13:R}|{14:R}|{15:R}|{16:R}|{17}|{18:R}|{19:R}|{20:R}|{21:R}",
                contractId, vmIndex, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, vm.ContentionPct, Esc(vm.StatusNote),
                vm.LiveRamGb, vm.LiveGpuMhz, vm.LiveGpuDuty, vm.LiveStorageIoGbps, vm.LiveWanGbps, vm.LiveLanGbps,
                vm.DemandGpuMhz, vm.EffectiveDelayMs, clkFlags,
                vm.LiveStorageReadGBps, vm.LiveStorageWriteGBps, vm.LiveIoWaitFrac, vm.DemandWanGbps));
        }

        public static bool TryApplyVmTelemetryLine(string[] p, MsrActiveContract vc)
        {
            if (p == null || vc == null || p.Length < 10) return false;
            int vmIdx = ParseInt(p[2], -1);
            if (vmIdx < 0 || vmIdx >= vc.Vms.Count) return false;

            MsrVmInstance vm = vc.Vms[vmIdx];
            vm.HostComputeName = Unesc(p[3]);
            vm.HostRackName = Unesc(p[4]);
            vm.DemandCpuMhz = ParseFloat(p[5]);
            vm.LiveCpuMhz = ParseFloat(p[6]);
            vm.LiveCpuDuty = ParseFloat(p[7]);
            vm.ContentionPct = ParseFloat(p[8]);
            vm.StatusNote = Unesc(p[9]);
            if (p.Length >= 16)
            {
                vm.LiveRamGb = ParseFloat(p[10]);
                vm.LiveGpuMhz = ParseFloat(p[11]);
                vm.LiveGpuDuty = ParseFloat(p[12]);
                vm.LiveStorageIoGbps = ParseFloat(p[13]);
                vm.LiveWanGbps = ParseFloat(p[14]);
                vm.LiveLanGbps = ParseFloat(p[15]);
                vm.GpuLoadProfile = MsrLivingVmSim.ResolveGpuLoadProfile(vm.Name, vc.Path, vc.Mode, vm.GpuCores);
            }
            if (p.Length >= 19)
            {
                vm.DemandGpuMhz = ParseFloat(p[16]);
                vm.EffectiveDelayMs = Math.Max(0f, ParseFloat(p[17]));
                int clkFlags = ParseInt(p[18]);
                vm.IsCpuClockCapped = (clkFlags & 1) != 0;
                vm.IsGpuClockCapped = (clkFlags & 2) != 0;
                vm.CpuClockOverrunMs = (clkFlags & 4) != 0 ? vm.EffectiveDelayMs : 0f;
            }
            if (p.Length >= 23)
            {
                vm.LiveStorageReadGBps = Math.Max(0f, ParseFloat(p[19]));
                vm.LiveStorageWriteGBps = Math.Max(0f, ParseFloat(p[20]));
                vm.LiveIoWaitFrac = ClampFloat(ParseFloat(p[21]), 0f, 1f);
                vm.DemandWanGbps = Math.Max(0f, ParseFloat(p[22]));
            }
            return true;
        }

        public static void AppendArrayTelemetryLine(StringBuilder sb, MsrStorageArrayState arr)
        {
            if (sb == null || arr == null || arr.StorageRefId == 0L) return;
            var inv = CultureInfo.InvariantCulture;
            sb.AppendFormat(inv, "ATEL|{0}|{1}|{2:R}|{3:R}|{4:R}|{5:R}|{6:R}|{7:R}|{8}|{9}|{10}|",
                arr.StorageRefId, (int)arr.Health,
                arr.LiveUsedTb, arr.AllocatedTb, arr.LiveIoGbps,
                arr.ArraySanIoDelayMs, arr.LastRebuildRateGBps, arr.SpareDelaySec,
                arr.IsSanFull ? 1 : 0, arr.IsSanHigh ? 1 : 0,
                arr.HostedVolumeCount);
            for (int bi = 0; bi < 8; bi++)
            {
                if (bi > 0) sb.Append(',');
                sb.Append((int)arr.BayRoles[bi]);
            }
            sb.Append('|');
            sb.Append(arr.IsNvmeStandby ? '1' : '0');
            sb.Append('|');
            sb.Append(Esc(arr.PoolName));
            sb.AppendFormat(inv, "|{0:R}|{1:R}|{2:R}|{3:R}|{4:R}",
                arr.ReplicaReservedTb, arr.SanReplicationDelayMs,
                arr.LiveReadIoGbps, arr.LiveWriteIoGbps, arr.ActiveTxgFlushGBps);
            sb.AppendLine();
        }

        public static bool TryApplyArrayTelemetryLine(string[] p, MsrStorageArrayState arr)
        {
            if (p == null || arr == null || p.Length < 12) return false;
            arr.Health = (MsrArrayHealth)ClampInt(ParseInt(p[2]), 0, 4);
            arr.LiveUsedTb = Math.Max(0f, ParseFloat(p[3]));
            arr.AllocatedTb = Math.Max(0f, ParseFloat(p[4]));
            arr.LiveIoGbps = Math.Max(0f, ParseFloat(p[5]));
            arr.ArraySanIoDelayMs = Math.Max(0f, ParseFloat(p[6]));
            arr.LastRebuildRateGBps = Math.Max(0f, ParseFloat(p[7]));
            arr.SpareDelaySec = Math.Max(0f, ParseFloat(p[8]));
            arr.IsSanFull = ParseInt(p[9]) != 0;
            arr.IsSanHigh = ParseInt(p[10]) != 0;
            arr.HostedVolumeCount = Math.Max(0, ParseInt(p[11]));
            arr.HasTelemetryFromSync = true;
            if (p.Length >= 13)
            {
                string[] rParts = p[12].Split(',');
                for (int bi = 0; bi < 8 && bi < rParts.Length; bi++)
                    arr.BayRoles[bi] = (MsrBayRole)ClampInt(ParseInt(rParts[bi]), 0, 8);
            }
            if (p.Length >= 14)
                arr.IsNvmeStandby = ParseInt(p[13]) != 0;
            if (p.Length >= 15)
                arr.PoolName = MsrStorageArrayMath.SanitizePoolName(Unesc(p[14]));
            if (p.Length >= 16)
                arr.ReplicaReservedTb = Math.Max(0f, ParseFloat(p[15]));
            if (p.Length >= 17)
                arr.SanReplicationDelayMs = Math.Max(0f, ParseFloat(p[16]));
            if (p.Length >= 20)
            {
                arr.LiveReadIoGbps = Math.Max(0f, ParseFloat(p[17]));
                arr.LiveWriteIoGbps = Math.Max(0f, ParseFloat(p[18]));
                arr.ActiveTxgFlushGBps = Math.Max(0f, ParseFloat(p[19]));
            }
            return true;
        }

        private static int ClampVlanId(int vlanId) => vlanId <= 1 ? 1 : (vlanId > 4094 ? 4094 : vlanId);
        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float ClampFloat(float v, float min, float max) => v < min ? min : (v > max ? max : v);

        private static int ParseInt(string s, int def = 0) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static long ParseLong(string s, long def = 0L) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : def;

        private static float ParseFloat(string s, float def = 0f) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
    }
}
