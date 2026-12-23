namespace BuergerbusAPI.Services;

public interface ITemporaryParticipantCleanupService
{
    Task<int> CleanupAsync(int? userId = null, CancellationToken cancellationToken = default);
}