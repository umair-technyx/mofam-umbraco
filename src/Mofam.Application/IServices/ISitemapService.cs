using Mofam.Domain.Models.Dtos;

namespace Mofam.Application.IServices;

// The published pages for the sitemap, in the order of the content tree.
public interface ISitemapService
{
    // Returns null when the sitemap could not be built (the error is logged in the service).
    SitemapListDto? GetSitemap(string? culture);
}
