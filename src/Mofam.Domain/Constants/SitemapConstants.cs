namespace Mofam.Domain.Constants;

public static class SitemapConstants
{
    // Content types whose published nodes go in the sitemap. To put a new type in the sitemap, add its alias here.
    public static readonly string[] AllowedContentTypes =
    [
        CmsConstants.ContentTypes.Page,
        CmsConstants.ContentTypes.Service,
        CmsConstants.ContentTypes.Resource,
        CmsConstants.ContentTypes.Media,
        CmsConstants.ContentTypes.News,
        CmsConstants.ContentTypes.Story,
        CmsConstants.ContentTypes.Leader,
        CmsConstants.ContentTypes.Provider
    ];
}
