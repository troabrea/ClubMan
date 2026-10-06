using Hangfire.Dashboard;

namespace ClubMan.WebApi.Services;

public class HfAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        return true;
    }
}