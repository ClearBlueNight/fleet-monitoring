namespace Fleet.Api.Security;

public sealed class CompanyRouteFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        if(!Guid.TryParse(http.GetRouteValue("companyId")?.ToString(), out var routeCompany) || routeCompany != http.User.CompanyId())
        {
            return ValueTask.FromResult<object?>(Results.Problem(
                statusCode: 403, title: "Forbidden",
                detail: "The API key does not belong to this company."
                ));
        }

        return next(context);
    }
}