using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Application.Services;

public class AuthService
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ITokenService _tokens;

    public AuthService(IAppDbContext db, IPasswordHasher hasher, ITokenService tokens)
    {
        _db = db;
        _hasher = hasher;
        _tokens = tokens;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var username = request.Username?.Trim() ?? string.Empty;
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username, ct);
        if (user is null || !_hasher.Verify(request.Password, user.PasswordHash))
            throw new AuthenticationFailedException("Sai tên đăng nhập hoặc mật khẩu.");

        var (token, expires) = _tokens.CreateAccessToken(user);
        return new LoginResponse(token, expires, user.Role.ToString(), user.StudentId);
    }
}
