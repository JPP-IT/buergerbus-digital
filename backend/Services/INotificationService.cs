using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;

namespace BuergerbusAPI.Services;

public interface INotificationService
{
    /// <param name="onlyInitiativeId">The initiative of the disposition, which reaches nobody else. Missing for the administration.</param>
    Task<List<BroadcastRecipientDto>> GetBroadcastRecipientsAsync(int? onlyInitiativeId, CancellationToken ct = default);
    /// <inheritdoc cref="GetBroadcastRecipientsAsync" path="/param"/>
    /// <summary>The broadcast that was already queued under the same id, or null.</summary>
    Task<NotificationResultDto?> FindRepeatedAsync(SendBroadcastNotificationRequest request, int creatorId);
    Task<NotificationResultDto> SendBroadcastAsync(SendBroadcastNotificationRequest request, int creatorId, int? onlyInitiativeId);
    Task SendUserCreatedEmailAsync(Benutzer user, string inviteToken);
    Task<PagedNotificationResultDto> GetNotificationsAsync(int page, int pageSize, string? status, string? type, DateTime? fromUtc);
    Task<NotificationDetailsDto> GetNotificationDetailsAsync(Guid notificationId);
}
