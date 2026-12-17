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
using Umbraco.Cms.Core.Strings;
using Umbraco.Extensions;

namespace Mofam.Application.Services;

public sealed class ApiService(
    IPublishedContentQuery contentQuery,
    IVariationContextAccessor variationContextAccessor,
    IPageMapper pageMapper,
    IShortStringHelper shortStringHelper,
    ICachePolicy cachePolicy,
    PageCacheToken pageCacheToken,
    IOptions<CacheOptions> cacheOptions,
    ILogger logger) : IApiService
{
    private const string CacheKeyPrefix = "mofam:page:";
    private const string MissKeyPrefix = "mofam:page-miss:";
    private const string SlugMapKeyPrefix = "mofam:slugs:";

    #region Get page

    public PageDto? GetPageBySlug(string contentTypeAlias, string slug, string? culture)
    {
        // Lower case, so "Page" and "page" (or "EN" and "en") share one cache entry.
        var cacheKey = $"{CacheKeyPrefix}{contentTypeAlias.ToLowerInvariant()}:{culture?.ToLowerInvariant()}:{CommonHelper.NormaliseSlug(slug, shortStringHelper)}";
        var missKey = $"{MissKeyPrefix}{cacheKey}";

        // A page that was not found a moment ago is not looked up again.
        if (cachePolicy.TryGet<object>(missKey, out _)) return null;

        // The page cache is linked to a shared token, so a publish in the CMS clears all pages at once.
        // The token is read before the build, so a publish during the build is not missed.
        var token = pageCacheToken.Token;

        var page = cachePolicy.GetOrCreate(
            cacheKey,
            cacheOptions.Value.Page,
            () => BuildPage(contentTypeAlias, slug, culture),
            token);

        // Only short slugs are remembered, so a very long made-up slug cannot fill the memory.
        // A publish clears the entry through the token.
        if (page is null && slug.Length <= GeneralConstants.MaxRememberedSlugLength)
        {
            cachePolicy.Set<object>(missKey, true, cacheOptions.Value.PageNotFound, token);
        }

        return page;
    }

    #endregion

    #region Build page

    // Finds a page by content type and slug in the published content cache, not in Examine.
    // The published cache is ready as soon as the app runs and a publish updates it at once, but the Examine index
    // is empty on a new pod for a few minutes and is a little behind after a publish. A page must not be a 404 for that.
    // The slug map finds the node wherever it is in the tree, so moving a node in the CMS does not break this.
    private PageDto? BuildPage(string contentTypeAlias, string slug, string? culture)
    {
        using var tracer = new FunctionTracer(loginfile: true);

        try
        {
            var wanted = CommonHelper.NormaliseSlug(slug, shortStringHelper);
            if (wanted is null) return null;

            if (!SlugMap(culture).TryGetValue(MapKey(contentTypeAlias, wanted), out var nodeKeys)) return null;

            IPublishedContent? matchedContent = null;
            var matchesCount = 0;

            foreach (var nodeKey in nodeKeys)
            {
                var candidate = contentQuery.Content(nodeKey);

                // The map is rebuilt on a publish, but check the node is still published.
                if (candidate is null || !candidate.IsPublished(culture)) continue;

                matchesCount++;
                matchedContent ??= candidate;
            }

            if (matchedContent is null) return null;

            // Umbraco does not check that a custom slug field is unique, so two nodes can share a slug.
            if (matchesCount > 1)
            {
                logger.Warning(
                    "Duplicate slug '{Slug}' on {Count} '{ContentType}' nodes for culture {Culture} — serving the first",
                    wanted, matchesCount, contentTypeAlias, culture);
            }

            // Detail mode: everything, including detailPageComponents and SEO.
            return pageMapper.Map(matchedContent, culture, PageMapMode.Detail);
        }
        catch (Exception ex)
        {
            logger.Error(
                ex,
                "GetPageBySlug failed. PageContentTypeAlias={PageContentTypeAlias}, Slug={Slug}, Culture={Culture}",
                contentTypeAlias, slug, culture);
            throw;
        }
    }

    #endregion

    #region Slug map

    // The nodes that are published in the culture, by content type and slug. It is cached and linked to the publish
    // token, so a publish rebuilds it on the next request.
    private Dictionary<string, List<Guid>> SlugMap(string? culture)
    {
        var token = pageCacheToken.Token;

        return cachePolicy.GetOrCreate(
                   $"{SlugMapKeyPrefix}{culture?.ToLowerInvariant()}",
                   cacheOptions.Value.SlugMap,
                   // An empty map is not cached (null is never cached), so a map built while the content cache was not
                   // ready does not make every page a 404 for the whole cache time. The next request builds it again.
                   () => BuildSlugMap(culture) is { Count: > 0 } map ? map : null,
                   token)
               ?? [];
    }

    private Dictionary<string, List<Guid>> BuildSlugMap(string? culture)
    {
        var map = new Dictionary<string, List<Guid>>(StringComparer.OrdinalIgnoreCase);

        // Children lists only the nodes published in the culture of the current request. For an API request that is the
        // default culture (en), so set the requested culture first, or a page published only in Arabic is not found.
        if (!string.IsNullOrWhiteSpace(culture))
        {
            variationContextAccessor.VariationContext = new VariationContext(culture);
        }

        foreach (var root in contentQuery.ContentAtRoot())
        {
            Collect(root);
        }

        return map;

        void Collect(IPublishedContent node)
        {
            if (node.IsPublished(culture) && SlugOf(node, culture) is { } nodeSlug)
            {
                var key = MapKey(node.ContentType.Alias, nodeSlug);

                if (!map.TryGetValue(key, out var keys))
                {
                    map[key] = keys = [];
                }

                keys.Add(node.Key);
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

    private static string MapKey(string contentTypeAlias, string slug) => $"{contentTypeAlias}|{slug}";

    // The slug field of the node (the value of the culture, or the one of all cultures). Null when the node has no slug.
    private string? SlugOf(IPublishedContent node, string? culture)
    {
        var property = node.GetProperty(CmsConstants.Fields.Slug);
        var raw = (property?.GetValue(culture) ?? property?.GetValue(null))?.ToString();

        return CommonHelper.NormaliseSlug(raw, shortStringHelper);
    }

    #endregion
}
