namespace ScarlettSetup.Core.Models;

public sealed class PortCatalogEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string GpuTag { get; set; } = "";
    public string RepoOwner { get; set; } = "";
    public string RepoName { get; set; } = "";
    public string TagFilter { get; set; } = "";
    public bool IncludePrereleases { get; set; }
    public string FullAssetPattern { get; set; } = "";
    public string UpdateAssetPattern { get; set; } = "";
    public string Subfolder { get; set; } = "";
    public string ExeRelativePath { get; set; } = "";
    public string LaunchKind { get; set; } = "larp";
    public bool SupportsHeadlessPrecompile { get; set; }
    public string ExtraArgsTemplate { get; set; } = "";
    public List<string> PreserveDirs { get; set; } = new();
}
