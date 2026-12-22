using DataViewer.Core.Access;
using Microsoft.AspNetCore.Http.Features;

namespace DataViewer.Server.Access;

public static class UserAccessFeature
{
    /// <summary>この要求を送った人の判定結果。AccessGate を通った後だけ使える。</summary>
    public static UserAccess GetUserAccess(this HttpContext context) => context.Features.GetRequiredFeature<UserAccess>();
}
