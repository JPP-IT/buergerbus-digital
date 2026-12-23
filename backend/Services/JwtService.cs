using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using BuergerbusAPI.Models;
using BuergerbusAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace BuergerbusAPI.Services;

public class JwtService
{
    public const string SessionClaim = "session";

    private readonly IConfiguration _config;
    private readonly AppDbContext _db;

    public JwtService(IConfiguration config, AppDbContext db)
    {
        _config = config;
        _db = db;
    }

    public async Task<string> CreateTokenAsync(RefreshSession session, CancellationToken cancellationToken = default)
    {
        var user = await _db.Benutzer
            .AsNoTracking()
            .Include(item => item.BenutzerRollen)
                .ThenInclude(item => item.Rolle)
            .SingleAsync(item => item.Id == session.UserId, cancellationToken);

        return CreateToken(user, session);
    }

    public string CreateToken(Benutzer user, RefreshSession session)
    {
        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(_config["JWT_SECRET"]!)
        );

        var roles = user.BenutzerRollen
            .Where(r => r.Rolle is not null)
            .Select(r => r.Rolle!.Rollenname)
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct()
            .ToList();
        var activeRole = RolePriorityResolver.ResolveHighestRole(roles);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Email),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim("initiativeId", user.InitiativeId.ToString()),
            // Of the session: the account may have got a new password since it was read.
            new Claim("authVersion", session.AuthVersion.ToString()),
            new Claim(SessionClaim, session.FamilyId.ToString())
        };

        if (!string.IsNullOrWhiteSpace(activeRole))
        {
            claims.Add(new Claim(ClaimTypes.Role, activeRole));
            claims.Add(new Claim("activeRole", activeRole));
        }

        claims.AddRange(roles.Select(r => new Claim("roles", r)));

        var token = new JwtSecurityToken(
            issuer: _config["JWT_ISSUER"],
            audience: _config["JWT_AUDIENCE"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(
                int.Parse(_config["JWT_EXPIRES_MINUTES"] ?? "60")
            ),
            signingCredentials: new SigningCredentials(
                key,
                SecurityAlgorithms.HmacSha256
            )
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
