using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.AddControllers();
builder.Services.AddDbContext<Dz13DbContext>(opt => opt.UseSqlite("Data Source=dz13.db"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Dz13DbContext>();
    db.Database.EnsureCreated();
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
app.Run();

public class DbImageRecord
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string Url { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

public class CreateDbImageDto
{
    public int ProductId { get; set; }
    public string Url { get; set; } = string.Empty;
    public bool SimulateFailure { get; set; }
}

public class Dz13DbContext(DbContextOptions<Dz13DbContext> options) : DbContext(options)
{
    public DbSet<DbImageRecord> ProductImages => Set<DbImageRecord>();
}

[ApiController]
[Route("api/product-images")]
public class ProductImagesController(Dz13DbContext db, ILogger<ProductImagesController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct) =>
        Ok(await db.ProductImages.AsNoTracking().ToListAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateDbImageDto dto, CancellationToken ct)
    {
        try
        {
            if (dto.ProductId <= 0 || string.IsNullOrWhiteSpace(dto.Url))
            {
                logger.LogWarning("Невалідні дані зображення: ProductId={ProductId}, Url={Url}", dto.ProductId, dto.Url);
                return BadRequest("ProductId має бути > 0, а Url не може бути порожнім");
            }

            if (dto.SimulateFailure)
            {
                throw new InvalidOperationException("Помилка при записі об'єкту зображення у БД");
            }

            var entity = new DbImageRecord
            {
                ProductId = dto.ProductId,
                Url = dto.Url.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            };

            db.ProductImages.Add(entity);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Створено об'єкт зображення у БД: Id={Id}, ProductId={ProductId}, Url={Url}", entity.Id, entity.ProductId, entity.Url);
            return CreatedAtAction(nameof(GetAll), new { id = entity.Id }, entity);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Помилка при створенні об'єкту зображення у БД для ProductId={ProductId}", dto.ProductId);
            return StatusCode(StatusCodes.Status500InternalServerError, "Помилка при збереженні зображення у БД");
        }
    }
}
