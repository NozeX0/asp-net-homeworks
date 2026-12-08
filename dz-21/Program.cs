using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddSingleton<ChatHistoryStore>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapHub<ChatHistoryHub>("/hubs/chat");
app.MapGet("/api/chat/history", (ChatHistoryStore store) => Results.Ok(store.GetAll()));
app.Run();

public record ChatHistoryMessage(int Id, string Sender, string Text, DateTime SentAtUtc);

public class ChatHistoryStore
{
    private readonly List<ChatHistoryMessage> _messages = [];
    private readonly object _lock = new();
    private int _nextId = 1;

    public ChatHistoryMessage Add(string sender, string text)
    {
        lock (_lock)
        {
            var msg = new ChatHistoryMessage(_nextId++, sender, text, DateTime.UtcNow);
            _messages.Add(msg);
            return msg;
        }
    }

    public List<ChatHistoryMessage> GetAll()
    {
        lock (_lock)
        {
            return _messages.ToList();
        }
    }
}

public class ChatHistoryHub(ChatHistoryStore store) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var history = store.GetAll();
        await Clients.Caller.SendAsync("ReceiveHistory", history);
        await base.OnConnectedAsync();
    }

    public async Task SendMessage(string sender, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        var cleanSender = string.IsNullOrWhiteSpace(sender) ? "User" : sender.Trim();
        var item = store.Add(cleanSender, message.Trim());
        await Clients.All.SendAsync("ReceiveMessage", item);
    }
}
