namespace ModularServerRack.UI
{
    internal enum MsrConsoleTabId
    {
        Overview = 0,
        RacksAndServers = 1,
        Groups = 2,
        Security = 3,
        Workloads = 4,
        Contracts = 5,
        Research = 6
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

    /// <summary>
    /// Contract implemented by each Datacenter Console main tab module.
    /// Keeps tab UI state isolated and makes future tabs (e.g. AI Lab) plug-and-play.
    /// </summary>
    internal interface IMsrConsoleTab
    {
        MsrConsoleTabId Id { get; }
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
        void Draw(MsrConsoleContext ctx);
    }
}
