using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using p48_lessons_asp.Cqrs;
using p48_lessons_asp.Data;
using p48_lessons_asp.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<ShopDbContext>(opt => opt.UseSqlite("Data Source=dz18.db"));
builder.Services.AddScoped<GetProductsQueryHandler>();
builder.Services.AddScoped<GetCreateProductViewModelQueryHandler>();
builder.Services.AddScoped<CreateProductCommandHandler>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
    db.Database.EnsureCreated();
    if (!db.Categories.Any())
    {
        db.Categories.AddRange(
            new CategoryEntity { Id = Guid.Parse("ef2e3af3-ee40-4351-be38-3231b1505a96"), Name = "Most expensive gadgets(Apple)" },
            new CategoryEntity { Id = Guid.Parse("11ba17ad-3ef4-49b2-8a24-194ac2db596f"), Name = "Appliances" },
            new CategoryEntity { Id = Guid.Parse("afe51c95-3926-40c8-8fb3-3374c447ade6"), Name = "Clothes" }
        );
        db.SaveChanges();
    }
    if (!db.Products.Any())
    {
        db.Products.AddRange(
            new ProductEntity { Name = "Macbook Pro M4", Price = 90000, CategoryId = Guid.Parse("ef2e3af3-ee40-4351-be38-3231b1505a96") },
            new ProductEntity { Name = "Samsung Washmachine", Price = 30000, CategoryId = Guid.Parse("11ba17ad-3ef4-49b2-8a24-194ac2db596f") }
        );
        db.SaveChanges();
    }
}
app.MapDefaultControllerRoute();
app.Run();

namespace p48_lessons_asp.Models
{
    public class ProductListItemModel
    {
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string CategoryName { get; set; } = string.Empty;
    }

    public class CreateProductViewModel
    {
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public Guid CategoryId { get; set; }
        public SelectList? Categories { get; set; }
    }
}

namespace p48_lessons_asp.Data
{
    public class CategoryEntity
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class ProductEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public Guid CategoryId { get; set; }
        public CategoryEntity? Category { get; set; }
    }

    public class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
    {
        public DbSet<CategoryEntity> Categories => Set<CategoryEntity>();
        public DbSet<ProductEntity> Products => Set<ProductEntity>();
    }
}

namespace p48_lessons_asp.Cqrs
{
    public record GetProductsQuery();

    public class GetProductsQueryHandler(ShopDbContext db)
    {
        public async Task<List<ProductListItemModel>> HandleAsync(GetProductsQuery query, CancellationToken ct = default)
        {
            return await db.Products
                .Include(p => p.Category)
                .AsNoTracking()
                .Select(p => new ProductListItemModel
                {
                    Name = p.Name,
                    Price = p.Price,
                    CategoryName = p.Category != null ? p.Category.Name : string.Empty
                })
                .ToListAsync(ct);
        }
    }

    public record GetCreateProductViewModelQuery(Guid? SelectedCategoryId = null);

    public class GetCreateProductViewModelQueryHandler(ShopDbContext db)
    {
        public async Task<CreateProductViewModel> HandleAsync(GetCreateProductViewModelQuery query, CancellationToken ct = default)
        {
            var categories = await db.Categories.AsNoTracking().ToListAsync(ct);
            return new CreateProductViewModel
            {
                CategoryId = query.SelectedCategoryId ?? Guid.Empty,
                Categories = query.SelectedCategoryId.HasValue
                    ? new SelectList(categories, "Id", "Name", query.SelectedCategoryId.Value)
                    : new SelectList(categories, "Id", "Name")
            };
        }
    }

    public record CreateProductCommand(string Name, decimal Price, Guid CategoryId);

    public class CreateProductCommandHandler(ShopDbContext db)
    {
        public async Task<bool> HandleAsync(CreateProductCommand command, CancellationToken ct = default)
        {
            var exists = await db.Categories.AnyAsync(c => c.Id == command.CategoryId, ct);
            if (!exists) return false;

            db.Products.Add(new ProductEntity
            {
                Name = command.Name.Trim(),
                Price = command.Price,
                CategoryId = command.CategoryId
            });
            await db.SaveChangesAsync(ct);
            return true;
        }
    }
}

namespace p48_lessons_asp.Controllers
{
    public class ProductController(
        GetProductsQueryHandler getProductsHandler,
        GetCreateProductViewModelQueryHandler getCreateViewModelHandler,
        CreateProductCommandHandler createProductHandler) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Index(CancellationToken ct)
        {
            var products = await getProductsHandler.HandleAsync(new GetProductsQuery(), ct);
            return View(products);
        }

        [HttpGet]
        public async Task<IActionResult> Create(CancellationToken ct)
        {
            var viewModel = await getCreateViewModelHandler.HandleAsync(new GetCreateProductViewModelQuery(), ct);
            return View(viewModel);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateProductViewModel model, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                var invalidVm = await getCreateViewModelHandler.HandleAsync(new GetCreateProductViewModelQuery(model.CategoryId), ct);
                invalidVm.Name = model.Name;
                invalidVm.Price = model.Price;
                return View(invalidVm);
            }

            var created = await createProductHandler.HandleAsync(new CreateProductCommand(model.Name, model.Price, model.CategoryId), ct);
            if (!created)
            {
                ModelState.AddModelError(nameof(model.CategoryId), "Обрана категорія не існує");
                var invalidVm = await getCreateViewModelHandler.HandleAsync(new GetCreateProductViewModelQuery(model.CategoryId), ct);
                invalidVm.Name = model.Name;
                invalidVm.Price = model.Price;
                return View(invalidVm);
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
