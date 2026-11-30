using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Kino.Api;

public record LoginReq(string? Email, string? Senha);

public static class AuthEndpoints
{
    public static void Map(WebApplication app)
    {
        // Basic Auth (e-mail + senha) -> devolve JWT. Usuários são criados pelo administrador/seed (sem verificação de e-mail).
        app.MapPost("/auth/login", async (LoginReq req, KinoDb db, JwtSettings jwt) =>
        {
            var email = req.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(req.Senha))
                return Rules.Err(400, "Informe e-mail e senha.");

            var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Email == email);
            // mesma mensagem para e-mail inexistente e senha errada
            if (u is null || !BCrypt.Net.BCrypt.Verify(req.Senha, u.SenhaHash))
                return Rules.Err(401, "E-mail ou senha inválidos.");

            var claims = new[]
            {
                new Claim("sub", u.Id.ToString()),
                new Claim("name", u.Nome),
                new Claim("role", u.Perfil.ToString()),
            };
            var token = new JwtSecurityToken(
                claims: claims,
                expires: DateTime.UtcNow.Add(jwt.Expires),
                signingCredentials: new SigningCredentials(jwt.Key, SecurityAlgorithms.HmacSha256));

            return Results.Ok(new
            {
                token = new JwtSecurityTokenHandler().WriteToken(token),
                usuario = new { u.Id, u.Nome, u.Email, Perfil = u.Perfil.ToString() },
            });
        });

        // O app usa o "perfil" para montar o menu (Admin vê Financeiro; Motorista não)
        app.MapGet("/auth/me", async (ClaimsPrincipal user, KinoDb db) =>
        {
            var u = await db.Usuarios.FindAsync(Rules.UserId(user));
            return u is null
                ? Rules.Err(401, "Usuário não encontrado.")
                : Results.Ok(new { u.Id, u.Nome, u.Email, Perfil = u.Perfil.ToString() });
        }).RequireAuthorization();
    }
}
