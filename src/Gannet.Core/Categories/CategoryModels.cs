namespace Gannet.Core.Categories;

public static class WellKnownCategoryIds
{
    public static readonly Guid Compressed = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid Documents = Guid.Parse("00000000-0000-0000-0000-000000000002");
    public static readonly Guid Music = Guid.Parse("00000000-0000-0000-0000-000000000003");
    public static readonly Guid Programs = Guid.Parse("00000000-0000-0000-0000-000000000004");
    public static readonly Guid Video = Guid.Parse("00000000-0000-0000-0000-000000000005");
    public static readonly Guid General = Guid.Parse("00000000-0000-0000-0000-000000000006");
    public static readonly Guid[] BuiltIn = { Compressed, Documents, Music, Programs, Video, General };
}

public sealed record DownloadCategory(
    Guid Id, string Name, string FolderName, IReadOnlyList<string> Extensions,
    IReadOnlyList<string> MimePrefixes, bool IsBuiltIn);

public sealed record CategoryStoreSnapshot(IReadOnlyList<DownloadCategory> Categories, int SchemaVersion = 1);

public sealed record CategoryMatchResult(Guid CategoryId, string CategoryName, string Reason);
