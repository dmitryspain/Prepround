using Microsoft.AspNetCore.Mvc;
using Prepround.Domain.Shared;

namespace Prepround.Api.Extensions;

public static class ControllerExtensions
{
    /// <summary>One error shape for every failed handler, so clients parse a single format: { code, message }.</summary>
    public static BadRequestObjectResult BadRequestError(this ControllerBase controller, Error error) =>
        controller.BadRequest(new { code = error.Code, message = error.Message });

    /// <summary>The same { code, message } shape with 404: the item does not exist for this user.</summary>
    public static NotFoundObjectResult NotFoundError(this ControllerBase controller, Error error) =>
        controller.NotFound(new { code = error.Code, message = error.Message });

    /// <summary>The same { code, message } shape with 503: the feature is switched off on this server.</summary>
    public static ObjectResult ServiceUnavailableError(this ControllerBase controller, Error error) =>
        controller.StatusCode(StatusCodes.Status503ServiceUnavailable, new { code = error.Code, message = error.Message });
}
