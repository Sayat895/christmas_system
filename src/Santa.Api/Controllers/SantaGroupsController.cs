using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Santa.Api.Contracts;
using Santa.Api.Services;
using QRCoder;

namespace Santa.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/groups")]
public sealed class SantaGroupsController(SantaGroupService santaGroupService) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<GroupSummaryResponse>> List(CancellationToken cancellationToken) =>
        santaGroupService.List(cancellationToken);

    [HttpPost]
    public async Task<IActionResult> Create(CreateGroupRequest request, CancellationToken cancellationToken)
    {
        var group = await santaGroupService.Create(request, cancellationToken);
        return CreatedAtAction(nameof(Details), new { groupId = group.Id }, group);
    }

    [HttpPut("{groupId:guid}")]
    public async Task<IActionResult> Update(Guid groupId, UpdateGroupRequest request, CancellationToken cancellationToken)
    {
        await santaGroupService.Update(groupId, request, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{groupId:guid}")]
    public async Task<IActionResult> Delete(Guid groupId, CancellationToken cancellationToken)
    {
        await santaGroupService.Delete(groupId, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{groupId:guid}/membership")]
    public async Task<IActionResult> Leave(Guid groupId, CancellationToken cancellationToken)
    {
        await santaGroupService.Leave(groupId, cancellationToken);
        return NoContent();
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join(JoinGroupRequest request, CancellationToken cancellationToken) =>
        Ok(await santaGroupService.Join(request, cancellationToken));

    [HttpGet("{groupId:guid}")]
    public Task<GroupDetailsResponse> Details(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.Details(groupId, cancellationToken);

    [HttpGet("{groupId:guid}/invite-qr")]
    public async Task<IActionResult> InviteQr(
        Guid groupId,
        [FromQuery] string? url,
        CancellationToken cancellationToken)
    {
        await santaGroupService.Details(groupId, cancellationToken);
        if (string.IsNullOrWhiteSpace(url)
            || url.Length > 2048
            || !Uri.TryCreate(url, UriKind.Absolute, out var inviteUri)
            || inviteUri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("Укажите корректную ссылку-приглашение.");
        }

        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(qrCodeData).GetGraphic(8);
        return Content(svg, "image/svg+xml");
    }

    [HttpPost("{groupId:guid}/draw")]
    public async Task<IActionResult> Draw(Guid groupId, CancellationToken cancellationToken)
    {
        await santaGroupService.Draw(groupId, cancellationToken);
        return NoContent();
    }

    [HttpGet("{groupId:guid}/recipient")]
    public Task<RecipientResponse> Recipient(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.Recipient(groupId, cancellationToken);

    [HttpGet("{groupId:guid}/chat")]
    public Task<IReadOnlyList<ChatPartnerResponse>> ChatPartners(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.ChatPartners(groupId, cancellationToken);

    [HttpGet("{groupId:guid}/chat/{partnerMemberId:guid}")]
    public Task<IReadOnlyList<ChatMessageResponse>> ChatMessages(
        Guid groupId,
        Guid partnerMemberId,
        CancellationToken cancellationToken) =>
        santaGroupService.GetChatMessages(groupId, partnerMemberId, cancellationToken);

    [HttpPost("{groupId:guid}/chat/{partnerMemberId:guid}")]
    public async Task<IActionResult> SendChatMessage(
        Guid groupId,
        Guid partnerMemberId,
        SendChatMessageRequest request,
        CancellationToken cancellationToken)
    {
        await santaGroupService.SendChatMessage(groupId, partnerMemberId, request, cancellationToken);
        return NoContent();
    }

    [HttpGet("{groupId:guid}/wishlist")]
    public Task<WishlistResponse> GetWishlist(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.GetWishlist(groupId, cancellationToken);

    [HttpPut("{groupId:guid}/wishlist")]
    public async Task<IActionResult> SaveWishlist(Guid groupId, WishlistRequest request, CancellationToken cancellationToken)
    {
        await santaGroupService.SaveWishlist(groupId, request, cancellationToken);
        return NoContent();
    }

    [HttpPut("{groupId:guid}/gift-purchased")]
    public async Task<IActionResult> GiftPurchased(Guid groupId, CancellationToken cancellationToken)
    {
        await santaGroupService.SetGiftPurchased(groupId, cancellationToken);
        return NoContent();
    }

    [HttpPut("{groupId:guid}/gift-received")]
    public async Task<IActionResult> GiftReceived(Guid groupId, CancellationToken cancellationToken)
    {
        await santaGroupService.SetGiftReceived(groupId, cancellationToken);
        return NoContent();
    }

    [HttpGet("{groupId:guid}/progress")]
    public Task<GiftProgressResponse> Progress(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.Progress(groupId, cancellationToken);

    [HttpGet("{groupId:guid}/reveal")]
    public Task<IReadOnlyList<RevealedPairResponse>> Reveal(Guid groupId, CancellationToken cancellationToken) =>
        santaGroupService.Reveal(groupId, cancellationToken);

    [HttpPut("{groupId:guid}/reveal")]
    public async Task<IActionResult> SetRevealed(Guid groupId, [FromBody] bool revealed, CancellationToken cancellationToken)
    {
        await santaGroupService.SetRevealed(groupId, revealed, cancellationToken);
        return NoContent();
    }

    [HttpPost("{groupId:guid}/exclusions")]
    public async Task<IActionResult> AddExclusion(Guid groupId, ExclusionRequest request, CancellationToken cancellationToken)
    {
        await santaGroupService.AddExclusion(groupId, request, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{groupId:guid}/exclusions/{exclusionId:guid}")]
    public async Task<IActionResult> RemoveExclusion(Guid groupId, Guid exclusionId, CancellationToken cancellationToken)
    {
        await santaGroupService.RemoveExclusion(groupId, exclusionId, cancellationToken);
        return NoContent();
    }
}
