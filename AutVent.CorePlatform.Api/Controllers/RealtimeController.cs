using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>Short-lived tickets for live updates (the AutVent chat).</summary>
[Route("api/realtime")]
[Authorize]
public sealed class RealtimeController(IUnitOfWork unitOfWork, IJwtTokenService tokens) : ApiControllerBase
{
    [HttpPost("ticket")]
    [ProducesResponseType(typeof(ApiResponse<RealtimeTicketResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Ticket(CancellationToken cancellationToken)
    {
        var user = await unitOfWork.Query<User>()
            .Include(x => x.Role)
            .FirstOrDefaultAsync(x => x.Id == CurrentUserId && !x.IsDeleted, cancellationToken);
        if (user is null) return Unauthorized<RealtimeTicketResponse>("Sign in again.");

        var (token, expiresAt) = tokens.GenerateRealtimeTicket(user);
        return Ok(ApiResponse<RealtimeTicketResponse>.Ok(new RealtimeTicketResponse { Token = token, ExpiresAt = expiresAt }));
    }
}
