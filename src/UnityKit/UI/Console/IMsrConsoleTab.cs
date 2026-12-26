namespace ModularServerRack.UI
{
    internal enum MsrConsoleTabId
    {
        Overview = 0,
        Hardware = 1,   // Renamed from RacksAndServers (+ Maintenance Mode & Multi-Site)
        MsrVe = 2,      // Virtual Infrastructure & SDN (Groups + Security + Tunnels + VLANs + HA)
        Monitoring = 3, // Health & Triage, All VMs, Rolling Telemetry (+ Multi-Site Scope)
        Contracts = 4,  // Active, Offers (Single Deployment Matrix), Reputation
        Trading = 5,    // Supply Catalog & Deterministic Shuttles, Route Commissioning (Qualification Trials)
        Research = 6,   // Tech Tree (incl. Early T2 Auto-DRS) & R&D Clusters
        Platforms = 7   // Milestone G Endgame Ventures (hidden in Milestone D..F)
    }

    internal enum MsrVeNodeKind
    {
        DatacenterRoot = 0,
        SiteRoot = 1,
        SiteFirewallAndTunnels = 2,
        ClusterRoot = 3,
        ClusterNodes = 4,
        ClusterStorage = 5,
        ClusterVlans = 6,
        ClusterWorkloads = 7,
        SiteUnassigned = 8,
        ClusterPolicies = 9
    }

    internal enum MsrSiteNetworkSubTab
    {
        VlansAndTraffic = 0,
        SatelliteUplinks = 1,
        FirewallAndSecurity = 2,
        MultiSiteTunnels = 3,
        CoreAndAccess = 4
    }

    internal enum MsrMonitoringSubTab
    {
        HealthAndTriage = 0,
        AllVms = 1,
        TelemetryAndCapacity = 2
    }

    internal enum MsrVmTriageFilter
    {
        All = 0,
        IssuesOnly = 1,
        HighDelay = 2,
        ClockCapped = 3,
        Pinned = 4
    }

    internal enum MsrContractsSubTab
    {
        Active = 0,
        Offers = 1,
        Reputation = 2
    }

    internal enum MsrGroupSubTab
    {
        Members = 0,
        Workloads = 1,
        Policy = 2,
        Readiness = 3
    }

    internal enum MsrResearchSubTab
    {
        TechTree = 0,
        Clusters = 1
    }

    internal enum MsrTradingSubTab
    {
        SupplyCatalog = 0,
        RouteCommissioning = 1
    }

    /// <summary>
    /// Contract implemented by each Datacenter Console main tab module.
    /// Keeps tab UI state isolated and makes future tabs (e.g. AI Lab) plug-and-play.
    /// </summary>
    internal interface IMsrConsoleTab
    {
        MsrConsoleTabId Id { get; }
        bool IsVisible(MsrConsoleContext ctx);
        string GetTabLabel(MsrConsoleContext ctx);
        void OnComputerChanged(MsrConsoleContext ctx);
        void OnSnapshotRefreshed(MsrConsoleContext ctx);
        void OnViewOnlyEnforced(MsrConsoleContext ctx);
        bool TryHandleEscape(MsrConsoleContext ctx);
        void OnClose(MsrConsoleContext ctx);
        void Draw(MsrConsoleContext ctx);
    }

    /// <summary>
    /// Contract for standalone/detachable popup telemetry or monitoring windows rendered alongside the console.
    /// </summary>
    internal interface IMsrPopupWindow
    {
        string WindowId { get; }
        bool IsOpen { get; }

        /// <summary>
        /// Monotonic counter incremented whenever this popup is opened or re-requested while already open.
        /// <see cref="MsrDatacenterConsole"/> watches this globally to focus, un-collapse, and bring the popup
        /// to the front automatically without per-button boilerplate.
        /// </summary>
        int FocusVersion { get; }

        void Draw(MsrConsoleContext ctx);
    }
}
