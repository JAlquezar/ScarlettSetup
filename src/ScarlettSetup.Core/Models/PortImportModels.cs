namespace ScarlettSetup.Core.Models;

public sealed record DetectedPortSource(
    string Label,
    string FolderPath,
    string SuggestedTargetPortId,
    string Hint);

public sealed record PortInspection(
    string SourceFolder,
    string? CompanionBinDir,
    string? CacheDir,
    string? DataDir,
    string? ModsDir,
    string? ShaderReplaceDir,
    string SuggestedTargetPortId,
    string DetectedKindLabel,
    bool HasBinaries,
    bool HasRuntimes,
    int CacheFileCount,
    long CacheBytes,
    int ShaderFileCount,
    int PipelineFileCount,
    bool HasSaves,
    int ModCount,
    string? DetectedVersionTag);

public sealed record PortImportPlan(
    PortInspection Source,
    PortCatalogEntry TargetPort,
    bool IncludeBinaries,
    bool IncludeRuntimes,
    bool IncludeCache,
    bool IncludeSaves,
    bool IncludeMods,
    bool MoveInsteadOfCopy);

public sealed record PortImportResult(
    int FilesTransferred,
    long BytesTransferred,
    string TargetRootDir);
