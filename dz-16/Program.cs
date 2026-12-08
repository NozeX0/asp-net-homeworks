using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddDbContext<Dz16DbContext>(opt => opt.UseSqlite("Data Source=dz16.db"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtConfig.SecretKey))
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Dz16DbContext>();
    db.Database.EnsureCreated();
    if (!db.Users.Any())
    {
        db.Users.AddRange(
            new UserProfileEntity { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Email = "admin@test.com", Role = "Admin", FullName = "Admin User" },
            new UserProfileEntity { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), Email = "user@test.com", Role = "User" }
        );
        db.SaveChanges();
    }
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public class UserProfileEntity
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = "User";
    public string? FullName { get; set; }
    public DateOnly? BirthDate { get; set; }
}

public class IssueTokenRequest
{
    [Required, EmailAddress] public string Email { get; set; } = string.Empty;
    [Required] public string Role { get; set; } = "User";
}

public class FillProfileRequest
{
    [Required, MinLength(3)] public string FullName { get; set; } = string.Empty;
    [Required] public DateOnly BirthDate { get; set; }
}

public class Dz16DbContext(DbContextOptions<Dz16DbContext> options) : DbContext(options)
{
    public DbSet<UserProfileEntity> Users => Set<UserProfileEntity>();
}

[ApiController]
[Route("api/users")]
public class UsersController(Dz16DbContext db) : ControllerBase
{
    [HttpPost("token")]
    public async Task<IActionResult> IssueToken([FromBody] IssueTokenRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var email = request.Email.Trim().ToLowerInvariant();
        var role = string.Equals(request.Role, "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "User";

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            user = new UserProfileEntity { Id = Guid.NewGuid(), Email = email, Role = role };
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtConfig.SecretKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role)
        };
        var token = new JwtSecurityToken(claims: claims, expires: DateTime.UtcNow.AddDays(1), signingCredentials: creds);
        var jwt = new JwtSecurityTokenHandler().WriteToken(token);

        return Ok(new { user, token = jwt });
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct) =>
        Ok(await db.Users.AsNoTracking().ToListAsync(ct));

    [Authorize]
    [HttpPut("profile")]
    public async Task<IActionResult> FillProfile([FromBody] FillProfileRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        if (request.BirthDate >= DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return BadRequest("Дата народження має бути у минулому");
        }

        var idValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(idValue, out var userId)) return Unauthorized();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound();

        user.FullName = request.FullName.Trim();
        user.BirthDate = request.BirthDate;
        await db.SaveChangesAsync(ct);
        return Ok(user);
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

internal static class JwtConfig
{
    public const string SecretKey = "SuperSecretJwtKeyForHomework2026!987654";
}
