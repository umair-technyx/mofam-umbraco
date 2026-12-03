using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mofam.Application.IServices;
using Mofam.Domain.Constants;
using Mofam.Domain.Models.Common;
using Mofam.Domain.Models.Dtos;

namespace Mofam.CMS.Controllers.Web;

[ApiController]
[Route("api/web")]
public sealed class SitemapController(ISitemapService sitemapService) : ControllerBase
{
    [HttpGet("{culture}/sitemap")]
    public ActionResult<ApiResponse<SitemapListDto>> GetSitemap(string culture)
    {
        var supported = CmsConstants.Cultures.Resolve(culture);
        if (supported is null)
        {
            return BadRequest(ApiResponse<SitemapListDto>.BadRequest("Culture not supported."));
        }

        var data = sitemapService.GetSitemap(supported);

        return data is null
            ? StatusCode(StatusCodes.Status500InternalServerError, ApiResponse<SitemapListDto>.InternalServerError(GeneralConstants.UnexpectedErrorMessage))
            : Ok(ApiResponse<SitemapListDto>.Ok(data, "Sitemap fetched successfully."));
    }
}
