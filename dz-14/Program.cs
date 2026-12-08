using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddDbContext<Dz14DbContext>(opt => opt.UseSqlite("Data Source=dz14.db"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Dz14DbContext>();
    db.Database.EnsureCreated();
}
app.UseStaticFiles();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
app.Run();

public class FileAssetEntity
{
    public int Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string RelativeUrl { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}

public class Dz14DbContext(DbContextOptions<Dz14DbContext> options) : DbContext(options)
{
    public DbSet<FileAssetEntity> FileAssets => Set<FileAssetEntity>();
}

[ApiController]
[Route("api/product-images")]
public class ProductImagesController(Dz14DbContext db, IWebHostEnvironment env, ILogger<ProductImagesController> logger) : ControllerBase
{
    private static readonly string[] AllowedExt = [".jpg", ".jpeg", ".png", ".webp"];
    private const long MaxBytes = 5 * 1024 * 1024;

    private string GetFolder()
    {
        var webRoot = env.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var dir = Path.Combine(webRoot, "uploads", "products");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct) =>
        Ok(await db.FileAssets.AsNoTracking().ToListAsync(ct));

    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length <= 0 || file.Length > MaxBytes)
        {
            return BadRequest("Файл має бути розміром від 1 байта до 5 МБ");
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExt.Contains(ext))
        {
            return BadRequest("Дозволені формати: .jpg, .jpeg, .png, .webp");
        }

        var fileName = $"{Guid.NewGuid()}{ext}";
        var fullPath = Path.Combine(GetFolder(), fileName);
        await using var fs = System.IO.File.Create(fullPath);
        await file.CopyToAsync(fs, ct);

        var asset = new FileAssetEntity
        {
            FileName = fileName,
            RelativeUrl = $"/uploads/products/{fileName}",
            SizeBytes = file.Length
        };

        db.FileAssets.Add(asset);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Завантажено файл Id={Id}, FileName={FileName}", asset.Id, asset.FileName);
        return Ok(asset);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var asset = await db.FileAssets.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (asset is null) return NotFound();

        var fullPath = Path.Combine(GetFolder(), asset.FileName);
        if (System.IO.File.Exists(fullPath))
        {
            System.IO.File.Delete(fullPath);
            logger.LogInformation("Файл видалено з файлової системи: {FullPath}", fullPath);
        }

        db.FileAssets.Remove(asset);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Запис видалено з БД: Id={Id}", id);
        return NoContent();
    }
}
