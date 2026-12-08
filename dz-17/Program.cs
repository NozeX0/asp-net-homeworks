using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddDbContext<Dz17DbContext>(opt => opt.UseSqlite("Data Source=dz17.db"));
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
    var db = scope.ServiceProvider.GetRequiredService<Dz17DbContext>();
    db.Database.EnsureCreated();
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

public class EmailUserState
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public bool IsEmailConfirmed { get; set; }
    public string? Code { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public int FailedAttempts { get; set; }
    public int MaxAttempts { get; set; } = 3;
}

public class Dz17DbContext(DbContextOptions<Dz17DbContext> options) : DbContext(options)
{
    public DbSet<EmailUserState> EmailUsers => Set<EmailUserState>();
}

public class RequireConfirmedEmailAttribute : TypeFilterAttribute
{
    public RequireConfirmedEmailAttribute() : base(typeof(RequireConfirmedEmailFilter)) { }

    private sealed class RequireConfirmedEmailFilter(Dz17DbContext db) : IAsyncAuthorizationFilter
    {
        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (context.HttpContext.User.Identity?.IsAuthenticated != true)
            {
                context.Result = new UnauthorizedResult();
                return;
            }

            var email = context.HttpContext.User.FindFirstValue(ClaimTypes.Email)?.ToLowerInvariant();
            var user = await db.EmailUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email);
            if (user is null || !user.IsEmailConfirmed)
            {
                context.Result = new ObjectResult(new
                {
                    message = "Доступ заборонено: спочатку підтвердіть електронну пошту"
                })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
            }
        }
    }
}

public class StartVerificationRequest
{
    [Required, EmailAddress] public string Email { get; set; } = string.Empty;
}

public class ConfirmEmailCodeRequest
{
    [Required, EmailAddress] public string Email { get; set; } = string.Empty;
    [Required, MinLength(4), MaxLength(8)] public string Code { get; set; } = string.Empty;
}

[ApiController]
[Route("api/email-verification")]
public class EmailVerificationController(Dz17DbContext db, ILogger<EmailVerificationController> logger) : ControllerBase
{
    private static string GenerateSixDigitCode() => RandomNumberGenerator.GetInt32(100000, 999999).ToString();

    private static string CreateJwt(EmailUserState user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtConfig.SecretKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email)
        };
        var token = new JwtSecurityToken(claims: claims, expires: DateTime.UtcNow.AddDays(1), signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [HttpPost("start")]
    public async Task<IActionResult> Start([FromBody] StartVerificationRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.EmailUsers.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
        {
            user = new EmailUserState
            {
                Email = email,
                Code = GenerateSixDigitCode(),
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10),
                FailedAttempts = 0
            };
            db.EmailUsers.Add(user);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Код підтвердження для {Email}: {Code}", user.Email, user.Code);
        }

        return Ok(new
        {
            userId = user.Id,
            email = user.Email,
            isEmailConfirmed = user.IsEmailConfirmed,
            code = user.Code,
            expiresAtUtc = user.ExpiresAtUtc,
            token = CreateJwt(user)
        });
    }

    [HttpPost("resend")]
    public async Task<IActionResult> Resend([FromBody] StartVerificationRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.EmailUsers.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null) return NotFound();
        if (user.IsEmailConfirmed) return Ok("Email вже підтверджено");

        user.Code = GenerateSixDigitCode();
        user.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(10);
        user.FailedAttempts = 0;
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Повторно надіслано код для {Email}: {Code}", user.Email, user.Code);
        return Ok(new { message = "Новий лист із кодом надіслано", code = user.Code, expiresAtUtc = user.ExpiresAtUtc });
    }

    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] ConfirmEmailCodeRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.EmailUsers.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null) return NotFound();
        if (user.IsEmailConfirmed) return Ok("Email вже підтверджено");

        if (user.FailedAttempts >= user.MaxAttempts)
        {
            return BadRequest("Перевищено кількість спроб введення коду. Запитайте новий лист.");
        }

        if (user.ExpiresAtUtc is null || DateTime.UtcNow > user.ExpiresAtUtc)
        {
            return BadRequest("Термін дії коду закінчився. Запитайте новий лист.");
        }

        if (!string.Equals(user.Code, request.Code.Trim(), StringComparison.Ordinal))
        {
            user.FailedAttempts++;
            await db.SaveChangesAsync(ct);
            var remaining = Math.Max(0, user.MaxAttempts - user.FailedAttempts);
            return BadRequest($"Невірний код. Залишилось спроб: {remaining}");
        }

        user.IsEmailConfirmed = true;
        user.Code = null;
        user.ExpiresAtUtc = null;
        user.FailedAttempts = 0;
        await db.SaveChangesAsync(ct);

        return Ok("Електронну пошту успішно підтверджено");
    }

    [Authorize]
    [RequireConfirmedEmail]
    [HttpGet("protected")]
    public IActionResult GetProtected() => Ok("Доступ до авторизованого ендпоінту відкрито: email підтверджено");
}

internal static class JwtConfig
{
    public const string SecretKey = "SuperSecretJwtKeyForHomework2026!987654";
}
