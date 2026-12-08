using AutoMapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddAutoMapper(typeof(Program));
builder.Services.AddDbContext<Dz12DbContext>(opt => opt.UseSqlite("Data Source=dz12.db"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Dz12DbContext>();
    db.Database.EnsureCreated();
    if (!db.Products.Any())
    {
        var prod = new CatalogProduct
        {
            Name = "Macbook Pro M4",
            Price = 90000,
            Photos =
            [
                new() { Url = "https://cdn.example.com/1.jpg", Priority = 2, IsMain = false },
                new() { Url = "https://cdn.example.com/2.jpg", Priority = 1, IsMain = false }
            ]
        };
        db.Products.Add(prod);
        db.SaveChanges();
    }
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
app.Run();

public class ProductPhoto
{
    public int Id { get; set; }
    public int CatalogProductId { get; set; }
    public string Url { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool IsMain { get; set; }
}

public class CatalogProduct
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public List<ProductPhoto> Photos { get; set; } = [];
}

public class ProductCardDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? FirstImageUrl { get; set; }
}

public class PhotoResponseDto
{
    public int Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public int Priority { get; set; }
    public bool IsMain { get; set; }
}

public class AddProductPhotoRequest
{
    public int ProductId { get; set; }
    public string? Url { get; set; }
    public int Priority { get; set; } = 1;
    public bool IsMain { get; set; }
    public IFormFile? File { get; set; }
}

public class CatalogProfile : Profile
{
    public CatalogProfile()
    {
        CreateMap<ProductPhoto, PhotoResponseDto>();
        CreateMap<CatalogProduct, ProductCardDto>()
            .ForMember(
                d => d.FirstImageUrl,
                o => o.MapFrom(s => s.Photos
                    .OrderByDescending(p => p.IsMain)
                    .ThenBy(p => p.Priority)
                    .ThenBy(p => p.Id)
                    .Select(p => p.Url)
                    .FirstOrDefault()));
    }
}

public static class PhotoValidator
{
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp"];
    private static readonly string[] MimeTypes = ["image/jpeg", "image/png", "image/webp"];
    private const long MaxSize = 5 * 1024 * 1024;

    public static List<string> Check(AddProductPhotoRequest req)
    {
        var errors = new List<string>();
        if (req.ProductId <= 0) errors.Add("ProductId має бути більшим за 0");
        if (req.Priority < 0) errors.Add("Priority не може бути від'ємним");

        if (req.File is not null)
        {
            if (req.File.Length <= 0 || req.File.Length > MaxSize) errors.Add("Розмір файлу від 1 байта до 5 МБ");
            var ext = Path.GetExtension(req.File.FileName).ToLowerInvariant();
            if (!Extensions.Contains(ext)) errors.Add("Дозволені формати: .jpg, .jpeg, .png, .webp");
            if (!MimeTypes.Contains(req.File.ContentType.ToLowerInvariant())) errors.Add("Недопустимий MIME-тип");
        }
        else if (!string.IsNullOrWhiteSpace(req.Url))
        {
            var trimmed = req.Url.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors.Add("Url має бути коректним http/https посиланням");
            }
            var clean = trimmed.Split('?')[0].ToLowerInvariant();
            if (!Extensions.Any(clean.EndsWith)) errors.Add("Посилання має вести на .jpg, .jpeg, .png або .webp");
        }
        else
        {
            errors.Add("Передайте File або Url");
        }

        return errors;
    }
}

public class Dz12DbContext(DbContextOptions<Dz12DbContext> options) : DbContext(options)
{
    public DbSet<CatalogProduct> Products => Set<CatalogProduct>();
    public DbSet<ProductPhoto> Photos => Set<ProductPhoto>();
}

[ApiController]
[Route("api/products")]
public class ProductsController(Dz12DbContext db, IMapper mapper) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var products = await db.Products.Include(p => p.Photos).AsNoTracking().ToListAsync(ct);
        return Ok(mapper.Map<List<ProductCardDto>>(products));
    }

    [HttpPost("images")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> AddImage([FromForm] AddProductPhotoRequest request, CancellationToken ct)
    {
        var prod = await db.Products.Include(p => p.Photos).FirstOrDefaultAsync(x => x.Id == request.ProductId, ct);
        if (prod is null) return NotFound();

        var errors = PhotoValidator.Check(request);
        if (errors.Count > 0) return BadRequest(new { errors });

        var finalUrl = request.File is not null
            ? $"/uploads/products/{Guid.NewGuid()}{Path.GetExtension(request.File.FileName).ToLowerInvariant()}"
            : request.Url!.Trim();

        var photo = new ProductPhoto
        {
            CatalogProductId = prod.Id,
            Url = finalUrl,
            Priority = request.Priority,
            IsMain = request.IsMain
        };

        db.Photos.Add(photo);
        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            addedPhoto = mapper.Map<PhotoResponseDto>(photo),
            product = mapper.Map<ProductCardDto>(prod)
        });
    }
}
