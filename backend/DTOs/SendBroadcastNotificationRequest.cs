using System.Text.Json.Serialization;

namespace BuergerbusAPI.DTOs;

/// <summary>
/// Exactly one of <paramref name="Everybody"/>, <paramref name="Roles"/> and <paramref name="UserIds"/> says who gets the
/// mail. Nothing chosen, an empty list or an unknown field is refused, so that a mistake never reaches everybody (F17).
/// <paramref name="Id"/> is chosen by the sender and stays the same when the same mail is sent again after a lost answer.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SendBroadcastNotificationRequest(
    string Subject, string Message, string Type, List<int>? InitiativeIds = null, List<string>? Roles = null, List<int>? UserIds = null, bool Everybody = false, Guid? Id = null);
