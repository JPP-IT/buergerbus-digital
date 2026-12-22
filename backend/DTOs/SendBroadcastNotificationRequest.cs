using System.Text.Json.Serialization;
namespace BuergerbusAPI.DTOs;
// Without a choice the mail goes to everybody, so a field that has no effect is refused.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SendBroadcastNotificationRequest(string Subject,string Message,string Type,List<int>? InitiativeIds=null,List<string>? Roles=null,string? RecipientGroup=null);
