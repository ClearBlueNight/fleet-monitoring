using System.Security.Claims;

namespace Fleet.Api.Security;

public static class ClaimsPrincipalExtensions
{
    public static Guid CompanyId(this ClaimsPrincipal user) => 
        Guid.Parse(user.FindFirst("company_id")?.Value 
            ?? throw new InvalidOperationException("Authenticated request without a company_id claim."));
}