using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutVent.CorePlatform.Api.Controllers;

/// <summary>
/// Every automatic email: what each job sends and to whom, what's coming up with its real recipients and
/// content, and the controls to stop it (pause a job or everything, cancel a picked send time, release or
/// discard held emails).
/// </summary>
[Route("api/admin/email-jobs")]
[Authorize(Policy = "PlatformAdminOnly")]
[RequireAdminPermission("admin.overview", "admin.support", "admin.users")]
public sealed class AdminEmailJobsController(IEmailJobsService emailJobs) : ApiControllerBase
{
    // Stopping or sending other people's emails: the admins who can manage workspaces or support.
    private const string Manage = "admin.workspaces.manage";
    private const string Support = "admin.support";

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<EmailJobsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetJobs(CancellationToken cancellationToken) =>
        Result(await emailJobs.GetJobsAsync(cancellationToken));

    [HttpGet("upcoming")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<UpcomingEmailResponse>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUpcoming([FromQuery] int days = 7, CancellationToken cancellationToken = default) =>
        Result(await emailJobs.GetUpcomingAsync(days, cancellationToken));

    /// <summary>Who it would go to and what it would say, from a dry run of the real email code (nothing is sent).</summary>
    [HttpGet("upcoming/preview")]
    [ProducesResponseType(typeof(ApiResponse<EmailPreviewResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PreviewUpcoming([FromQuery] string reference, [FromQuery] int show = 0, CancellationToken cancellationToken = default) =>
        Result(await emailJobs.PreviewUpcomingAsync(reference, show, cancellationToken));

    [HttpPost("upcoming/cancel")]
    [RequireAdminPermission(Manage, Support)]
    [ProducesResponseType(typeof(ApiResponse<UpcomingEmailResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelUpcoming([FromQuery] string reference, CancellationToken cancellationToken) =>
        Result(await emailJobs.CancelScheduledAsync(CurrentUserId, reference, cancellationToken));

    /// <summary>Pause a job, or "all": its emails are held instead of sent until released or discarded.</summary>
    [HttpPut("{jobKey}/pause")]
    [RequireAdminPermission(Manage, Support)]
    [ProducesResponseType(typeof(ApiResponse<EmailJobsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Pause(string jobKey, [FromBody] PauseEmailJobRequest? request, CancellationToken cancellationToken) =>
        Result(await emailJobs.PauseAsync(CurrentUserId, jobKey, request ?? new PauseEmailJobRequest(), cancellationToken));

    [HttpPut("{jobKey}/resume")]
    [RequireAdminPermission(Manage, Support)]
    [ProducesResponseType(typeof(ApiResponse<EmailJobsResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Resume(string jobKey, CancellationToken cancellationToken) =>
        Result(await emailJobs.ResumeAsync(CurrentUserId, jobKey, cancellationToken));

    [HttpGet("held")]
    [ProducesResponseType(typeof(ApiResponse<HeldEmailPageResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHeld([FromQuery] HeldEmailQuery query, CancellationToken cancellationToken) =>
        Result(await emailJobs.GetHeldAsync(query, cancellationToken));

    [HttpGet("held/{id:long}/preview")]
    [ProducesResponseType(typeof(ApiResponse<EmailPreviewResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PreviewHeld(long id, CancellationToken cancellationToken) =>
        Result(await emailJobs.PreviewHeldAsync(id, cancellationToken));

    [HttpPost("held/release")]
    [RequireAdminPermission(Manage, Support)]
    [ProducesResponseType(typeof(ApiResponse<HeldEmailDecisionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Release([FromBody] HeldEmailDecisionRequest request, CancellationToken cancellationToken) =>
        Result(await emailJobs.ReleaseAsync(CurrentUserId, request, cancellationToken));

    [HttpPost("held/discard")]
    [RequireAdminPermission(Manage, Support)]
    [ProducesResponseType(typeof(ApiResponse<HeldEmailDecisionResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Discard([FromBody] HeldEmailDecisionRequest request, CancellationToken cancellationToken) =>
        Result(await emailJobs.DiscardAsync(CurrentUserId, request, cancellationToken));

    private IActionResult Result<T>(ApiResponse<T> response) => StatusCode(response.StatusCode, response);
}
