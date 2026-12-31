/**
 * 農業部農田水利署新竹管理處 - 公務出差路徑劃設圖台 API (C# ASP.NET Core Minimal API)
 * 適用版本：.NET 8.0 以上
 * 功能：
 * 1. POST /api/trip/init          接收差勤系統傳來的出差單號及起迄點
 * 2. GET  /api/trip/{tripId}      供前端圖台依出差單號取得鎖定之起迄點資料
 * 3. POST /api/trip/{tripId}/save 接收前端圖台劃設完成後的總里程與經過點
 */

using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);

// 1. 註冊 CORS 服務 (允許前端跨網域呼叫)
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

app.UseCors();

// 啟用靜態檔案服務 (可將 index.html 放在 wwwroot 資料夾中直接託管)
app.UseDefaultFiles();
app.UseStaticFiles();

// 模擬資料庫 (使用執行緒安全的 ConcurrentDictionary；實務上請改用 EF Core / SQL Server / PostgreSQL)
var tripStore = new ConcurrentDictionary<string, TripRecord>(StringComparer.OrdinalIgnoreCase);

// 預先塞入一筆測試資料，方便直接開啟測試
tripStore["TEST-001"] = new TripRecord
{
    TripId = "TEST-001",
    Start = new GeoPoint { Name = "新竹管理處本部", Lat = 24.8118, Lng = 120.9702 },
    End = new GeoPoint { Name = "竹北工作站", Lat = 24.8322, Lng = 121.0118 },
    Waypoints = new List<object>(),
    TotalDistanceKm = null,
    Status = "pending",
    CreatedAt = DateTime.UtcNow,
    UpdatedAt = DateTime.UtcNow
};

// 座標驗證輔助函式
static bool IsValidPoint(GeoPoint? point)
{
    return point != null &&
           !string.IsNullOrWhiteSpace(point.Name) &&
           point.Lat is >= -90 and <= 90 &&
           point.Lng is >= -180 and <= 180;
}

/**
 * 1. 接收其他系統 (如差勤系統) 傳來的出差單號與起迄點
 * POST /api/trip/init
 */
app.MapPost("/api/trip/init", (TripInitRequest req, HttpRequest httpRequest) =>
{
    try
    {
        if (string.IsNullOrWhiteSpace(req.TripId))
        {
            return Results.BadRequest(new { success = false, message = "缺少有效的出差單號 (tripId)" });
        }

        if (!IsValidPoint(req.Start) || !IsValidPoint(req.End))
        {
            return Results.BadRequest(new
            {
                success = false,
                message = "起點 (start) 或終點 (end) 格式錯誤，須包含 name(string)、lat(number)、lng(number)"
            });
        }

        var cleanTripId = req.TripId.Trim();
        var record = new TripRecord
        {
            TripId = cleanTripId,
            Start = new GeoPoint { Name = req.Start!.Name.Trim(), Lat = req.Start.Lat, Lng = req.Start.Lng },
            End = new GeoPoint { Name = req.End!.Name.Trim(), Lat = req.End.Lat, Lng = req.End.Lng },
            Waypoints = new List<object>(),
            TotalDistanceKm = null,
            Status = "pending",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        // 儲存或覆寫出差單資料
        tripStore[cleanTripId] = record;

        // 產生供差勤系統導向的前端圖台 URL
        var baseUrl = $"{httpRequest.Scheme}://{httpRequest.Host}";
        var mapUrl = $"{baseUrl}/index.html?tripId={Uri.EscapeDataString(cleanTripId)}";

        return Results.Ok(new
        {
            success = true,
            message = "出差單資料已接收，請導向圖台網址進行路徑劃設",
            tripId = cleanTripId,
            mapUrl
        });
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[POST /api/trip/init Error] {ex}");
        return Results.Problem("伺服器內部錯誤", statusCode: 500);
    }
});

/**
 * 2. 供前端圖台依據 tripId 取得出差單號與起迄點
 * GET /api/trip/{tripId}
 */
app.MapGet("/api/trip/{tripId}", (string tripId) =>
{
    try
    {
        if (!tripStore.TryGetValue(tripId, out var record))
        {
            return Results.NotFound(new
            {
                success = false,
                message = $"查無出差單號：{tripId}"
            });
        }

        return Results.Ok(new
        {
            success = true,
            data = record
        });
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[GET /api/trip/{tripId} Error] {ex}");
        return Results.Problem("伺服器內部錯誤", statusCode: 500);
    }
});

/**
 * 3. 接收前端圖台存檔回傳的核定總里程與經過點
 * POST /api/trip/{tripId}/save
 */
app.MapPost("/api/trip/{tripId}/save", (string tripId, TripSaveRequest req) =>
{
    try
    {
        if (!tripStore.TryGetValue(tripId, out var record))
        {
            return Results.NotFound(new
            {
                success = false,
                message = $"查無出差單號：{tripId}"
            });
        }

        record.TotalDistanceKm = req.TotalDistanceKm;
        record.Waypoints = req.Waypoints ?? new List<object>();
        record.Status = "saved";
        record.UpdatedAt = DateTime.UtcNow;

        tripStore[tripId] = record;

        return Results.Ok(new
        {
            success = true,
            message = "出差路徑與里程已存檔",
            data = record
        });
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[POST /api/trip/{tripId}/save Error] {ex}");
        return Results.Problem("伺服器內部錯誤", statusCode: 500);
    }
});

app.Run();

// === DTO 與資料模型定義 ===

public class GeoPoint
{
    public string Name { get; set; } = string.Empty;
    public double Lat { get; set; }
    public double Lng { get; set; }
}

public class TripInitRequest
{
    public string TripId { get; set; } = string.Empty;
    public GeoPoint? Start { get; set; }
    public GeoPoint? End { get; set; }
}

public class TripSaveRequest
{
    public double TotalDistanceKm { get; set; }
    public List<object>? Waypoints { get; set; }
}

public class TripRecord
{
    public string TripId { get; set; } = string.Empty;
    public GeoPoint Start { get; set; } = new();
    public GeoPoint End { get; set; } = new();
    public List<object> Waypoints { get; set; } = new();
    public double? TotalDistanceKm { get; set; }
    public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}