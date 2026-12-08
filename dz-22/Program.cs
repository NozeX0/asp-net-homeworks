using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddSingleton<RoomChatStore>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapHub<RoomChatHub>("/hubs/rooms");
app.MapControllers();
app.Run();

public record SendRoomMessageRequest(string Message, string? RoomName = null);

public record RoomChatMessage(
    int Id,
    string Message,
    string Scope,
    string? RoomName,
    string Color,
    DateTime SentAtUtc);

public class RoomChatStore
{
    public static readonly Dictionary<string, string> RoomColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Room1"] = "#3B82F6",
        ["Room2"] = "#10B981"
    };

    public const string GlobalColor = "#8B5CF6";

    private readonly List<RoomChatMessage> _messages = [];
    private readonly object _lock = new();
    private int _nextId = 1;

    public RoomChatMessage AddMessage(string message, string? roomName)
    {
        lock (_lock)
        {
            var trimmedRoom = string.IsNullOrWhiteSpace(roomName) ? null : roomName.Trim();
            var isRoom = trimmedRoom is not null && RoomColors.ContainsKey(trimmedRoom);

            var canonicalRoom = isRoom
                ? RoomColors.Keys.First(k => k.Equals(trimmedRoom, StringComparison.OrdinalIgnoreCase))
                : null;

            var color = canonicalRoom is not null ? RoomColors[canonicalRoom] : GlobalColor;
            var scope = canonicalRoom is not null ? "Room" : "Global";

            var item = new RoomChatMessage(
                _nextId++,
                message.Trim(),
                scope,
                canonicalRoom,
                color,
                DateTime.UtcNow);

            _messages.Add(item);
            return item;
        }
    }

    public List<RoomChatMessage> GetHistory()
    {
        lock (_lock)
        {
            return _messages.ToList();
        }
    }
}

public class RoomChatHub(RoomChatStore store) : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("ReceiveHistory", store.GetHistory());
        await base.OnConnectedAsync();
    }

    public async Task JoinRoom(string roomName)
    {
        if (RoomChatStore.RoomColors.ContainsKey(roomName))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, roomName);
        }
    }

    public async Task LeaveRoom(string roomName)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, roomName);
    }
}

[ApiController]
[Route("api/messages")]
public class MessagesController(RoomChatStore store, IHubContext<RoomChatHub> hubContext) : ControllerBase
{
    [HttpGet("rooms")]
    public IActionResult GetRooms() =>
        Ok(RoomChatStore.RoomColors.Select(r => new { roomName = r.Key, color = r.Value }));

    [HttpGet]
    public IActionResult GetHistory() => Ok(store.GetHistory());

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] SendRoomMessageRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest("Поле message не може бути порожнім");
        }

        if (!string.IsNullOrWhiteSpace(request.RoomName) &&
            !RoomChatStore.RoomColors.ContainsKey(request.RoomName.Trim()))
        {
            return BadRequest("Доступні кімнати: Room1, Room2 або порожнє значення для глобального повідомлення");
        }

        var item = store.AddMessage(request.Message, request.RoomName);

        if (item.RoomName is not null)
        {
            await hubContext.Clients.Group(item.RoomName).SendAsync("ReceiveRoomMessage", item, ct);
        }
        else
        {
            await hubContext.Clients.All.SendAsync("ReceiveGlobalMessage", item, ct);
        }

        return Ok(item);
    }
}
