namespace Fleet.Api.Security;

public sealed class ApiKeyEntry
{
    public string KeyHash { get; set; } = "";
    public Guid CompanyId { get; set; }
    public string Scope { get; set; } = ""; 
}

public sealed class ApiKeyDirectory(IEnumerable<ApiKeyEntry> entries)
{
    public IReadOnlyList<ApiKeyEntry> Entries { get; } = entries.ToList();
}