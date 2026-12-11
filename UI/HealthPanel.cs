using Dalamud.Bindings.ImGui;
using SentinelHub.Health;
using SentinelHub.Ecosystem;
using SentinelCore.UI;
using Dalamud.Interface.Utility;
namespace SentinelHub.UI;

public sealed class HealthPanel(Func<HealthView> view,Action refresh,Action publicVersions)
{
    public void Draw()
    {
        var v=view();
        ImGui.TextWrapped("Sentinel Health / Dependency Doctor");
        ImGui.TextWrapped("Loaded, responding and ready are different observations. Optional dependencies apply only to their owning features.");
        if(ImGui.Button("Refresh health"))refresh();
        if(ImGui.Button("Fetch public catalog versions"))publicVersions();
        ImGui.TextWrapped(v.CatalogStatus+(v.CatalogAt is {} at?" — "+at.ToLocalTime().ToString("g"):""));
        if(!v.Available)ImGui.TextWrapped("Current inventory unavailable. No cached state is presented as current.");
        foreach (var check in v.Checks)
        {
            var tone = check.State switch
            {
                HealthState.Ready or HealthState.Loaded => SentinelCardTone.Enabled,
                HealthState.Degraded => SentinelCardTone.Error,
                HealthState.IpcUnavailable or HealthState.VersionMismatch or HealthState.DependencyMissing or HealthState.DependencyDisabled => SentinelCardTone.Warning,
                _ => SentinelCardTone.Neutral,
            };
            var status = check.State switch
            {
                HealthState.Missing or HealthState.DependencyMissing => "NOT INSTALLED",
                HealthState.DependencyDisabled => "DISABLED",
                HealthState.IpcUnavailable => "IPC UNAVAILABLE",
                HealthState.VersionMismatch => "VERSION MISMATCH",
                HealthState.DevelopmentBuild => "DEVELOPMENT",
                _ => check.State.ToString().ToUpperInvariant(),
            };
            var name = Catalog.Find(check.Id)?.Name ?? Catalog.Dependencies.FirstOrDefault(x => x.Id == check.Id)?.Name ?? check.Id;
            var provider = check.ProviderHealth switch
            {
                0 => "Ready", 1 => "Automation disabled/paused", 2 => "Degraded", _ => "IPC unavailable / unsupported",
            };
            SentinelStatusCard.Draw(check.Id, name, status, tone, ImGuiHelpers.GlobalScale, check.Explanation,
                ["Runtime: " + check.RuntimeVersion + (check.DevelopmentOverride ? " DEV" : ""),
                    "Public catalog: " + check.PublicVersion, "Provider observation: " + provider]);
        }
    }
}
