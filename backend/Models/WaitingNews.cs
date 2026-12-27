namespace BuergerbusAPI.Models;

/// <summary>
/// Something that has happened and that one person may not know yet (F12.6). It is not a mail: what to say is decided when the
/// mail is made, see <see cref="Services.MailBundleService"/>. Afterwards it is deleted.
/// </summary>
public class WaitingNews
{
    public long Id { get; set; }

    /// <summary>Empty once the account is deleted. Then others may have to be told instead.</summary>
    public int? UserId { get; set; }

    // Of the ride or the request. Like them it has no reference, because all of them can be deleted meanwhile.
    public int InitiativeId { get; set; }
    public int? RideId { get; set; }
    public int? RentalRequestId { get; set; }

    /// <summary>The <see cref="Services.RideEvent"/>. For a rental request there is nothing to add.</summary>
    public string? EventJson { get; set; }

    /// <summary>Does not wait for others, see <see cref="Services.MailUrgency"/>.</summary>
    public bool IsUrgent { get; set; }

    /// <summary>
    /// For the disposition: the numbers of all accounts that were told, so one of them takes care of it, and of whoever has
    /// done it. A driver has none.
    /// </summary>
    public string? ToldTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
