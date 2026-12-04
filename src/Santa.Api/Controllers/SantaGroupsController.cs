using Microsoft.AspNetCore.Mvc;
using Santa.Api.Contracts;
using Santa.Api.Services;

namespace Santa.Api.Controllers;

[ApiController]
[Route("api/groups")]
public sealed class SantaGroupsController(SantaGroupService groups) : ControllerBase
{
    [HttpGet] public Task<IReadOnlyList<object>> List(CancellationToken ct) => groups.List(ct);
    [HttpPost] public async Task<IActionResult> Create(CreateGroupRequest request, CancellationToken ct) => Created("", await groups.Create(request, ct));
    [HttpPost("join")] public async Task<IActionResult> Join(JoinGroupRequest request, CancellationToken ct) => Ok(await groups.Join(request, ct));
    [HttpGet("{groupId:guid}")] public Task<object> Details(Guid groupId, CancellationToken ct) => groups.Details(groupId, ct);
    [HttpPost("{groupId:guid}/draw")] public async Task<IActionResult> Draw(Guid groupId, CancellationToken ct) { await groups.Draw(groupId, ct); return NoContent(); }
    [HttpGet("{groupId:guid}/recipient")] public Task<object> Recipient(Guid groupId, CancellationToken ct) => groups.Recipient(groupId, ct);
    [HttpPut("{groupId:guid}/wishlist")] public async Task<IActionResult> SaveWishlist(Guid groupId, WishlistRequest request, CancellationToken ct) { await groups.SaveWishlist(groupId, request, ct); return NoContent(); }
    [HttpPut("{groupId:guid}/gift-purchased")] public async Task<IActionResult> GiftPurchased(Guid groupId, CancellationToken ct) { await groups.SetGiftStatus(groupId, true, ct); return NoContent(); }
    [HttpPut("{groupId:guid}/gift-received")] public async Task<IActionResult> GiftReceived(Guid groupId, CancellationToken ct) { await groups.SetGiftStatus(groupId, false, ct); return NoContent(); }
    [HttpGet("{groupId:guid}/progress")] public Task<object> Progress(Guid groupId, CancellationToken ct) => groups.Progress(groupId, ct);
    [HttpGet("{groupId:guid}/reveal")] public Task<IReadOnlyList<object>> Reveal(Guid groupId, CancellationToken ct) => groups.Reveal(groupId, ct);
    [HttpPut("{groupId:guid}/reveal")] public async Task<IActionResult> SetRevealed(Guid groupId, [FromBody] bool revealed, CancellationToken ct) { await groups.SetRevealed(groupId, revealed, ct); return NoContent(); }
    [HttpPost("{groupId:guid}/exclusions")] public async Task<IActionResult> Exclusion(Guid groupId, ExclusionRequest request, CancellationToken ct) { await groups.AddExclusion(groupId, request, ct); return NoContent(); }
}
