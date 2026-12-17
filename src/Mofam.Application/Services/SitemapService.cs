using Microsoft.Extensions.Options;
using Mofam.Application.Abstractions;
using Mofam.Application.Helpers;
using Mofam.Application.IServices;
using Mofam.Domain.Constants;
using Mofam.Domain.Models.Dtos;
using Mofam.Domain.Options;
using Serilog;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;

namespace Mofam.Application.Services;

public sealed class SitemapService(
    IPublishedContentQuery contentQuery,
    IVariationContextAccessor variationContextAccessor,
    IPublishedUrlProvider urlProvider,
    IPropertyValueMapper valueMapper,
    ICachePolicy cachePolicy,
    PageCacheToken pageCacheToken,
    IOptions<CacheOptions> cacheOptions,
    ILogger logger) : ISitemapService
{
    public const string CacheKeyPrefix = "mofam:sitemap:";

    public SitemapListDto? GetSitemap(string? culture)
    {
        using var tracer = new FunctionTracer(loginfile: true);

        try
        {
            // Linked to the publish token, so a publish clears it at once.
            // An empty sitemap is returned but not cached, so one built while the content cache was not ready is not kept.
            SitemapListDto? built = null;
            var cached = cachePolicy.GetOrCreate(
                $"{CacheKeyPrefix}{culture}",
                cacheOptions.Value.Sitemap,
                () => (built = Build(culture)).Total > 0 ? built : null,
                pageCacheToken.Token);

            return cached ?? built;
        }
        catch (Exception ex)
        {
            logger.Error(ex, "GetSitemap failed. Culture={Culture}", culture);
            return null;
        }
    }

    private SitemapListDto Build(string? culture)
    {
        var entries = new List<SitemapEntryDto>();

        // Children lists only the nodes published in the culture of the current request (en by default for the API),
        // so set the requested culture first, or the Arabic sitemap misses pages published only in Arabic.
        if (!string.IsNullOrWhiteSpace(culture))
        {
            variationContextAccessor.VariationContext = new VariationContext(culture);
        }

        foreach (var root in contentQuery.ContentAtRoot())
        {
            Collect(root);
        }

        return new SitemapListDto { Items = entries, Total = entries.Count };

        void Collect(IPublishedContent node)
        {
            if (SitemapConstants.AllowedContentTypes.Contains(node.ContentType.Alias, StringComparer.OrdinalIgnoreCase)
                && node.IsPublished(culture)
                && ToEntry(node, culture) is { } entry)
            {
                entries.Add(entry);
            }

            // Children is obsolete. See SiteRootResolver for the Umbraco 18 note.
#pragma warning disable CS0618
            foreach (var child in node.Children)
#pragma warning restore CS0618
            {
                Collect(child);
            }
        }
    }

    // Null when the page is hidden from the sitemap or has no URL.
    private SitemapEntryDto? ToEntry(IPublishedContent node, string? culture)
    {
        if (valueMapper.Raw(node, CmsConstants.SeoFields.HideFromSitemap, culture) is true) return null;

        var url = urlProvider.GetUrl(node, UrlMode.Default, culture);
        if (string.IsNullOrWhiteSpace(url) || url == "#") return null;

        var lastUpdated = valueMapper.Raw(node, CmsConstants.SeoFields.LastUpdatedDate, culture) is DateTime date && date != default
            ? date
            : node.UpdateDate;

        // The title field of the page. If it is empty, the name of the node in the CMS tree.
        node.Cultures.TryGetValue(culture ?? string.Empty, out var cultureInfo);
        var title = valueMapper.Text(node, CmsConstants.Fields.Title, culture);

        return new SitemapEntryDto
        {
            Name = !string.IsNullOrWhiteSpace(title) ? title.Trim() : cultureInfo?.Name ?? node.Name,
            Url = url,
            ContentType = node.ContentType.Alias,
            LastModified = lastUpdated,
            Priority = valueMapper.Raw(node, CmsConstants.SeoFields.CustomPriority, culture) switch
            {
                int i => i,
                long l => (int)l,
                _ => null,
            },
            ChangeFrequency = ChangeFrequency(node, culture),
        };
    }

    private string? ChangeFrequency(IPublishedContent node, string? culture) =>
        valueMapper.Raw(node, CmsConstants.SeoFields.CustomChangeFrequency, culture) switch
        {
            IEnumerable<string> many => many.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)),
            string one when !string.IsNullOrWhiteSpace(one) => one,
            _ => null,
        };
}
