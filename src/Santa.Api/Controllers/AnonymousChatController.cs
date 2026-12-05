using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Santa.Api.Contracts;
using Santa.Api.Services;

namespace Santa.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/groups/{groupId:guid}/chat")]
public sealed class AnonymousChatController(AnonymousChatService chatService) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ChatConversationResponse>> Conversations(
        Guid groupId,
        CancellationToken cancellationToken) =>
        chatService.Conversations(groupId, cancellationToken);

    [HttpGet("{assignmentId:guid}/messages")]
    public Task<IReadOnlyList<AnonymousChatMessageResponse>> Messages(
        Guid groupId,
        Guid assignmentId,
        CancellationToken cancellationToken) =>
        chatService.Messages(groupId, assignmentId, cancellationToken);

    [HttpPost("{assignmentId:guid}/messages")]
    public async Task<IActionResult> Send(
        Guid groupId,
        Guid assignmentId,
        SendAnonymousMessageRequest request,
        CancellationToken cancellationToken)
    {
        var message = await chatService.Send(groupId, assignmentId, request, cancellationToken);
        return CreatedAtAction(nameof(Messages), new { groupId, assignmentId }, message);
    }
}