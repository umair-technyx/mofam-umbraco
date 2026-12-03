namespace Mofam.Domain.Models.Dtos;

// The sitemap: the pages, then how many there are.
public sealed record SitemapListDto
{
    public IReadOnlyList<SitemapEntryDto> Items { get; init; } = [];
    public int Total { get; init; }
}

// One page of the sitemap. The front end adds its own domain to the url.
public sealed record SitemapEntryDto
{
    public required string Name { get; init; }
    public required string Url { get; init; }
    public required string ContentType { get; init; }
    public DateTime? LastModified { get; init; }
    public int? Priority { get; init; }
    public string? ChangeFrequency { get; init; }
}
